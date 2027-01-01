namespace TzOrbity;

/// <summary>
/// A voz de uma pessoa: o quanto o anel aparece, a força da fala agora e a de há pouco. A força é a do medidor do Windows; sem ele, o
/// anel fica de um tamanho só, em vez de fingir que acompanha a voz.
/// </summary>
internal sealed class VoiceRing
{
    /// <summary>Tamanho parado, quando não há medidor ou as animações estão desligadas.</summary>
    internal const double Flat = .35;
    const double Every = .07;
    readonly double[] _past = new double[4];
    double _sample;

    public double Energy { get; private set; }
    public double Level { get; private set; }
    public double Time { get; private set; }
    /// <summary>A força de há <paramref name="ago"/> amostras: a onda nasce no meio e corre para as pontas.</summary>
    public double Past(int ago) => _past[Math.Clamp(ago, 0, _past.Length - 1)];

    /// <summary>Um quadro. Falso = assentou, não precisa de outro.</summary>
    public bool Step(double dt, bool speaking, double? level)
    {
        double want = speaking ? level ?? Flat : 0;
        Energy += ((speaking ? 1 : 0) - Energy) * (1 - Math.Exp(-dt * (speaking ? 13 : 5.5)));
        Level += (want - Level) * (1 - Math.Exp(-dt * (want > Level ? 24 : 7)));
        Time += dt * (.55 + .9 * Level);
        for (_sample += dt; _sample >= Every; _sample -= Every)
        {
            Array.Copy(_past, 0, _past, 1, _past.Length - 1);
            _past[0] = Level;
        }
        if (speaking || Energy > .01) return true;
        Rest(false);
        return false;
    }

    /// <summary>Sem animação: aceso ou apagado, de uma vez.</summary>
    public void Rest(bool speaking, double level = Flat, double time = 0)
    {
        Energy = speaking ? 1 : 0; Level = speaking ? level : 0; Time = time;
        for (int i = 0; i < _past.Length; i++) _past[i] = Level * (1 - .18 * i);
    }
}

/// <summary>Os traços da chamada do Discord: a foto, o anel líquido, as ondas e os selos. Só desenha; quem anima é quem chama.</summary>
internal static class CallArt
{
    internal static readonly Color Voice = Color.FromRgb(0x2B, 0xE8, 0xB0), Voice2 = Color.FromRgb(0x4F, 0xD8, 0xF5), Blurple = Color.FromRgb(0x58, 0x65, 0xF2);
    internal static readonly Brush VoiceInk = Solid(Voice), BlurpleInk = Solid(Blurple), Red = Solid(Color.FromRgb(0xF2, 0x3F, 0x55));
    static readonly Brush Halo = MakeHalo();
    static readonly Brush Lip = Solid(Color.FromArgb(0xE6, 0x0D, 0x10, 0x18));
    static readonly Dictionary<ImageSource, ImageBrush> Photos = new();
    static readonly Dictionary<string, Geometry> Glyphs = new();

