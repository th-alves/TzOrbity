using System.Windows.Interop;

namespace TzOrbity;

/// <summary>
/// A mini ilha do download: uma cápsula curta ao lado da pílula, com a porcentagem, quanto já baixou de quanto e o andamento na
/// borda. Sai da ilha como uma gota, esticando um pescoço, e se abre depois de romper; no fim fecha e volta para dentro. Sem
/// saber o tamanho final, mostra uma seta, o que já baixou e uma luz que dá voltas: nunca inventa um número.
/// </summary>
internal sealed class DownloadDot : MiniDrop
{
    internal const double Turn = 1.9;
    static readonly Color Ink = ((SolidColorBrush)K.Sky).Color, Done = ((SolidColorBrush)K.Green).Color;
    static readonly Geometry Arrow = Fixed(Geometry.Parse(Ico.Path("download"))), Tick = Fixed(Geometry.Parse(Ico.Path("check")));
    static readonly Style2 Running = new(Ink), Finished = new(Done);

    /// <summary>As canetas de um andamento: o trilho e o que já veio, sem brilho em volta.</summary>
    sealed class Style2
    {
        public readonly Pen Track, Core;
        public Style2(Color ink)
        {
            Pen Make(Color c, double alpha, double wide) => Fixed(new Pen(Fixed(new SolidColorBrush(c with { A = (byte)Math.Round(255 * alpha) })), wide) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
            Track = Make(ink, .2, 1.8); Core = Make(ink, 1, 2.2);
        }
    }

    bool _known, _done;
    long _bytes, _total;
    double _spin;
    readonly Spring _level = new Spring(0).Tune(.0005);
    string _said = "";

    public DownloadDot() { _level.Snap(0); }

    /// <param name="progress">0 a 1; null = o navegador não disse o tamanho.</param>
    /// <param name="bytes">O que já chegou.</param>
    /// <param name="total">Tamanho final; 0 = não se sabe.</param>
    /// <param name="calm">Sem a luz girando (economia, jogo ou animações desligadas).</param>
    public void Set(double? progress, long bytes, long total, bool done, bool animate, bool calm)
    {
        bool first = !_live;
        _live = true; _calm = calm;
        if (done && !_done) { _doneFor = animate ? 0 : 99; }
        if (!done) _doneFor = 99;
        // A porcentagem só anda para trás se for outro download.
        if (!done) (_bytes, _total) = (bytes, progress == null ? 0 : total);
        double to = done ? 1 : Math.Clamp(progress ?? 0, 0, 1);
        bool was = _known;
        _known = progress != null || done && _known; _done = done;
        if (!animate || first || to < _level.Value - .02 && !done) _level.Snap(to);
        else if (Math.Abs(_level.Target - to) > .0001) _level.Glide(to, done ? .35 : was ? .7 : .5);
        double wide = Need();
        if (!animate || first) _wide.Snap(wide);
        else if (Math.Abs(_wide.Target - wide) > .5) _wide.Glide(wide, .35);
        InvalidateVisual();
        Wake();
    }

    public override void Forget() { base.Forget(); _known = _done = false; _level.Snap(0); _said = ""; _bytes = _total = 0; }

    /// <summary>O que está escrito agora: a porcentagem, ou vazio com a seta ou o sinal de pronto.</summary>
    internal string Said => _known && !_done ? _said : "";
    internal double Level => _level.Value;

    protected override bool ContentSettled => _level.Settled;
    /// <summary>Parada na tela, só a luz girando não precisa de todo quadro.</summary>
    protected override bool ContentMoving => !_level.Settled || !_known && !_done && !_calm;      // a luz do download gira enquanto não se sabe o tamanho
    protected override void Advance(double dt) { _spin = (_spin + dt / Turn) % 1; _level.Step(dt); }

    /// <summary>Folha de quadros: <paramref name="t"/> segundos depois de sair da ilha, ou de começar a voltar.</summary>
    internal void Shot(double? progress, bool done, long bytes, long total, double t = 99, bool leaving = false, double spin = .1, double doneFor = 99)
    {
        Halt();
        (_known, _done, _spin) = (progress != null, done, spin);
        (_bytes, _total) = (bytes, progress == null ? 0 : total);
        _level.Snap(done ? 1 : progress ?? 0);
        Stage(t, leaving, doneFor);
    }

    // ---------------- Anel e conteúdo ----------------

