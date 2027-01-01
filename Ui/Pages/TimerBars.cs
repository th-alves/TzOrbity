namespace TzOrbity;

/// <summary>
/// As barras do Timer e do Pomodoro como uma onda elástica. A frente (<see cref="BarRun"/>) solta uma barra por vez; cada uma nasce
/// de um ponto no meio, acende, estica além do tamanho e puxa a vizinha antes de assentar. Ao diminuir, a onda volta. Com o tempo
/// correndo, a barra do momento sobe do pé e uma onda leve chega até ela. Sob o mouse, as barras se erguem e mostram a duração que o
/// clique daria. Fica por cima das células e não recebe clique; os botões continuam embaixo.
/// </summary>
internal sealed class TimerBars : FrameworkElement, IFrameSink
{
    internal const double Radius = 8;
    const double Least = 7, Seed = .36, Tick = 1 / 240d;
    static readonly Color Ink = ((SolidColorBrush)K.Orange).Color;
    static readonly Brush Body = Down(FK.Lerp(Ink, Colors.White, .2), FK.Lerp(Ink, Color.FromRgb(0xFF, 0x6A, 0x1A), .55)),
        Hot = Down(Color.FromRgb(0xFF, 0xF6, 0xE0), FK.Lerp(Ink, Colors.White, .42)),
        Track = AyaKit.Soft(K.Orange, 0x1F), Halo = AyaKit.Soft(K.Orange, 0x2E);
    static readonly Pen Current = Line(AyaKit.Soft(K.Orange, 0x8C), 1);

    /// <summary>Uma barra: quanto encheu, quanto esticou (DIPs), o clarão, de onde cresce (0 meio, 1 pé) e, sob o mouse, a prévia do que entra e o apagado do que sai.</summary>
    struct Bar { public double Fill, FillSpeed, Swell, SwellSpeed, Heat, Foot, Veil, Ghost, Dim; }

    readonly FrameworkElement[] _cells;
    readonly Rect[] _bars;
    readonly Bar[] _now;
    readonly double[] _push;
    readonly Pulse _pulse;
    bool _ready, _started, _alive, _moving;
    double _time, _left;
    int _hover = -1;

    internal TimerBars(FrameworkElement[] cells)
    {
        _cells = cells;
        _bars = new Rect[cells.Length];
        _now = new Bar[cells.Length];
        _push = new double[cells.Length];
        Run = new BarRun(cells.Length);
        _pulse = new Pulse(this);
        IsHitTestVisible = false;
        Unloaded += (_, _) => Resolve();
        for (int i = 0; i < cells.Length; i++)
        {
            int bar = i;
            cells[i].MouseEnter += (_, _) => Hover(bar);
            cells[i].MouseLeave += (_, _) => { if (_hover == bar) Hover(-1); };
        }
    }

    internal BarRun Run { get; }
    /// <summary>Barras que fazem parte da duração.</summary>
    internal int Count { get; private set; }
    /// <summary>Algo ainda se mexe, sem contar a onda leve do tempo correndo.</summary>
    internal bool Busy => Run.Moving || _moving;
    internal double SwellOf(int bar) => _now[bar].Swell;
    internal double FillOf(int bar) => _now[bar].Fill;

    static bool Live => Settings.Current.Animations && !SystemMotion.Snap;

    static Brush Down(Color top, Color bottom)
    {
        var b = new LinearGradientBrush(top, bottom, 90);
        b.Freeze();
        return b;
    }

    static Pen Line(Brush brush, double width)
    {
        var pen = new Pen(brush, width);
        pen.Freeze();
        return pen;
    }