    // O desenho oficial do Discord, para dizer de que programa é a chamada.
    static readonly Geometry Logo = Ready(Geometry.Parse("F0 M 20.317,4.3698 A 19.7913,19.7913 0 0 0 15.4319,2.8546 A 0.0741,0.0741 0 0 0 15.3534,2.8917 C 15.1424,3.267 14.9087,3.7565 14.7451,4.1412 C 12.9004,3.865 11.0651,3.865 9.2583,4.1412 C 9.0947,3.7479 8.8525,3.267 8.6406,2.8917 A 0.077,0.077 0 0 0 8.5621,2.8547 A 19.7363,19.7363 0 0 0 3.6769,4.3697 A 0.0699,0.0699 0 0 0 3.6448,4.3974 C 0.5334,9.0458 -0.319,13.5799 0.0992,18.0578 A 0.0824,0.0824 0 0 0 0.1304,18.1139 C 2.1832,19.6215 4.1717,20.5367 6.1233,21.1433 A 0.0777,0.0777 0 0 0 6.2075,21.1157 C 6.6691,20.4853 7.0806,19.8205 7.4335,19.1215 A 0.076,0.076 0 0 0 7.3919,19.0158 C 6.7391,18.7682 6.1176,18.4663 5.5197,18.1235 A 0.077,0.077 0 0 1 5.5121,17.9958 C 5.6379,17.9015 5.7638,17.8035 5.8839,17.7044 A 0.0743,0.0743 0 0 1 5.9615,17.6939 C 9.8893,19.4872 14.1415,19.4872 18.0229,17.6939 A 0.0739,0.0739 0 0 1 18.1014,17.7034 C 18.2216,17.8024 18.3474,17.9015 18.4742,17.9958 A 0.077,0.077 0 0 1 18.4676,18.1234 A 12.2986,12.2986 0 0 1 16.5946,19.0148 A 0.0766,0.0766 0 0 0 16.5539,19.1215 C 16.9143,19.8195 17.3258,20.4843 17.7789,21.1147 A 0.076,0.076 0 0 0 17.8631,21.1433 C 19.8241,20.5366 21.8126,19.6214 23.8654,18.1139 A 0.077,0.077 0 0 0 23.8967,18.0587 C 24.3971,12.8817 23.0585,8.3848 20.3482,4.3983 A 0.061,0.061 0 0 0 20.317,4.3698 Z M 8.02,15.3312 C 6.8375,15.3312 5.8631,14.2455 5.8631,12.9122 C 5.8631,11.579 6.8186,10.4933 8.0201,10.4933 C 9.2309,10.4933 10.1958,11.5885 10.1769,12.9122 C 10.1769,14.2455 9.2214,15.3312 8.02,15.3312 Z M 15.9948,15.3312 C 14.8123,15.3312 13.8379,14.2455 13.8379,12.9122 C 13.8379,11.579 14.7933,10.4933 15.9948,10.4933 C 17.2056,10.4933 18.1705,11.5885 18.1516,12.9122 C 18.1516,14.2455 17.2056,15.3312 15.9948,15.3312 Z"));

    /// <summary>As ondas e o anel param com as animações desligadas, na economia de energia, nos jogos ou com as ondas de som desligadas.</summary>
    internal static bool Calm => !Settings.Current.Animate || SystemMotion.Snap || Eco.Active || !Settings.Current.SoundBars;
    internal static double? LevelOf(CallPerson p) => p.Me ? Svc.Voices.Me : Svc.Voices.Others;

