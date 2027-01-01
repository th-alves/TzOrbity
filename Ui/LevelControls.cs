using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;

namespace TzOrbity;

/// <summary>
/// Controle de nível 0..1 (barra e dial): arraste, roda, teclado, leitor de tela e a mola do desenho são os mesmos;
/// cada forma só diz como se desenha e que valor corresponde a um ponto. `Changed` só dispara em ação do usuário.
/// </summary>
abstract class LevelControl : FrameworkElement
{
    const double KeyStep = 0.02, BigStep = 0.10;

    protected static readonly Typeface Face = new(K.Font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    /// <summary>Trilho: véu claro sobre o vidro, sem borda (o contorno desenhava uma caixa).</summary>
    protected static readonly Brush Rail = K.Hex("#1AFFFFFF");

    readonly Spring _shown = new Spring(0).Tune(0.002, 0.02);
    readonly MotionLoop _loop;
    double _value;
    bool _muted, _placed;

    public event Action<double>? Changed;

    protected LevelControl()
    {
        Cursor = Cursors.Hand;
        FK.Focusable(this, null);
        FK.SetOwnsArrows(this, true);
        _loop = new MotionLoop(InvalidateVisual);
        _loop.Add(_shown);
        Unloaded += (_, _) => { _loop.Stop(); _shown.Snap(_value); };
        IsEnabledChanged += (_, _) => InvalidateVisual();
    }

    /// <summary>Valor 0..1 sob o ponto; nulo quando ali não se pega o controle.</summary>
    protected abstract double? At(Point p);

    /// <summary>O preenchimento corre até o ponto clicado e acompanha a mão com um pouco de inércia, em vez de saltar.</summary>
    protected virtual bool Fluid => false;

    protected double Shown => Math.Clamp(_shown.Value, 0, 1);
    protected double Level { get; private set; }
    public bool Dragging { get; private set; }

    /// <summary>Mudo: o preenchimento fica neutro e o nível do som some.</summary>
    public bool Muted
    {
        get => _muted;
        set { if (_muted == value) return; _muted = value; InvalidateVisual(); OnMuted(); }
    }
    protected virtual void OnMuted() { }

    /// <summary>Valor vindo de fora: anima com mola; enquanto o usuário arrasta, o cursor manda.</summary>
    public double Value
    {
        get => _value;
        set
        {
            value = double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
            if (Dragging || (_placed && Math.Abs(value - _value) < 0.0005)) return;
            _value = value;
            MoveTo(value, _placed);
            _placed = true;
        }
    }

    /// <summary>Pico do som: sobe na hora, desce devagar (como um VU).</summary>
    public virtual void PushLevel(double peak)
    {
        double t = Math.Clamp(peak, 0, 1), nv = t > Level ? t : Math.Max(t, Level - 0.06);
        if (Math.Abs(nv - Level) < 0.004) return;
        Level = nv;
        InvalidateVisual();
    }

    static readonly SpringSpec Follow = new(900, 58);

    void MoveTo(double v, bool animate)
    {
        if (animate && IsVisible && Settings.Current.Animate)
        {
            _shown.To(v, 0, Dragging && Fluid ? Follow : Tz.Springs.Settle);
            _loop.Kick();
        }
        else
        {
            _shown.Snap(v);
            InvalidateVisual();
        }
    }

    /// <summary>Único caminho de mudança do usuário: arraste, roda, teclado e leitor de tela.</summary>
    void Apply(double v, bool animate)
    {
        _value = Math.Clamp(v, 0, 1);
        _placed = true;
        MoveTo(_value, animate);
        Changed?.Invoke(_value);
    }

    void Nudge(double d) => Apply(Math.Round(_value + d, 2), true);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (At(e.GetPosition(this)) is not double v) return;
        e.Handled = true;
        if (!CaptureMouse()) return;
        Dragging = true;
        Apply(v, Fluid);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (Dragging && At(e.GetPosition(this)) is double v) Apply(v, Fluid);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!Dragging) return;
        e.Handled = true;
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) => Dragging = false;

    static double Step => (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? BigStep : KeyStep;

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        e.Handled = true;
        Nudge(Math.Sign(e.Delta) * Step);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Up or Key.Right: Nudge(Step); break;
            case Key.Down or Key.Left: Nudge(-Step); break;
            case Key.PageUp: Nudge(BigStep); break;
            case Key.PageDown: Nudge(-BigStep); break;
            case Key.Home: Apply(0, true); break;
            case Key.End: Apply(1, true); break;
            default: base.OnKeyDown(e); return;
        }
        e.Handled = true;
    }

    protected FormattedText Text(string text, double size, Brush ink)
    {
        var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, size, ink,
            VisualTreeHelper.GetDpi(this).PixelsPerDip) { MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        return ft;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new LevelPeer(this);

    sealed class LevelPeer : FrameworkElementAutomationPeer, IRangeValueProvider
    {
        public LevelPeer(LevelControl owner) : base(owner) { }
        LevelControl C => (LevelControl)Owner;
        protected override string GetClassNameCore() => Owner.GetType().Name;
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
        public override object? GetPattern(PatternInterface pattern) =>
            pattern == PatternInterface.RangeValue ? this : base.GetPattern(pattern);
        public double Value => C.Value;
        public bool IsReadOnly => !C.IsEnabled;
        public double Minimum => 0;
        public double Maximum => 1;
        public double SmallChange => KeyStep;
        public double LargeChange => BigStep;
        public void SetValue(double value)
        {
            if (!C.IsEnabled) throw new ElementNotEnabledException();
            C.Apply(value, true);
        }
    }
}

