namespace TzOrbity;

/// <summary>Liga uma barra de progresso ao tempo da faixa. Usada pela página Mídia e pelo widget do Início.</summary>
internal static class SeekBar
{
    const double Step = 5, Leap = 30;      // segundos das setas e do PageUp/PageDown, como nos players

    /// <summary><paramref name="preview"/> recebe (segundos, duração) enquanto arrasta; <paramref name="settle"/> roda quando a barra solta.</summary>
    public static void Bind(PillSlider bar, Action<double, double> preview, Action settle)
    {
        bar.Changed += v => { double d = Svc.Media.Timeline().dur; if (bar.Dragging) preview(v * d, d); };
        bar.Committed += v => { Svc.Media.Seek(v * Svc.Media.Timeline().dur); settle(); };
        bar.Cancelled += settle;
        bar.IsVisibleChanged += (_, _) => { if (!bar.IsVisible) bar.CancelDrag(); };
        Sync(bar);
    }

    /// <summary>A cada tique e a cada mudança da mídia. Trocar de faixa no meio do arrasto o cancela: o ponto escolhido era da outra.</summary>
    public static void Sync(PillSlider bar)
    {
        var m = Svc.Media;
        var (_, d) = m.Timeline();
        var track = (m.AppId, m.Title, m.Artist);
        if (bar.Tag is not ValueTuple<string, string, string> was || was != track) { bar.CancelDrag(); bar.Tag = track; }
        bool can = m.CanSeek && d > 0;
        if (can) { bar.KeyStep = Math.Min(1, Step / d); bar.JumpStep = Math.Min(1, Leap / d); }
        bar.ReadOnly = !can;
    }
}
