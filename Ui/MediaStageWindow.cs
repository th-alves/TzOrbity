using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace TzOrbity;

/// <summary>
/// As contas da passagem ilha ↔ tela cheia: a ilha prende o fôlego, abre para os lados e escorre para baixo, com a barriga na frente
/// dos cantos, como um líquido. Só números: quem desenha é o <see cref="StageVeil"/>.
/// </summary>
internal static class StageMorph
{
    internal const double In = 1.02, Out = .66;
    const double Breath = .13;

    /// <param name="Belly">Quanto o meio da borda de baixo passa à frente (ou atrás) dos cantos, em DIPs.</param>
    internal readonly record struct Shape(Rect Body, double Radius, double Belly);

    static double OutSoft(double u) { u = Math.Clamp(u, 0, 1); return 1 - Math.Pow(1 - u, 4.2); }
    static double InOut(double u) { u = Math.Clamp(u, 0, 1); return u * u * u * (u * (6 * u - 15) + 10); }
    static double Mix(double a, double b, double t) => a + (b - a) * t;

    /// <summary>No fim os cantos redondos já saíram da tela: sobra só o palco.</summary>
    static Rect Whole(Size full, double r) => new(-r, -r, full.Width + 2 * r, full.Height + 2 * r);

    internal static Shape Open(double t, Rect island, double radius, Size full)
    {
        if (t <= 0) return new(island, radius, 0);
        const double Big = 72;
        var end = Whole(full, Big);
        double hold = t < Breath ? Math.Sin(Math.PI * t / Breath) : 0;
        double w = OutSoft((t - Breath * .6) / .62), down = InOut((t - Breath * .8) / .84), up = OutSoft((t - Breath) / .5);
        double left = Mix(island.Left, end.Left, w) + hold * island.Width * .025, right = Mix(island.Right, end.Right, w) - hold * island.Width * .025;
        double top = Mix(island.Top, end.Top, up), bottom = Mix(island.Bottom, end.Bottom, down) + hold * 5;
        // A barriga é a velocidade da descida: nasce, cresce e some junto com ela.
        double belly = full.Height * .2 * Math.Sin(Math.PI * Math.Clamp((t - Breath) / .84, 0, 1)) * (1 - down * .35);
        return new(new Rect(new Point(left, top), new Point(right, Math.Max(bottom, top + 1))), Mix(radius, Big, w), belly);
    }

    internal static Shape Close(double t, Rect island, double radius, Size full)
    {
        double u = Math.Clamp(t / Out, 0, 1);
        const double Big = 72;
        var start = Whole(full, Big);
        double w = InOut((u - .06) / .86), h = InOut(u / .82);
        double land = u > .82 ? Math.Sin(Math.PI * (u - .82) / .18) * 4 : 0;         // encosta passando um pouco e volta
        var body = new Rect(new Point(Mix(start.Left, island.Left, w), Mix(start.Top, island.Top, h)),
            new Point(Mix(start.Right, island.Right, w), Math.Max(Mix(start.Bottom, island.Bottom, h) - land, Mix(start.Top, island.Top, h) + 1)));
        return new(body, Mix(Big, radius, w), -full.Height * .1 * Math.Sin(Math.PI * Math.Clamp(u / .82, 0, 1)));
    }
}

/// <summary>
/// A foto da tela com um buraco no formato da ilha: por ele se vê o palco. Desenhar a foto por cima custa um preenchimento só; recortar
/// o palco inteiro a cada quadro custaria uma camada do tamanho da tela.
/// </summary>
internal sealed class StageVeil : FrameworkElement
{
    BitmapSource? _photo;
    ImageBrush? _paper;
    StageMorph.Shape? _shape;
    double _glow, _ghost;
    Color _ink = Colors.White;

    public StageVeil() { IsHitTestVisible = false; }

    internal void Photo(BitmapSource? image) { _photo = image; _paper = null; InvalidateVisual(); }
    /// <param name="ghost">Quanto a ilha da foto ainda aparece dentro do buraco: ela se desfaz no palco, em vez de sumir de uma vez.</param>
    internal void Cut(StageMorph.Shape shape, double glow, Color ink, double ghost = 0) { (_shape, _glow, _ink, _ghost) = (shape, glow, ink, ghost); InvalidateVisual(); }
    internal void Lift() { _shape = null; _photo = null; _paper = null; InvalidateVisual(); }

