namespace TzOrbity;

/// <summary>Quem pede um passo por quadro. Devolve false quando assentou (sai do laço).</summary>
public interface IFrameSink
{
    bool Step(double dt);
    /// <summary>
    /// Intervalo mínimo entre passos (s). 0 = precisa de todo quadro do vsync. Cada consumidor declara o seu
    /// ritmo (ex.: cobrinha/espectro 1/30, respiração 1/20); o host agenda por consumidor e entrega o tempo
    /// acumulado desde o passo anterior, então a animação continua na duração certa mesmo rodando mais devagar.
    /// Quando todos os consumidores toleram menos que o vsync, o host troca o CompositionTarget.Rendering por um
    /// timer de thread no ritmo do consumidor mais rápido.
    /// </summary>
    double MinInterval => 0;
}

/// <summary>
/// Dono único do relógio de animação: uma assinatura de CompositionTarget.Rendering para o app inteiro,
/// um dt calculado por quadro e distribuído a todos os consumidores (molas, tracks, medidores).
/// Zero custo quando ninguém precisa de quadros — o laço se desliga sozinho.
/// </summary>
public static class MotionHost
{
    static readonly List<IFrameSink> Sinks = new();
    static readonly List<IFrameSink> Buffer = new();
    static readonly HashSet<IFrameSink> Set = new();   // pertinência em O(1): Contains na lista era O(n) por consumidor, por quadro
    static readonly Dictionary<IFrameSink, double> Acc = new();   // tempo acumulado por consumidor lento
    static bool _on;
    static long _last;
    static bool _paused;
    static bool _stepping;      // já dentro de um passo por quadro (ver OnRender)
    static bool _slow;          // relógio em modo lento (timer) em vez de CompositionTarget.Rendering
    static bool _render;        // há assinatura de Rendering ativa
    static System.Threading.Timer? _slowT;
    static System.Windows.Threading.Dispatcher? _ui;
    static int _tickQueued;     // um passo por tique: o dispatcher não acumula pedidos atrasados
    static int _slowMs;         // intervalo do timer lento (ms); 0 = quem marca é o relógio fino
    static readonly FineClock Fine = new(PostTick);
    static double _quality = 1;
    static double _nextAdapt;
    static readonly Action TickOnce = () => { _tickQueued = 0; OnRender(null, EventArgs.Empty); };   // sem closure nova a cada 33 ms

    /// <summary>
    /// Pausado quando a ilha está oculta, a sessão está bloqueada ou a máquina dormindo —
    /// nada de animar o que ninguém vê (é o maior gasto de bateria de uma app sempre-ligada).
    /// </summary>
    public static bool Paused
    {
        get => _paused;
        set
        {
            if (_paused == value) return;
            _paused = value;
            if (value) Stop(); else Kick();
        }
    }

    /// <summary>Tempo acumulado de animação (s). Fases de respiração/espectro usam este relógio para continuar entre superfícies.</summary>
    public static double Now { get; private set; }

    /// <summary>Escala adaptativa da taxa dos consumidores lentos (1 = nominal; cai até 0,5 sob carga e sobe com histerese).</summary>
    public static double Quality => _quality;

    public static int SinksCount => Sinks.Count;
    /// <summary>Nomes dos consumidores ativos: o "quem" por trás dos quadros de um estado em repouso.</summary>
    public static string Active => Sinks.Count == 0
        ? "nenhum"
        : string.Join(", ", Sinks.GroupBy(s => s.GetType().Name).Select(g => g.Count() == 1 ? g.Key : $"{g.Key}×{g.Count()}"));
    public static bool Running => _on;
    /// <summary>O estado do relógio por dentro, para as ferramentas.</summary>
    internal static string Inside => $"lento {_slow} timer {_slowMs} fila {_tickQueued} dentro {_stepping}";
    public static int RenderSubscriptions => _render ? 1 : 0;

    /// <summary>Entra no relógio. Quem já está nele e mudou de ritmo chama de novo para valer na hora.</summary>
    public static void Attach(IFrameSink sink)
    {
        if (sink == null) return;
        if (Set.Add(sink))
        {
            Sinks.Add(sink);
            Acc.Remove(sink);
        }
        Kick();
    }