    /// <summary>
    /// <paramref name="count"/> barras na duração e <paramref name="level"/> (0 a 1) do total já cheio.
    /// </summary>
    internal void Set(int count, double level, bool started, bool running, bool visible)
    {
        bool live = visible && Live, instant = !_ready || !live, same = _ready && count == Count && started == _started;
        _ready = true;
        double before = Run.Head, target = count * Math.Clamp(double.IsFinite(level) ? level : 0, 0, 1);
        bool alive = _alive;
        Count = count;
        _started = started;
        // O tempo passando sobe um fio de cada vez: não vale ligar o relógio rápido a cada tique.
        bool creep = same && !Run.Moving && Math.Abs(target - Run.Head) < Tz.Bars.Creep;
        Run.To(target, !instant && !creep);
        _alive = running && live && !Eco.Active;
        if (instant) Rest();
        else
        {
            if (creep && !_moving) for (int i = 0; i < _now.Length; i++) _now[i].Fill = Run.Fill(i);
            if (!same || Run.Moving) _moving = true;
            Spark(before);
        }

        // Os dois entram por aqui, nunca de dentro do Step do outro: o host pararia o relógio com o novo na fila.
        if (Busy) MotionHost.Attach(this); else MotionHost.Detach(this);
        if (_alive) MotionHost.Attach(_pulse); else MotionHost.Detach(_pulse);
        if (!same || before != Run.Head || alive != _alive) InvalidateVisual();
    }

    /// <summary>O mouse sobre uma barra (-1: nenhuma).</summary>
    internal void Hover(int bar)
    {
        if (bar == _hover || !_ready || !Live) return;
        _hover = bar;
        _moving = true;
        MotionHost.Attach(this);
    }

    public bool Step(double dt)
    {
        if (!Live)
        {
            Resolve();
            return false;
        }
        double before = Run.Head;
        Run.Step(dt);
        Spark(before);
        _left += double.IsFinite(dt) ? Math.Clamp(dt, 0, .1) : 0;
        while (_left >= Tick) { _left -= Tick; Spring(); }
        InvalidateVisual();
        return Busy;
    }

    void Spring()
    {
        bool still = !Run.Moving;
        int n = _now.Length;
        for (int i = 0; i < n; i++)
        {
            double me = _now[i].Swell;
            _push[i] = Tz.Bars.Pull * ((i > 0 ? _now[i - 1].Swell - me : 0) + (i < n - 1 ? _now[i + 1].Swell - me : 0));
        }
        for (int i = 0; i < n; i++)
        {
            ref var b = ref _now[i];
            double to = Run.Fill(i);
            b.FillSpeed += ((to - b.Fill) * Tz.Bars.FillK - b.FillSpeed * Tz.Bars.FillC) * Tick;
            b.Fill += b.FillSpeed * Tick;
            if (Math.Abs(to - b.Fill) < .0015 && Math.Abs(b.FillSpeed) < .02) (b.Fill, b.FillSpeed) = (to, 0); else still = false;

            double far = i - _hover, rise = _hover < 0 ? 0 : Tz.Bars.Lift * Math.Exp(-far * far / 1.3);
            double pull = Math.Clamp(b.FillSpeed * Tz.Bars.Throw, -Tz.Bars.Tall, Tz.Bars.Tall) + rise;
            double force = (pull - b.Swell) * Tz.Bars.SwellK + _push[i] - b.SwellSpeed * Tz.Bars.SwellC;
            b.SwellSpeed += force * Tick;
            b.Swell += b.SwellSpeed * Tick;
            if (Math.Abs(b.SwellSpeed) > .12 || Math.Abs(force) > 1.5) still = false;

            // Acende com a subida e esfria devagar.
            double heat = Math.Clamp(b.FillSpeed / 2.6, 0, 1);
            b.Heat = heat > b.Heat ? b.Heat + (heat - b.Heat) * 18 * Tick : b.Heat - b.Heat / Tz.Bars.Cool * 2.2 * Tick;
            if (b.Heat < .004) b.Heat = 0; else still = false;

            still &= Slide(ref b.Foot, FootTarget(i), Tz.Bars.Foot) & Slide(ref b.Veil, VeilTarget(i), Tz.Bars.Veil) & Slide(ref b.Ghost, GhostTarget(i), .22) & Slide(ref b.Dim, DimTarget(i), .22);
        }
        if (!still) { _moving = true; return; }
        if (_hover < 0) for (int i = 0; i < n; i++) _now[i].Swell = 0;
        for (int i = 0; i < n; i++) _now[i].SwellSpeed = 0;
        _moving = false;
        _left = 0;
    }