    static void Figure(StreamGeometryContext ctx, StageMorph.Shape s)
    {
        var b = s.Body;
        double r = Math.Min(s.Radius, Math.Min(b.Width, b.Height) / 2), belly = Math.Max(s.Belly, -(b.Height - 2 * r) * .4);
        ctx.BeginFigure(new Point(b.Left + r, b.Top), true, true);
        ctx.LineTo(new Point(b.Right - r, b.Top), true, true);
        ctx.ArcTo(new Point(b.Right, b.Top + r), new Size(r, r), 0, false, SweepDirection.Clockwise, true, true);
        ctx.LineTo(new Point(b.Right, b.Bottom - r), true, true);
        ctx.ArcTo(new Point(b.Right - r, b.Bottom), new Size(r, r), 0, false, SweepDirection.Clockwise, true, true);
        double reach = (b.Width - 2 * r) * .28, mid = b.Left + b.Width / 2;
        ctx.BezierTo(new Point(b.Right - r - reach * .7, b.Bottom), new Point(mid + reach, b.Bottom + belly), new Point(mid, b.Bottom + belly), true, true);
        ctx.BezierTo(new Point(mid - reach, b.Bottom + belly), new Point(b.Left + r + reach * .7, b.Bottom), new Point(b.Left + r, b.Bottom), true, true);
        ctx.ArcTo(new Point(b.Left, b.Bottom - r), new Size(r, r), 0, false, SweepDirection.Clockwise, true, true);
        ctx.LineTo(new Point(b.Left, b.Top + r), true, true);
        ctx.ArcTo(new Point(b.Left + r, b.Top), new Size(r, r), 0, false, SweepDirection.Clockwise, true, true);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_shape is not { } shape) return;
        var all = new Rect(RenderSize);
        var hole = new StreamGeometry { FillRule = FillRule.EvenOdd };
        using (var ctx = hole.Open())
        {
            ctx.BeginFigure(all.TopLeft, true, true);
            ctx.PolyLineTo(new[] { all.TopRight, all.BottomRight, all.BottomLeft }, true, true);
            Figure(ctx, shape);
        }
        hole.Freeze();
        // Presa à tela, e não à caixa do desenho: o buraco passa das bordas, e a foto esticaria junto com ele.
        if (_photo != null && _paper?.Viewport != all)
        {
            _paper = new ImageBrush(_photo) { Stretch = Stretch.Fill, ViewportUnits = BrushMappingMode.Absolute, Viewport = all };
            _paper.Freeze();
        }
        dc.DrawGeometry((Brush?)_paper ?? Brushes.Black, null, hole);
        if (_ghost > .01 && _paper != null)
        {
            var inside = new StreamGeometry();
            using (var ctx = inside.Open()) Figure(ctx, shape);
            inside.Freeze();
            dc.PushOpacity(_ghost);
            dc.DrawGeometry(_paper, null, inside);
            dc.Pop();
        }
        if (_glow <= .01) return;
        var rim = new StreamGeometry();
        using (var ctx = rim.Open()) Figure(ctx, shape);
        rim.Freeze();
        // De fora para dentro, três traços leem como um brilho; um desfoque aqui custaria a tela inteira por quadro.
        foreach (var (wide, alpha) in new[] { (26.0, .05), (11.0, .1), (2.2, .75) })
        {
            var brush = new SolidColorBrush(_ink) { Opacity = alpha * _glow };
            brush.Freeze();
            var pen = new Pen(brush, wide);
            pen.Freeze();
            dc.DrawGeometry(null, pen, rim);
        }
    }
}

