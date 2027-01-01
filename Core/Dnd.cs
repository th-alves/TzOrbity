using System.Windows.Threading;

namespace TzOrbity;

/// <summary>
/// O Não Perturbe: quem liga (a pessoa, o horário, uma chamada, o foco), até quando, e o que ainda passa.
/// As escolhas ficam em <see cref="AppSettings"/> e são feitas em Configurações → Não Perturbe.
/// </summary>
public static class Dnd
{
    /// <summary>Durações especiais de <see cref="On"/>.</summary>
    public const int UntilOff = 0, UntilMorning = -1;
    /// <summary>"Até amanhã" acaba às 7h, seja qual for o horário de silêncio.</summary>
    internal const int Morning = 7 * 60;

    /// <summary>Entrou, saiu ou mudou de motivo: a lua do topo e a página de ajustes se redesenham.</summary>
    public static event Action? Changed;

    static AppSettings S => Settings.Current;
    static DispatcherTimer? _clock;
    static bool _autoPaused;
    static string _last = "";
    static bool _wanted;

    /// <summary>Ligado à mão e ainda dentro do prazo.</summary>
    public static bool ManualNow => Manual(S.ManualDnd, S.DndUntil, DateTime.UtcNow);
    internal static bool Manual(bool on, DateTime? until, DateTime nowUtc) => on && (until == null || until > nowUtc);

    public static bool ScheduledNow => S.DndSchedule && !(S.DndSkipUntil > DateTime.UtcNow) && InSchedule(DateTime.Now, S.DndFrom, S.DndTo, S.DndDays);

    /// <summary>Pedido pela pessoa (à mão ou pelo horário dela): aí o silêncio vale para quase tudo.</summary>
    public static bool UserQuiet => ManualNow || ScheduledNow;

    static bool Calling => S.MicDnd && Hub.Callers(Svc.Audio.MicApps).Count > 0;
    static bool Focusing => S.FocusDnd && Svc.Focus.Pomo.Running && Svc.Focus.Pomo.Phase == FocusPhase.Focus;

    /// <summary>Ligado sozinho (chamada ou foco) e não dispensado pela pessoa.</summary>
    public static bool AutoQuiet => !_autoPaused && (Calling || Focusing);

    public static bool Active => UserQuiet || AutoQuiet;

    /// <summary>
    /// Minuto do dia dentro do horário. O horário que atravessa a meia-noite pertence ao dia em que começa:
    /// "sexta, das 22h às 7h" ainda vale no sábado de manhã. <paramref name="days"/>: bit 0 = domingo.
    /// </summary>
    internal static bool InSchedule(DateTime local, int from, int to, int days)
    {
        if (from == to) return false;
        int now = local.Hour * 60 + local.Minute;
        bool Day(DayOfWeek d) => (days & (1 << (int)d)) != 0;
        if (from < to) return now >= from && now < to && Day(local.DayOfWeek);
        return now >= from && Day(local.DayOfWeek) || now < to && Day(local.AddDays(-1).DayOfWeek);
    }

    /// <summary>A próxima vez que o relógio marcar <paramref name="minute"/>, depois de agora.</summary>
    internal static DateTime Next(DateTime local, int minute)
    {
        var at = local.Date.AddMinutes(minute);
        return at > local ? at : at.AddDays(1);
    }

    public static void On(int minutes)
    {
        S.ManualDnd = true;
        S.DndUntil = minutes switch
        {
            UntilOff => null,
            UntilMorning => Next(DateTime.Now, Morning).ToUniversalTime(),
            _ => DateTime.UtcNow.AddMinutes(minutes)
        };
        S.DndSkipUntil = null;
        _autoPaused = false;
        Commit();
    }

    /// <summary>Desliga tudo o que está valendo: o horário volta no próximo ciclo, e a chamada ou o foco no próximo começo.</summary>
    public static void Off()
    {
        S.ManualDnd = false;
        S.DndUntil = null;
        if (S.DndSchedule && InSchedule(DateTime.Now, S.DndFrom, S.DndTo, S.DndDays)) S.DndSkipUntil = Next(DateTime.Now, S.DndTo).ToUniversalTime();
        _autoPaused = Calling || Focusing;
        Commit();
    }

    public static void Toggle()
    {
        if (Active) Off(); else On(S.DndMinutes);
    }

    static void Commit()
    {
        Settings.Save();
        Hub.EvaluateDnd();
    }

    /// <summary>Quando acaba; nulo se não há hora marcada.</summary>
    public static DateTime? Ends => ManualNow ? S.DndUntil?.ToLocalTime() : ScheduledNow ? Next(DateTime.Now, S.DndTo) : null;

