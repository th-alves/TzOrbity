namespace TzOrbity;

/// <summary>
/// Histórico do Foco: minutos de foco por dia, guardados como "yyyy-MM-dd" → minutos.
/// A conta toda é pura (sem arquivo e sem janela), para dar para testar no runner.
/// </summary>
public sealed class FocusLog
{
    /// <summary>Janela do histórico. Um ano cobre a sequência e o arquivo não cresce sem fim.</summary>
    public const int KeepDays = 400;

    public Dictionary<string, int> Days { get; set; } = new();
    /// <summary>Sessões concluídas por dia. Dias de antes desta conta não têm registro.</summary>
    public Dictionary<string, int> Sessions { get; set; } = new();

    public static string Key(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Sessões do dia; sem registro, a conta de antes: os minutos divididos pela duração de agora.</summary>
    public int SessionsOn(DateOnly day, int length) => Sessions.TryGetValue(Key(day), out int n) ? n : MinutesOn(day) / Math.Max(1, length);

    public int MinutesOn(DateOnly day) => Days.TryGetValue(Key(day), out int m) ? m : 0;

    /// <summary>Soma os minutos do dia (com teto de 24 h: relógio errado não estoura a conta).</summary>
    public void Add(DateOnly day, int minutes)
    {
        if (minutes <= 0) return;
        Sessions[Key(day)] = SessionsOn(day, minutes) + 1;       // antes de somar os minutos desta
        Days[Key(day)] = Math.Min(MinutesOn(day) + minutes, 24 * 60);
        Prune(day);
    }

    /// <summary>
    /// Uma sessão que acabou em <paramref name="end"/>. Se atravessou a meia-noite, cada dia fica com os seus minutos, e a sessão conta uma vez só,
    /// no dia em que durou mais.
    /// </summary>
    public void Finish(DateTime end, int minutes)
    {
        var today = DateOnly.FromDateTime(end);
        int here = Math.Min(minutes, (int)Math.Round(end.TimeOfDay.TotalMinutes)), before = minutes - here;
        var (most, rest, more, less) = here >= before ? (today, today.AddDays(-1), here, before) : (today.AddDays(-1), today, before, here);
        Add(most, more);
        if (less <= 0) return;
        Sessions[Key(rest)] = SessionsOn(rest, minutes);        // sem este registro, os minutos a mais virariam uma sessão
        Days[Key(rest)] = Math.Min(MinutesOn(rest) + less, 24 * 60);
    }

    /// <summary>
    /// Dias seguidos com foco, de hoje para trás. Um dia ainda sem sessão não corta a sequência
    /// (quem abre o app de manhã não perde a marca de ontem): a contagem começa em ontem nesse caso.
    /// </summary>
    public int Streak(DateOnly today)
    {
        var day = MinutesOn(today) > 0 ? today : today.AddDays(-1);
        int n = 0;
        while (MinutesOn(day) > 0 && n < KeepDays) { n++; day = day.AddDays(-1); }
        return n;
    }

    /// <summary>Minutos de foco desta semana: segunda até hoje.</summary>
    public int Week(DateOnly today)
    {
        int back = ((int)today.DayOfWeek + 6) % 7;     // segunda = 0
        int sum = 0;
        for (int i = 0; i <= back; i++) sum += MinutesOn(today.AddDays(-i));
        return sum;
    }

    /// <summary>Linha da página do Foco: hoje, semana e sequência (sem sequência, não mostra).</summary>
    public string Describe(DateOnly today)
    {
        int t = MinutesOn(today), w = Week(today);
        if (t == 0 && w == 0) return "Sem sessões ainda";
        int s = Streak(today);
        return $"Hoje {t} min · semana {w} min{(s > 1 ? $" · {s} dias seguidos" : "")}";
    }

    // Só limpa quando a lista já passou de metade a mais do limite: varrer 600 chaves a cada sessão não vale.
    void Prune(DateOnly today)
    {
        if (Days.Count <= KeepDays + KeepDays / 2) return;
        string limit = Key(today.AddDays(-KeepDays));
        foreach (var k in Days.Keys.Where(k => string.CompareOrdinal(k, limit) < 0).ToList()) { Days.Remove(k); Sessions.Remove(k); }
    }
}