/// <summary>
/// A mídia em tela cheia. Uma janela opaca: transparente, o Windows copiaria a tela inteira pela memória a cada quadro. Por isso a ilha
/// cresce por cima de uma foto da tela, tirada na hora e guardada só enquanto a passagem dura.
/// </summary>
internal sealed class MediaStageWindow : Window, IFrameSink
{
    readonly Grid _root = new() { Background = Brushes.Black };
    readonly StageVeil _veil = new();
    readonly System.Drawing.Rectangle _screen;
    readonly double _dpi;
    /// <summary>Onde a ilha está agora, em pixels da tela, e o raio dela em DIPs. Perguntado de novo ao fechar: ela pode ter mudado.</summary>
    readonly Func<(Rect Body, double Radius)> _island;
    readonly bool _animate;
    Rect _from;
    double _radius, _t = -1;
    bool _closing, _gone;

    internal IntPtr Handle { get; private set; }
    internal Color Ink { get; set; } = Colors.White;
    /// <summary>De 0 a 1, o quanto a tela já é do palco. Na volta, de 1 a 0.</summary>
    internal event Action<double>? Grown;
    /// <summary>Cobriu a tela inteira.</summary>
    internal event Action? Settled;
    /// <summary>Vai voltar a ser ilha.</summary>
    internal event Action? Leaving;
    internal bool Moving => _t >= 0;
    internal bool Closing_ => _closing;

