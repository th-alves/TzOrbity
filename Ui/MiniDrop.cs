namespace TzOrbity;

/// <summary>
/// A base da mini ilha: a cápsula sai da pílula como uma gota, estica um pescoço, abre e volta para dentro. O corpo, o
/// movimento e a janela são iguais para todas; quem desenha só diz o que está escrito e o que gira dentro (download, agente).
/// </summary>
internal abstract class MiniDrop : FrameworkElement, IFrameSink
{
    /// <summary>Folga em volta da cápsula (DIP), lentidão do pescoço, tempo de voltar e de abrir (s).</summary>
    internal const double Pad = 12, Slow = .72, Leave = .42, Open = .3;
    protected static readonly Typeface Bold = new(K.FontSemi, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    protected static readonly CultureInfo Br = new("pt-BR");
    protected static readonly Brush Soft = Fixed(new SolidColorBrush(Color.FromArgb(170, 255, 255, 255)));

    protected double _size = 32, _rest = 8;
    protected bool _left, _live, _leaving, _still = true, _calm, _tight;
    protected double _t = 99, _out, _doneFor = 99;
    protected readonly Spring _wide = new Spring(32).Tune(.05);
    protected Brush _fill = K.Bg;
    protected Pen? _rim;
    Geometry? _shape;
    (double X, double W, double R) _shapeKey;
    Geometry? _clip;
    Rect _clipKey;

    protected MiniDrop() { SnapsToDevicePixels = false; }

    protected static T Fixed<T>(T f) where T : Freezable { f.Freeze(); return f; }

    /// <summary>Quando a cápsula nasceu inteira: depois disso o corpo só assenta.</summary>
    protected static double Born => (Goo.Pull + Math.Max(Goo.Settle, Open)) / Slow;

    /// <summary>Terminou de voltar para dentro da ilha.</summary>
    public event Action? Gone;
    public bool Leaving => _leaving;
    /// <summary>Largura da cápsula aberta, para o que ela mostra agora.</summary>
    internal double Wide => _wide.Target;
    /// <summary>Precisa de quadros agora (para os testes e o agendador).</summary>
    internal bool Moving => _t < Born || _leaving || !_wide.Settled || _doneFor < .6 || ContentMoving;

    /// <summary>Intervalo mínimo entre quadros (s). 0 = quadro a quadro, enquanto a cápsula entra ou sai.</summary>
    public virtual double MinInterval => _t >= Born && !_leaving && ContentSettled && _wide.Settled && _doneFor > .6 ? 1 / 30.0 : 0;

    /// <summary>Quem desenha diz se ainda está ajustando o que mostra (ex.: a barra de andamento).</summary>
    protected virtual bool ContentSettled => true;
    /// <summary>Quem desenha diz se o conteúdo ainda se mexe, além do corpo.</summary>
    protected virtual bool ContentMoving => false;

    /// <summary>O que o conteúdo avança a cada quadro, além do corpo.</summary>
    protected virtual void Advance(double dt) { }

    /// <summary>
    /// Falta espaço ao lado da ilha: a cápsula deixa só o essencial (o texto sai antes do ícone). Devolve se assim ela cabe em
    /// <paramref name="room"/> DIP.
    /// </summary>
    internal bool Squeeze(double room)
    {
        bool was = _tight;
        _tight = false;
        if (Need() > room) _tight = true;
        double need = Need();
        if (_tight != was) { _wide.Snap(need); InvalidateVisual(); }
        return need <= room;
    }
    internal bool Tight => _tight;

    /// <summary>O que cabe dentro da cápsula, em DIP; a largura é ajustada pela mola.</summary>
    protected abstract double Need();
    /// <summary>Desenha o conteúdo: x e y são a esquerda e o centro vertical; a janela já está recortada na cápsula.</summary>
    protected abstract void Inside(DrawingContext dc, double x, double y, double wide);
    /// <summary>Um anel por baixo do conteúdo, recortado na cápsula.</summary>
    protected virtual void Ring(DrawingContext dc, Rect at) { }
    /// <summary>A borda neutra da ilha.</summary>
    void Rim(DrawingContext dc, Rect body, double r)
    {
        if (_rim == null) return;
        dc.PushOpacity(.3);      // quase sem contorno, como a pílula recolhida
        dc.DrawRoundedRectangle(null, _rim, Rect.Inflate(body, -.4, -.4), r - .4, r - .4);
        dc.Pop();
    }

    protected void Wake()
    {
        if (Moving) MotionHost.Attach(this);
        InvalidateVisual();
    }

    public bool Step(double dt)
    {
        _t = Math.Min(99, _t + dt); _doneFor = Math.Min(99, _doneFor + dt);
        Advance(dt);
        _wide.Step(dt);
        InvalidateVisual();
        if (_leaving && (_out += dt) >= Leave) { Halt(); Dispatcher.InvokeAsync(() => Gone?.Invoke()); return false; }
        return Moving;
    }

    public void Fit(double size, double rest, bool left)
    {
        if (_size == size && _rest == rest && _left == left) return;
        (_size, _rest, _left) = (size, rest, left);
        _wide.Snap(Need());
        InvalidateVisual();
    }

    public void Dress(Brush fill, Brush? rim)
    {
        if (_fill is SolidColorBrush a && fill is SolidColorBrush b && a.Color == b.Color && ReferenceEquals(_rim?.Brush, rim)) return;
        _fill = fill; _rim = rim == null ? null : new Pen(rim, .8);
        InvalidateVisual();
    }

    /// <summary>Sai da ilha. Sem animação, já aparece no lugar.</summary>
    public void Enter(bool animate)
    {
        _leaving = false; _out = 0;
        _t = animate ? 0 : 99;
        _still = !animate;
        Wake();
    }

    /// <summary>Volta para dentro da ilha.</summary>
    public void Exit(bool animate)
    {
        if (_leaving) return;
        if (!animate) { Halt(); Gone?.Invoke(); return; }
        _leaving = true; _out = 0;
        Wake();
    }

    public virtual void Forget() { _live = false; }

    public void Halt() { MotionHost.Detach(this); _leaving = false; _t = 99; }

    /// <summary>Folha de quadros: a cápsula na pose de <paramref name="t"/> s, ou voltando (<paramref name="leaving"/>).</summary>
    protected void Stage(double t, bool leaving, double doneFor)
    {
        Halt();
        _live = true;
        (_t, _leaving, _out, _doneFor, _still) = (leaving ? 99 : t, leaving, leaving ? t : 0, doneFor, t >= 99);
        _wide.Snap(Need());
        InvalidateVisual();
    }

    /// <summary>
    /// Distância até a pílula, tempo desde que o pescoço rompeu (negativo = inteiro), o quanto o conteúdo aparece e o quanto a
    /// cápsula está aberta (0 = gota redonda).
    /// </summary>
    internal (double Gap, double Age, double Shown, double Open) Pose()
    {
        if (_leaving)
        {
            double u = Goo.Ease((_out - Leave * .35) / (Leave * .65));
            return (_rest + (-_size - _rest) * u * u, 99, 1 - Goo.Ease(_out / (Leave * .3)), 1 - Goo.Ease(_out / (Leave * .6)));
        }
        if (_still || _t >= Born) return (_rest, 99, 1, 1);
        var (gap, age) = Goo.Split(_t * Slow, -_size, _rest);
        double open = Goo.Ease(age / Open);
        return (gap, age, Goo.Ease((age - Open * .3) / (Open * .6)), open);
    }

    /// <summary>A cápsula parada e aberta.</summary>
    internal Rect Body => new(_left ? Room(_size, _rest).Width - _size / 2 - _rest - Wide : _size / 2 + _rest, Pad, Wide, _size);
    /// <summary>O maior espaço que ela pode ocupar: a janela não muda de tamanho com o texto.</summary>
    internal static Size Room(double size, double rest) => new(size / 2 + rest + Widest(size) + Pad, size + 2 * Pad);
    internal static double Widest(double size) => size * 6.5;

    protected override Size MeasureOverride(Size available) => Room(_size, _rest);
    protected override HitTestResult? HitTestCore(PointHitTestParameters p) =>
        !_leaving && Rect.Inflate(Body, 1, 1).Contains(p.HitPoint) ? new PointHitTestResult(this, p.HitPoint) : null;

    protected override void OnRender(DrawingContext dc)
    {
        if (!_live) return;
        var (gap, age, shown, open) = Pose();
        double r = _size / 2, y = Pad + r, whole = Room(_size, _rest).Width;
        double x = r + gap, wide = _size + (_wide.Value - _size) * open;      // tudo é pensado com a pílula à esquerda; do outro lado, espelha
        var body = new Rect(_left ? whole - x - wide : x, Pad, wide, _size);

        if (_left) dc.PushTransform(new ScaleTransform(-1, 1, whole / 2, 0));
        dc.DrawGeometry(_fill, null, Shape(x, wide, r, y, gap, age));
        if (_left) dc.Pop();
        if (shown <= .01) return;

        dc.PushOpacity(shown);
        dc.PushClip(Window(body, r));
        Ring(dc, Rect.Inflate(body, -2.6, -2.6));
        // O conteúdo já nasce no lugar final e a cápsula se abre sobre ele.
        Inside(dc, _left ? body.Right - _wide.Value : body.X, y, _wide.Value);
        dc.Pop();
        Rim(dc, body, r);
        dc.Pop();
    }

    /// <summary>O corpo, com o pescoço e as pontas se estiver saindo ou voltando. Parado e assentado, é reaproveitado.</summary>
    Geometry Shape(double x, double wide, double r, double y, double gap, double age)
    {
        bool settled = !_leaving && age >= 99;
        if (settled && _shape is { } kept && _shapeKey == (x, wide, r)) return kept;
        var shape = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var ctx = shape.Open())
        {
            Goo.Body(ctx, new Rect(x, Pad, wide, _size), r);
            if (_leaving)
            {
                // De volta, o pescoço engrossa enquanto ela chega.
                double near = r * Goo.Ease(1 - gap / Math.Max(1, _rest));
                if (gap > .5 && gap < _rest - .5 && near > 1) Goo.Neck(ctx, r, Math.Max(r + .5, x), y, near);
            }
            else if (age < 0) { if (gap > 0) Goo.Neck(ctx, r, x, y, r * .86); }
            else { Goo.Tip(ctx, r, y, r * .86, 1, age); Goo.Tip(ctx, x, y, r * .86, -1, age); }
        }
        shape.Freeze();
        if (settled) { _shape = shape; _shapeKey = (x, wide, r); }
        return shape;
    }

    RectangleGeometry Window(Rect body, double r)
    {
        if (_clip is RectangleGeometry kept && _clipKey == body && kept.RadiusX == r - .5) return kept;
        var clip = Fixed(new RectangleGeometry(Rect.Inflate(body, -.5, -.5), r - .5, r - .5));
        _clip = clip; _clipKey = body;
        return clip;
    }

    // ---------------- Texto ----------------

    protected FormattedText Write(string text, double size, Brush ink, Typeface? face = null) =>
        new(text, Br, FlowDirection.LeftToRight, face ?? Bold, size, ink, null, TextFormattingMode.Ideal, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    /// <summary>Do topo do texto até o meio dos números: é por ele que o olho alinha.</summary>
    protected static double Middle(FormattedText text) => text.Baseline - text.Height * .3;
}
