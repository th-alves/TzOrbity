namespace TzOrbity;

/// <summary>A cor de cada estado de um agente.</summary>
internal static class AgentFx
{
    static readonly Color Mint = Color.FromRgb(0x7E, 0xEB, 0xB0), Amber = Color.FromRgb(0xFF, 0xC8, 0x6B), Gray = Color.FromRgb(0x8A, 0x8A, 0x92);

    /// <summary>A cor de cada estado; executando usa a cor do próprio agente.</summary>
    public static Color Ink(AgentPhase phase, Color agent) => phase switch
    {
        AgentPhase.Available => Mint,
        AgentPhase.Running => Lighten(agent),
        AgentPhase.Waiting => Amber,
        AgentPhase.Analyzing => ((SolidColorBrush)K.Sky).Color,
        AgentPhase.Finishing => ((SolidColorBrush)K.Violet).Color,
        AgentPhase.Done => Color.FromRgb(0x4C, 0xD9, 0x7B),
        AgentPhase.Error => ((SolidColorBrush)K.Red).Color,
        _ => Gray
    };

    static Color Lighten(Color c) => Color.FromRgb((byte)(c.R + (255 - c.R) * .28), (byte)(c.G + (255 - c.G) * .28), (byte)(c.B + (255 - c.B) * .28));
}