    protected override void Ring(DrawingContext dc, Rect at)
    {
        var look = _done ? Finished : Running;
        dc.DrawRoundedRectangle(null, look.Track, at, at.Height / 2, at.Height / 2);
        double from = 0, sweep = _level.Value;
        if (!_known && !_done) { if (_calm) return; from = _spin; sweep = .2 + .06 * Math.Sin(_spin * 2 * Math.PI); }
        if (sweep <= .004) return;
        dc.DrawGeometry(null, look.Core, Arc(at, from, sweep));
    }

    /// <summary>Um trecho do contorno da cápsula, em voltas, a partir do meio do topo e no sentido do relógio.</summary>
    internal static Geometry Arc(Rect at, double from, double sweep)
    {
        double r = at.Height / 2, flat = Math.Max(0, at.Width - at.Height), bend = Math.PI * r, all = 2 * flat + 2 * bend;
        if (sweep >= .999) return Fixed(new RectangleGeometry(at, r, r));
        double[] ends = { flat / 2, flat / 2 + bend, flat * 1.5 + bend, flat * 1.5 + 2 * bend, all };
        Point On(double s)
        {
            s %= all;
            if (s <= ends[0]) return new(at.X + at.Width / 2 + s, at.Top);
            if (s <= ends[1]) { double a = (s - ends[0]) / r; return new(at.Right - r + r * Math.Sin(a), at.Top + r - r * Math.Cos(a)); }
            if (s <= ends[2]) return new(at.Right - r - (s - ends[1]), at.Bottom);
            if (s <= ends[3]) { double a = (s - ends[2]) / r; return new(at.Left + r - r * Math.Sin(a), at.Bottom - r + r * Math.Cos(a)); }
            return new(at.Left + r + (s - ends[3]), at.Top);
        }
        double now = from % 1 * all, end = now + sweep * all;
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(On(now), false, false);
            for (int lap = 0; lap < 2 && now < end; lap++)
                for (int i = 0; i < ends.Length && now < end; i++)
                {
                    double stop = Math.Min(end, lap * all + ends[i]);
                    if (stop <= now + 1e-6) continue;
                    if (i is 1 or 3) ctx.ArcTo(On(stop), new Size(r, r), 0, false, SweepDirection.Clockwise, true, true);
                    else ctx.LineTo(On(stop), true, true);
                    now = stop;
                }
        }
        g.Freeze();
        return g;
    }

    // ---------------- O que está escrito ----------------

    /// <summary>Numa ilha baixa não cabem duas linhas legíveis: fica tudo em uma.</summary>
    bool Flat => _size < 30;
    double Side => _size * (Flat ? .46 : .4);
    double Between => _size * .22;

    FormattedText Percent(string text)
    {
        var t = Write(text, _size * .4, K.Fg);
        t.SetFontSize(_size * .29, text.Length - 1, 1);
        return t;
    }

    (string Top, string Under) Lines()
    {
        if (_done) return ("Pronto", _total > 0 ? Amount(_total, false) : _bytes > 0 ? Amount(_bytes, false) : "");
        return _known && _total > 0 ? (Amount(_level.Value * _total, true), "de " + Amount(_total, false)) : (Amount(_bytes, true), "");
    }

    /// <summary>Tamanho curto. <paramref name="moving"/>: o número está andando e mantém a casa decimal, para o texto não pular.</summary>
    internal static string Amount(double bytes, bool moving)
    {
        string[] units = { "KB", "MB", "GB", "TB" };
        double v = Math.Max(0, bytes) / 1024;
        int i = 0;
        while (v >= 999.5 && i < units.Length - 1) { v /= 1024; i++; }
        return v.ToString(i == 0 || v >= 99.95 || i == 1 && v >= 9.95 ? "0" : moving ? "0.0" : "0.#", Br) + " " + units[i];
    }

    double Upper => Flat ? Math.Max(10, _size * .4) : _size * .3;
    double Lower => Flat ? Upper : _size * .275;

    /// <summary>Largura para o que ela diz, com lugar guardado para os números crescerem sem a cápsula tremer.</summary>
    protected override double Need()
    {
        double lead = _done || !_known ? _size * .46 : Percent("88%").WidthIncludingTrailingWhitespace;
        if (_tight) return Math.Round(2 * Side + lead);
        var (top, under) = Lines();
        double a = Math.Max(Write(top, Upper, K.Fg).Width, _done ? 0 : Write("888 MB", Upper, K.Fg).Width), b = under == "" ? 0 : Write(under, Lower, K.Fg).Width;
        double text = Flat ? a + (b > 0 ? b + _size * .16 : 0) : Math.Max(a, b);
        return Math.Round(Math.Min(Widest(_size), 2 * Side + lead + Between + text));
    }

