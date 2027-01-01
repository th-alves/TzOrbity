namespace TzOrbity;

/// <summary>
/// Um agente na seção Agentes de IA: o ícone grande, a luz ambiente na cor dele e o cometa que dá voltas em torno dele enquanto
/// trabalha. A metade de trás da órbita passa por baixo do ícone. No fim, uma última volta inteira e o cometa se desfaz em
/// partículas. Tudo num desenho só, em unidades da arte de referência (ícone de 218); só pede quadros enquanto algo se move.
/// </summary>
internal sealed class AgentOrb : FrameworkElement, IFrameSink
{
    /// <summary>Quanto duram a última volta e as partículas (s).</summary>
    internal const double Lap = 1.05, Burst = .95;
    const double Icon = 218, OrbitA = 172, OrbitB = 60, Tilt = -24 * Math.PI / 180, Tau = Math.PI * 2, Still = -.43;
    const int Segments = 60, Levels = 20, Sparks = 28;
    static readonly Color Amber = Color.FromRgb(0xFF, 0xC8, 0x6B);

    readonly string? _brand;
    readonly string _letter;
    readonly Color _ink, _light;
    AgentPhase _phase = AgentPhase.Offline;
    bool _live, _hover, _picked;
    double _angle = Still, _rate, _t, _float, _lift, _glow, _orbit, _amber, _shake = 9;
    double _lap = -1, _burst = -1, _from, _speed;     // tempo da última volta e das partículas; negativo = não está acontecendo
    Point _end;
    (Color Color, double Scale) _penKey;
    Pen[]? _pens;

    public AgentOrb(string name, string letter, string hex)
    {
        _brand = Brand.Match(name); _letter = letter;
        (_ink, _light) = Look(name, hex);
        IsHitTestVisible = false;
        IsVisibleChanged += (_, _) => Wake();
        Unloaded += (_, _) => MotionHost.Detach(this);
    }

    /// <summary>A cor de cada agente nesta seção (texto e cometa) e a da luz em volta dele.</summary>
    internal static (Color Ink, Color Light) Look(string name, string hex)
    {
        switch (Brand.Match(name))
        {
            case "claude": return (Color.FromRgb(0xFF, 0x8A, 0x66), Color.FromRgb(0xFF, 0x6A, 0x26));
            case "codex": return (Color.FromRgb(0x3D, 0xF0, 0x8C), Color.FromRgb(0x10, 0xB9, 0x81));
            case "opencode": return (Color.FromRgb(0xEE, 0xEE, 0xF2), Color.FromRgb(0xA8, 0xB0, 0xC4));
        }
        Color c;
        try { c = (Color)ColorConverter.ConvertFromString(hex); } catch (FormatException) { c = Colors.Silver; }
        c = AgentDot.Readable(c);
        return (c, c);
    }

    public Color Ink => _ink;
    /// <summary>O cometa está na última volta: a tarefa acabou, mas o estado novo ainda espera por ele.</summary>
    public bool Closing => _lap >= 0;
    /// <summary>A última volta terminou e as partículas começaram.</summary>
    public event Action? Landed;

    static bool Busy(AgentPhase p) => p is AgentPhase.Running or AgentPhase.Analyzing or AgentPhase.Finishing;
    double RateOf(AgentPhase p) => p == AgentPhase.Analyzing ? Tau / 3.2 : Busy(p) ? Tau / 2.4 : 0;

    /// <param name="finished">O trabalho terminou agora: o cometa se despede em vez de sumir.</param>
    public void Set(AgentPhase phase, bool picked, bool live, bool finished = false)
    {
        bool was = Busy(_phase);
        if (live && finished && was && _lap < 0) { _lap = 0; _burst = -1; _from = _angle; _speed = Math.Max(1, _rate); }
        else if (Busy(phase) && phase != AgentPhase.Finishing || !live) { _lap = _burst = -1; }
        if (phase == AgentPhase.Error && _phase != phase && live) _shake = 0;
        (_phase, _picked, _live) = (phase, picked, live);
        if (!live)
        {
            // Sem animação, a cena da foto: a órbita inteira e o cometa parado no alto.
            (_glow, _orbit, _amber) = (GlowGoal, OrbitGoal, AmberGoal);
            _angle = Still; _rate = 0; _float = _lift = 0; _shake = 9;
        }
        Wake();
    }