    static Brush Solid(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    static T Ready<T>(T f) where T : Freezable { f.Freeze(); return f; }

    static RadialGradientBrush MakeHalo()
    {
        var g = new RadialGradientBrush();
        foreach (var (at, a) in new[] { (0.0, 0), (.56, 0), (.62, 120), (.76, 46), (1.0, 0) }) g.GradientStops.Add(new GradientStop(Color.FromArgb((byte)a, Voice.R, Voice.G, Voice.B), at));
        return Ready(g);
    }

    /// <summary>O logotipo do Discord, centrado.</summary>
    internal static void Discord(DrawingContext dc, Point c, double size, Brush ink)
    {
        double k = size / 24;
        dc.PushTransform(new MatrixTransform(k, 0, 0, k, c.X - 12 * k, c.Y - 12 * k));
        dc.DrawGeometry(ink, null, Logo);
        dc.Pop();
    }

    /// <summary>Do branco ao verde da voz, para o nome acender sem ser desenhado duas vezes.</summary>
    internal static Brush Lit(double k) => k <= .01 ? K.Fg : k >= .99 ? VoiceInk : Solid(Color.FromRgb((byte)(255 + (Voice.R - 255) * k), (byte)(255 + (Voice.G - 255) * k), (byte)(255 + (Voice.B - 255) * k)));
    internal static readonly Pen Rim = Ready(new Pen(Solid(Color.FromArgb(0x4C, 0xC8, 0xC4, 0xF0)), 1.2));

    /// <summary>Um ícone de traço, centrado.</summary>
    internal static void Glyph(DrawingContext dc, string id, Point c, double size, Brush ink, double thick = 2)
    {
        if (!Glyphs.TryGetValue(id, out var g)) Glyphs[id] = g = Ready(Geometry.Parse(Ico.Path(id)));
        double k = size / 24;
        dc.PushTransform(new MatrixTransform(k, 0, 0, k, c.X - 12 * k, c.Y - 12 * k));
        dc.DrawGeometry(null, new Pen(ink, thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, g);
        dc.Pop();
    }

    // ---------------- A foto ----------------

    static readonly Color[] Tints = [Color.FromRgb(0x5B, 0x6C, 0xF0), Color.FromRgb(0x8B, 0x5C, 0xE6), Color.FromRgb(0x2F, 0x9E, 0xC9), Color.FromRgb(0xC2, 0x5B, 0x9B), Color.FromRgb(0x3F, 0x8F, 0x74), Color.FromRgb(0xB8, 0x74, 0x3A)];

    internal static string Letter(string name)
    {
        var all = StringInfo.GetTextElementEnumerator(name);
        while (all.MoveNext()) if (all.GetTextElement() is var e && char.IsLetterOrDigit(e, 0)) return e.ToUpper(CultureInfo.CurrentCulture);
        return "?";
    }

    internal static void Face(DrawingContext dc, CallPerson p, Point c, double r, double dpi)
    {
        if (DiscordFaces.Of(p) is { } photo)
        {
            if (Photos.Count > 128) Photos.Clear();
            if (!Photos.TryGetValue(photo, out var fill)) { fill = new ImageBrush(photo) { Stretch = Stretch.UniformToFill }; RenderOptions.SetBitmapScalingMode(fill, BitmapScalingMode.HighQuality); Photos[photo] = Ready(fill); }
            dc.DrawEllipse(fill, null, c, r, r);
            return;
        }
        int sum = 0;
        foreach (char d in p.Id) sum = (sum * 31 + d) & 0x7FFFFFFF;
        var tint = Tints[sum % Tints.Length];
        dc.DrawEllipse(Ready(new LinearGradientBrush(tint, Color.FromRgb((byte)(tint.R * .55), (byte)(tint.G * .55), (byte)(tint.B * .6)), 60)), null, c, r, r);
        var letter = Write(Letter(p.Name), r * .95, Brushes.White, dpi);
        dc.DrawText(letter, new Point(c.X - letter.Width / 2, c.Y - Middle(letter)));
    }

    static readonly Dictionary<(string, double, Brush, double, double), FormattedText> Texts = new();

    /// <summary>Medir letras é caro e o nome é o mesmo por centenas de quadros: o texto pronto fica guardado.</summary>
    internal static FormattedText Write(string text, double size, Brush ink, double dpi, double most = double.PositiveInfinity)
    {
        var key = (text, size, ink, dpi, most);
        if (Texts.TryGetValue(key, out var kept)) return kept;
        if (Texts.Count >= 48) Texts.Clear();      // o tempo de chamada é um texto novo por segundo
        var t = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(K.FontSemi, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), size, ink, null, TextFormattingMode.Ideal, dpi);
        if (most < 9999) { t.MaxTextWidth = Math.Max(1, most); t.MaxLineCount = 1; t.Trimming = TextTrimming.CharacterEllipsis; }
        return Texts[key] = t;
    }

    static char _broad;
    /// <summary>
    /// O texto com todo número trocado pelo mais largo: é por ele que se mede o tempo de chamada. Pelo texto de verdade, a pílula mudava
    /// de largura a cada segundo e a mola dela pedia uns 60 quadros por segundo a chamada inteira.
    /// </summary>
    internal static string Steady(string text)
    {
        if (_broad == 0) _broad = "0123456789".MaxBy(d => new FormattedText(d.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(K.FontSemi, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 100, Brushes.White, 1).WidthIncludingTrailingWhitespace);
        return string.Create(text.Length, text, static (to, from) => { for (int i = 0; i < to.Length; i++) to[i] = char.IsAsciiDigit(from[i]) ? _broad : from[i]; });
    }
    internal static double Middle(FormattedText t) => t.Baseline - t.Height * .3;

    // ---------------- O anel ----------------

    /// <summary>Até onde o anel e o brilho chegam, em raios da foto.</summary>
    internal const double Reach = 1.46;

    /// <summary>O anel firme colado na foto e, em volta, duas linhas que ondulam cada uma no seu passo e crescem com a voz.</summary>
    internal static void Ring(DrawingContext dc, VoiceRing v, Point c, double r)
    {
        if (v.Energy <= .01) return;
        double e = v.Energy, l = v.Level;
        // Cada PushOpacity é uma camada a mais para compor: só entra quando muda alguma coisa.
        bool fading = e < .995;
        if (fading) dc.PushOpacity(e);
        double glow = r * (1.5 + .2 * l);
        dc.DrawEllipse(Dim.Of(Halo, .45 + .55 * l), null, c, glow, glow);
        double thick = Math.Max(1.3, r * .06), at = r + thick * .5 + Math.Max(.8, r * .035);
        dc.DrawEllipse(null, new Pen(VoiceInk, thick), c, at, at);
        // Parando de falar, as linhas voltam para junto do anel enquanto somem.
        double fine = Math.Max(.8, r * .028);
        Wave(dc, c, at + r * (.10 + .10 * l) * e, r * (.012 + .055 * l) * e, v.Time * 2.1, 5, 3, new Pen(Solid(Color.FromArgb(0xC8, Voice.R, Voice.G, Voice.B)), fine));
        Wave(dc, c, at + r * (.17 + .15 * l) * e, r * (.016 + .075 * l) * e, -v.Time * 1.5 + 2, 4, 7, new Pen(Solid(Color.FromArgb(0x78, Voice2.R, Voice2.G, Voice2.B)), fine));
        if (fading) dc.Pop();
    }

    static void Wave(DrawingContext dc, Point c, double r, double amp, double t, int a, int b, Pen pen)
    {
        int n = r < 18 ? 40 : 84;
        var line = new StreamGeometry();
        using (var ctx = line.Open())
        {
            var points = new Point[n];
            for (int i = 0; i < n; i++)
            {
                double u = 2 * Math.PI * i / n, d = r + amp * (.62 * Math.Sin(a * u + t * 1.7) + .38 * Math.Sin(b * u - t * 2.3));
                points[i] = new Point(c.X + d * Math.Cos(u), c.Y + d * Math.Sin(u));
            }
            ctx.BeginFigure(points[0], false, true);
            ctx.PolyLineTo(points.AsSpan(1).ToArray(), true, true);
        }
        line.Freeze();
        pen.LineJoin = PenLineJoin.Round;
        dc.DrawGeometry(null, pen, line);
    }

    /// <summary>As ondas da voz: a barra do meio é agora, as de fora são há pouco.</summary>
    internal static void Bars(DrawingContext dc, VoiceRing v, double x, double cy, double wide, double high, int count, Brush ink)
    {
        if (v.Energy <= .01) return;
        double step = wide / count, thick = step * .52;
        var pen = new Pen(ink, thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        bool fading = v.Energy < .995;
        if (fading) dc.PushOpacity(v.Energy);
        for (int i = 0; i < count; i++)
        {
            int off = Math.Abs(i - count / 2);
            double half = Math.Max(.3, (high - thick) / 2 * Math.Clamp(.16 + v.Past(off) * (1 - .13 * off), 0, 1)), at = x + (i + .5) * step;
            dc.DrawLine(pen, new Point(at, cy - half), new Point(at, cy + half));
        }
        if (fading) dc.Pop();
    }

    static readonly Brush[] StreakBlue = Spots(0x2E, 0x7B, 0xF0), StreakViolet = Spots(0x86, 0x3C, 0xF2);
    static readonly Brush Night = Solid(Color.FromArgb(0x66, 0x07, 0x08, 0x18));

    /// <summary>
    /// O mesmo feixe em 201 forças, feitas quando usadas (1/200 é menos que um degrau da tela). Com PushOpacity, cada um dos cinco virava uma
    /// camada para a placa compor, e os 12 quadros por segundo da aurora custavam mais que os 30 das barras de som.
    /// </summary>
    static Brush[] Spots(byte r, byte g, byte b) { var all = new Brush[201]; all[200] = Spot(r, g, b); return all; }
    static Brush Faint(Brush[] all, double a)
    {
        int k = (int)Math.Round(Math.Clamp(a, 0, 1) * 200);
        if (all[k] is { } made) return made;
        var b = all[200].Clone(); b.Opacity = k / 200.0;
        return all[k] = Ready(b);
    }

    static Brush Spot(byte r, byte g, byte b)
    {
        var s = new RadialGradientBrush();
        foreach (var (at, k) in new[] { (0.0, 1.0), (.3, .62), (.65, .17), (1.0, 0.0) }) s.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(190 * k), r, g, b), at));
        return Ready(s);
    }