    /// <summary>
    /// 60 quadros regulares, para um corpo que anda devagar. O timer comum oscila entre 16 e 31 ms e o vsync custa todos os quadros da tela:
    /// quem pede este compasso (ou mais rápido) é marcado pelo <see cref="FineClock"/>.
    /// </summary>
    public const double Even = 1 / 60d;

    /// <summary>
    /// Quantos pedem todo quadro (MinInterval 0). Contado na hora: um consumidor pode mudar de ritmo depois de entrar, e a
    /// conta guardada ficava errada, com o relógio preso no vsync sem ninguém rápido.
    /// </summary>
    static int Fast()
    {
        int n = 0;
        foreach (var s in Sinks) if (s.MinInterval <= 0) n++;
        return n;
    }

    static void Drop(IFrameSink s)
    {
        if (!Set.Remove(s)) return;
        Sinks.Remove(s);
        Acc.Remove(s);
    }

    public static void Detach(IFrameSink sink)
    {
        Drop(sink);
        if (_stepping || !_on) return;
        if (Sinks.Count == 0) Stop(); else Kick();
    }

    // Período do timer quando só há consumidores lentos: o menor MinInterval ativo, desacelerado pela
    // qualidade adaptativa. O timer anda um pouco mais rápido que o período (o passo por consumidor aplica
    // o acumulado); isto evita que o jitter do WM_TIMER derrube a taxa para metade.
    static double SlowPeriodMs()
    {
        double min = double.MaxValue;
        foreach (var s in Sinks)
        {
            double m = s.MinInterval;
            if (m > 0 && m < min) min = m;
        }
        if (min == double.MaxValue) min = 1.0 / 30;
        double period = min / Math.Clamp(_quality, 0.5, 1);
        return Math.Clamp(period, 1.0 / 60, 0.1) * 1000.0;
    }

    static void ApplySlowPeriod()
    {
        if (!_slow || _slowT == null) return;
        double period = SlowPeriodMs();
        int ms = period <= Even * 1000 + .01 && Fine.Start(period) ? 0 : Math.Max(16, (int)Math.Ceiling(period));
        if (ms == _slowMs) return;
        _slowMs = ms;
        if (ms > 0) Fine.Stop();
        try { _slowT.Change(ms > 0 ? ms : Timeout.Infinite, ms > 0 ? ms : Timeout.Infinite); } catch { }
    }

    static void StopDriver()
    {
        if (_render) { CompositionTarget.Rendering -= OnRender; _render = false; }
        try { _slowT?.Change(Timeout.Infinite, Timeout.Infinite); } catch { }
        Fine.Stop();
        _slowMs = -1;
    }

    public static void Kick()
    {
        if (Paused || Sinks.Count == 0) return;
        bool slow = Fast() == 0;
        if (_on && _slow == slow)
        {
            if (slow) ApplySlowPeriod();
            return;
        }
        StopDriver();
        _on = true; _slow = slow;
        _last = Stopwatch.GetTimestamp();
        _ui ??= System.Windows.Application.Current?.Dispatcher ?? System.Windows.Threading.Dispatcher.CurrentDispatcher;
        _slowT ??= new System.Threading.Timer(_ => { if (!_render || Stopwatch.GetElapsedTime(Interlocked.Read(ref _last)).TotalMilliseconds >= LostMs * .8) PostTick(); }, null, Timeout.Infinite, Timeout.Infinite);
        if (slow)
        {
            // Com só consumidores lentos, o vsync (que acorda a UI na taxa do monitor) sai de cena.
            // Um timer de thread entrega o período sem o WM_TIMER coalescido; o passo continua no
            // dispatcher da UI, em prioridade Render.
            ApplySlowPeriod();
        }
        else
        {
            CompositionTarget.Rendering += OnRender; _render = true;
            try { _slowT.Change(LostMs, LostMs); } catch { }
        }
    }

    public static void Stop()
    {
        if (!_on) return;
        StopDriver();
        _on = false;
        _last = 0;
    }

