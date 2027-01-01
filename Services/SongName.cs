using System.Text;
using System.Text.RegularExpressions;

namespace TzOrbity;

/// <summary>
/// O nome da música por trás do que o player informa. Um vídeo chega como "Artista - Música (Clipe Oficial) | Álbum", no canal de outra
/// pessoa. Daqui saem as leituras possíveis, da mais provável para a menos, e a conferência do que a busca devolveu.
/// </summary>
public readonly record struct SongName(string Title, string Artist)
{
    // Título e artista vêm da página aberta no navegador: um texto armado não pode travar a interface nas regex.
    const int MaxName = 300, MaxReadings = 5;
    static readonly TimeSpan Slack = TimeSpan.FromSeconds(1);          // folga: a primeira execução compila a regex
    static Regex Rx(string pattern) => new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, Slack);

    // Parênteses que mudam a música (parte, remix) ficam; os outros são enfeite ou informação do vídeo.
    static readonly Regex Brackets = Rx(@"\s*[\(\[【]([^\)\]】]*)[\)\]】]");
    static readonly Regex Keep = Rx(@"\b(remix|parte?|pt|vol|volume|ac[uú]stic[oa]?|acoustic|cover|vers[aã]o|version)\b");
    static readonly Regex KeepNot = Rx(@"\b(official|oficial|v[ií]deo|audio|áudio|lyrics?|album|álbum|single|radio|remaster\w*)\b");
    static readonly Regex Feat = Rx(@"\s*[\(\[]?\b(feat|ft|part|prod)\b(\.|\s+(by|de|esp))\s*.*$|\s+(feat|ft|prod)\s.*$");
    static readonly Regex Tail = Rx(@"\s+(official\s+(music\s+|lyrics?\s+)?(video|audio|visuali[sz]er|m/?v)|v[ií]deo\s*clipe(\s+oficial)?|(v[ií]deo|clipe|[aá]udio)\s+oficial|lyrics?(\s+video)?|com\s+letra|legendado|tradu[cç][aã]o|m/v|hd|4k)$");
    static readonly Regex Channel = Rx(@"\s*-\s*Topic$|\s*VEVO$|\s+(oficial|official|tv|music|canal\s+oficial)$|^(official|canal)\s+");
    static readonly Regex Quoted = Rx("^(.{2,80}?)[\\s:]+[\"“‘']([^\"”’']{2,120})[\"”’'](?=\\s|$)");
    static readonly Regex Part = Rx(@"\b(?:pt|parte?|vol|volume)\.?\s*(\d+|i{1,3}|iv|v)\b");
    static readonly HashSet<string> Extra = new(
        ("remaster remastered remasterizado remasterizada version versao ao vivo live radio edit official oficial video clipe lyric lyrics letra audio hd 4k " +
         "mono stereo single album original deluxe bonus track dvd music no na em do da de from at in en the visualizer").Split(' '));

    /// <summary>A leitura mais provável.</summary>
    public static (string title, string artist) Clean(string title, string artist)
    {
        var first = Readings(title, artist)[0];
        return (first.Title, first.Artist);
    }

    /// <summary>Leituras possíveis, sem repetir. Sempre há ao menos uma.</summary>
    public static IReadOnlyList<SongName> Readings(string? title, string? artist)
    {
        title = Cut(title); artist = Cut(artist);
        try { return Guess(title, artist); }
        catch (RegexMatchTimeoutException) { return [new(title, artist)]; }   // fica o título como veio
    }

    static string Cut(string? s) => (s ?? "") is var t && t.Length > MaxName ? t[..MaxName].Trim() : t.Trim();

    static List<SongName> Guess(string title, string artist)
    {
        string who = artist;
        for (int i = 0; i < 2; i++) who = Channel.Replace(who, "").Trim() is { Length: > 0 } a ? a : who;
        string t = Brackets.Replace(title, m => Keep.IsMatch(m.Groups[1].Value) && !KeepNot.IsMatch(m.Groups[1].Value) ? m.Value
            : m.Index == 0 && m.Length < title.Length ? m.Groups[1].Value + " " : "").Trim();
        if (t.Length == 0) t = title;
        t = Regex.Replace(t, @"\s+[–—―‒]\s+|\s+-{2,}\s+", " - ", RegexOptions.None, Slack);

        var bars = t.Split(['|', '｜', '¦'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string main = bars.Length > 0 ? bars[0] : t;
        var parts = main.Split(" - ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        if (parts.Count == 0) parts.Add(main);
        // "Música - Ao Vivo", "Música - Remastered 2011": o fim não é o nome. Já em "Oasis - Live Forever" ele é.
        for (int i = parts.Count - 1; i > 0; i--)
            if (Decoration(parts[i]) && !(i == 1 && Alike(parts[0], who))) parts.RemoveAt(i);
        if (parts.Count == 1) main = parts[0];

        var all = new List<SongName>();
        void Add(string name, string by)
        {
            name = Tail.Replace(Feat.Replace(name, ""), "").Trim(' ', '"', '“', '”', '-', '.');
            by = Feat.Replace(by, "").Trim(' ', '-');
            if (name.Length == 0 || all.Any(x => Fold(x.Title) == Fold(name) && Fold(x.Artist) == Fold(by))) return;
            all.Add(new(name, by));
        }
        if (parts.Count == 1)
        {
            if (Quoted.Match(main) is { Success: true } q && (who.Length == 0 || Alike(q.Groups[1].Value, who))) Add(q.Groups[2].Value, q.Groups[1].Value);
            // "Artista Música", sem traço, no canal do próprio artista.
            if (who.Length >= 4 && main.Length > who.Length + 2 && main.StartsWith(who + " ", StringComparison.OrdinalIgnoreCase)) Add(main[(who.Length + 1)..], who);
            Add(main, who);
            if (bars.Length > 1 && !Decoration(bars[1]) && !Alike(bars[1], who)) Add(main, bars[1]);
        }
        else
        {
            bool first = who.Length == 0 || Alike(parts[0], who), second = !first && Alike(parts[1], who);
            if (second) Add(parts[0], parts[1]);
            else
            {
                Add(parts[1], parts[0]);
                if (!first) { Add(parts[0], who); Add(parts[0], parts[1]); }
            }
        }
        // Vários artistas no mesmo campo: o serviço costuma cadastrar só o primeiro.
        foreach (var x in all.ToArray())
            if (Names(x.Artist) is [{ Length: > 1 } lead, _, ..]) Add(x.Title, lead);
        if (all.Count == 0) all.Add(new(title, who));
        return all.Count > MaxReadings ? all[..MaxReadings] : all;
    }

    static bool Decoration(string part)
    {
        var words = Fold(part).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return true;
        if (words[0] is "remaster" or "remastered" or "dvd" || words is ["ao", "vivo", ..] or ["en", "vivo", ..] or ["live", "at" or "from" or "in", ..]
            || words is ["video" or "clipe" or "audio", "oficial" or "official", ..]) return true;
        return words.All(w => Extra.Contains(w) || w.All(char.IsDigit) && w.Length == 4) && words.Any(w => !w.All(char.IsDigit));
    }

    // ---------------- conferência ----------------

    /// <summary>
    /// O que a busca devolveu é mesmo esta música? Letra de outra música é pior que nenhuma, então o título e o artista precisam bater.
    /// </summary>
    public bool Fits(string? title, string? artist)
    {
        try
        {
            string mine = Cut(Title), other = Cut(title);
            if (!Parts(mine).SetEquals(Parts(other))) return false;
            return Artist.Length > 0 && Alike(Artist, Cut(artist)) && (SameTitle(Base(mine), Base(other)) || SameTitle(Fold(mine), Fold(other)));
        }
        catch (RegexMatchTimeoutException) { return false; }
    }

    static string Base(string s)
    {
        string b = Part.Replace(Feat.Replace(Brackets.Replace(s, ""), ""), "");
        int dash = b.IndexOf(" - ", StringComparison.Ordinal);
        if (dash > 0 && Decoration(b[(dash + 3)..])) b = b[..dash];
        return Fold(b) is { Length: > 0 } f ? f : Fold(s);
    }

    /// <summary>"Parte 2" e "Pt. II" são outra letra.</summary>
    static HashSet<string> Parts(string s) => Part.Matches(s).Select(m => m.Groups[1].Value.ToLowerInvariant() switch
        { "i" => "1", "ii" => "2", "iii" => "3", "iv" => "4", "v" => "5", var n => n.TrimStart('0') }).Where(n => n != "1").ToHashSet();

    static bool SameTitle(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return false;
        string x = a.Replace(" ", ""), y = b.Replace(" ", "");
        if (x == y) return true;
        int longest = Math.Max(x.Length, y.Length);
        // Erro de digitação só vale em título comprido: "Amor" e "Amar" são músicas diferentes. Número diferente também.
        if (longest < 8 || new string(x.Where(char.IsDigit).ToArray()) != new string(y.Where(char.IsDigit).ToArray())) return false;
        return Distance(x, y) <= longest / 8;
    }

    /// <summary>Mesmo artista: um dos nomes de um lado é o do outro ("Jorge e Mateus" e "Jorge &amp; Mateus", "MatuêVEVO" e "Matuê").</summary>
    internal static bool Alike(string? a, string? b)
    {
        string x = Fold(a), y = Fold(b);
        if (x.Length == 0 || y.Length == 0) return false;
        if (Near(x, y)) return true;
        var left = Names(a); var right = Names(b);
        return left.Any(l => right.Any(r => Near(Fold(l), Fold(r))));
    }

    static bool Near(string x, string y)
    {
        if (x.Length == 0 || y.Length == 0) return false;
        string p = x.Replace(" ", ""), q = y.Replace(" ", "");
        if (p == q) return true;
        if (p.Length > q.Length) (x, y, p, q) = (y, x, q, p);
        if (p.Length < 4) return false;
        // Nome dentro do outro, por palavras inteiras ("Charlie Brown Jr" em "Charlie Brown Jr Oficial"), ou quase todo ele.
        return p.Length * 2 >= q.Length && (" " + y + " ").Contains(" " + x + " ", StringComparison.Ordinal)
            || p.Length * 10 >= q.Length * 7 && q.Contains(p, StringComparison.Ordinal)
            || p.Length >= 8 && Distance(p, q) <= 1;
    }

    static string[] Names(string? artist) => Regex.Split(artist ?? "", @"\s*[,;/&]\s*|\s+(?:e|and|x|y|com|feat\.?|ft\.?)\s+", RegexOptions.IgnoreCase, Slack)
        .Select(n => n.Trim()).Where(n => n.Length > 0).ToArray();

    /// <summary>Sem acento, sem pontuação, em minúsculas, com "&amp;" lido como "e". Letra de outro alfabeto fica.</summary>
    internal static string Fold(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var b = new StringBuilder(s.Length);
        bool gap = false;
        string plain;
        try { plain = s.Normalize(NormalizationForm.FormD); }
        catch (ArgumentException) { return ""; }                       // metade de um par: não é nome de música
        foreach (char c in plain)
        {
            var kind = CharUnicodeInfo.GetUnicodeCategory(c);
            if (kind == UnicodeCategory.NonSpacingMark || c is '\'' or '’' or '.') continue;
            if (char.IsLetterOrDigit(c)) { if (gap && b.Length > 0) b.Append(' '); gap = false; b.Append(char.ToLowerInvariant(c)); }
            else if (c == '&') { if (b.Length > 0) b.Append(' '); b.Append('e'); gap = true; }
            else gap = true;
        }
        return b.ToString();
    }

    static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            int diagonal = row[0]; row[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int up = row[j];
                row[j] = Math.Min(Math.Min(row[j], row[j - 1]) + 1, diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                diagonal = up;
            }
        }
        return row[^1];
    }
}
