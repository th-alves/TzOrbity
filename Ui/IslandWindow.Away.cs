using System.Windows.Threading;

namespace TzOrbity;

/// <summary>
/// Sem ninguém no PC, a chamada e o agente da ilha recolhida param de se mexer, pela mesma regra do Mini Orb (<see cref="UserAway"/>).
/// Só o movimento: tempo, quem fala, mudo, conclusão, erro e pedido continuam trocando na hora. <c>Tz.Blink.RestMinis = false</c> desliga.
/// </summary>
public partial class IslandWindow
{
    readonly DispatcherTimer _awayT = new();
    /// <summary>Ninguém no PC: a chamada e o agente estão parados.</summary>
    bool _minisRest;
    internal bool MinisRest => _minisRest;
    /// <summary>Harness: como se o Windows estivesse bloqueado ou o PC, dormindo.</summary>
    internal void LiveSleep(bool on) => SetAsleep(on);

    bool MinisShown => !_closed && !RenderOnly && S.Animate && CanPollPages && _st == St.Collapsed
        && (_agMini is { IsVisible: true }
#if !LOJA
            || _live == Live.Call || _dcMini is { IsVisible: true }
#endif
        );

    /// <summary>Chamado por quem desenha a chamada ou o agente: começa a olhar, se há o que parar.</summary>
    void WatchAway()
    {
        if (!Tz.Blink.RestMinis) return;
        if (!_awayT.IsEnabled || !MinisShown) LookAway();
        _agMini?.Dot.Rest(_minisRest);
    }

    void LookAway()
    {
        _awayT.Stop();
        bool shown = MinisShown, away = shown && UserAway(), changed = away != _minisRest;
        _minisRest = away;
        if (shown)
        {
            // Presente, a conferência pode tardar; ausente, a volta tem de ser notada logo.
            double left = Tz.Blink.AwayAfterSeconds - IdleFor();
            _awayT.Interval = TimeSpan.FromSeconds(away ? .15 : Math.Clamp(left, 5, 30));
            _awayT.Start();
        }
        if (!changed) return;
        _agMini?.Dot.Rest(away);
#if !LOJA
        PaceCall();
#endif
    }
}
