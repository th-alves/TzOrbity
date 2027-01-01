using System.Text.RegularExpressions;

namespace TzOrbity;

/// <summary>Palavra dentro de um trecho: início (s) e fim, que é o início da próxima.</summary>
public readonly record struct LyricWord(string Text, double Start, double End);

/// <summary>Trecho de letra exibido de uma vez. Linha longa vira dois trechos seguidos, com o tempo dividido pelo tamanho.</summary>
public sealed class LyricTake
{
    public int Index { get; init; }
    /// <summary>Linha original do LRC (um trecho longo divide a mesma linha).</summary>
    public int Source { get; init; }
    /// <summary>Quando o trecho começa a entrar (s).</summary>
    public double Start { get; init; }
    /// <summary>Quando ele deixa de ser o atual: o início do próximo, ou o fim do canto estimado (s).</summary>
    public double End { get; init; }
    /// <summary>Texto normalizado (espaços simples), com a caixa de origem.</summary>
    public string Text { get; init; } = "";
    public LyricWord[] Words { get; init; } = Array.Empty<LyricWord>();
}

/// <summary>
/// Matemática do palco de letra, sem nada visual: divide as linhas em trechos e estima o tempo de cada palavra. Quando a letra só
/// traz o tempo de cada linha, o de cada palavra é uma estimativa pelas sílabas.
/// </summary>
public static class LyricBeat
{
    /// <summary>Acima disso um trecho passa a ser dividido em dois (cabe em tela sem reduzir a letra até virar pó).</summary>
    public const int MaxChars = 110;
    static readonly Regex Ws = new(@"\s+", RegexOptions.Compiled);

    /// <summary>Texto como chega do LRC: sem espaços duplos, sem bordas. Nunca troca letra por outra.</summary>
    public static string Normalize(string? text) => string.IsNullOrWhiteSpace(text) ? "" : Ws.Replace(text, " ").Trim();

    /// <summary>
    /// Trechos a partir das linhas. Linha vazia é pausa: ela encerra a anterior e não gera trecho. Tempos repetidos: vale o último
    /// texto não vazio. Sem duração conhecida, a última linha usa o canto estimado.
    /// </summary>
    public static IReadOnlyList<LyricTake> Build(IReadOnlyList<LyricLine>? lines, double duration = 0)
    {
        var ordered = new List<LyricLine>();
        if (lines != null)
        {
            int i = 0;
            foreach (var l in lines.Where(l => l != null && double.IsFinite(l.Time)).OrderBy(l => Math.Max(0, l.Time)))
            {
                var text = Normalize(l.Text);
                if (!text.Any(char.IsLetterOrDigit)) text = "";         // "♪" e parecidos marcam só a pausa
                double t = Math.Max(0, l.Time);
                i++;
                if (ordered.Count > 0 && ordered[^1].Time == t)
                {
                    if (text.Length > 0) ordered[^1] = l with { Time = t, Text = text };
                    continue;
                }
                ordered.Add(l with { Time = t, Text = text });
            }
        }
        var takes = new List<LyricTake>();
        for (int k = 0; k < ordered.Count; k++)
        {
            var line = ordered[k];
            if (line.Text.Length == 0) continue;
            double next = k + 1 < ordered.Count ? ordered[k + 1].Time : duration > line.Time ? duration : line.Time + Natural(line.Text);
            double gap = next - line.Time;
            // Canto natural: a linha não se estica até a próxima quando há um intervalo longo (instrumental).
            double span = gap > 0.05 ? Math.Min(gap, Natural(line.Text)) : 0;
            int said = 0;
            foreach (var part in Split(line.Text, MaxChars, line.Time, span))
            {
                var take = MakeTake(takes.Count, k, part.Text, part.Start, part.Span);
                takes.Add(Sung(take, line, ref said) ?? take);
            }
        }
        // Cada trecho acaba quando o seguinte começa, se a linha ainda estiver cantando.
        for (int i = 0; i + 1 < takes.Count; i++)
            if (takes[i + 1].Start < takes[i].End) takes[i] = Clone(takes[i], takes[i + 1].Start);
        return takes;
    }

    /// <summary>O trecho com o tempo real das palavras. Nulo se a letra não o traz ou se as palavras não são as mesmas.</summary>
    static LyricTake? Sung(LyricTake take, LyricLine line, ref int from)
    {
        if (line.Words is not { } real || from + take.Words.Length > real.Count) return null;
        var words = new LyricWord[take.Words.Length];
        for (int i = 0; i < words.Length; i++)
        {
            words[i] = real[from + i];
            if (words[i].Text != take.Words[i].Text || words[i].End < words[i].Start) return null;
        }
        bool first = from == 0;
        from += words.Length;
        double start = first ? Math.Min(line.Time, words[0].Start) : words[0].Start;
        return new() { Index = take.Index, Source = take.Source, Start = start, End = Math.Max(start, words[^1].End), Text = take.Text, Words = words };
    }

    static LyricTake Clone(LyricTake t, double end) => new()
    {
        Index = t.Index, Source = t.Source, Start = t.Start, End = end, Text = t.Text, Words = t.Words,
    };