/// <summary>
/// Cápsula de nível deitada (Sistema). O preenchimento tem a ponta redonda e nunca fica menor que um círculo, onde mora o ícone;
/// nome e valor ficam dentro dela e trocam de cor exatamente onde o preenchimento passa.
/// </summary>
sealed class LevelPill : LevelControl
{
    readonly FrameworkElement _icon;
    readonly string _label;
    RectangleGeometry? _clip;
    Brush _fill = K.AccentGradient;

    public LevelPill(FrameworkElement icon, string label = "")
    {
        _icon = icon; _label = label;
        MinHeight = 28;
        AddVisualChild(icon);
        AddLogicalChild(icon);
    }

    public Brush Fill { get => _fill; set { if (ReferenceEquals(_fill, value)) return; _fill = value; InvalidateVisual(); } }

    /// <summary>Comprimento do preenchimento: o círculo da ponta conta como zero.</summary>
    internal static double Reach(double value, double length, double thick) => thick + Math.Clamp(value, 0, 1) * Math.Max(0, length - thick);

    /// <summary>Valor com o centro da ponta redonda debaixo do cursor.</summary>
    internal static double ValueAt(double along, double length, double thick) =>
        length - thick < 1 ? 0 : Math.Clamp((along - thick / 2) / (length - thick), 0, 1);

    protected override double? At(Point p) => ValueAt(p.X, ActualWidth, ActualHeight);

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _icon;
    protected override System.Collections.IEnumerator LogicalChildren { get { yield return _icon; } }

    protected override Size MeasureOverride(Size s)
    {
        _icon.Measure(s);
        return new Size(double.IsInfinity(s.Width) ? 46 : s.Width, 0);
    }

    protected override Size ArrangeOverride(Size s)
    {
        double thick = Math.Min(s.Width, s.Height);
        var d = _icon.DesiredSize;
        _icon.Arrange(new Rect((thick - d.Width) / 2, (thick - d.Height) / 2, d.Width, d.Height));
        _clip = new RectangleGeometry(new Rect(s), thick / 2, thick / 2);
        _clip.Freeze();
        return s;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, thick = Math.Min(w, h), r = thick / 2;
        if (w <= 1 || h <= 1 || _clip == null) return;
        dc.DrawGeometry(Rail, null, _clip);
        double reach = Reach(Shown, w, thick);
        dc.DrawRoundedRectangle(Muted ? K.Muted : _fill, null, new Rect(0, 0, reach, h), r, r);
        Brush over = Muted ? K.Fg : K.Ink;
        string value = Math.Round(Value * 100).ToString(CultureInfo.InvariantCulture) + "%";
        var num = Text(value, 12, K.Fg);
        var right = new Point(w - 14 - num.Width, (h - num.Height) / 2);
        Split(dc, value, right, new Rect(right, new Size(num.Width, num.Height)), reach - 3, over, double.PositiveInfinity);
        double left = thick + 6, max = right.X - left - 8;
        if (_label.Length == 0 || max < 24) return;
        var name = Text(_label, 12, K.Fg);
        name.MaxTextWidth = max;
        var start = new Point(left, (h - name.Height) / 2);
        Split(dc, _label, start, new Rect(start, new Size(name.Width, name.Height)), reach - 3, over, max);
    }