    protected override void Inside(DrawingContext dc, double x, double y, double wide)
    {
        x += Side;
        double lead;
        if (_done || !_known)
        {
            lead = _size * .46;
            double pop = _done ? Goo.Bounce(_doneFor) : 1, k = lead / 24 * Math.Max(.01, pop), cx = x + lead / 2;
            var pen = new Pen(_done ? K.Green : K.Fg, 2.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            dc.PushTransform(new MatrixTransform(k, 0, 0, k, cx - 12 * k, y - 12 * k));
            dc.DrawGeometry(null, pen, _done ? Tick : Arrow);
            dc.Pop();
            _said = "";
        }
        else
        {
            _said = ((int)Math.Floor(_level.Value * 100 + .001)).ToString(CultureInfo.InvariantCulture) + "%";
            lead = Percent("88%").WidthIncludingTrailingWhitespace;
            var number = Percent(_said);
            // Alinhado ao texto do lado: 9% e 42% terminam no mesmo ponto.
            dc.DrawText(number, new Point(x + lead - number.WidthIncludingTrailingWhitespace, y - Middle(number)));
        }
        if (_tight) return;
        x += lead + Between;
        var (top, under) = Lines();
        FormattedText first = Write(top, Upper, K.Fg);
        if (under == "") { dc.DrawText(first, new Point(x, y - Middle(first))); return; }
        FormattedText second = Write(under, Lower, Soft);
        if (Flat)
        {
            dc.DrawText(first, new Point(x, y - Middle(first)));
            dc.DrawText(second, new Point(x + first.Width + _size * .16, y - Middle(second)));
            return;
        }
        double half = _size * .175;
        dc.DrawText(first, new Point(x, y - half - Middle(first)));
        dc.DrawText(second, new Point(x, y + half - Middle(second)));
    }
}

/// <summary>
/// A janela de uma mini ilha: sem ativação e logo abaixo da ilha. O clique só vale em cima da cápsula. Serve a qualquer
/// <see cref="MiniDrop"/>; cada uma tem a sua subclasse abaixo.
/// </summary>
internal class DropWindow<T> : Window where T : MiniDrop
{
    public T Dot { get; }
    public IntPtr Handle { get; private set; }
    (int X, int Y, int W, int H) _at;

    public DropWindow(T dot, string title)
    {
        Dot = dot;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; ShowActivated = false; Focusable = false; Topmost = true; WindowStartupLocation = WindowStartupLocation.Manual;
        Title = title; Content = dot; Width = Height = 1;
        ScreenCapture.Watch(this);
        SourceInitialized += (_, _) =>
        {
            Handle = new WindowInteropHelper(this).Handle;
            // Como no palco do Mini Orb: janela em camadas pequena sai mais barata desenhada direto no processador, sem buscar cada quadro na placa.
            if (HwndSource.FromHwnd(Handle)?.CompositionTarget is { } target) target.RenderMode = RenderMode.SoftwareOnly;
            Native.SetWindowLong(Handle, Native.GWL_EXSTYLE, Native.GetWindowLong(Handle, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
        };
    }

    /// <summary>Põe a janela no lugar, em pixels do sistema, com a ilha por cima.</summary>
    public void Put(IntPtr island, double x, double y, Size room, double dpi)
    {
        var at = ((int)Math.Round(x), (int)Math.Round(y), (int)Math.Ceiling(room.Width * dpi), (int)Math.Ceiling(room.Height * dpi));
        bool shown = IsVisible;
        if (shown && at == _at) return;
        _at = at;
        Width = room.Width; Height = room.Height;
        if (!shown) Show();
        Native.SetWindowPos(Handle, island, at.Item1, at.Item2, at.Item3, at.Item4, Native.SWP_NOACTIVATE);
    }
}

/// <summary>A janela da mini ilha do download.</summary>
internal sealed class DownloadMini : DropWindow<DownloadDot>
{
    public DownloadMini() : base(new DownloadDot { Cursor = Cursors.Hand }, "TzOrbity: download") { }
}
