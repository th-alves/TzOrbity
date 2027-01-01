using System.Windows.Automation;

namespace TzOrbity;

/// <summary>
/// A chamada do Discord com a ilha fechada. Sozinha, ocupa a pílula, com a aurora atrás. Com música ou timer, vira uma mini ilha ao
/// lado, sempre à esquerda, e a pílula continua deles.
/// </summary>
public sealed partial class IslandWindow
{
    readonly CallStrip _call = new();
    readonly CallCast _callCast = new();
    readonly Aurora _miniAurora = new() { Opacity = .9 };
    readonly DispatcherTimer _callT = new();
    DiscordMini? _dcMini;
    bool _dcLeft, _dcOuter;

    static bool CallOn => S.DiscordPill && S.IsOn("discord") && Svc.Discord.View.InCall;
    bool CallMiniOn => CallOn && _live != Live.Call;

    void HookDiscord()
    {
        Svc.Discord.Changed += OnCall;
        DiscordFaces.Arrived += OnCallFace;
        _callT.Tick += (_, _) => { _callT.Stop(); OnCall(); };
        _awayT.Tick += (_, _) => LookAway();
        _call.Who.MouseLeftButtonDown += (_, e) => e.Handled = true;
        _call.Who.MouseLeftButtonUp += (_, e) => { e.Handled = true; OpenPage("discord"); };
        _call.Who.ToolTip = "Abrir a chamada";
        _call.Mic.MouseLeftButtonDown += (_, e) => e.Handled = true;
        _call.Mic.MouseLeftButtonUp += (_, e) => { e.Handled = true; Svc.Discord.ToggleMute(); };
        // Em cima dos botões a ilha não abre sozinha: ela cobriria o que a pessoa ia clicar.
        foreach (var part in new[] { _call.Who, _call.Mic })
        {
            part.MouseEnter += (_, _) => _hoverT.Stop();
            part.MouseLeave += (_, _) => { if (_st == St.Collapsed && S.ExpandOnHover && !_noExpand && _island.IsMouseOver) { _hoverT.Interval = TimeSpan.FromMilliseconds(S.HoverDelayMs); _hoverT.Start(); } };
        }
        AutomationProperties.SetName(_call.Who, "Abrir a chamada do Discord");
    }

    void UnhookDiscord()
    {
        Svc.Discord.Changed -= OnCall;
        DiscordFaces.Arrived -= OnCallFace;
        _callT.Stop(); _awayT.Stop();
        _call.Wake(false); _miniAurora.Show(false, false);
        try { _dcMini?.Dot.Halt(); _dcMini?.Dot.Forget(); _dcMini?.Close(); } catch (Exception e) { Log.Write(e); }
        _dcMini = null;
    }

    /// <summary>A pílula saiu de vista: nada dela pede quadros nem o medidor de voz.</summary>
    void RestCall() { _callT.Stop(); _call.Wake(false); _miniAurora.Show(_live == Live.Call, false); _dcMini?.Dot.Quiet(); }

    /// <summary>A economia ou um jogo começou ou acabou: as animações param ou voltam já, sem esperar alguém falar.</summary>
    void PaceCall() { if (!_closed && _st == St.Collapsed && CanPollPages && (_live == Live.Call || _dcMini is { IsVisible: true })) OnCall(); }

    /// <summary>
    /// Antes de fechar o TzOrbity: sem a ilha, o microfone fica como o Discord quiser. Quem o silenciou por aqui é lembrado disso.
    /// </summary>
    internal static bool MayLeave() => !Svc.Discord.MuteDependsOnUs || LeaveCallDialog.Ask();

    void OnCallFace() { _call.Who.InvalidateVisual(); _dcMini?.Dot.InvalidateVisual(); }

    // A fala muda várias vezes por segundo: só refaz a pílula inteira quando ela troca de modo.
    void OnCall()
    {
        if (_st == St.Expanded || !CanPollPages) return;
        bool shown = _live == Live.Call || _dcMini is { IsVisible: true };
        if (CallOn != shown) { RefreshMini(); return; }
        if (!shown) return;
        try
        {
            double before = _liveExtra;
            UpdateCall();
            if (_live == Live.Call) FitLive();
            if (Math.Abs(before - _liveExtra) > .5) SyncMiniOrb();
        }
        catch (Exception e) { Log.Write(e); }
    }

    /// <summary>O que dizer enquanto ninguém fala: o tempo, se a ilha viu a entrada; senão, só que há uma chamada.</summary>
    internal static string CallIdle(CallView v, DateTime now) =>
        v.Route == VoiceRoute.Lost ? "Sem conexão" : v.Elapsed(now) ?? "Em chamada";