    /// <summary>Os feixes da aurora: finos, inclinados e só nas beiradas, para o nome e o horário ficarem sobre o escuro.</summary>
    internal static void Streaks(DrawingContext dc, Rect area, double t)
    {
        double w = area.Width, h = area.Height;
        bool strip = w > h * 3.2;         // na pílula os feixes deitam; na seção, sobem mais
        double tilt = strip ? -21 : -40, high = strip ? h * .30 : h * .085, wide = strip ? Math.Min(w * .24, h * 3) : h * .52;
        dc.DrawRectangle(Night, null, area);
        void Beam(Brush[] b, double x, double y, double k, double a, double speed, double phase)
        {
            var c = new Point(area.X + w * (x + .035 * Math.Sin(t * speed + phase)), area.Y + h * (y + .05 * Math.Cos(t * speed * .7 + phase)));
            dc.PushTransform(new RotateTransform(tilt, c.X, c.Y));
            dc.DrawEllipse(Faint(b, a * (.82 + .18 * Math.Sin(t * speed * 1.3 + phase * 2))), null, c, wide * k, high * (.75 + .25 * k));
            dc.Pop();
        }
        if (strip)
        {
            Beam(StreakBlue, .02, .35, .7, .42, .31, 0); Beam(StreakViolet, .30, .08, 1, .62, .24, 1.2);
            Beam(StreakViolet, .64, .98, 1, .60, .22, 2.6); Beam(StreakBlue, .76, .62, 1.1, .46, .27, 3.4); Beam(StreakViolet, .99, .80, .7, .40, .3, 5);
            return;
        }
        Beam(StreakViolet, .07, .24, 1, .50, .23, 0); Beam(StreakBlue, .13, .06, .9, .34, .27, 1.1); Beam(StreakViolet, .10, .58, .8, .42, .19, 2.2);
        Beam(StreakBlue, .73, .22, 1.2, .42, .21, 3); Beam(StreakViolet, .89, .12, 1, .52, .25, 4.1); Beam(StreakBlue, .95, .38, 1, .46, .2, 5.2);
        Beam(StreakViolet, .28, .92, 1.1, .30, .18, .6); Beam(StreakBlue, .66, .84, 1.4, .24, .17, 2.9);
    }

