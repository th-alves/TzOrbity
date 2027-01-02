namespace TzOrbity;

/// <summary>Na versão da Microsoft Store não há a chamada do Discord (IslandWindow.Discord.cs): nada aparece nem impede de fechar.</summary>
public sealed partial class IslandWindow
{
    const bool CallOn = false;
    internal static bool MayLeave() => true;
    void SyncCallMini() { }
    /// <summary>Lá, é daqui que começa a conferência de alguém no PC; o agente também depende dela.</summary>
    void UpdateCall() => WatchAway();
    internal Live LiveMode => _live;
    internal Rect LiveClockBounds => new(_miniClock.TranslatePoint(default, this), _miniClock.RenderSize);
}
