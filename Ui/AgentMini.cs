namespace TzOrbity;

/// <summary>O que a mini ilha de um agente mostra: quem é (nome, letra, cor), em que fase está e a mensagem dele.</summary>
internal sealed record AgentFace(string Id, string Name, string Letter, string ColorHex, AgentPhase Phase, string Text, int Others = 0);

/// <summary>
/// O que se lê na cápsula: o nome curto de quem trabalha, ou o recado de quem parou. O que ele está fazendo muda a toda hora e fica
/// na dica do mouse e na seção Agentes.
/// </summary>
internal static class AgentLine
{
    public static string Of(AgentFace face) => face.Phase switch
    {
        AgentPhase.Waiting => "Aguardando você",
        AgentPhase.Done => "Concluído",
        AgentPhase.Error => "Parou por um erro",
        _ => Nick(face.Name)
    };

    /// <summary>"OpenAI Codex" → "Codex"; "Claude Code" → "Claude". Nomes que não conhece ficam como são.</summary>
    internal static string Nick(string name)
    {
        string s = name.Trim();
        if (s.StartsWith("OpenAI ", StringComparison.OrdinalIgnoreCase)) s = s[7..];
        if (s.EndsWith(" Code", StringComparison.OrdinalIgnoreCase) && s.Length > 5) s = s[..^5];
        return s.Length > 0 ? s : "Agente";
    }
}