    /// <summary>
    /// Às vezes o WPF aceita a assinatura de Rendering e só entrega o primeiro quadro uns 300 ms depois: o Mini Orb congelava quando o mouse
    /// chegava, e o clique passava para o programa de trás. Passado este tempo sem quadro, o timer dá o passo, e o desenho volta a andar.
    /// </summary>
    const int LostMs = 50;

    static void PostTick()
    {
        if (Interlocked.Exchange(ref _tickQueued, 1) == 1) return;
        var d = _ui;
        if (d == null) { _tickQueued = 0; return; }
        try { d.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, TickOnce); }
        catch { _tickQueued = 0; }
    }

    /// <summary>
    /// Agenda de um consumidor: devolve true quando é a hora de Step e entrega <paramref name="stepDt"/> com
    /// o tempo acumulado desde o passo anterior. Consumidor rápido (MinInterval 0) anda todo quadro.
    /// </summary>
    internal static bool ShouldStep(ref double acc, double dt, double minInterval, double quality, out double stepDt, double early = 0.9)
    {
        if (minInterval <= 0)
        {
            stepDt = dt;
            return true;
        }
        double period = minInterval / Math.Clamp(quality, 0.5, 1);
        acc += dt;
        // Aceita o tique um pouco cedo (10%): o timer de 33 ms costuma chegar a 31–34 ms; sem a folga
        // um período exato de 1/30 perderia tiques alternados e cairia para 15 fps.
        // No relógio lento quem marca o compasso é o próprio timer, que oscila mais (25 a 47 ms para 33): lá a folga é maior.
        if (acc < period * early) { stepDt = 0; return false; }
        stepDt = acc;
        acc = 0;
        return true;
    }

    /// <summary>
    /// Qualidade adaptativa com histerese. Sob trabalho p95 &gt; 2,2 ms (ou quadro longo no vsync) reduz a
    /// taxa dos consumidores lentos em degraus de 25% até 50%; só recupera com folga (trabalho &lt; 0,9 ms
    /// e quadro curto), para não oscilar entre duas qualidades.
    /// </summary>
    internal static double NextQuality(double current, double workP95Ms, double frameP95Ms, bool slowClock, int fastSinks)
    {
        current = Math.Clamp(current, 0.5, 1.0);
        bool heavyWork = workP95Ms > 2.2;
        bool heavyFrame = !slowClock && fastSinks > 0 && frameP95Ms > 24;
        if (heavyWork || heavyFrame) return Math.Max(0.5, current - 0.25);
        bool lightWork = workP95Ms < 0.9;
        bool lightFrame = slowClock || fastSinks == 0 || frameP95Ms < 18.5;     // 60 Hz no ritmo certo dá 16,7
        if (lightWork && lightFrame && current < 1.0) return Math.Min(1.0, current + 0.25);
        return current;
    }

    static void OnRender(object? sender, EventArgs e)
    {
        // Tique que já estava na fila do dispatcher quando o laço parou (Stop/Pause): com _last zerado, o dt cairia
        // no teto de 0,25 s e avançaria as molas de um quarto de segundo de uma vez.
        if (!_on) return;
        // Um SetWindowPos/UpdateLayout DENTRO de um passo (o canvas que encolhe quando o recolhimento assenta)
        // faz o WPF processar o WM_SIZE na hora e voltar aqui pelo MediaContext.Resize: o segundo passo limpava
        // o Buffer no meio da enumeração do primeiro ("Collection was modified"). Um passo por quadro, sempre.
        if (_stepping) return;
        _stepping = true;
        try
        {
            long now = Stopwatch.GetTimestamp();
            double dt = (now - _last) / (double)Stopwatch.Frequency;
            _last = now;
            dt = Math.Clamp(dt, 0, 0.25);      // volta de suspensão: não teleporta o estado
            MotionStats.Sample(dt, _slow);
            // Um passo por quadro entregue pelo vsync: acumular espera aqui vira solução entre quadros.
            Now += dt;

            // Qualidade adaptativa: reavalia a cada 1,5 s de relógio de animação, com histerese.
            if (Now >= _nextAdapt)
            {
                _nextAdapt = Now + 1.5;
                double q = NextQuality(_quality, MotionStats.WorkPercentile(0.95),
                    _slow ? 0 : MotionStats.Percentile(0.95), _slow, Fast());
                _quality = q;          // o período do timer se acerta no fim deste passo
            }

            // Custo do app por quadro (não o intervalo do vsync): é o número que compara máquinas, taxas de
            // atualização e versões. O intervalo diz quando o quadro chegou; este diz quanto trabalho houve.
            long work0 = Stopwatch.GetTimestamp();
            Buffer.AddRange(Sinks);
            foreach (var s in Buffer)
            {
                if (!Set.Contains(s)) continue;          // foi detachado no meio do quadro
                double inner = 0;
                double stepDt = dt;
                if (s.MinInterval > 0)
                {
                    Acc.TryGetValue(s, out inner);
                    if (!ShouldStep(ref inner, dt, s.MinInterval, _quality, out stepDt, _slow ? 0.7 : 0.9))
                    {
                        Acc[s] = inner;
                        continue;                        // continua vivo; só não é a hora dele
                    }
                    Acc.Remove(s);
                }
                if (!s.Step(stepDt)) Drop(s);
            }
            // Quem terminou já saiu da lista. Quem entrou durante o último passo dos outros ainda precisa do relógio,
            // e quem mudou de ritmo no passo troca o relógio ou o período aqui.
            if (Sinks.Count == 0) Stop(); else Kick();
            MotionStats.SampleWork((Stopwatch.GetTimestamp() - work0) / (double)Stopwatch.Frequency);
        }
        finally
        {
            Buffer.Clear(); // não reter os consumidores do último quadro em repouso
            _stepping = false;
        }
    }
}