    internal MediaStageWindow(FrameworkElement stage, System.Drawing.Rectangle screen, double dpi, Func<(Rect, double)> island, bool animate, bool activate = true)
    {
        (_screen, _dpi, _island, _animate) = (screen, dpi, island, animate);
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; Background = Brushes.Black; Topmost = true;
        ShowInTaskbar = false; ShowActivated = activate; WindowStartupLocation = WindowStartupLocation.Manual;
        Title = "TzOrbity: mídia em tela cheia";
        Width = screen.Width / dpi; Height = screen.Height / dpi;
        UseLayoutRounding = false;
        _root.Children.Add(stage);
        _root.Children.Add(_veil);
        Content = _root;
        ScreenCapture.Watch(this);
        SourceInitialized += (_, _) =>
        {
            Handle = new WindowInteropHelper(this).Handle;
            Native.SetWindowPos(Handle, IntPtr.Zero, screen.Left, screen.Top, screen.Width, screen.Height, Native.SWP_NOACTIVATE | Native.SWP_NOZORDER);
        };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Leave(); } };
        // Com outra janela na frente ela vira uma janela comum: por cima de tudo, prenderia a pessoa no palco.
        Activated += (_, _) => { if (!_closing) Topmost = true; };
        Deactivated += (_, _) => Dispatcher.InvokeAsync(StepBack, DispatcherPriority.Background);
    }

    /// <summary>Era ela que tinha o teclado ao fechar.</summary>
    internal bool WasActive { get; private set; }

    void StepBack()
    {
        if (_closing || _gone || Moving || IsActive) return;
        IntPtr front = Native.GetForegroundWindow();
        _ = GetWindowThreadProcessId(front, out int owner);
        if (front == IntPtr.Zero || owner == Environment.ProcessId) return;      // um menu ou a própria ilha: ela continua no lugar
        Topmost = false;
        // Deixar de ficar por cima a põe na frente das janelas comuns, inclusive da que acabou de ser aberta.
        Native.SetWindowPos(Handle, front, 0, 0, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOSIZE | 0x2);
    }

    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);

    /// <summary>De volta à frente da ilha, sem tomar o teclado de ninguém.</summary>
    internal void Rise()
    {
        if (Topmost && !_gone) Native.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOSIZE | 0x2);
    }

    /// <summary>A janela da frente tapa a tela inteira (ou tudo menos a barra de tarefas).</summary>
    internal bool Buried()
    {
        IntPtr front = Native.GetForegroundWindow();
        if (front == Handle || front == IntPtr.Zero || !Native.GetWindowRect(front, out var r)) return false;
        var area = System.Windows.Forms.Screen.FromRectangle(_screen).WorkingArea;
        return r.Left <= area.Left && r.Top <= area.Top && r.Right >= area.Right && r.Bottom >= area.Bottom;
    }

    Rect Local((Rect Body, double Radius) at) =>
        new((at.Body.X - _screen.Left) / _dpi, (at.Body.Y - _screen.Top) / _dpi, at.Body.Width / _dpi, at.Body.Height / _dpi);

    /// <summary>A tela como está, sem esta janela. Fica na memória e é solta quando a passagem acaba.</summary>
    static BitmapSource? Photograph(System.Drawing.Rectangle at)
    {
        IntPtr handle = IntPtr.Zero;
        try
        {
            using var bmp = new System.Drawing.Bitmap(at.Width, at.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            using (var g = System.Drawing.Graphics.FromImage(bmp)) g.CopyFromScreen(at.Left, at.Top, 0, 0, at.Size);
            var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, at.Width, at.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            try
            {
                var image = BitmapSource.Create(at.Width, at.Height, 96, 96, PixelFormats.Bgr32, null, data.Scan0, data.Stride * at.Height, data.Stride);
                image.Freeze();
                return image;
            }
            finally { bmp.UnlockBits(data); }
        }
        catch (Exception e) { Log.Write("tela cheia: sem a foto da tela: " + e.Message); return null; }
    }

    /// <summary>Nasce do tamanho da ilha, por cima dela.</summary>
    internal void Enter()
    {
        var at = _island();
        (_from, _radius) = (Local(at), at.Radius);
        var photo = _animate ? Photograph(_screen) : null;
        if (photo == null) { Show(); Rest(); return; }
        _veil.Photo(photo);
        _veil.Cut(StageMorph.Open(0, _from, _radius, new Size(Width, Height)), 0, Ink, Seen);
        Show();
        Grown?.Invoke(0);
        _t = 0;
        MotionHost.Attach(this);
    }

    void Rest()
    {
        _t = -1;
        _veil.Lift();
        Grown?.Invoke(1);
        Settled?.Invoke();
    }

    /// <summary>Volta a ser ilha. Chamar de novo no meio não faz nada.</summary>
    internal async void Leave()
    {
        if (_closing) return;
        _closing = true;
        WasActive = IsActive;
        Leaving?.Invoke();
        if (!_animate || Handle == IntPtr.Zero) { Close(); return; }
        BitmapSource? photo = null;
        try
        {
            // Fora da captura por um instante, a foto pega o que está atrás desta janela.
            if (Native.SetWindowDisplayAffinity(Handle, 0x11)) { await Task.Delay(50); photo = await Task.Run(() => Photograph(_screen)); }
        }
        catch (Exception e) { Log.Write(e); }
        finally { if (!_gone) Native.SetWindowDisplayAffinity(Handle, ScreenCapture.Resting); }
        if (_gone) return;
        if (photo == null) { Close(); return; }
        var at = _island();
        (_from, _radius) = (Local(at), at.Radius);
        _veil.Photo(photo);
        _veil.Cut(StageMorph.Close(0, _from, _radius, new Size(Width, Height)), 0, Ink);
        _t = 0;
        MotionHost.Attach(this);
    }

    /// <summary>Com a ilha escondida das capturas, a foto não a tem: ali aparece o que está atrás dela.</summary>
    static double Seen => ScreenCapture.Resting == 0 ? 1 : 0;

    public bool Step(double dt)
    {
        if (_t < 0 || _gone) return false;
        // Montar a janela atrasa o primeiro quadro: ele não pode comer o começo.
        _t += Math.Min(dt, 1 / 24.0);
        double span = _closing ? StageMorph.Out : StageMorph.In, u = Math.Min(1, _t / span);
        var size = new Size(Width, Height);
        if (u >= 1)
        {
            if (_closing) { Dispatcher.InvokeAsync(Close); _t = -1; return false; }
            Rest();
            return false;
        }
        var shape = _closing ? StageMorph.Close(_t, _from, _radius, size) : StageMorph.Open(_t, _from, _radius, size);
        double ghost = Seen * (_closing ? Math.Clamp((u - .7) / .28, 0, 1) : 1 - Math.Clamp((_t - .04) / .15, 0, 1));
        _veil.Cut(shape, Math.Sin(Math.PI * Math.Min(1, u * 1.15)) * .9, Ink, ghost);
        Grown?.Invoke(_closing ? 1 - u : u);
        return true;
    }

    protected override void OnClosed(EventArgs e)
    {
        _gone = true;
        MotionHost.Detach(this);
        _veil.Lift();
        base.OnClosed(e);
    }
}