    /// <summary>Texto na cor do fundo que tem embaixo. O recorte é um retângulo: não desliga o ClearType.</summary>
    void Split(DrawingContext dc, string text, Point at, Rect box, double edge, Brush over, double max)
    {
        void Draw(Brush ink, Rect? only)
        {
            var ft = Text(text, 12, ink);
            if (!double.IsInfinity(max)) ft.MaxTextWidth = max;
            if (only is { } r) dc.PushClip(new RectangleGeometry(r));
            dc.DrawText(ft, at);
            if (only != null) dc.Pop();
        }
        bool covered = edge >= box.Right, bare = edge <= box.Left;
        if (covered || bare) { Draw(covered ? over : K.Fg, null); return; }
        double w = ActualWidth, h = ActualHeight;
        Draw(K.Fg, new Rect(edge, 0, Math.Max(0, w - edge), h));
        Draw(over, new Rect(0, 0, edge, h));
    }
}

/// <summary>O que se mexe nos controles do Mixer além do valor: o som, o mudo e o mouse em cima. Para sozinho quando nada muda.</summary>
abstract class SoundLevel : LevelControl
{
    sealed class Beat(SoundLevel owner) : IFrameSink
    {
        public bool Step(double dt) => owner.Advance(dt);
        public double MinInterval => owner.Smooth ? owner.Pace : 0;
    }

    readonly Beat _beat;
    double _heard, _gray;

    protected SoundLevel()
    {
        _beat = new Beat(this);
        MouseEnter += (_, _) => Stir();
        MouseLeave += (_, _) => Stir();
        GotKeyboardFocus += (_, _) => Stir();
        LostKeyboardFocus += (_, _) => Stir();
        LostMouseCapture += (_, _) => Stir();
        IsVisibleChanged += (_, _) => { if (!IsVisible) Rest(); };
        Unloaded += (_, _) => Rest();
    }

    protected override bool Fluid => true;
    protected static bool Lively => Settings.Current.Animate && !Eco.Active && !Game.QuietAnimations;

    /// <summary>O som agora, sem os degraus da leitura; quanto a cor já virou cinza; quanto o mouse já engrossou o traço (0 a 1).</summary>
    protected double Sound { get; private set; }
    protected double Gray => _gray;
    protected double Over { get; private set; }
    protected bool Pointed => IsEnabled && (IsMouseOver || Dragging || IsKeyboardFocused);
    /// <summary>Só a onda do som corre: 30 quadros por segundo bastam.</summary>
    protected virtual bool Smooth => Math.Abs(Over - (Pointed ? 1 : 0)) < .01 && Math.Abs(_gray - (Muted ? 1 : 0)) < .01;

    protected virtual double Pace => 1 / 30.0;

    public override void PushLevel(double peak)
    {
        _heard = Lively && !Muted && IsEnabled ? Math.Clamp(peak, 0, 1) : 0;
        if (_heard < .004) _heard = 0;
        if (_heard > 0 || Sound > 0) Stir();
    }

    protected override void OnMuted() { if (Muted) _heard = 0; Stir(); }

    protected void Stir()
    {
        if (Lively && IsVisible) { MotionHost.Attach(_beat); return; }
        Snap();
    }

    void Snap()
    {
        Over = Pointed ? 1 : 0; _gray = Muted ? 1 : 0; Sound = 0;
        InvalidateVisual();
    }

    /// <summary>Página fechada: nada fica pela metade.</summary>
    internal virtual void Rest() { MotionHost.Detach(_beat); _heard = 0; Snap(); }

    static double Ease(double now, double to, double dt, double speed)
    {
        double next = now + (to - now) * (1 - Math.Exp(-dt * speed));
        return Math.Abs(next - to) < .003 ? to : next;
    }