    public void Hover(bool on) { _hover = on; Wake(); }

    double GlowGoal => _phase == AgentPhase.Waiting ? .9 : Busy(_phase) ? 1 : _picked && _phase != AgentPhase.Offline ? .3 : 0;
    double OrbitGoal => Busy(_phase) || _phase == AgentPhase.Waiting ? 1 : 0;
    double AmberGoal => _phase == AgentPhase.Waiting ? 1 : 0;

    bool Moves => _live && IsVisible && (_lap >= 0 || _burst >= 0 || OrbitGoal > 0 || _hover || _shake < .5 || _lift > .004
        || Math.Abs(_glow - GlowGoal) > .004 || Math.Abs(_orbit - OrbitGoal) > .004 || Math.Abs(_amber - AmberGoal) > .004);

    /// <summary>A despedida e o mouse em cima vão a 60; a volta comum, que pode durar horas, a 30.</summary>
    public double MinInterval => _lap >= 0 || _burst >= 0 || _hover || _lift > .004 ? 1 / 60.0 : 1 / 30.0;

    void Wake()
    {
        if (Moves) MotionHost.Attach(this); else MotionHost.Detach(this);
        InvalidateVisual();
    }

    public bool Step(double dt)
    {
        dt = Math.Min(dt, .1);
        _t += dt;
        double Near(double now, double goal, double speed) => now + (goal - now) * (1 - Math.Exp(-speed * dt));
        _glow = Near(_glow, GlowGoal, 4); _amber = Near(_amber, AmberGoal, 6);
        _lift = Near(_lift, _hover ? 1 : 0, 7);
        _float += dt;
        if (_lift <= .004 && !_hover) { _lift = 0; _float = 0; }
        _shake += dt;
        if (_lap >= 0)
        {
            _lap += dt;
            // Sai na velocidade em que vinha e acelera até fechar uma volta exata.
            double t = Math.Min(_lap, Lap), push = 2 * (Tau - _speed * Lap) / (Lap * Lap);
            _angle = _from + _speed * t + push * t * t / 2;
            if (_lap >= Lap)
            {
                _lap = -1; _burst = 0; _orbit = _rate = 0; _end = On(_angle);
                Landed?.Invoke();
            }
        }
        else
        {
            _rate = Near(_rate, RateOf(_phase), 3);
            _angle += _rate * dt;
            _orbit = Near(_orbit, OrbitGoal, OrbitGoal > _orbit ? 4 : 7);
            if (_burst >= 0 && (_burst += dt) >= Burst) _burst = -1;
        }
        if (_angle > Tau * 4) { _angle -= Tau * 4; _from -= Tau * 4; }
        InvalidateVisual();
        return Moves;
    }

    /// <summary>Folha de quadros: a cena num instante, sem relógio.</summary>
    internal void Pose(AgentPhase phase, double angle = Still, double lap = -1, double burst = -1, double hover = 0)
    {
        _phase = phase; _live = false;
        (_glow, _orbit, _amber) = (lap >= 0 || burst >= 0 ? 1 - Math.Max(0, burst) : GlowGoal, lap >= 0 ? 1 : OrbitGoal, AmberGoal);
        _angle = angle; _lap = lap; _burst = burst; _lift = hover; _float = .7;
        if (burst >= 0) { _orbit = 0; _end = On(angle); }
        InvalidateVisual();
    }

    internal double Lift => _lift;
    internal (double Angle, double Lap, double Burst) Live => (_angle, _lap, _burst);

    /// <summary>Um ponto da órbita, em unidades da arte, a partir do centro do ícone.</summary>
    static Point On(double a)
    {
        double x = OrbitA * Math.Cos(a), y = OrbitB * Math.Sin(a);
        return new(7 + x * Math.Cos(Tilt) - y * Math.Sin(Tilt), x * Math.Sin(Tilt) + y * Math.Cos(Tilt));
    }

    static readonly Point[] Path = Enumerable.Range(0, Segments + 1).Select(i => On(i * Tau / Segments)).ToArray();

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        double k = Math.Min(Math.Min(h * .76, w * .5), 132) / Icon;
        double sway = _shake < .45 ? Math.Sin(_shake * 42) * 7 * (1 - _shake / .45) : 0;
        var c = new Point(w / 2 + sway * k, h * .51);
        var tint = FK.Lerp(FK.Lerp(_light, Colors.White, .32), Amber, _amber);

