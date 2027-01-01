using System.Windows.Interop;

namespace TzOrbity;

/// <summary>O Mini Orb na tela: mostra o <see cref="MiniOrbActor"/> em volta do topo da pílula, em <see cref="Origin"/>.</summary>
sealed class MiniOrbView : FrameworkElement
{
    public MiniOrbActor Actor { get; } = new();
    /// <summary>O meio do topo da pílula nas coordenadas deste elemento.</summary>
    public Point Origin { get; set; }

    protected override void OnRender(DrawingContext dc)
    {
        dc.PushTransform(new TranslateTransform(Origin.X, Origin.Y));
        Actor.Draw(dc);
        dc.Pop();
    }

    /// <summary>Só o corpo recebe o mouse; chapéu, luz e faíscas não.</summary>
    protected override HitTestResult? HitTestCore(PointHitTestParameters p) =>
        Actor.State == MiniOrbActor.Phase.Free && (p.HitPoint - Origin - (Vector)Actor.At).LengthSquared <= Actor.Radius * Actor.Radius * 1.12
            ? new PointHitTestResult(this, p.HitPoint) : null;
}

/// <summary>
/// O palco do Mini Orb: uma janela em camadas do tamanho do que ele percorre, para o chapéu e as faíscas não serem cortados na
/// silhueta. Encaixado na pílula, ela fica logo acima da ilha; solto em volta, logo abaixo, para ele passar por trás. Atravessa o mouse, menos quando o cursor está no corpo.
/// </summary>
sealed class MiniOrbStage : Window
{
    public IntPtr Handle { get; private set; }
    (int X, int Y, int W, int H) _at;
    bool _through = true, _over;

    public MiniOrbStage(MiniOrbView view)
    {
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; ShowActivated = false; Focusable = false; Topmost = true; WindowStartupLocation = WindowStartupLocation.Manual;
        Title = "TzOrbity: Mini Orb"; Content = view; Width = Height = 1;
        ScreenCapture.Watch(this);
        SourceInitialized += (_, _) =>
        {
            Handle = new WindowInteropHelper(this).Handle;
            // Janela em camadas volta da placa de vídeo para a memória a cada quadro. Nesta, tão pequena, desenhar direto
            // no processador gasta quase metade.
            if (HwndSource.FromHwnd(Handle)?.CompositionTarget is { } target) target.RenderMode = RenderMode.SoftwareOnly;
            Native.SetWindowLong(Handle, Native.GWL_EXSTYLE, Native.GetWindowLong(Handle, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT);
        };
    }

    /// <summary>Deixa o mouse passar para o app de baixo, ou não.</summary>
    public void Through(bool on)
    {
        if (_through == on || Handle == IntPtr.Zero) return;
        _through = on;
        int ex = Native.GetWindowLong(Handle, Native.GWL_EXSTYLE);
        Native.SetWindowLong(Handle, Native.GWL_EXSTYLE, on ? ex | Native.WS_EX_TRANSPARENT : ex & ~Native.WS_EX_TRANSPARENT);
    }

    /// <summary>Põe a janela no lugar, em pixels do sistema, colada na ilha: por cima dela (<paramref name="over"/>) ou por baixo.</summary>
    public void Put(Window home, IntPtr island, int x, int y, Size room, double dpi, bool over)
    {
        var at = (x, y, (int)Math.Ceiling(room.Width * dpi), (int)Math.Ceiling(room.Height * dpi));
        bool shown = IsVisible;
        // Dono e filha: ao subir a ilha (qualquer coisa que a traga para a frente), o Windows leva o palco junto. Sem isso a pílula passava por cima dele, e
        // ao abrir aparecia como uma barra preta atravessando o Mini Orb.
        if (Owner != (over ? home : null)) Owner = over ? home : null;
        IntPtr above = over ? Native.GetWindow(island, Native.GW_HWNDPREV) : IntPtr.Zero;
        // A ilha pode ter subido sozinha: a vizinhança é conferida mesmo com ele parado.
        bool near = over ? above == Handle : Native.GetWindow(island, Native.GW_HWNDNEXT) != IntPtr.Zero && !_over;
        if (shown && at == _at && near) return;
        (_at, _over) = (at, over);
        Width = room.Width; Height = room.Height;
        if (!shown) Show();
        uint how = Native.SWP_NOACTIVATE;
        if (over && above == Handle) how |= Native.SWP_NOZORDER;
        Native.SetWindowPos(Handle, !over ? island : above == IntPtr.Zero ? new IntPtr(-1) : above, at.x, at.y, at.Item3, at.Item4, how);
    }
}