/// <summary>
/// Instrumentação mínima (Etapa 0): tempo de quadro p50/p95, quadros longos e quantos consumidores
/// estão ativos. Ligada por atalho na ilha (Ctrl+Shift+M); custo desprezível quando ninguém lê.
/// </summary>
public static class MotionStats
{
    const int Cap = 180;
    static readonly double[] Samples = new double[Cap];
    static readonly double[] Work = new double[Cap];
    static int _n, _i, _wn, _wi;

    public static long Frames { get; private set; }
    public static long LongFrames { get; private set; }
    public static double LastMs { get; private set; }

    public static void Sample(double dt, bool slowClock = false)
    {
        double ms = dt * 1000;
        LastMs = ms;
        Samples[_i] = ms;
        _i = (_i + 1) % Cap;
        if (_n < Cap) _n++;
        Frames++;
        // No relógio lento o intervalo é o do timer (33–66 ms), não um engasgo da interface.
        if (!slowClock && ms > 20) LongFrames++;
    }

    /// <summary>Tempo gasto dentro do passo de animação (todas as molas e tracks), separado da cadência do vsync.</summary>
    public static void SampleWork(double seconds)
    {
        Work[_wi] = seconds * 1000;
        _wi = (_wi + 1) % Cap;
        if (_wn < Cap) _wn++;
    }

    public static double WorkPercentile(double p)
    {
        if (_wn == 0) return 0;
        var a = new double[_wn];
        Array.Copy(Work, a, _wn);
        Array.Sort(a);
        return a[(int)Math.Round((a.Length - 1) * Math.Clamp(p, 0, 1))];
    }

    public static double Percentile(double p)
    {
        if (_n == 0) return 0;
        var a = new double[_n];
        Array.Copy(Samples, a, _n);
        Array.Sort(a);
        int idx = (int)Math.Round((a.Length - 1) * Math.Clamp(p, 0, 1));
        return a[idx];
    }

    public static void Reset()
    {
        _n = _i = _wn = _wi = 0;
        Frames = LongFrames = 0;
        LastMs = 0;
    }

    public static string Line() =>
        $"quadro {LastMs:0.0} ms · p50 {Percentile(0.5):0.0} · p95 {Percentile(0.95):0.0} · trabalho p95 {WorkPercentile(0.95):0.00} ms · longos {LongFrames}/{Frames} · sinks {MotionHost.SinksCount} ({MotionHost.Active}) · render {MotionHost.RenderSubscriptions} · q {MotionHost.Quality:0.00}";
}