        if (_glow > .004)
        {
            // Respira junto com o trabalho; parada, é só a luz de quem está escolhido.
            double breath = _live && OrbitGoal > 0 ? .9 + .1 * Math.Sin(_t * 1.7) : 1;
            double wide = Math.Min(w / 2, 300 * k), high = 262 * k;
            dc.PushOpacity(Math.Clamp(_glow * breath, 0, 1));
            Blend(dc, new Rect(c.X - wide, c.Y - high, wide * 2, high * 2), (_glowOwn ??= Soft(_light, Ambient), _glowAsk ??= Soft(Amber, Ambient)));
            dc.Pop();
        }

        bool orbit = _orbit > .004 || _lap >= 0;
        if (orbit) Orbit(dc, c, k, tint, behind: true);

        double bob = _lift * (-5 + 6 * Math.Sin(_float * 2.6));
        dc.PushTransform(new MatrixTransform(k * (1 + .03 * _lift), 0, 0, k * (1 + .03 * _lift), c.X, c.Y + bob * k * 1.4));
        if (_phase == AgentPhase.Offline) dc.PushOpacity(.38);
        Face(dc);
        if (_phase == AgentPhase.Offline) dc.Pop();
        dc.Pop();

        if (orbit) Orbit(dc, c, k, tint, behind: false);
        if (_burst >= 0) Dust(dc, c, k, tint);
    }

    static readonly (double At, double Alpha, double White)[] Ambient = { (0, .40, 0), (.3, .29, 0), (.55, .14, 0), (.8, .04, 0), (1, 0, 0) },
        Comet = { (0, .94, 1), (.28, .69, .45), (.55, .28, 0), (1, 0, 0) };
    ImageSource? _glowOwn, _glowAsk, _haloOwn, _haloAsk;

    /// <summary>
    /// Uma luz redonda já pintada numa imagem: a cada quadro ela só é copiada, com mais ou menos força.
    /// </summary>
    static ImageSource Soft(Color color, (double At, double Alpha, double White)[] stops)
    {
        const int side = 256;
        var brush = new RadialGradientBrush();
        foreach (var (at, alpha, white) in stops) brush.GradientStops.Add(new GradientStop(FK.Lerp(color, Colors.White, white) with { A = (byte)(alpha * 255) }, at));
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen()) dc.DrawRectangle(brush, null, new Rect(0, 0, side, side));
        var image = new System.Windows.Media.Imaging.RenderTargetBitmap(side, side, 96, 96, PixelFormats.Pbgra32);
        image.Render(dv);
        image.Freeze();
        return image;
    }

    /// <summary>A luz do agente virando a do pedido, conforme o âmbar entra.</summary>
    void Blend(DrawingContext dc, Rect area, (ImageSource Own, ImageSource Ask) light)
    {
        if (_amber < .996) { dc.PushOpacity(1 - _amber); dc.DrawImage(light.Own, area); dc.Pop(); }
        if (_amber > .004) { dc.PushOpacity(_amber); dc.DrawImage(light.Ask, area); dc.Pop(); }
    }

    void Halo(DrawingContext dc, Point p, double r) =>
        Blend(dc, new Rect(p.X - r, p.Y - r, r * 2, r * 2), (_haloOwn ??= Soft(FK.Lerp(_light, Colors.White, .32), Comet), _haloAsk ??= Soft(Amber, Comet)));

    void Orbit(DrawingContext dc, Point c, double k, Color tint, bool behind)
    {
        if (_pens == null || _penKey != (tint, k))
        {
            _penKey = (tint, k);
            _pens = new Pen[Levels + 1];
            for (int i = 0; i <= Levels; i++)
            {
                double u = i / (double)Levels;
                var color = FK.Lerp(tint, Colors.White, u * u * .55);
                var brush = new SolidColorBrush(color with { A = (byte)(255 * (.26 + .72 * u)) });
                brush.Freeze();
                _pens[i] = new Pen(brush, Math.Max(.7, (2.6 + 2.6 * u) * k));
                _pens[i].Freeze();
            }
        }
        // Na última volta a cauda encurta até sobrar só o cometa.
        double left = _lap >= 0 ? 1 - Math.Pow(Math.Min(1, _lap / Lap), 3) : 1;
        dc.PushOpacity(Math.Clamp(_lap >= 0 ? 1 : _orbit, 0, 1));
        double head = ((_angle % Tau) + Tau) % Tau;
        Point At(Point p) => new(c.X + p.X * k, c.Y + p.Y * k);
        // A metade de cima da elipse (ângulos de π a 2π) é a que passa por trás.
        for (int i = behind ? Segments / 2 : 0, last = behind ? Segments : Segments / 2; i < last; i++)
        {
            double away = (head - (i + .5) * Tau / Segments + Tau) % Tau / Tau;     // 0 = junto do cometa, 1 = quase uma volta atrás
            double light = Math.Pow(1 - away, 1.35) * left;
            if (left < 1 && light < .02) continue;
            dc.DrawLine(_pens[(int)Math.Round(light * Levels)], At(Path[i]), At(Path[i + 1]));
        }
        if (behind == head >= Math.PI)
        {
            double depth = .86 + .14 * Math.Sin(_angle), pulse = _phase == AgentPhase.Waiting && _live ? 1 + .25 * Math.Sin(_t * 4) : 1;
            var p = At(On(_angle));
            Halo(dc, p, 31 * k * depth * pulse);
            dc.DrawEllipse(Brushes.White, null, p, 9.5 * k * depth, 9.5 * k * depth);
        }
        dc.Pop();
    }

    void Dust(DrawingContext dc, Point c, double k, Color tint)
    {
        double u = Math.Clamp(_burst / Burst, 0, 1), far = 1 - Math.Pow(1 - u, 3);
        var o = new Point(c.X + _end.X * k, c.Y + _end.Y * k);
        if (u < .35)
        {
            dc.PushOpacity(1 - u / .35);
            Halo(dc, o, (31 + 60 * u) * k);
            dc.Pop();
        }
        var warm = new SolidColorBrush(FK.Lerp(Colors.White, tint, Math.Min(1, .25 + u)));
        warm.Freeze();
        for (int i = 0; i < Sparks; i++)
        {
            // Espalhamento fixo (ângulo de ouro): igual em todo fim, sem sorteio.
            double a = i * 2.39996, r = (26 + 78 * ((i * 7 % 11) / 10.0)) * far, life = .55 + .45 * ((i * 5 % 9) / 8.0), left = 1 - u / life;
            if (left <= 0) continue;
            double size = (2.6 + 3.8 * ((i * 3 % 7) / 6.0)) * left * k;
            dc.PushOpacity(Math.Min(1, left * 1.4));
            dc.DrawEllipse(warm, null, new Point(o.X + Math.Cos(a) * r * k, o.Y + (Math.Sin(a) * r + 26 * u * u) * k), size, size);
            dc.Pop();
        }
    }

    // ---------------- Os ícones da seção ----------------

    static T Fixed<T>(T f) where T : Freezable { f.Freeze(); return f; }
    static Brush Down(string from, string to) => Fixed(new LinearGradientBrush((Color)ColorConverter.ConvertFromString(from), (Color)ColorConverter.ConvertFromString(to), 90));

    static readonly Pen Ray = Fixed(new Pen(Fixed(new SolidColorBrush(Color.FromRgb(0xFF, 0x86, 0x62))), 21) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
    static readonly Point[] Rays =
    {
        new(-31, -89), new(24, -87), new(69, -56), new(91, -2), new(72, 50), new(42, 78), new(0, 92), new(-46, 78), new(-74, 48), new(-90, -2), new(-70, -56)
    };
    static readonly Brush Green = Down("#0B8067", "#033A2F"), Dark = Down("#303032", "#131314");
    static readonly Pen GreenRim = Fixed(new Pen(Down("#5538D3AC", "#0838D3AC"), 2)), DarkRim = Fixed(new Pen(Down("#40FFFFFF", "#08FFFFFF"), 2));
    static readonly Brush Lime = Fixed(new SolidColorBrush(Color.FromRgb(0x3D, 0xF5, 0x8A)));
    static readonly Pen Prompt = Fixed(new Pen(Lime, 17) { LineJoin = PenLineJoin.Miter, StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat });
    static readonly Geometry Arrow = Fixed(Geometry.Parse("M -50,-34 L -8,-3 L -50,28"));
    static readonly Pen Frame = Fixed(new Pen(Brushes.White, 19));
    static readonly Rect Tile = new(-109, -109, 218, 218);

    void Face(DrawingContext dc)
    {
        switch (_brand)
        {
            case "claude":
                foreach (var tip in Rays) dc.DrawLine(Ray, new Point(0, 0), tip);
                return;
            case "codex":
                dc.DrawRoundedRectangle(Green, GreenRim, Tile, 46, 46);
                dc.DrawGeometry(null, Prompt, Arrow);
                dc.DrawRectangle(Lime, null, new Rect(5, 25, 57, 15));
                return;
            case "opencode":
                dc.DrawRoundedRectangle(Dark, DarkRim, Tile, 46, 46);
                dc.DrawRectangle(null, Frame, new Rect(-47.5, -47.5, 95, 95));
                return;
        }
        dc.DrawRoundedRectangle(Dark, DarkRim, Tile, 46, 46);
        if (_brand is { } id)
        {
            const double k = 118 / 24.0;
            dc.PushTransform(new MatrixTransform(k, 0, 0, k, -12 * k, -12 * k));
            foreach (var layer in Brand.Paint(id).Layers) dc.DrawGeometry(Brushes.White, null, layer);
            dc.Pop();
            return;
        }
        var ink = new SolidColorBrush(_ink);
        var text = new FormattedText(_letter.Length > 0 ? _letter : "•", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(K.Font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 96, ink, 1);
        dc.DrawText(text, new Point(-text.Width / 2, -text.Height / 2));
    }
}

/// <summary>O sinal ao lado do estado: a onda de quem trabalha, o ponto de quem está livre, o check de quem terminou.</summary>
internal sealed class AgentSign : FrameworkElement, IFrameSink
{
    AgentPhase _phase = AgentPhase.Offline;
    Color _ink = Colors.Gray;
    bool _live;
    double _t;

    public AgentSign()
    {
        IsHitTestVisible = false;
        VerticalAlignment = VerticalAlignment.Center;
        IsVisibleChanged += (_, _) => Wake();
        Unloaded += (_, _) => MotionHost.Detach(this);
    }

    static bool Wave(AgentPhase p) => p is AgentPhase.Running or AgentPhase.Analyzing or AgentPhase.Finishing;

    public void Set(AgentPhase phase, Color ink, bool live, double scale)
    {
        if (phase != _phase) _t = 0;
        (_phase, _ink, _live) = (phase, ink, live);
        Width = (Wave(phase) ? 16 : phase == AgentPhase.Done ? 12 : 9) * scale; Height = 12 * scale;
        Wake();
    }

    bool Moves => _live && IsVisible && (Wave(_phase) || _phase == AgentPhase.Waiting);
    public double MinInterval => 1 / 20.0;
    void Wake() { if (Moves) MotionHost.Attach(this); else MotionHost.Detach(this); InvalidateVisual(); }
    public bool Step(double dt) { _t += dt; InvalidateVisual(); return Moves; }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, k = h / 12;
        if (w <= 0 || h <= 0) return;
        double beat = _phase == AgentPhase.Waiting && _live ? .65 + .35 * Math.Sin(_t * 4) : 1;
        var ink = new SolidColorBrush(_ink) { Opacity = beat };
        ink.Freeze();
        var pen = new Pen(ink, 1.9 * k) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        if (Wave(_phase) || _phase == AgentPhase.Done)
        {
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                if (_phase == AgentPhase.Done)
                {
                    ctx.BeginFigure(new Point(1.5 * k, 6.4 * k), false, false);
                    ctx.LineTo(new Point(4.6 * k, 9.3 * k), true, true);
                    ctx.LineTo(new Point(10.4 * k, 2.8 * k), true, true);
                }
                else
                    for (int i = 0; i <= 14; i++)
                    {
                        var p = new Point(1 * k + (w - 2 * k) * i / 14, h / 2 - Math.Sin(i / 14.0 * Math.PI * 2 - _t * 4) * 2.2 * k);
                        if (i == 0) ctx.BeginFigure(p, false, false); else ctx.LineTo(p, true, true);
                    }
            }
            g.Freeze();
            dc.DrawGeometry(null, pen, g);
            return;
        }
        dc.DrawEllipse(ink, null, new Point(w / 2, h / 2), 4 * k, 4 * k);
    }
}