    /// <summary>Um selo no canto de baixo da foto, com a borda escura que o descola dela.</summary>
    internal static void Badge(DrawingContext dc, Point face, double r, double size, Brush fill, Action<Point> mark)
    {
        var c = new Point(face.X + r * .7, face.Y + r * .7);
        dc.DrawEllipse(Lip, null, c, size / 2 + Math.Max(1, size * .1), size / 2 + Math.Max(1, size * .1));
        dc.DrawEllipse(fill, null, c, size / 2, size / 2);
        mark(c);
    }
    internal static void MutedBadge(DrawingContext dc, CallPerson p, Point face, double r, double size) =>
        Badge(dc, face, r, size, Red, c => Glyph(dc, p.Deaf ? "headphones-off" : "mic-off", c, size * .62, Brushes.White, 2.6));
}

/// <summary>
/// A aurora atrás da chamada: feixes de luz finos e inclinados, azuis e violeta, que passeiam bem devagar. Sem desfoque ao vivo.
/// Parada quando não é vista, com as animações desligadas ou na economia.
/// </summary>
internal sealed class Aurora : FrameworkElement, IFrameSink
{
    double _t = 3;
    bool _on, _run;

    public Aurora() { IsHitTestVisible = false; ClipToBounds = true; IsVisibleChanged += (_, _) => Sync(); Unloaded += (_, _) => MotionHost.Detach(this); }

    /// <summary>Mostra ou esconde; <paramref name="run"/> = pode se mexer (a ilha está à vista neste modo).</summary>
    public void Show(bool on, bool run)
    {
        bool same = _on == on;
        (_on, _run) = (on, run);
        Sync();
        if (!same) InvalidateVisual();
    }
    void Sync() { if (Moving) MotionHost.Attach(this); else MotionHost.Detach(this); }
    internal bool Moving => _on && _run && IsVisible && !CallArt.Calm;

    public double MinInterval => 1 / 12.0;
    public bool Step(double dt) { _t += dt; InvalidateVisual(); return Moving; }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (!_on || w <= 0 || h <= 0) return;
        CallArt.Streaks(dc, new Rect(0, 0, w, h), _t);
    }
}