    static bool Slide(ref double value, double to, double time)
    {
        value += Math.Clamp(to - value, -Tick / time, Tick / time);
        return value == to;
    }

    // Com o tempo correndo, a barra que acabou de se completar dá um salto, e a onda corre dela para as vizinhas.
    void Spark(double before)
    {
        if (!_started || !_alive || Run.Moving && Run.Target - before > 1.01) return;
        for (int i = (int)before; i < (int)Run.Head && i < _now.Length; i++)
        {
            _now[i].SwellSpeed += Tz.Bars.Kick;
            _now[i].Heat = 1;
            _moving = true;
        }
    }

    int At => Math.Min((int)Run.Head, Count - 1);
    double VeilTarget(int bar) => _started && bar < Count ? 1 : 0;
    // Só a barra do momento sobe do pé: ela marca quanto do tempo passou.
    double FootTarget(int bar) => _started && bar == Math.Min((int)Run.Target, Count - 1) ? 1 : 0;
    double GhostTarget(int bar) => !_started && bar >= Count && bar <= _hover ? 1 : 0;
    // Depois do clique, a que está saindo continua apagada até sumir.
    double DimTarget(int bar) => !_started && _hover >= 0 && bar > _hover && (bar < Count || _now[bar].Fill > .01) ? 1 : 0;
    internal double GhostOf(int bar) => .3 * Soft(_now[bar].Ghost);
    internal double SolidOf(int bar) => 1 - .5 * Soft(_now[bar].Dim);

    void Rest()
    {
        _hover = -1;
        _moving = false;
        _left = 0;
        for (int i = 0; i < _now.Length; i++)
            _now[i] = new Bar { Fill = Run.Fill(i), Foot = FootTarget(i), Veil = VeilTarget(i) };
    }

    void Resolve()
    {
        Run.To(Run.Target, false);
        Rest();
        _alive = false;
        MotionHost.Detach(this);
        MotionHost.Detach(_pulse);
        InvalidateVisual();
    }

    // As barras são as células já arrumadas pelo layout: as larguras variam um pixel pelo arredondamento.
    bool ReadBars()
    {
        var own = VisualTreeHelper.GetOffset(this);
        for (int i = 0; i < _cells.Length; i++)
        {
            var at = VisualTreeHelper.GetOffset(_cells[i]);
            var size = _cells[i].RenderSize;
            _bars[i] = new Rect(at.X - own.X, at.Y - own.Y, size.Width, size.Height);
        }
        return _bars.Length > 0 && _bars[0].Width > 0 && _bars[0].Height > 0;
    }

    static double Soft(double u) { u = Math.Clamp(u, 0, 1); return u * u * (3 - 2 * u); }

    internal void Drift(double dt) => _time = (_time + dt) % Tz.Bars.Tour;