    bool Advance(double dt)
    {
        if (!Lively) { Snap(); return false; }
        Over = Ease(Over, Pointed ? 1 : 0, dt, 14);
        _gray = Ease(_gray, Muted ? 1 : 0, dt, 10);
        Sound = Ease(Sound, _heard, dt, _heard > Sound ? 16 : 5);
        bool more = Tick(dt);
        InvalidateVisual();
        return more || Sound > 0 || _heard > 0 || Over != (Pointed ? 1 : 0) || _gray != (Muted ? 1 : 0);
    }

    /// <summary>O que mais o desenho avança. Verdadeiro enquanto precisa de outro quadro.</summary>
    protected virtual bool Tick(double dt) => false;

    /// <summary>O que está desenhado agora (para as conferências).</summary>
    internal (double Shown, double Over, double Gray, double Sound) Live => (Shown, Over, Gray, Sound);

    /// <summary>Folha de conferência: a pose, sem relógio.</summary>
    internal void ShotPose(double sound, bool over = false) { Sound = sound; Over = over ? 1 : 0; _gray = Muted ? 1 : 0; InvalidateVisual(); }
}

/// <summary>
/// A barra fina de um app no Mixer: a cor do ícone dele, um botão branco redondo e a porcentagem alinhada à direita. Engrossa com o
/// mouse em cima, ondula por dentro enquanto há som e perde a cor no mudo.
/// </summary>
sealed class LevelBar : SoundLevel
{
    internal const double Thin = 6, Thick = 10, Knob = 5.5, Number = 42;
    static readonly Brush Crest = Veil(.30), Swell = Veil(.18);
    static readonly Color Ash = Color.FromRgb(0x6C, 0x6E, 0x75);

    Color _tint = Colors.White;
    double _wave;
    (Color Color, SolidColorBrush Brush) _paint;

    static Brush Veil(double a) { var b = new SolidColorBrush(Color.FromArgb((byte)(255 * a), 255, 255, 255)); b.Freeze(); return b; }

    public LevelBar() { MinHeight = 24; }

    /// <summary>A cor do app.</summary>
    public Color Tint { get => _tint; set { if (_tint == value) return; _tint = value; InvalidateVisual(); } }

    /// <summary>Sem a porcentagem no fim: a barra vai até a borda (quem usa já mostra o número noutro lugar).</summary>
    public bool Bare { get; init; }

    double Track => Math.Max(1, ActualWidth - (Bare ? 0 : Number));

    internal static double ValueAt(double x, double track) => track - 2 * Knob < 1 ? 0 : Math.Clamp((x - Knob) / (track - 2 * Knob), 0, 1);
    internal static double KnobAt(double value, double track) => Knob + Math.Clamp(value, 0, 1) * Math.Max(0, track - 2 * Knob);

    protected override double? At(Point p) => !Dragging && p.X > Track + 6 ? null : ValueAt(p.X, Track);
    protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);
    protected override Size MeasureOverride(Size s) => new(double.IsInfinity(s.Width) ? 120 : s.Width, 24);
    protected override bool Tick(double dt) { if (Sound > 0) _wave += dt; return false; }

    protected override void OnRender(DrawingContext dc)
    {
        double w = Track, y = ActualHeight / 2;
        if (w < 14 || y < 6) return;
        double t = Thin + (Thick - Thin) * Math.Clamp(Over + Sound * .25, 0, 1), x = KnobAt(Shown, w);
        dc.DrawRoundedRectangle(Rail, null, new Rect(0, y - t / 2, w, t), t / 2, t / 2);
        var color = FK.Lerp(_tint, Ash, Gray);
        if (_paint.Brush == null || _paint.Color != color) { var b = new SolidColorBrush(color); b.Freeze(); _paint = (color, b); }
        var fill = new Rect(0, y - t / 2, x, t);
        dc.DrawRoundedRectangle(_paint.Brush, null, fill, t / 2, t / 2);
        if (Sound > .01 && x > 12)
        {
            var clip = new RectangleGeometry(fill, t / 2, t / 2); clip.Freeze();
            dc.PushClip(clip);
            dc.DrawGeometry(Swell, null, Wave(x, y, t, 58, _wave * 3.4 + 1.2, .7));
            dc.DrawGeometry(Crest, null, Wave(x, y, t, 38, _wave * 5.2, 1));
            dc.Pop();
        }
        double knob = Knob + Over;
        dc.DrawEllipse(K.White, null, new Point(x, y), knob, knob);
        if (Bare) return;
        var num = Text(Math.Round(Shown * 100).ToString(CultureInfo.InvariantCulture) + "%", 12.5, Muted ? K.Faint : K.Fg);
        dc.DrawText(num, new Point(ActualWidth - num.Width, y - num.Height / 2));
    }

    /// <summary>Uma onda clara que corre dentro do preenchimento, mais alta quanto mais alto o som.</summary>
    Geometry Wave(double w, double y, double t, double length, double phase, double size)
    {
        double high = t * .34 * Math.Min(1, .25 + Sound * 1.1) * size;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(0, y + t), true, true);
            for (double x = 0; x <= w + 4; x += 4) c.LineTo(new Point(x, y + high * Math.Sin(x / length * Math.PI * 2 + phase)), false, false);
            c.LineTo(new Point(w + 4, y + t), false, false);
        }
        g.Freeze();
        return g;
    }
}