    /// <summary>Quantos segundos uma linha merece cantar: cresce com as sílabas, dentro de limites.</summary>
    public static double Natural(string text) => Math.Clamp(0.9 + 0.34 * Syllables(text), 1.6, 7.0);

    /// <summary>Estimativa grosseira de sílabas: grupos de vogais, com o mínimo de uma por palavra e um por ideograma.</summary>
    public static int Syllables(string text)
    {
        int n = 0; bool inVowel = false, inWord = false;
        foreach (char raw in text)
        {
            char c = char.ToLowerInvariant(raw);
            if (c >= 0x3040 && c <= 0x9FFF) { n++; inVowel = false; inWord = false; continue; }   // CJK: cada caractere é uma sílaba
            if (!char.IsLetter(c)) { inVowel = false; inWord = false; continue; }
            bool vowel = "aeiouyáéíóúâêôãõàèìòùüä".IndexOf(c) >= 0;
            if (vowel && !inVowel) n++;
            inVowel = vowel;
            if (!inWord) { inWord = true; }
        }
        return Math.Max(1, n);
    }

    sealed record Piece(string Text, double Start, double Span);

    /// <summary>Divide um texto longo em pedaços de até <paramref name="max"/> caracteres, cortando em espaço, e reparte o tempo por caracteres.</summary>
    static List<Piece> Split(string text, int max, double start, double span)
    {
        var parts = new List<string>();
        var rest = text;
        while (rest.Length > max)
        {
            int mid = rest.Length / 2, cut = -1;
            for (int d = 0; d <= mid && cut < 0; d++)
            {
                if (mid - d > 0 && rest[mid - d] == ' ') cut = mid - d;
                else if (mid + d < rest.Length && rest[mid + d] == ' ') cut = mid + d;
            }
            if (cut <= 0) cut = mid;                        // sem espaço (CJK ou palavra gigante): corta no meio
            parts.Add(rest[..cut].Trim());
            rest = rest[cut..].Trim();
        }
        if (rest.Length > 0) parts.Add(rest);
        if (parts.Count == 0) parts.Add(text);
        int total = parts.Sum(p => Math.Max(1, p.Length));
        var res = new List<Piece>(parts.Count);
        double at = start, acc = 0;
        for (int i = 0; i < parts.Count; i++)
        {
            double share = Math.Max(1, parts[i].Length) / (double)total;
            double s = span * share;
            res.Add(new Piece(parts[i], at, s));
            at += s; acc += share;
        }
        return res;
    }

    static LyricTake MakeTake(int index, int source, string text, double start, double span)
    {
        var tokens = Tokens(text);
        var weights = new double[tokens.Length];
        double total = 0;
        for (int i = 0; i < tokens.Length; i++)
        {
            weights[i] = Math.Max(1, Syllables(tokens[i])) + 0.12 * tokens[i].Length + Pause(tokens[i]);
            total += weights[i];
        }
        // Cantar ocupa quase todo o trecho; a folga do início é a respiração antes da primeira palavra.
        double lead = span * .02, sing = span * .94;
        var words = new LyricWord[tokens.Length];
        double cum = 0;
        for (int i = 0; i < tokens.Length; i++)
        {
            double start1 = start + lead + sing * cum / total;
            cum += weights[i];
            double end1 = start + lead + sing * cum / total;
            words[i] = new LyricWord(tokens[i], start1, end1);
        }
        return new LyricTake { Index = index, Source = source, Start = start, End = start + span, Text = text, Words = words };
    }

    static double Pause(string w)
    {
        if (w.Length == 0) return 0;
        char last = w[^1];
        if (",;:".IndexOf(last) >= 0) return .5;
        if (".!?…".IndexOf(last) >= 0) return .8;
        return 0;
    }

    /// <summary>Palavras por espaço; sem espaço (chinês, japonês), grupos de 3 caracteres para não virar uma palavra só.</summary>
    public static string[] Tokens(string text)
    {
        if (text.Length == 0) return Array.Empty<string>();
        if (text.Contains(' ')) return text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (text.Length <= 12) return new[] { text };
        var res = new List<string>();
        for (int i = 0; i < text.Length; i += 3) res.Add(text.Substring(i, Math.Min(3, text.Length - i)));
        return res.ToArray();
    }

    /// <summary>Índice do trecho que começou por último em <paramref name="t"/>, ou −1 antes do primeiro.</summary>
    public static int Current(IReadOnlyList<LyricTake> takes, double t)
    {
        int lo = 0, hi = takes.Count - 1, r = -1;
        while (lo <= hi)
        {
            int m = (lo + hi) / 2;
            if (takes[m].Start <= t) { r = m; lo = m + 1; } else hi = m - 1;
        }
        return r;
    }

    /// <summary>Hash determinístico (FNV-1a + mistura): mesmo trecho, mesma escolha, em qualquer execução.</summary>
    public static uint Hash(int a, int b, string s)
    {
        uint h = 2166136261;
        h = (h ^ (uint)a) * 16777619;
        h = (h ^ (uint)b) * 16777619;
        foreach (char c in s) h = (h ^ c) * 16777619;
        h ^= h >> 15; h *= 0x2c1b3c6d; h ^= h >> 12;
        return h;
    }
}