/// <summary>
/// A mini ilha de um agente, ao lado da pílula: uma cápsula com o logo dentro de uma órbita inclinada, um cometa que a percorre, o nome
/// e três pontos que pulsam. Pensando e trabalhando giram; aguardando vira âmbar e respira; concluído vira um check verde;
/// erro, vermelho. Só pede quadros enquanto há o que mexer, e <c>calm</c> para tudo.
/// </summary>
internal sealed class AgentDot : MiniDrop
{
    // Frase: espera mínima antes de trocar; cruzamento da troca; tempo de mudar de cor; quanto a cápsula espera para encolher.
    const double Hold = .9, Cross = .22, Recolor = .35, Settle = 1.2, Slide = .36;
    const double CalmAt = .5, Tau = 2 * Math.PI;
    static readonly Color Amber = Color.FromRgb(0xFF, 0xC8, 0x6B), Green = Color.FromRgb(0x4C, 0xD9, 0x7B), Gray = Color.FromRgb(0x8A, 0x8A, 0x92);
    static readonly Color Coral = Color.FromRgb(0xD9, 0x77, 0x57), White = Color.FromRgb(0xFF, 0xFF, 0xFF);
    static readonly Typeface TextFace = new(K.Font, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
    static readonly Brush Hot = Fixed(new SolidColorBrush(White));
    static readonly Brush HotHalo = Fixed(new RadialGradientBrush { GradientStops = { new GradientStop(White, 0), new GradientStop(Color.FromArgb(120, 255, 255, 255), .4), new GradientStop(Color.FromArgb(0, 255, 255, 255), 1) } });

    AgentFace? _face;
    AgentPhase _phase = AgentPhase.Offline;
    Color _from = Gray, _to = Gray;
    double _phaseFor = 99, _clock, _angle = 2.2, _rate, _held = 99, _swap = 99, _quiet = 99, _fixed;
    string _pending = "", _shown = "", _fromText = "", _display = "";     // _display é o que está escrito agora
    FormattedText? _shownFt, _fromFt, _others, _letter;
    bool _dirty = true;
    double _built = -1, _paintSize = -1, _flat = 1;
    Paint? _paint;
    string? _brand;
    Geometry[]? _logo;
    Brush? _logoBrush, _logoDim;

    // Troca de agente: o desenho de quem sai fica guardado e desliza para fora enquanto o outro entra.
    Drawing? _old;
    double _slideFor = 99, _slideWay = 1, _oldWide;
    readonly Spring _pull = new Spring(0).Tune(.1);

    // Gesto: arrastar para os lados com o mouse, ou dois dedos no touchpad.
    const double Far = 26;
    Point _down;
    bool _pressed, _swiped;
    double _wheel, _force;
    long _wheelAt, _turnedAt;

    /// <summary>A pessoa deslizou: 1 = próximo agente, -1 = anterior. Devolve se havia outro.</summary>
    internal event Func<int, bool>? Swiped;

    /// <summary>O que está na cápsula agora (para a folha de quadros e para os testes).</summary>
    internal AgentFace? Face => _face;
    /// <summary>Texto mostrado agora.</summary>
    internal string Said => _display;

    /// <summary>Cor de cada fase; pensando e trabalhando usam a do agente.</summary>
    internal static Color InkOf(AgentPhase phase, Color agent) => phase switch
    {
        AgentPhase.Waiting => Amber,
        AgentPhase.Done => Green,
        AgentPhase.Error => ((SolidColorBrush)K.Red).Color,
        AgentPhase.Offline => Gray,
        _ => agent
    };

    /// <summary>Cor que lê bem sobre o preto: cinza ou muito escuro clareia.</summary>
    internal static Color Readable(Color c)
    {
        int hi = Math.Max(c.R, Math.Max(c.G, c.B)), lo = Math.Min(c.R, Math.Min(c.G, c.B));
        double lum = .2126 * c.R + .7152 * c.G + .0722 * c.B;
        if (hi - lo < 28 && lum < 150) return Mix(c, Color.FromRgb(0xE6, 0xE6, 0xEC), .6);
        if (lum < 70) return Mix(c, White, .35);
        return c;
    }

    static Color ColorOf(string hex)
    {
        try { return Readable((Color)ColorConverter.ConvertFromString(hex)); }
        catch (Exception) { return Coral; }
    }

    static Color Mix(Color a, Color b, double u) =>
        Color.FromRgb((byte)Math.Round(a.R + (b.R - a.R) * u), (byte)Math.Round(a.G + (b.G - a.G) * u), (byte)Math.Round(a.B + (b.B - a.B) * u));

    /// <summary>A cor agora: no meio da troca de estado, a transição vem da cor anterior.</summary>
    Color Tint
    {
        get
        {
            double u = Goo.Ease(_phaseFor / Recolor);
            return u >= 1 ? _to : Mix(_from, _to, u);
        }
    }

    /// <summary>Velocidade do cometa, em radianos por segundo.</summary>
    static double RateOf(AgentPhase phase) => phase switch
    {
        AgentPhase.Analyzing => Tau / 1.6,           // pensando: volta lenta
        AgentPhase.Running or AgentPhase.Finishing => Tau / 1.1,   // trabalhando: mais rápido, cauda menor
        _ => 0
    };

    public AgentDot() { _rate = 0; }

    /// <summary>Mostra o agente. <paramref name="animate"/> false ou <paramref name="calm"/>: troca tudo sem transição.</summary>
    /// <param name="way">Se o agente é outro, de que lado ele entra: 1 = da direita.</param>
    public void Show(AgentFace face, bool animate, bool calm, int way = 1)
    {
        bool other = _face != null && _face.Id != face.Id;
        if (other && animate && !calm && _live) Keep(way); else if (other) { _old = null; _slideFor = 99; }
        bool first = _face == null, snap = !animate || calm;      // cor e check: a primeira vez também anima
        Color now = Tint, before = _to;
        bool changed = face.Phase != _phase, named = _face?.Name != face.Name, others = _face?.Others != face.Others;
        _face = face; _calm = calm; _live = true;
        _phase = face.Phase;
        _to = InkOf(_phase, ColorOf(face.ColorHex));
        if (named) SetBrand(face);
        if (snap) { _from = _to; _phaseFor = 99; }
        else if (changed || first || _to != before) { _from = first ? _to : now; _phaseFor = 0; }
        if (changed || named || others || _to != before) _dirty = true;
        if (calm) { _clock = CalmAt; _angle = 2.2; _rate = RateOf(_phase); }

        if (snap || first) _flat = DotsOn ? 1 : 0;
        string text = AgentLine.Of(face);
        bool instant = face.Phase is AgentPhase.Waiting or AgentPhase.Done or AgentPhase.Error;
        if (first || snap || other || _shown.Length == 0) { _pending = _shown = text; _fromText = ""; _swap = 99; _held = 0; _dirty = true; }
        else if (text != _pending)
        {
            _pending = text;
            if (instant) Swap();      // aviso, conclusão e erro não esperam
        }
        Ensure();
        if (first || snap) _wide.Snap(Need());
        else if (other) _wide.Glide(Need(), Slide);
        else Retarget();
        Wake();
    }

    /// <summary>Guarda o desenho de quem está em cena, para ele sair deslizando.</summary>
    void Keep(int way)
    {
        var kept = new DrawingGroup();
        using (var dc = kept.Open()) Content(dc, 0, 0);
        kept.Freeze();
        (_old, _slideFor, _slideWay, _oldWide) = (kept, 0, way, _wide.Value);
    }

    // ---------------- Gesto ----------------

    /// <summary>O último toque foi um gesto, e não um clique.</summary>
    internal bool TookSwipe { get { bool was = _swiped; _swiped = false; return was; } }

    internal static bool IsSwipe(Vector d) => Math.Abs(d.X) >= Far && Math.Abs(d.X) > Math.Abs(d.Y) * 1.4;

    bool Swipe(int way)
    {
        return Swiped?.Invoke(way) == true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _down = e.GetPosition(this); _swiped = false;
        _pressed = CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!_pressed || _swiped) return;
        var d = e.GetPosition(this) - _down;
        if (IsSwipe(d)) { _swiped = true; Swipe(d.X < 0 ? 1 : -1); LetGo(); return; }
        // Enquanto há outro agente, o conteúdo acompanha um pouco a mão.
        if (_face?.Others > 0 && !_calm) { _pull.Snap(Math.Clamp(d.X * .5, -Far, Far)); InvalidateVisual(); }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!_pressed) return;
        // Uma tentativa curta de deslizar não abre a página.
        if ((e.GetPosition(this) - _down).Length > 12) _swiped = true;
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) { _pressed = false; LetGo(); }

    void LetGo()
    {
        if (_pull.Value == 0) return;
        if (_calm) _pull.Snap(0); else _pull.To(0, 0, Tz.Springs.Settle);
        Wake();
    }

    /// <summary>Dois dedos para o lado: um gesto troca um agente só, por mais que a rolagem continue sozinha depois.</summary>
    internal bool Wheel(int delta, long now)
    {
        bool same = now - _wheelAt < 180;
        _wheelAt = now;
        if (!same) _wheel = 0;
        // A inércia só diminui: se a força volta a crescer, a mão puxou de novo.
        else if (double.IsNaN(_wheel) && !(now - _turnedAt > 350 && Math.Abs(delta) > _force * 1.6 + 8)) { _force = Math.Abs(delta); return false; }
        else if (double.IsNaN(_wheel)) _wheel = 0;
        _force = Math.Abs(delta);
        _wheel += delta;
        if (Math.Abs(_wheel) < 60 || now - _turnedAt < 250) return false;
        int way = _wheel > 0 ? 1 : -1;
        _wheel = double.NaN; _turnedAt = now;
        return Swipe(way);
    }

    public override void Forget()
    {
        base.Forget();
        _face = null; _phase = AgentPhase.Offline; _phaseFor = 99;
        _pending = _shown = _fromText = "";
        _dirty = true;
        _old = null; _slideFor = 99; _pull.Snap(0); _pressed = false;
    }

    /// <summary>Folha de quadros da troca: <paramref name="u"/> s depois de o agente mudar.</summary>
    internal void ShotTurn(AgentFace from, AgentFace to, int way, double u)
    {
        Shot(from);
        Keep(way);
        double was = _wide.Value;
        Shot(to);
        _slideFor = u;
        _wide.Snap(was + (_wide.Value - was) * Goo.Ease(u / Slide));
        if (u >= Slide) _old = null;
        InvalidateVisual();
    }

    /// <summary>Folha de quadros: <paramref name="t"/> s depois de sair da ilha, ou voltando; <paramref name="clock"/> o tempo do cometa e dos pontos; <paramref name="phaseFor"/> o tempo desde a mudança de fase.</summary>
    internal void Shot(AgentFace face, double t = 99, bool leaving = false, double clock = .6, double phaseFor = 99, AgentPhase? fromPhase = null, string? fromText = null, double swapFor = 99)
    {
        Halt();
        _face = face; _calm = false;
        _phase = face.Phase;
        SetBrand(face);
        var ink = ColorOf(face.ColorHex);
        _to = InkOf(_phase, ink);
        _from = fromPhase is { } fp ? InkOf(fp, ink) : _to;
        _phaseFor = phaseFor; _clock = clock;
        _rate = RateOf(_phase);
        _angle = clock * _rate;
        _pending = _shown = AgentLine.Of(face);
        double was = fromPhase is { } f0 ? Works(f0) ? 1 : 0 : DotsOn ? 1 : 0;
        _flat = was + ((DotsOn ? 1 : 0) - was) * Goo.Ease(phaseFor / Recolor);
        _fromText = fromText ?? "";
        _swap = fromText == null ? 99 : swapFor; _held = _quiet = 99;
        _dirty = true;
        Ensure();
        _wide.Snap(Need());
        Stage(t, leaving, 99);
    }

    void SetBrand(AgentFace face)
    {
        _brand = Brand.Match(face.Name);
        if (_brand is { } id)
        {
            _logo = Brand.Paint(id).Layers;
            // O Claude é coral; os monocromáticos (Codex, OpenCode, Cursor) saem em branco, como sobre o preto.
            _logoBrush = id == "claude" ? Brand.Colors(id).bg : Fixed(new SolidColorBrush(Color.FromArgb(255, 245, 245, 247)));
            _logoDim = Fixed(new SolidColorBrush(Color.FromArgb(90, 245, 245, 247)));
        }
        else _logo = null;
    }

    // ---------------- Frase ----------------

    void Swap()
    {
        _fromText = _display; _shown = _pending;
        _swap = 0; _held = 0; _quiet = 0;
        _dirty = true;
    }

    /// <summary>Monta o que precisa de texto e de posição fixa (tamanho, fase, enfeite "+N"). Só refaz quando algo muda.</summary>
    void Ensure()
    {
        if (!_dirty && _built == _size) return;
        _dirty = false; _built = _size;
        int others = _face?.Others ?? 0;
        _others = others > 0 ? Write("+" + others, _size * .26, Soft, TextFace) : null;
        _letter = _brand == null && _face != null ? Write(_face.Letter.ToUpperInvariant(), _size * .36, new SolidColorBrush(_to), TextFace) : null;
        _fixed = Side * 2 + RingD + GapT + (DotsOn ? GapD + 2 * Spacing + DotD : 0) + (_others is { } o ? GapO + o.WidthIncludingTrailingWhitespace : 0);
        double avail = Math.Max(1, Widest(_size) - _fixed);
        _display = _shown;
        // Quem precisa de você ou parou diz isso na cor do aviso.
        _shownFt = Line(_shown, avail, _phase is AgentPhase.Waiting or AgentPhase.Error ? Fixed(new SolidColorBrush(_to)) : K.Fg, DotsOn);
        _fromFt = _fromText.Length > 0 ? Line(_fromText, avail, K.Fg, !DotsOn) : null;
    }

    /// <summary>O nome é maior que os recados, que são mais compridos.</summary>
    FormattedText Line(string text, double max, Brush ink, bool name)
    {
        var t = Write(text, _size * (name ? .41 : .36), ink, TextFace);
        t.MaxTextWidth = max; t.MaxLineCount = 1;      // uma linha só: o que não cabe vira reticências
        t.Trimming = TextTrimming.CharacterEllipsis;
        return t;
    }

    protected override double Need()
    {
        Ensure();
        if (_tight) return Math.Round(_size * .24 * 2 + RingD);
        double text = Math.Max(_shownFt?.WidthIncludingTrailingWhitespace ?? 0, _fromFt?.WidthIncludingTrailingWhitespace ?? 0);
        return Math.Round(Math.Min(Widest(_size), _fixed + text));
    }

    /// <summary>Só cresce na hora; encolhe depois de um tempo sem trocar a frase, e só se a diferença for visível.</summary>
    void Retarget()
    {
        double want = Need(), cur = _wide.Target, slack = _size * .25;
        if (want > cur + _size * .08) _wide.Glide(want, .35);
        // Quem trabalha troca de frase toda hora, e a cápsula não fica encolhendo e crescendo; um aviso ou o fim fica.
        else if (want < cur - slack && _quiet >= (DotsOn ? Settle : Cross)) _wide.Glide(want, .35);
    }

    bool _resting;
    internal double Angle => _angle;
    /// <summary>
    /// Ninguém no PC: a órbita e os pontos param onde estão, e seguem dali na volta. O que é novidade (cor, check, erro, frase) ainda se
    /// mexe, e um pedido respira por um minuto antes de parar aceso.
    /// </summary>
    internal void Rest(bool on)
    {
        if (_resting == on) return;
        _resting = on;
        if (!on) Wake();
    }
    bool Loops => _phase == AgentPhase.Waiting ? !_resting || _phaseFor < Plea : Works(_phase) && !_resting;
    const double Plea = 60;

    protected override void Advance(double dt)
    {
        _clock += dt;
        _phaseFor = Math.Min(99, _phaseFor + dt);
        _held = Math.Min(99, _held + dt); _swap = Math.Min(99, _swap + dt); _quiet = Math.Min(99, _quiet + dt);
        _slideFor = Math.Min(99, _slideFor + dt);
        if (_old != null && _slideFor >= Slide) _old = null;
        _pull.Step(dt);
        _flat += ((DotsOn ? 1 : 0) - _flat) * (1 - Math.Exp(-dt * 10));
        _rate += (RateOf(_phase) - _rate) * Math.Min(1, dt * 3);
        _angle += _rate * dt;
        if (_pending != _shown && _held >= Hold) Swap();
        if (_fromFt != null && _swap >= Cross) { _fromFt = null; _fromText = ""; }
        if (_resting && _phase == AgentPhase.Waiting && !Loops) _clock = CalmAt;
        Retarget();
    }

    protected override bool ContentMoving
    {
        get
        {
            if (_calm || _face == null) return false;
            return _slideFor < Slide || !_pull.Settled
                || _phaseFor < 1.1                                         // cor, anel fechando e check
                || Loops
                || _pending != _shown || _fromFt != null                  // frase trocando
                || Need() < _wide.Target - _size * .25;                   // encolhendo
        }
    }

    /// <summary>Enquanto a cor, o check e a troca de frase acontecem, o quadro é o do vsync; depois, o ritmo da cápsula parada.</summary>
    protected override bool ContentSettled => _slideFor >= Slide && _pull.Settled && _phaseFor >= 1.1 && _fromFt == null;

    public override double MinInterval
    {
        get
        {
            double b = base.MinInterval;
            return b == 0 ? 0 : _phase == AgentPhase.Waiting ? 1 / 20.0 : 1 / 30.0;
        }
    }

    // ---------------- Medidas ----------------

    double Side => _size * .38;
    double RingD => _size * 1.02;
    /// <summary>A órbita: deitada e inclinada enquanto trabalha, redonda quando para (o check e o aviso cabem dentro).</summary>
    double OrbitX => _size * (.375 + .125 * _flat) - .6;
    double OrbitY => _size * (.375 - .125 * _flat) - .6;
    double Lean => -15 * _flat;
    double GapT => _size * .32;
    double GapD => _size * .3;
    double Spacing => _size * .165;
    double DotD => _size * .1;
    double GapO => _size * .2;
    static bool Works(AgentPhase phase) => phase is AgentPhase.Analyzing or AgentPhase.Running or AgentPhase.Finishing;
    bool DotsOn => Works(_phase);

    /// <summary>O ponto da órbita no ângulo <paramref name="a"/>, em volta de <paramref name="c"/>.</summary>
    Point On(Point c, double a)
    {
        double x = OrbitX * Math.Cos(a), y = OrbitY * Math.Sin(a), t = Lean * Math.PI / 180;
        return new(c.X + x * Math.Cos(t) - y * Math.Sin(t), c.Y + x * Math.Sin(t) + y * Math.Cos(t));
    }

    // ---------------- Desenho ----------------

    protected override void Inside(DrawingContext dc, double x, double y, double wide)
    {
        double pull = _pull.Value;
        if (_old == null) { Content(dc, x + pull, y); return; }
        double e = Goo.Ease(_slideFor / Slide), far = _slideWay > 0 ? _oldWide : Need();      // um encosta no outro, sem se cruzarem
        void At(double dx, double alpha, Action draw)
        {
            dc.PushOpacity(alpha); dc.PushTransform(new TranslateTransform(dx, 0));
            draw();
            dc.Pop(); dc.Pop();
        }
        At(x - _slideWay * far * e + pull * (1 - e), 1 - Goo.Ease(_slideFor / (Slide * .7)), () => { dc.PushTransform(new TranslateTransform(0, y)); dc.DrawDrawing(_old); dc.Pop(); });
        At(_slideWay * far * (1 - e), e, () => Content(dc, x, y));
    }

    void Content(DrawingContext dc, double x, double y)
    {
        Ensure();
        var tint = Tint;
        var p = PaintFor(tint);
        double s = _size;
        var c = new Point(x + (_tight ? s * .24 : Side) + RingD / 2, y);

        Orbit(dc, c, p.Track);
        // Ao concluir, o logo some e o check toma o lugar.
        DrawLogo(dc, c, s, _phase == AgentPhase.Done ? 1 - Goo.Ease(_phaseFor / Recolor) : 1);
        switch (_phase)
        {
            case AgentPhase.Analyzing or AgentPhase.Running or AgentPhase.Finishing:
                Comet(dc, c, p, _phase == AgentPhase.Analyzing ? 12 : 7);
                break;
            case AgentPhase.Waiting:
                Orbit(dc, c, p.Breath[Breath()]);
                Head(dc, c, -Math.PI / 2, p);
                break;
            case AgentPhase.Done:
                double since = Math.Max(0, _phaseFor - .15);
                if (_phaseFor < Recolor) Arc(dc, c, -Math.PI / 2, Tau * Goo.Ease(_phaseFor / Recolor), p.Full);
                else Orbit(dc, c, p.Full);
                Check(dc, c, p, since);
                break;
            case AgentPhase.Error:
                Orbit(dc, c, p.Full);
                break;
        }

        if (_tight) return;
        // Frase: troca com cruzamento e um pequeno deslize para cima.
        double tx = c.X + RingD / 2 + GapT;
        double e = _fromFt == null ? 1 : Goo.Ease(_swap / Cross), k = s * .22;
        if (_fromFt is { } old && e < 1)
        {
            dc.PushOpacity(1 - e);
            dc.DrawText(old, new Point(tx, y - Middle(old) - e * k));
            dc.Pop();
        }
        var now = _shownFt!;
        dc.PushOpacity(e);
        dc.DrawText(now, new Point(tx, y - Middle(now) + (1 - e) * k));
        dc.Pop();

        // Pontinhos em sequência, depois da frase; o "+N" fica no fim, apagado.
        double end = tx + now.WidthIncludingTrailingWhitespace;
        if (DotsOn)
        {
            double dx = end + GapD;
            for (int i = 0; i < 3; i++)
            {
                double ph = _clock * Tau / 1.2 - i * Tau / 3;
                double a = .25 + .75 * Math.Pow(.5 + .5 * Math.Cos(ph), 2);
                int level = (int)Math.Round(Math.Clamp((a - .25) / .75, 0, 1) * 10);
                dc.DrawEllipse(p.Dot[level], null, new Point(dx + DotD / 2 + i * Spacing, y), DotD / 2, DotD / 2);
            }
            end = dx + 2 * Spacing + DotD;
        }
        if (_others is { } more) dc.DrawText(more, new Point(end + GapO, y - Middle(more)));
    }

    void DrawLogo(DrawingContext dc, Point c, double s, double fade)
    {
        if (fade <= .01) return;
        dc.PushOpacity(fade);
        if (_logo is { } layers)
        {
            double k = s * .42 / 24;
            dc.PushTransform(new MatrixTransform(k, 0, 0, k, c.X - 12 * k, c.Y - 12 * k));
            for (int i = 0; i < layers.Length; i++) dc.DrawGeometry(i == 0 ? _logoBrush : _logoDim, null, layers[i]);
            dc.Pop();
        }
        else if (_letter is { } letter) dc.DrawText(letter, new Point(c.X - letter.Width / 2, c.Y - letter.Height / 2));
        dc.Pop();
    }

    /// <summary>A cabeça do cometa, com um halo colorido e um núcleo branco e quente.</summary>
    void Head(DrawingContext dc, Point c, double angle, Paint p)
    {
        var h = On(c, angle);
        dc.DrawEllipse(p.Halo, null, h, _size * .2, _size * .2);
        dc.DrawEllipse(HotHalo, null, h, _size * .12, _size * .12);
        dc.DrawEllipse(Hot, null, h, _size * .05, _size * .05);
    }

    /// <summary>O cometa dando voltas: a cauda são arcos de 200° no total, cada vez mais apagados longe da cabeça.</summary>
    void Comet(DrawingContext dc, Point c, Paint p, int segments)
    {
        const double step = 200 * Math.PI / 180 / 12;
        double head = _angle + .22 * Math.Sin(_clock * Tau / 3.1);
        for (int i = 0; i < segments; i++) Arc(dc, c, head - (i + 1) * step, step, p.Tail[i]);
        Head(dc, c, head, p);
    }

    void Orbit(DrawingContext dc, Point c, Pen pen)
    {
        dc.PushTransform(new RotateTransform(Lean, c.X, c.Y));
        dc.DrawEllipse(null, pen, c, OrbitX, OrbitY);
        dc.Pop();
    }

    /// <summary>Um trecho da órbita a partir de <paramref name="from"/>, no sentido do relógio.</summary>
    void Arc(DrawingContext dc, Point c, double from, double sweep, Pen pen)
    {
        if (sweep <= .002) return;
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(On(c, from), false, false);
            ctx.ArcTo(On(c, from + Math.Min(sweep, Tau - .001)), new Size(OrbitX, OrbitY), Lean, sweep > Math.PI, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        dc.DrawGeometry(null, pen, g);
    }

    /// <summary>O check: a primeira perna desenha, a segunda depois, e a marca passa um pouco do tamanho (Goo.Bounce).</summary>
    void Check(DrawingContext dc, Point c, Paint p, double since)
    {
        double k = _size * .18 * Goo.Bounce(since);
        if (k <= .05) return;
        var a = new Point(-1, .05); var b = new Point(-.34, .72); var e = new Point(1, -.62);
        double first = Math.Clamp(since / .3, 0, 1), second = Math.Clamp((since - .3) / .4, 0, 1);
        Point At(Point q) => new(c.X + q.X * k, c.Y + q.Y * k);
        dc.DrawLine(p.Check, At(a), At(a + (b - a) * first));
        if (second > 0) dc.DrawLine(p.Check, At(b), At(b + (e - b) * second));
    }

    int Breath() => (int)Math.Round((.5 + .5 * Math.Sin(_clock * Tau / 1.8)) * 9);

    // ---------------- Cores ----------------

    /// <summary>As canetas e pincéis de uma cor, rebuilt só quando a cor ou o tamanho mudam.</summary>
    sealed class Paint
    {
        public readonly Color C;
        public readonly Pen Track, Full, Check;
        public readonly Pen[] Breath, Tail;
        public readonly Brush[] Dot;
        public readonly RadialGradientBrush Halo;

        public Paint(Color c, double s)
        {
            C = c;
            double tw = Math.Max(1, s * .035);
            Track = Mk(Solid(c, .5), tw);
            Full = Mk(Solid(c, .95), tw * 1.5);
            Check = Mk(Solid(c, 1), Math.Max(1.8, s * .085));
            Breath = new Pen[10];
            for (int k = 0; k < 10; k++) Breath[k] = Mk(Solid(c, .4 + .6 * k / 9), tw * 1.5);
            Tail = new Pen[12];
            for (int i = 0; i < 12; i++) Tail[i] = Plain(Solid(c, .95 * Math.Pow(1 - i / 12.0, 1.8)), Math.Max(1.4, s * .06));
            Dot = new Brush[11];
            for (int lvl = 0; lvl <= 10; lvl++) Dot[lvl] = Solid(c, .25 + .75 * lvl / 10);
            Halo = new RadialGradientBrush { GradientStops = { new GradientStop(Color.FromArgb(230, c.R, c.G, c.B), 0), new GradientStop(Color.FromArgb(90, c.R, c.G, c.B), .35), new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1) } };
            Halo.Freeze();
        }

        static Brush Solid(Color c, double alpha)
        {
            var b = new SolidColorBrush(c with { A = (byte)Math.Round(255 * Math.Clamp(alpha, 0, 1)) });
            b.Freeze();
            return b;
        }

        /// <summary>Pontas retas: arcos vizinhos com transparência não formam contas.</summary>
        static Pen Plain(Brush brush, double width)
        {
            var pen = new Pen(brush, width);
            pen.Freeze();
            return pen;
        }

        static Pen Mk(Brush brush, double width)
        {
            var pen = new Pen(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            pen.Freeze();
            return pen;
        }
    }

    Paint PaintFor(Color c)
    {
        if (_paint is { } p && p.C == c && _paintSize == _size) return p;
        _paint = new Paint(c, _size); _paintSize = _size;
        return _paint;
    }
}

/// <summary>A janela da mini ilha de um agente.</summary>
internal sealed class AgentMini : DropWindow<AgentDot>
{
    const int Sideways = 0x020E;      // WM_MOUSEHWHEEL: o WPF não entrega a rolagem para os lados

    public AgentMini() : base(new AgentDot { Cursor = Cursors.Hand }, "TzOrbity: agente")
    {
        SourceInitialized += (_, _) => System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(this).Handle)?.AddHook(Listen);
    }

    IntPtr Listen(IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message != Sideways) return IntPtr.Zero;
        handled = true;
        Dot.Wheel((short)((long)w >> 16), Environment.TickCount64);
        return new IntPtr(1);
    }
}