/// <summary>
/// Dial do volume geral: arco de 270° na cor do tema, com uma luz suave em volta que respira com o som, o botão branco na ponta, o
/// número no centro e a abertura embaixo (onde fica o botão de mudo). Ao trocar de aparelho, o arco esvazia e enche no volume novo.
/// </summary>
sealed class LevelDial : SoundLevel
{
    const double From = 135, Sweep = 270, Thick = 10;
    /// <summary>Tempo da troca de aparelho (s): metade esvaziando, metade enchendo.</summary>
    internal const double Swap = .8;
    // A luz é uma pilha de traços largos e quase transparentes: segue a cor do tema sem desfoque ao vivo.
    static readonly Pen[] Glow = Enumerable.Range(0, 11)
        .Select(i => Round(K.AccentTint((byte)(2 + i * i / 9)), 42 - i * 2.8)).ToArray();
    static readonly Pen Track = Round(Rail, Thick), Lit = Round(K.AccentGradient, Thick), Off = Round(K.Muted, Thick);
    static readonly Brush KnobLight = new RadialGradientBrush { GradientStops = { K.AccentStop(0x99, 0), K.AccentStop(0x40, .5), K.AccentStop(0, 1) } };
    double _swapFor = 99;

    static Pen Round(Brush b, double t)
    {
        var p = new Pen(b, t) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (b.IsFrozen) p.Freeze();      // congelar a caneta congelaria o acento, que muda de cor
        return p;
    }

    double Side => Math.Min(ActualWidth, ActualHeight);
    double Radius => Math.Max(1, Side / 2 - Thick / 2 - 5);
    Point Center => new(ActualWidth / 2, ActualHeight / 2);

    double _turn;      // giro do cursor desde o começo do arco, sem voltar a zero ao completar a volta

    /// <summary>Ângulo do ponto a partir do começo do arco: 0 a 270 no arco; na abertura, a ponta mais próxima manda.</summary>
    internal static double TurnAt(Vector from)
    {
        double turn = (Math.Atan2(from.Y, from.X) * 180 / Math.PI - From + 720) % 360;
        return turn > (Sweep + 360) / 2 ? turn - 360 : turn;
    }

    /// <summary>Continua o giro pelo caminho mais curto: cruzar a abertura do arco nunca salta de 0 a 100%.</summary>
    internal static double Follow(double turn, double next) => next + 360 * Math.Round((turn - next) / 360);

    protected override double? At(Point p)
    {
        var d = p - Center;
        // Só o anel se pega: um clique no número mudaria o volume sem querer.
        if (!Dragging && Math.Abs(d.Length - Radius) > Thick / 2 + 7) return null;
        _turn = Dragging ? Follow(_turn, TurnAt(d)) : TurnAt(d);
        return Math.Clamp(_turn / Sweep, 0, 1);
    }

    protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);
    protected override Size MeasureOverride(Size s) => new(double.IsInfinity(s.Width) ? 96 : Math.Min(s.Width, double.IsInfinity(s.Height) ? s.Width : s.Height), 0);

    /// <summary>O aparelho mudou: o arco esvazia e volta a encher.</summary>
    public void Renew()
    {
        if (!Lively || !IsVisible) return;
        // No meio de outra troca, continua do ponto em que o arco está.
        _swapFor = _swapFor < Swap / 2 ? _swapFor : _swapFor < Swap ? Swap - _swapFor : 0;
        Stir();
    }

    internal bool Renewing => _swapFor < Swap;
    protected override bool Smooth => base.Smooth && !Renewing;
    protected override double Pace => 1 / 12.0;      // a luz só respira: não precisa de mais
    (double Side, double Value, Color Tone, double Dpi) _haloKey;
    System.Windows.Media.Imaging.RenderTargetBitmap? _halo;

    /// <summary>A luz pronta em imagem enquanto o volume está parado: respirar vira só mudar a opacidade dela.</summary>
    ImageSource? Halo(double r, double v, Geometry arc)
    {
        var key = (Side, v, K.Accent.Color, VisualTreeHelper.GetDpi(this).DpiScaleX);
        if (_haloKey != key) { _haloKey = key; _halo = null; return null; }      // ainda mudando: os traços saem direto
        if (_halo != null) return _halo;
        double full = 2 * (r + Spill);
        int px = (int)Math.Ceiling(full * key.Item4);
        var v2 = new DrawingVisual();
        using (var dc = v2.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(full / 2 - Center.X, full / 2 - Center.Y));
            foreach (var pen in Glow) dc.DrawGeometry(null, pen, arc);
        }
        var image = new System.Windows.Media.Imaging.RenderTargetBitmap(px, px, 96 * px / full, 96 * px / full, PixelFormats.Pbgra32);
        image.Render(v2); image.Freeze();
        return _halo = image;
    }
    const double Spill = 23;
    protected override bool Tick(double dt) { _swapFor = Math.Min(99, _swapFor + dt); return Renewing; }
    internal override void Rest() { _swapFor = 99; base.Rest(); }
    internal void ShotSwap(double t) { _swapFor = t; InvalidateVisual(); }

    /// <summary>Quanto do arco aparece durante a troca: 1, 0 no meio, 1.</summary>
    internal static double Fullness(double t)
    {
        if (t >= Swap) return 1;
        double u = Math.Abs(t / Swap * 2 - 1);
        return u * u * (3 - 2 * u);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Side < 40) return;
        if (!IsEnabled) dc.PushOpacity(.35);
        double r = Radius, full = Fullness(_swapFor), v = Shown * full, color = IsEnabled ? 1 - Gray : 0;
        dc.DrawGeometry(null, Track, Arc(r, 1));
        var arc = Arc(r, v);
        if (color > .01)
        {
            dc.PushOpacity(color * (.72 + .28 * Math.Min(1, Sound * 1.3) + .2 * Over) * (.4 + .6 * full));
            if (Halo(r, v, arc) is { } halo) dc.DrawImage(halo, new Rect(Center.X - r - Spill, Center.Y - r - Spill, 2 * (r + Spill), 2 * (r + Spill)));
            else foreach (var pen in Glow) dc.DrawGeometry(null, pen, arc);
            dc.Pop();
        }
        if (color < 1) dc.DrawGeometry(null, Off, arc);
        if (color > 0) { dc.PushOpacity(color); dc.DrawGeometry(null, Lit, arc); dc.Pop(); }
        var tip = Tip(r, v);
        if (color > .01) { dc.PushOpacity(color); dc.DrawEllipse(KnobLight, null, tip, 14, 14); dc.Pop(); }
        dc.DrawEllipse(K.White, null, tip, 5.5 + Over, 5.5 + Over);

        bool quiet = Muted && IsEnabled;
        string text = !IsEnabled ? "—" : quiet ? "Mudo" : Math.Round(Shown * 100).ToString(CultureInfo.InvariantCulture);
        var ft = Text(text, quiet ? Side * .16 : Side * .29, Muted ? K.Dim : K.Fg);
        double unit = 0;
        FormattedText? pct = null;
        if (!Muted && IsEnabled) { pct = Text("%", Side * .12, K.Label); unit = pct.Width + 3; }
        var at = new Point(Center.X - (ft.Width + unit) / 2, Center.Y - ft.Height / 2);
        dc.PushOpacity(full);
        dc.DrawText(ft, at);
        if (pct != null) dc.DrawText(pct, new Point(at.X + ft.Width + 3, at.Y + ft.Baseline - pct.Baseline));
        dc.Pop();
        if (!IsEnabled) dc.Pop();
    }

    Point Tip(double r, double v)
    {
        double a = (From + Sweep * v) * Math.PI / 180;
        return new Point(Center.X + r * Math.Cos(a), Center.Y + r * Math.Sin(a));
    }

    Geometry Arc(double r, double v)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(Tip(r, 0), false, false);
            c.ArcTo(Tip(r, Math.Max(v, .0005)), new Size(r, r), 0, Sweep * v > 180, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        return g;
    }
}

