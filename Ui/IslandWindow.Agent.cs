using System.Windows.Automation;

namespace TzOrbity;

/// <summary>
/// Os agentes com a ilha recolhida: uma mini ilha que se desprende quando um começa a trabalhar, conta o que ele faz, fica âmbar
/// quando ele precisa de você e, no fim, mostra o check e volta para dentro. Quem decide o que ela diz é o <see cref="AgentCast"/>.
/// </summary>
public sealed partial class IslandWindow
{
    AgentMini? _agMini;
    AgentPart? _agPart;
    readonly AgentCast _agCast = new();
    readonly DispatcherTimer _agTimer = new();
    /// <summary>De que lado da ilha cada uma ficou: a direita, a não ser que só caiba do outro.</summary>
    bool _agLeft, _dlLeft;
    int _agWay = 1;

    static bool CalmMinis => !S.Animate || Eco.Active || Game.QuietAnimations;

    void HookAgents()
    {
        Svc.Agents.Changed += RefreshMini;
        Approvals.Changed += RefreshMini;
        Hub.TakeOver = TakeAgentNotice;
        _agTimer.Tick += (_, _) => { _agTimer.Stop(); RefreshMini(); };
    }

    void UnhookAgents()
    {
        Svc.Agents.Changed -= RefreshMini;
        Approvals.Changed -= RefreshMini;
        if (Hub.TakeOver == TakeAgentNotice) Hub.TakeOver = null;
        _agTimer.Stop();
        try { _agMini?.Dot.Halt(); _agMini?.Close(); } catch { }
        _agMini = null;
    }

    /// <summary>O balão daria o mesmo recado duas vezes e cobriria a animação: com a pílula parada, quem avisa é a mini ilha.</summary>
    bool TakeAgentNotice(InboxItem it)
    {
        if (!it.AppId.StartsWith("agent:", StringComparison.Ordinal) || !S.IsOn("ai")) return false;
        // Com a mídia em tela cheia a mini ilha está coberta: o aviso sai no balão, que sobe por cima dela.
        if (RenderOnly || _closed || !IsVisible || _st != St.Collapsed || _moving || _stage != null) return false;
        _agCast.Notice(it.AppId[6..], it.Text, it.Title == "Tarefa concluída", DateTime.UtcNow);
        Dispatcher.InvokeAsync(RefreshMini, DispatcherPriority.Background);
        return true;
    }

    void UpdateAgent()
    {
        var all = S.IsOn("ai") ? Svc.Agents.Statuses : Array.Empty<AgentStatus>();
        var now = DateTime.UtcNow;
        _agPart = _agCast.Look(all, now, Dnd.Active || !S.BannerEnabled);
        _agTimer.Stop();
        if (_agCast.Next is { } next) { _agTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(20, (next - now).TotalMilliseconds + 20)); _agTimer.Start(); }
        SyncAgentMini();
        if (AgentOn && _agPart is { } part && _agMini is { IsVisible: true } mini) DressAgent(mini.Dot, part, S.Animate);
        WatchAway();
    }

    void DressAgent(AgentDot dot, AgentPart part, bool animate)
    {
        if (Svc.Agents.Statuses.FirstOrDefault(a => a.Id == part.Id) is not { } agent) return;
        dot.Dress(MiniFill(), _outline.Stroke);
        dot.Show(new AgentFace(agent.Id, agent.Name, agent.Letter, agent.ColorHex, part.Phase, part.Message, part.Others), animate, CalmMinis, _agWay);
        string does = part.Phase switch
        {
            AgentPhase.Waiting => "precisa de você",
            AgentPhase.Done => "terminou",
            AgentPhase.Error => "parou por um erro",
            _ => "está trabalhando"
        };
        string tip = $"{agent.Name} {does}" + (part.Message.Length > 0 ? "\n" + part.Message : "") + "\nClique para ver" + (part.Others > 0 ? "\nDeslize para os lados para trocar de agente" : "");
        if (Equals(dot.ToolTip, tip)) return;
        dot.ToolTip = tip;
        AutomationProperties.SetName(dot, $"{agent.Name} {does}. {part.Message}");
    }

    /// <summary>Deslizou na mini ilha: outro agente vem para a frente, entrando do lado para onde a mão puxou.</summary>
    internal bool TurnAgent(int way)
    {
        if (!_agCast.Turn(Svc.Agents.Statuses, way)) return false;
        _agWay = way;
        try { RefreshMini(); } finally { _agWay = 1; }
        return true;
    }

    void SyncAgentMini()
    {
        if (RenderOnly || _closed) return;
        bool place = SidesReady, fresh = _agMini is not { IsVisible: true };
        if (fresh && !(AgentOn && place && _dlMini is not { IsVisible: true })) return;
        if (!place)
        {
            if (SidesFold) _agMini!.Dot.Exit(true); else DropAgentMini();
            return;
        }
        if (_agMini == null)
        {
            _agMini = new AgentMini();
            _agMini.Dot.Gone += () => { if (!AgentOn || _st != St.Collapsed) DropAgentMini(); SyncDownload(); SyncCallMini(); };
            _agMini.Dot.Swiped += TurnAgent;
            _agMini.Dot.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (_agMini.Dot.TookSwipe || _agPart is not { } part) return;
                AiPage.Wanted = part.Id;
                _agCast.Seen();
                OpenPage("ai");
            };
        }
        var dot = _agMini.Dot;
        if (fresh && _agPart is { } first) DressAgent(dot, first, false);
        _agLeft = PutRight(_agMini, fresh);
        if (!AgentOn) dot.Exit(S.Animate);
        else if (fresh || dot.Leaving) dot.Enter(S.Animate);
    }

    internal AgentDot? LiveAgent => _agMini is { IsVisible: true } mini ? mini.Dot : null;

    /// <summary>Conferência ao vivo: um clique no meio dela chega nela, segundo o Windows, e abre os Agentes. Não mexe no mouse.</summary>
    internal bool LiveAgentClick()
    {
        if (LiveAgent is not { } dot) return false;
        var body = dot.Body;
        var p = dot.PointToScreen(new Point(body.X + body.Width / 2, body.Y + body.Height / 2));
        if (Native.WindowFromPoint(new Native.POINT { X = (int)p.X, Y = (int)p.Y }) != new System.Windows.Interop.WindowInteropHelper(_agMini!).Handle) return false;
        dot.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = MouseLeftButtonUpEvent });
        return _st == St.Expanded && CurrentPage() is AiPage;
    }

    void DropAgentMini()
    {
        if (_agMini == null) return;
        _agMini.Dot.Halt();
        _agMini.Dot.Forget();
        if (_agMini.IsVisible) _agMini.Hide();
    }
}