    /// <summary>"Até 14:30", "Ligado até você desligar", "Durante a chamada"… Vazio = desligado.</summary>
    public static string Why()
    {
        if (ManualNow) return S.DndUntil is { } u ? "Até " + When(u.ToLocalTime()) : "Até você desligar";
        if (ScheduledNow) return "Horário de silêncio, até " + When(Next(DateTime.Now, S.DndTo));
        if (_autoPaused) return "";
        return Calling ? "Microfone em uso" : Focusing ? "Durante o foco" : "";
    }

    static string When(DateTime at) => (at.Date == DateTime.Today ? "" : "amanhã, ") + at.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Vence o prazo, atravessa o horário e mantém o som do PC de acordo. Chamado por <see cref="Hub.EvaluateDnd"/>.</summary>
    internal static void Sync()
    {
        if (_autoPaused && !Calling && !Focusing) _autoPaused = false;
        MutePc();
        string state = $"{Active}|{Why()}";
        if (state == _last) return;
        _last = state;
        Changed?.Invoke();
    }

    // Só no silêncio pedido pela pessoa: calar o PC numa chamada calaria a própria chamada.
    static void MutePc()
    {
        bool want = S.DndMutePc && UserQuiet;
        bool started = want && !_wanted;       // só no começo: quem tirar o mudo no meio do silêncio manda
        _wanted = want;
        try
        {
            if (started && !S.DndMutedPc && !Svc.Audio.Muted) { Svc.Audio.Muted = true; S.DndMutedPc = true; Settings.Save(); }
            else if (!want && S.DndMutedPc) { Svc.Audio.Muted = false; S.DndMutedPc = false; Settings.Save(); }
        }
        catch (Exception e) { Log.Write(e); }
    }

    internal static void Tick()
    {
        var now = DateTime.UtcNow;
        bool dirty = false;
        if (S.ManualDnd && S.DndUntil <= now) { S.ManualDnd = false; S.DndUntil = null; dirty = true; }
        if (S.DndSkipUntil <= now) { S.DndSkipUntil = null; dirty = true; }
        if (dirty) Settings.Save();
        Hub.EvaluateDnd();
    }

    public static void Start()
    {
        if (_clock != null) return;
        _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _clock.Tick += (_, _) => Tick();
        _clock.Start();
        Tick();
    }

    public static void Stop()
    {
        _clock?.Stop();
        _clock = null;
        if (!S.DndMutedPc) return;
        try { Svc.Audio.Muted = false; S.DndMutedPc = false; Settings.Save(); }
        catch (Exception e) { Log.Write(e); }
    }

    // ---------------- o que passa ----------------

    /// <summary>Alarmes que a própria pessoa armou.</summary>
    internal static bool IsAlarm(string source) => source is "Timer" or "Foco" or "Tarefas" or "Agenda";

    /// <summary>Um dos nomes da lista aparece no aplicativo ou em quem mandou.</summary>
    internal static bool Allowed(string list, string source, string title)
        => list.Split(new[] { '\n', ',', ';' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Any(n => source.Contains(n, StringComparison.CurrentCultureIgnoreCase) || title.Contains(n, StringComparison.CurrentCultureIgnoreCase));

    static readonly Dictionary<string, List<DateTime>> _knocks = new();

    /// <summary>A terceira mensagem da mesma pessoa em cinco minutos: é insistência.</summary>
    internal static bool Insists(string who, DateTime now)
    {
        if (_knocks.Count > 200) _knocks.Clear();
        if (!_knocks.TryGetValue(who, out var times)) _knocks[who] = times = new();
        times.RemoveAll(t => now - t > TimeSpan.FromMinutes(5));
        times.Add(now);
        return times.Count >= 3;
    }

    internal enum Verdict { Hold, Quietly, Ring }

    /// <summary>
    /// O destino de um aviso que chegou durante o silêncio. <paramref name="own"/>: aviso do próprio app que o foco e a
    /// chamada nunca seguraram (alarmes, atualização).
    /// </summary>
    internal static Verdict Judge(AppSettings s, string source, string title, bool own, bool userQuiet, DateTime now, string action = "")
    {
        bool battery = source == "Bateria";
        // Foco, chamada e jogo seguram o que vem de fora; alarme e bateria continuam como sempre.
        if (!userQuiet && (own || battery)) return Verdict.Ring;
        if (battery && s.DndBattery) return Verdict.Ring;
        if (own && IsAlarm(source) && s.DndAlarms) return Verdict.Ring;
        if (own && action.Length == 0 && source == "Atualização") return Verdict.Quietly;      // resposta a algo que a pessoa acabou de pedir
        if (!own && !battery && userQuiet)
        {
            if (Allowed(s.DndAllow, source, title)) return Verdict.Ring;
            if (s.DndRepeat && Insists(source + "|" + title, now)) return Verdict.Ring;
        }
        return userQuiet && s.DndSoundOnly ? Verdict.Quietly : Verdict.Hold;
    }
}