    void UpdateCall()
    {
        var view = Svc.Discord.View;
        var now = DateTime.UtcNow;
        var (cast, more, next) = _callCast.Look(view, now);
        _callT.Stop();
        if (CallOn && next is { } at) { _callT.Interval = TimeSpan.FromMilliseconds(Math.Max(20, (at - now).TotalMilliseconds + 20)); _callT.Start(); }
        string idle = CallIdle(view, now);
        bool pill = _live == Live.Call, seen = pill && !_underStage && CanPollPages && _st == St.Collapsed && !_minisRest;
        _miniAurora.Show(pill, seen);
        if (pill)
        {
            _call.Actor.Size = Math.Clamp(S.CollapsedHeight * .69, 14, 27);
            _call.Actor.Set(view, cast, more, idle, S.Animate && !RenderOnly && !CallArt.Calm && !_minisRest);
            string mic = view.MicOff ? "Abrir o microfone" : "Silenciar o microfone";
            if (!Equals(_call.Mic.ToolTip, mic)) { _call.Mic.ToolTip = mic; AutomationProperties.SetName(_call.Mic, mic); }
        }
        _call.Wake(seen);
        SyncCallMini();
        if (!_callT.IsEnabled && (pill ? _call.Actor : LiveCallDot?.Actor)?.ShrinksIn(Environment.TickCount64) is { } left) { _callT.Interval = TimeSpan.FromMilliseconds(left + 60); _callT.Start(); }
        if (_dcMini is { IsVisible: true } mini && CallMiniOn) DressCall(mini.Dot, view, cast, more, idle, S.Animate);
        WatchAway();
    }

    void DressCall(DiscordDot dot, CallView view, IReadOnlyList<CallPerson> cast, int more, string idle, bool animate)
    {
        dot.Dress(MiniFill(), _outline.Stroke);
        dot.Show(view, cast, more, idle, animate, CallArt.Calm || _minisRest);
        string who = cast.Count > 0 ? CallActor.Names(cast, more) + (cast.Count > 1 ? " estão falando" : " está falando") : view.Room;
        string tip = who + "\nClique para abrir a chamada\nNo microfone, " + (view.MicOff ? "clique para abrir" : "clique para silenciar");
        if (Equals(dot.ToolTip, tip)) return;
        dot.ToolTip = tip; AutomationProperties.SetName(dot, "Chamada do Discord. " + who);
    }

    /// <summary>O lado do agente ou do download, se um deles está em cena.</summary>
    bool? SlotSide => _agMini is { IsVisible: true } ? _agLeft : _dlMini is { IsVisible: true } ? _dlLeft : null;

    void SyncCallMini()
    {
        if (RenderOnly || _closed) return;
        bool on = CallMiniOn, place = SidesReady, fresh = _dcMini is not { IsVisible: true };
        if (fresh && !(on && place)) return;
        if (!place)
        {
            if (SidesFold && !_dcOuter) _dcMini!.Dot.Exit(true); else DropCallMini();
            return;
        }
        if (_dcMini == null)
        {
            _dcMini = new DiscordMini();
            _dcMini.Dot.Gone += () => { if (!CallMiniOn || _st != St.Collapsed) DropCallMini(); };
            _dcMini.Dot.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (_dcMini.Dot.MicZone.Contains(e.GetPosition(_dcMini.Dot))) Svc.Discord.ToggleMute(); else OpenPage("discord");
            };
        }
        var dot = _dcMini.Dot;
        var (size, rest) = MiniFit(S.CollapsedHeight, Floating);
        if (fresh)
        {
            dot.Fit(size, rest, true);
            var now = DateTime.UtcNow;
            var (cast, more, _) = _callCast.Look(Svc.Discord.View, now);
            DressCall(dot, Svc.Discord.View, cast, more, CallIdle(Svc.Discord.View, now), false);
        }
        var (body, dpi, roomLeft, roomRight) = Sides();
        // Por fora: o quanto a vizinha avança a partir da pílula, com o mesmo vão entre as duas.
        double push = SlotSide == null ? 0 : (_agMini is { IsVisible: true } ? _agMini.Dot.Wide : _dlMini!.Dot.Wide) + (Floating ? rest : 8);
        if (CallSpot(SlotSide, (l, outer) => dot.Squeeze((l ? roomLeft : roomRight) - (outer ? push : 0))) is not { } at) { if (!fresh) DropCallMini(); return; }
        bool moved = !fresh && (_dcLeft != at.Left || _dcOuter != at.Outer);
        (_dcLeft, _dcOuter) = at;
        dot.Fit(size, rest, at.Left);
        var spot = MiniPlace(body, dpi, Floating, S.CollapsedHeight, at.Left);
        if (at.Outer) spot.X += (at.Left ? -push : push) * dpi;
        // Por fora, a gota sairia da vizinha, não da ilha: aparece pronta no lugar.
        if (fresh || moved) dot.Enter(S.Animate && !at.Outer);
        _dcMini.Put(_hwnd, spot.X, spot.Y, MiniDrop.Room(size, rest), dpi);
        if (!on) { if (at.Outer) DropCallMini(); else dot.Exit(S.Animate); }
        else if (dot.Leaving) dot.Enter(S.Animate && !at.Outer);
    }

    void DropCallMini()
    {
        _dcOuter = false;
        if (_dcMini == null) return;
        _dcMini.Dot.Halt(); _dcMini.Dot.Forget();
        if (_dcMini.IsVisible) _dcMini.Hide();
    }

    internal CallStrip LiveCall => _call;
    internal Live LiveMode => _live;
    internal Rect LiveClockBounds => new(_miniClock.TranslatePoint(default, this), _miniClock.RenderSize);
    internal DiscordDot? LiveCallDot => _dcMini is { IsVisible: true } mini ? mini.Dot : null;
}