/// <summary>
/// Quem está em cena com a ilha fechada, na pílula ou na mini ilha: até duas fotos, cada uma com o seu anel, os nomes e as ondas. Sem
/// ninguém falando, o Discord e o tempo de chamada. A troca é por opacidade, sem mudar a largura a cada palavra.
/// </summary>
internal sealed class CallActor
{
    sealed class Slot(CallPerson p) { public CallPerson Who = p; public readonly VoiceRing Ring = new(); public double In, X; public bool Off; }
    readonly List<Slot> _slots = new();
    static readonly VoiceRing Quiet = new();
    string _names = "", _idle = "";
    double _talk, _pop = 9, _held;
    long _calmAt;
    bool _mute, _set, _shrunk;

    /// <summary>Diâmetro da foto.</summary>
    public double Size = 22;
    public double Most = 118;
    /// <summary>Da foto ao texto, o tamanho da letra em relação à foto e a cor do tempo de chamada.</summary>
    public double Gap = 6, Letter = .56;
    public Brush Idle = K.Dim;       // apagado: ao lado do horário, dois números iguais parecem dois relógios
    double Overlap => Size * .72;
    double Faces(int n) => n <= 0 ? 0 : Size + (n - 1) * Overlap;
    double Font => Math.Clamp(Size * .56, 9.5, 13);
    double IdleFont => Math.Clamp(Size * Letter, 9.5, 19);
    public bool Talking => _slots.Any(s => !s.Off);
    public bool AnySpeaking => _slots.Any(s => !s.Off && s.Who.Speaking);

    internal static string Names(IReadOnlyList<CallPerson> cast, int more) =>
        cast.Count == 0 ? "" : cast.Count == 1 ? cast[0].Name : string.Join(" e ", cast.Select(p => p.Name.Split(' ')[0])) + (more > 0 ? " +" + more : "");

    public void Set(CallView view, IReadOnlyList<CallPerson> cast, int more, string idle, bool animate)
    {
        _idle = idle;
        if (_set && _mute != view.MicOff && animate) _pop = 0;
        (_mute, _set) = (view.MicOff, true);
        if (cast.Count > 0) _names = Names(cast, more);
        foreach (var s in _slots) s.Off = cast.All(p => p.Id != s.Who.Id);
        for (int i = 0; i < cast.Count; i++)
        {
            var s = _slots.Find(x => x.Who.Id == cast[i].Id);
            if (s == null) _slots.Add(s = new Slot(cast[i]) { X = i * Overlap });
            s.Who = cast[i]; s.Off = false;
        }
        if (animate) return;
        _slots.RemoveAll(s => s.Off);
        for (int i = 0; i < _slots.Count; i++) { var s = _slots[i]; s.In = 1; s.X = i * Overlap; s.Ring.Rest(s.Who.Speaking); }
        _talk = _slots.Count > 0 ? 1 : 0;
    }

    /// <summary>Uma pose para as capturas: a força e o instante de cada anel.</summary>
    internal void Pose(double level, double time) { int i = 0; foreach (var s in _slots) s.Ring.Rest(s.Who.Speaking, level * (1 - .25 * i), time + 1.7 * i++); }

    /// <summary>Um quadro. Falso = parou.</summary>
    public bool Step(double dt)
    {
        bool moving = false;
        int at = 0;
        for (int i = 0; i < _slots.Count; i++)
        {
            var s = _slots[i];
            moving |= s.Ring.Step(dt, s.Who.Speaking && !s.Off, CallArt.LevelOf(s.Who));
            s.In += ((s.Off ? 0 : 1) - s.In) * (1 - Math.Exp(-dt * 11));
            double x = (s.Off ? s.X : at++ * Overlap);
            s.X += (x - s.X) * (1 - Math.Exp(-dt * 12));
            if (Math.Abs(s.In - (s.Off ? 0 : 1)) > .01 || Math.Abs(x - s.X) > .1) moving = true; else { s.In = s.Off ? 0 : 1; s.X = x; }
        }
        _slots.RemoveAll(s => s.Off && s.In <= .01);
        double talk = Talking ? 1 : 0;
        _talk += (talk - _talk) * (1 - Math.Exp(-dt * 10));
        if (Math.Abs(talk - _talk) < .01) _talk = talk; else moving = true;
        if (_pop < .5) { _pop += dt; moving = true; }
        return moving;
    }

    // ---------------- Medidas ----------------