    /// <summary>A onda leve do tempo correndo nesta barra, de 0 a 1.</summary>
    double Tour(int bar)
    {
        if (!_alive) return 0;
        double span = At + 5, at = _time / Tz.Bars.Tour * span - 2.5, far = bar - at;
        return Math.Exp(-far * far / 1.6);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (!ReadBars()) return;
        int at = At;
        for (int i = 0; i < _bars.Length; i++)
        {
            ref var b = ref _now[i];
            var bar = _bars[i];
            if (b.Veil > 0)
            {
                dc.PushOpacity(Soft(b.Veil));
                dc.DrawRoundedRectangle(Track, null, bar, Radius, Radius);
                if (i == at && _started) dc.DrawRoundedRectangle(null, Current, new Rect(bar.X + .5, bar.Y + .5, bar.Width - 1, bar.Height - 1), Radius - .5, Radius - .5);
                dc.Pop();
            }
            double fill = Math.Clamp(b.Fill, 0, 1.05);
            // Sem olhar a duração: ela muda no clique, e a prévia tem de sair aos poucos por baixo da barra que nasce.
            if (b.Ghost > 0 && fill < 1) Shape(dc, bar, Soft(b.Ghost), b.Swell, 0, 0, GhostOf(i));
            // No primeiro minuto a barra já mostra um começo: vazia, pareceria parada.
            if (_started && i == at) fill = Math.Max(fill, Least / bar.Height * b.Foot);
            double wave = Tour(i);
            // A onda chega à barra do momento e levanta a ponta: com uma barra só, é ela que mostra que o tempo corre.
            if (_started && i == at) fill = Math.Min(Math.Max(fill, 1), fill + Tz.Bars.Crest * wave * b.Foot / bar.Height);
            if (fill <= .004) continue;
            double breath = _alive && i == at ? .16 + .16 * Math.Sin(Math.Tau * _time / Tz.Bars.Tour * 2) : 0;
            Shape(dc, bar, fill, b.Swell + 2.6 * wave * (1 - b.Foot), b.Foot, Math.Min(1, b.Heat + .3 * wave + breath), SolidOf(i));
        }
    }

    /// <summary>Uma barra: nasce estreita no meio (ou larga, no pé), e esticar afina como borracha.</summary>
    static void Shape(DrawingContext dc, Rect bar, double fill, double swell, double foot, double heat, double opacity)
    {
        double part = Math.Min(1, fill), grow = Seed + (1 - Seed) * Soft(part / .75);
        double w = bar.Width * (grow + (1 - grow) * foot) - Math.Clamp(swell, -4, 12) * .3 * part;
        double h = Math.Max(2, bar.Height * fill + swell * part * (1 - .6 * foot));
        double mid = bar.Y + bar.Height / 2 - swell * .22 * part, top = mid - h / 2;
        top += (bar.Bottom - h - top) * foot;
        w = Math.Max(2, w);
        // Recém-nascida, é um ponto redondo que surge, não um risco.
        if (foot < 1 && h < w) { double dot = h + (w - h) * (1 - foot); top -= (dot - h) / 2 * (1 - foot); h = dot; opacity *= Soft(fill / .14 + foot); }
        var r = new Rect(bar.X + (bar.Width - w) / 2, top, w, h);
        double round = Math.Min(Radius, Math.Min(w, h) / 2);
        if (opacity < 1) dc.PushOpacity(opacity);
        if (heat > .01)
        {
            // Três camadas macias em volta: um efeito de desfoque custaria um quadro inteiro.
            dc.PushOpacity(heat);
            for (double out_ = 2; out_ <= 7; out_ += 2.5)
                dc.DrawRoundedRectangle(Halo, null, Rect.Inflate(r, out_ * .6, out_), round + out_ * .6, round + out_ * .6);
            dc.Pop();
        }
        dc.DrawRoundedRectangle(Body, null, r, round, round);
        if (heat > .01)
        {
            dc.PushOpacity(.85 * heat);
            dc.DrawRoundedRectangle(Hot, null, r, round, round);
            dc.Pop();
        }
        if (opacity < 1) dc.Pop();
    }

    /// <summary>A onda leve, no ritmo lento; só existe com o tempo correndo e a página à vista.</summary>
    sealed class Pulse(TimerBars bars) : IFrameSink
    {
        public double MinInterval => Tz.Bars.Slow;

        public bool Step(double dt)
        {
            if (!Live || Eco.Active)
            {
                bars.Resolve();
                return false;
            }
            bars.Drift(dt);
            // Com a frente andando, quem redesenha é o relógio rápido.
            if (!bars.Busy) bars.InvalidateVisual();
            return true;
        }
    }
}
