namespace TzOrbity;

/// <summary>
/// A chamada na pílula: à esquerda quem fala, à direita as ondas e o microfone. São duas peças do mesmo ator, para o horário ficar no
/// meio. Clicar na foto abre a seção; no microfone, silencia ou abre.
/// </summary>
internal sealed class CallStrip : IFrameSink
{
    internal sealed class Part(CallStrip owner, bool who) : FrameworkElement
    {
        protected override Size MeasureOverride(Size available) => owner.Measure(this, who);
        protected override void OnRender(DrawingContext dc) => owner.Draw(this, dc, who);
        protected override HitTestResult? HitTestCore(PointHitTestParameters p) => owner.Zone(this, who).Contains(p.HitPoint) ? new PointHitTestResult(this, p.HitPoint) : null;
    }

    public readonly CallActor Actor = new();
    public readonly Part Who, Mic;
    bool _on;

    public CallStrip()
    {
        Who = new Part(this, true) { Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
        Mic = new Part(this, false) { Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
    }

    double High => Math.Max(20, Actor.Size + 8);
    double Waves => Math.Round(Actor.Size * .9);
    double MicBox => Math.Max(18, Actor.Size + 2);
    double Edge => Actor.Size * .16;      // o anel passa da foto

    Size Measure(Part p, bool who) => who ? new(Edge + Actor.Wide(Dpi(p), Environment.TickCount64), High) : new(Waves + 7 + MicBox, High);
    static double Dpi(Visual v) => VisualTreeHelper.GetDpi(v).PixelsPerDip;
    Rect Zone(Part p, bool who) => who ? Rect.Inflate(Actor.FacesAt(Edge, p.ActualHeight / 2), 3, 4) : new Rect(Waves + 5, 0, MicBox + 4, p.ActualHeight);

    void Draw(Part p, DrawingContext dc, bool who)
    {
        double cy = p.ActualHeight / 2;
        if (who) { Actor.DrawWho(dc, Edge, cy, p.ActualWidth - Edge, Dpi(p)); return; }
        Actor.DrawWaves(dc, 0, cy, Waves, Actor.Size * .74);
        Actor.DrawMic(dc, new Point(Waves + 7 + MicBox / 2, cy), Actor.Size * .74);
    }

    /// <summary>Algo mudou: mede de novo e volta a se mexer, se houver o que mexer.</summary>
    public void Wake(bool on)
    {
        _on = on;
        bool run = on && !CallArt.Calm;
        Svc.Voices.Watch(this, run && Actor.AnySpeaking);
        if (run) MotionHost.Attach(this); else MotionHost.Detach(this);
        Who.InvalidateMeasure(); Who.InvalidateVisual(); Mic.InvalidateVisual();
        // Quem mede a pílula mede a faixa, e ela só mede os filhos de novo se também estiver marcada.
        (VisualTreeHelper.GetParent(Who) as UIElement)?.InvalidateMeasure();
    }

    public double MinInterval => 1 / 30.0;
    public bool Step(double dt)
    {
        bool more = Actor.Step(dt);
        Who.InvalidateVisual(); Mic.InvalidateVisual();
        return more && _on && !CallArt.Calm;
    }
}

/// <summary>
/// A chamada numa mini ilha à esquerda da pílula, quando a música ou o timer ocupam a principal: o símbolo ou quem fala, o tempo ou o
/// nome, e o microfone. A largura é a mesma com alguém falando ou não: o nome se ajusta a ela, e as peças ao lado não se mexem.
/// </summary>
internal sealed class DiscordDot : MiniDrop
{
    public readonly CallActor Actor = new() { Letter = .635, Idle = K.Fg };
    bool _run;

    double MicBox => _size * .62;
    double Lead => _size * .34;
    /// <summary>Do microfone até a ponta.</summary>
    double Tail => _size * .35;
    double Dpi => VisualTreeHelper.GetDpi(this).PixelsPerDip;

    public void Show(CallView view, IReadOnlyList<CallPerson> cast, int more, string idle, bool animate, bool calm)
    {
        (Actor.Size, Actor.Gap) = (Math.Round(_size * .66), _size * .36);
        _calm = calm; _live = true;
        Actor.Set(view, cast, more, idle, animate && !calm);
        _run = !calm && (Actor.AnySpeaking || animate);
        Svc.Voices.Watch(this, !calm && Actor.AnySpeaking);
        double need = Need();
        if (animate && !calm) _wide.To(need, 0, 320, 30); else _wide.Snap(need);
        Wake();
    }

    /// <summary>Pose para as capturas.</summary>
    internal void Shot(CallView view, IReadOnlyList<CallPerson> cast, int more, string idle, double level, double time, double t = 99, bool leaving = false)
    {
        (Actor.Size, Actor.Gap) = (Math.Round(_size * .66), _size * .36);
        Actor.Set(view, cast, more, idle, false); Actor.Pose(level, time);
        Stage(t, leaving, 99);
    }

    /// <summary>Fora de vista (tela bloqueada, suspensão): sem quadros e sem medidor até a próxima atualização.</summary>
    public void Quiet() { _run = false; Svc.Voices.Watch(this, false); }

    public override void Forget() { base.Forget(); Svc.Voices.Watch(this, false); Actor.ForgetWidth(); }
    protected override double Need() => Math.Round(_tight ? _size * .24 + Actor.Size + MicBox + _size * .3 : Math.Min(Widest(_size), Math.Max(_size * 3.78, Lead + Actor.IdleWide(Dpi) + _size * .32 + MicBox + Tail)));
    protected override bool ContentMoving => _run && !_calm;
    protected override void Advance(double dt) { if (!_calm) _run = Actor.Step(dt); }

    /// <summary>Onde o microfone está, com a cápsula parada.</summary>
    internal Rect MicZone => new(Body.Right - MicBox - (_tight ? _size * .12 : Tail), Body.Y, MicBox + (_tight ? _size * .12 : Tail), Body.Height);

    protected override void Inside(DrawingContext dc, double x, double y, double wide)
    {
        double lead = _tight ? _size * .24 : Lead, right = x + wide - (_tight ? _size * .12 : Tail);
        Actor.DrawWho(dc, x + lead, y, right - MicBox - x - lead, Dpi, _tight);
        Actor.DrawMic(dc, new Point(right - MicBox / 2, y), _size * .47);
    }
}

/// <summary>A janela da mini ilha da chamada.</summary>
internal sealed class DiscordMini : DropWindow<DiscordDot>
{
    public DiscordMini() : base(new DiscordDot { Cursor = Cursors.Hand }, "TzOrbity: chamada do Discord") { }
}