/// <summary>O alto-falante dos botões de silenciar: no mudo, as ondas se recolhem e um X se desenha no lugar delas.</summary>
sealed class SpeakerSign : FrameworkElement
{
    static readonly Geometry Body = G("M11 5 L6 9 H2 v6 h4 l5 4 z"), Near = G("M15.5 8.5 a5 5 0 0 1 0 7"), Away = G("M18.8 5.2 a9.5 9.5 0 0 1 0 13.6");
    readonly double _thick;
    readonly Spring _off = new Spring(0).Tune(.004, .02), _loud = new Spring(1).Tune(.004, .02);
    readonly MotionLoop _loop;
    bool _set;

    static Geometry G(string d) { var g = Geometry.Parse(d); g.Freeze(); return g; }

    public SpeakerSign(double size, double thick = 1.8)
    {
        Width = Height = size; _thick = thick; IsHitTestVisible = false;
        _loop = new MotionLoop(InvalidateVisual);
        _loop.Add(_off); _loop.Add(_loud);
        Unloaded += (_, _) => { _loop.Stop(); _off.Snap(_off.Target); _loud.Snap(_loud.Target); };
    }

    /// <summary>Só anima quando algo muda; a primeira vez já nasce pronto.</summary>
    public void Set(bool muted, bool loud = true)
    {
        double off = muted ? 1 : 0, far = loud ? 1 : 0;
        if (_set && _off.Target == off && _loud.Target == far) return;
        if (_set && IsVisible && Settings.Current.Animate)
        {
            _off.To(off, 0, Tz.Springs.Lens); _loud.To(far, 0, Tz.Springs.Settle);
            _loop.Kick();
        }
        else { _off.Snap(off); _loud.Snap(far); InvalidateVisual(); }
        _set = true;
    }

    internal double Off => _off.Value;

    protected override void OnRender(DrawingContext dc)
    {
        double k = Width / 24, m = Math.Clamp(_off.Value, 0, 1), over = Math.Max(0, _off.Value);
        var ink = new SolidColorBrush(FK.Lerp(((SolidColorBrush)K.Fg).Color, ((SolidColorBrush)K.Red).Color, m)); ink.Freeze();
        var pen = new Pen(ink, _thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        pen.Freeze();
        dc.PushTransform(new ScaleTransform(k, k));
        dc.DrawGeometry(null, pen, Body);
        double waves = Math.Clamp(1 - m * 2, 0, 1), cross = Math.Clamp(m * 2 - 1, 0, 1);
        if (waves > 0)
        {
            dc.PushTransform(new ScaleTransform(.5 + .5 * waves, .5 + .5 * waves, 11, 12));
            dc.PushOpacity(waves); dc.DrawGeometry(null, pen, Near); dc.Pop();
            double far = waves * Math.Clamp(_loud.Value, 0, 1);
            if (far > .01) { dc.PushOpacity(far); dc.DrawGeometry(null, pen, Away); dc.Pop(); }
            dc.Pop();
        }
        if (cross > 0)
        {
            double a = 3 * cross * Math.Max(1, over);
            dc.DrawLine(pen, new Point(19 - a, 12 - a), new Point(19 + a, 12 + a));
            dc.DrawLine(pen, new Point(19 + a, 12 - a), new Point(19 - a, 12 + a));
        }
        dc.Pop();
    }
}