    /// <summary>
    /// A largura do lado de quem fala. Cresce na hora e só encolhe depois de alguns segundos de silêncio: a pílula não pulsa a cada
    /// palavra.
    /// </summary>
    public double Wide(double dpi, long now)
    {
        int faces = _slots.Count(s => !s.Off);
        double idle = IdleWide(dpi);
        double talk = faces == 0 ? 0 : Faces(faces) + 7 + Math.Min(Most, CallArt.Write(_names, Font, Brushes.White, dpi).WidthIncludingTrailingWhitespace);
        double want = Math.Ceiling(Math.Max(idle, talk));
        if (faces > 0) _calmAt = now;
        if (want >= _held || now - _calmAt > 5000) _held = want;
        _shrunk = _held <= want;
        return _held;
    }
    /// <summary>A foto e o tempo de chamada, sem ninguém falando.</summary>
    public double IdleWide(double dpi) => Size + Gap + CallArt.Write(CallArt.Steady(_idle), IdleFont, Brushes.White, dpi).WidthIncludingTrailingWhitespace;
    internal void ForgetWidth() => _held = 0;
    /// <summary>Quanto falta para a largura poder encolher, em milissegundos; nulo com alguém em cena ou já encolhida.</summary>
    public double? ShrinksIn(long now) => _held <= 0 || Talking || _shrunk ? null : Math.Max(1, 5000 - (now - _calmAt));

    public Rect FacesAt(double x, double cy) => new(x, cy - Size / 2, Math.Max(Size, Faces(_slots.Count(s => !s.Off))), Size);

    // ---------------- Desenho ----------------

    /// <param name="bare">Só a foto ou o símbolo, sem texto.</param>
    public void DrawWho(DrawingContext dc, double x, double cy, double wide, double dpi, bool bare = false)
    {
        double r = Size / 2;
        if (_talk < .99)
        {
            dc.PushOpacity(1 - _talk);
            dc.DrawEllipse(CallArt.BlurpleInk, null, new Point(x + r, cy), r * .92, r * .92);
            CallArt.Discord(dc, new Point(x + r, cy), Size * .56, Brushes.White);
            if (!bare)
            {
                var idle = CallArt.Write(_idle, IdleFont, Idle, dpi);
                dc.DrawText(idle, new Point(x + Size + Gap, cy - CallArt.Middle(idle)));
            }
            dc.Pop();
        }
        if (_slots.Count == 0) return;
        for (int i = _slots.Count - 1; i >= 0; i--)
        {
            var s = _slots[i];
            var c = new Point(x + r + s.X, cy);
            if (s.In < 1) dc.PushOpacity(s.In);
            CallArt.Ring(dc, s.Ring, c, r * .84);
            CallArt.Face(dc, s.Who, c, r * .84, dpi);
            if (s.In < 1) dc.Pop();
        }
        if (_talk < 1) dc.PushOpacity(_talk);
        double end = _slots.Max(s => s.X);
        CallArt.Badge(dc, new Point(x + r + end, cy), r * .84, Size * .42, CallArt.BlurpleInk, c => CallArt.Discord(dc, c, Size * .27, Brushes.White));
        if (bare) { if (_talk < 1) dc.Pop(); return; }
        double from = x + end + Size + 7;
        var names = CallArt.Write(_names, Font, CallArt.VoiceInk, dpi, Math.Max(12, Math.Min(Most, x + wide - from + 1)));
        dc.DrawText(names, new Point(from, cy - CallArt.Middle(names)));
        if (_talk < 1) dc.Pop();
    }

    public void DrawWaves(DrawingContext dc, double x, double cy, double wide, double high) =>
        CallArt.Bars(dc, _slots.OrderByDescending(s => s.Ring.Energy * (.2 + s.Ring.Level)).FirstOrDefault()?.Ring ?? Quiet, x, cy, wide, high, 7, CallArt.VoiceInk);

    /// <summary>O microfone: branco aberto, vermelho mudo, com um salto curto na troca.</summary>
    public void DrawMic(DrawingContext dc, Point c, double size)
    {
        double k = _pop >= .5 ? 1 : 1 + .28 * Math.Sin(_pop / .5 * Math.PI) * Math.Exp(-_pop * 3), tilt = _pop >= .5 ? 0 : 11 * Math.Sin(_pop * 26) * (1 - _pop / .5);
        dc.PushTransform(new RotateTransform(tilt, c.X, c.Y));
        CallArt.Glyph(dc, _mute ? "mic-off" : "mic", c, size * k, _mute ? CallArt.Red : Brushes.White, 2);
        dc.Pop();
    }
}
