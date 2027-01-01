using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace TzOrbity;

public enum LyricsState { Idle, Loading, Synced, Plain, Instrumental, NotFound, Error }

public sealed record LyricLine(double Time, string Text)
{
    /// <summary>Tempo real de cada palavra, uma para cada palavra do texto. Nulo quando a letra só marca as linhas.</summary>
    public IReadOnlyList<LyricWord>? Words { get; init; }
}

/// <summary>
/// Letra da música que toca. A busca está em <see cref="LyricsFinder"/>.
/// Só busca quando a página de Mídia pede (e se a opção estiver ligada). Resultados ficam em cache em disco.
/// </summary>
public sealed class LyricsService
{
    static readonly Lazy<LyricsFinder> Finder = new(() => new());

    static string CacheDir => Path.Combine(Settings.DataDir, "lyrics");
    string _key = "";
    double _dur, _found;                    // a duração usada no pedido e a da gravação achada
    bool _more;                             // o pedido incluiu o LRCMux
    int _again;
    long _failed;                           // quando a última busca falhou
    readonly object _requestGate = new();
    CancellationTokenSource? _request;
    bool _watchingSettings;
    volatile bool _stopped;

    public LyricsState State { get; private set; } = LyricsState.Idle;
    public IReadOnlyList<LyricLine> Lines { get; private set; } = Array.Empty<LyricLine>();
    public string Plain { get; private set; } = "";
    public string ForTitle { get; private set; } = "";
    public event Action? Changed;

    /// <summary>Letra de ensaio, para conferir as telas sem consultar a rede.</summary>
    internal void Fixture(LyricsState state, IReadOnlyList<LyricLine>? lines = null) { Fixed = true; Set(state, lines?.ToList(), "", ""); }
    internal bool Fixed { get; private set; }

    /// <summary>Pede a letra da faixa. Chamadas repetidas para a mesma faixa não refazem a busca.</summary>
    public void Request(string title, string artist, string album, double durationSec)
    {
        if (_stopped) return;
        if (!_watchingSettings) { Settings.Changed += OnSettings; _watchingSettings = true; }
        if (!Enabled || string.IsNullOrWhiteSpace(title)) { ResetRequest(); return; }
        // O player avisa dezenas de vezes da mesma faixa: ler o nome de novo só quando ele muda.
        var asked = (title, artist);
        if (_asked != asked) { _asked = asked; _songs = SongName.Readings(title, artist); }
        string key = (_songs[0].Title + "|" + _songs[0].Artist).ToLowerInvariant();
        bool more = Settings.Current.LyricsMoreOn;
        // O player avisa várias vezes por minuto: sem internet, a tela não fica trocando "Buscando" por "Sem conexão" a cada aviso.
        if (key == _key && State == LyricsState.Error && Environment.TickCount64 - _failed < 30_000) return;
        if (key == _key && State != LyricsState.Error && more == _more)
        {
            // O tempo da faixa chega depois do nome, e antes dele vale o da anterior. Se mudou, a resposta era para outra duração.
            if (!Shifted(State, _dur, _found, durationSec) || _again >= 4) return;
            _again++;
        }
        else if (key != _key) _again = 0;
        CancelRequest();
        (_key, _dur, _found, _more, ForTitle) = (key, durationSec, 0, more, title);
        bool ready = TryCache(key, durationSec, more, out var cached, out bool better);
        if (ready) Apply(cached!);
        if (ready && !better) return;
        if (!ready && !Searchable(durationSec)) { Apply(new Cached { Kind = "none" }); return; }
        var songs = _songs;
        var request = new CancellationTokenSource();
        lock (_requestGate) _request = request;
        if (!ready) Set(LyricsState.Loading, null, "", "");
        _ = Task.Run(() => Fetch(request, key, songs, album ?? "", durationSec, more, ready));
    }

    /// <summary>Acima de uma hora é show ou filme: o serviço recusa a busca, e a ilha dizia que estava sem conexão.</summary>
    internal static bool Searchable(double durationSec) => durationSec <= 3600;

    (string, string) _asked;
    IReadOnlyList<SongName> _songs = [];

    /// <summary>A duração agora conhecida pede outra busca?</summary>
    internal static bool Shifted(LyricsState state, double asked, double found, double now) =>
        now > 0 && Math.Abs(now - asked) > 3 && !(state == LyricsState.Synced && (found <= 0 || Math.Abs(now - found) <= LyricsFinder.Tolerance));

    bool Enabled => !_stopped && !Settings.Ephemeral && Settings.Current.LyricsOn;

    void OnSettings() { if (!Enabled) ResetRequest(); }

    void ResetRequest()
    {
        CancelRequest();
        _key = ForTitle = "";
        if (State != LyricsState.Idle) Set(LyricsState.Idle, null, "", "");
    }

    void CancelRequest()
    {
        lock (_requestGate)
        {
            _request?.Cancel();
            _request = null;
        }
    }

    public void Stop()
    {
        _stopped = true;
        if (_watchingSettings) Settings.Changed -= OnSettings;
        _watchingSettings = false;
        CancelRequest();
    }

    /// <summary>Índice da linha atual para a posição dada (−1 antes da primeira).</summary>
    public int IndexAt(double pos)
    {
        var l = Lines;
        int lo = 0, hi = l.Count - 1, r = -1;
        while (lo <= hi) { int m = (lo + hi) / 2; if (l[m].Time <= pos) { r = m; lo = m + 1; } else hi = m - 1; }
        return r;
    }

    // ---------------- busca ----------------
    async Task Fetch(CancellationTokenSource request, string key, IReadOnlyList<SongName> songs, string album, double dur, bool more, bool shown)
    {
        var token = request.Token;
        try
        {
            // Quem pula faixas não gera uma busca por faixa, e a duração certa tem tempo de chegar.
            await Task.Delay(400, token);
            var found = await Finder.Value.Find(songs, album, dur, more, token);
            token.ThrowIfCancellationRequested();
            // A letra guardada já está na tela: só sai se veio uma sincronizada da busca completa.
            if (shown && found is not { Kind: "synced", More: true }) return;
            if (found == null) { await PublishAsync(request, () => Set(LyricsState.Error, null, "", "")); return; }
            var res = new Cached { Kind = found.Kind, Text = found.Text, Duration = found.Duration, Asked = dur, More = found.More, V = Format };
            if (found.Sure) SaveCache(request, key, res);
            await PublishAsync(request, () => Apply(res));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e)
        {
            if (token.IsCancellationRequested || !Enabled) return;
            Log.Write("letra: " + e.GetType().Name);
            if (shown) return;
            await PublishAsync(request, () => Set(LyricsState.Error, null, "", ""));
        }
        finally
        {
            lock (_requestGate)
            {
                if (ReferenceEquals(_request, request)) _request = null;
                request.Dispose();
            }
        }
    }

    async Task PublishAsync(CancellationTokenSource request, Action publish)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownStarted) return;
        try
        {
            await dispatcher.InvokeAsync(() =>
            {
                if (!request.IsCancellationRequested && Enabled) publish();
            }, DispatcherPriority.Normal, request.Token);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested || dispatcher.HasShutdownStarted) { }
        catch (Exception e) { Log.Write(e); }
    }

    static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    void Apply(Cached c)
    {
        _found = c.Duration;
        switch (c.Kind)
        {
            case "synced": { var l = ParseLrc(c.Text ?? ""); if (l.Count > 0) Set(LyricsState.Synced, l, "", ""); else Set(LyricsState.Plain, null, StripTimes(c.Text ?? ""), ""); break; }
            case "plain": Set(LyricsState.Plain, null, c.Text ?? "", ""); break;
            case "instrumental": Set(LyricsState.Instrumental, null, "", ""); break;
            default: Set(LyricsState.NotFound, null, "", ""); break;
        }
    }

    void Set(LyricsState s, List<LyricLine>? lines, string plain, string _)
    {
        if (s == LyricsState.Error) _failed = Environment.TickCount64;
        State = s; Lines = lines ?? (IReadOnlyList<LyricLine>)Array.Empty<LyricLine>(); Plain = plain;
        Changed?.Invoke();
    }

    // ---------------- LRC ----------------
    static readonly Regex Stamp = new(@"\[(\d{1,3}):(\d{2})(?:[.:](\d{1,3}))?\]", RegexOptions.Compiled);
    static readonly Regex Offset = new(@"^\[offset:\s*([+-]?\d+)\]", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Tempo de uma palavra dentro da linha: "&lt;00:12.30&gt;".</summary>
    static readonly Regex Mark = new(@"<(\d{1,3}):(\d{2})(?:[.:](\d{1,3}))?>", RegexOptions.Compiled);

    static double Seconds(Match m)
    {
        double t = Number(m.Groups[1].Value) * 60 + Number(m.Groups[2].Value);
        if (m.Groups[3].Success) { var f = m.Groups[3].Value; t += Number(f) / Math.Pow(10, f.Length); }
        return t;
    }

    public static List<LyricLine> ParseLrc(string lrc)
    {
        var res = new List<LyricLine>();
        double off = 0;
        foreach (var raw in lrc.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            var om = Offset.Match(line);
            if (om.Success) { off = Number(om.Groups[1].Value) / 1000.0; continue; }
            var ms = Stamp.Matches(line);
            if (ms.Count == 0) continue;
            string body = Stamp.Replace(line, "").Trim(), text = LyricBeat.Normalize(Mark.Replace(body, ""));
            foreach (Match m in ms)
            {
                double t = Math.Max(0, Seconds(m) - off);
                res.Add(new LyricLine(t, text) { Words = ms.Count == 1 ? WordsOf(body, text, t, off) : null });
            }
        }
        return res.OrderBy(x => x.Time).ToList();
    }

    /// <summary>
    /// Uma marca pode valer para uma sílaba: a palavra começa na marca da sua primeira letra e acaba onde a seguinte começa.
    /// Tempo que volta para trás não serve: a linha fica com a estimativa.
    /// </summary>
    static LyricWord[]? WordsOf(string body, string text, double line, double off)
    {
        var marks = Mark.Matches(body);
        if (marks.Count == 0 || text.Length == 0) return null;
        var starts = new List<double>(); var words = new List<string>();
        var word = new StringBuilder();
        double at = line, last = 0;
        void Close() { if (word.Length > 0) { words.Add(word.ToString()); word.Clear(); } }
        for (int i = 0, from = 0; i <= marks.Count; i++)
        {
            int to = i < marks.Count ? marks[i].Index : body.Length;
            foreach (char c in body.AsSpan(from, to - from))
            {
                if (char.IsWhiteSpace(c)) { Close(); continue; }
                if (word.Length == 0) starts.Add(at);
                word.Append(c);
            }
            if (i == marks.Count) break;
            at = Math.Max(0, Seconds(marks[i]) - off);
            if (at < last) return null;
            last = at;
            from = marks[i].Index + marks[i].Length;
        }
        Close();
        if (words.Count == 0 || starts[0] < line - 1 || starts[0] > line + 10 || string.Join(' ', words) != text) return null;
        // A marca do fim, quando existe, vem depois da última palavra.
        double end = last > starts[^1] ? last : starts[^1] + .4;
        return words.Select((w, i) => new LyricWord(w, starts[i], i + 1 < starts.Count ? starts[i + 1] : end)).ToArray();
    }

    // A letra vem da internet: um número grande demais não pode derrubar a leitura.
    static double Number(string digits) => double.TryParse(digits, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out double n) ? n : 0;

    internal static string StripTimes(string s) => string.Join("\n", s.Replace("\r", "").Split('\n').Select(l => Mark.Replace(Stamp.Replace(l, ""), "").Trim()));

    /// <summary>Faixa e artista por trás do título de um vídeo.</summary>
    public static (string title, string artist) Clean(string title, string artist) => SongName.Clean(title, artist);

    // ---------------- cache em disco ----------------
    const int Format = 2;                   // o que foi guardado pela busca antiga não vale: ela deixava passar muita letra
    sealed class Cached
    {
        public string Kind { get; set; } = "none"; public string? Text { get; set; }
        public double Duration { get; set; } public double Asked { get; set; } public bool More { get; set; } public int V { get; set; }
    }

#pragma warning disable CA5350 // só o nome do arquivo de cache; trocar o hash perderia as letras já guardadas
    static string CachePath(string key) => Path.Combine(CacheDir, Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key)))[..16] + ".json");
#pragma warning restore CA5350

    static bool TryCache(string key, double dur, bool more, out Cached? c, out bool better)
    {
        c = null; better = false;
        try
        {
            var p = CachePath(key);
            if (!File.Exists(p)) return false;
            c = JsonSerializer.Deserialize<Cached>(File.ReadAllText(p), Json);
            better = c != null && Better(c.Kind, c.More, more);
            return c != null && c.V == Format && Fresh(c.Kind, c.Duration, c.Asked, c.More, (DateTime.Now - File.GetLastWriteTime(p)).TotalDays, dur, more);
        }
        catch { return false; }
    }

    /// <summary>
    /// O guardado ainda responde? "Não achou" vale 3 dias e o texto sem tempo, 14 (a letra pode ser cadastrada depois), e só para a
    /// duração e os serviços daquela busca.
    /// </summary>
    internal static bool Fresh(string kind, double found, double asked, bool hadMore, double days, double dur, bool more)
    {
        if (kind == "synced") return dur <= 0 || found <= 0 || Math.Abs(found - dur) <= LyricsFinder.Tolerance;
        return days <= (kind == "none" ? 3 : 14) && (hadMore || !more) && (dur <= 0 || Math.Abs(asked - dur) <= 3);
    }

    /// <summary>Guardada sem o LRCMux (desligado ou fora do ar): serve já, e uma busca por trás pode trazer o tempo das palavras.</summary>
    internal static bool Better(string kind, bool hadMore, bool more) => kind == "synced" && more && !hadMore;

    void SaveCache(CancellationTokenSource request, string key, Cached c)
    {
        try
        {
            lock (Settings.WriteGate)
            lock (_requestGate)
            {
                // Cancelamento e fechamento não podem recriar o cache de uma busca obsoleta.
                if (!Enabled || request.IsCancellationRequested || !ReferenceEquals(_request, request)) return;
                Directory.CreateDirectory(CacheDir);
                File.WriteAllText(CachePath(key), JsonSerializer.Serialize(c));
            }
        }
        catch (Exception e) { Log.Write(e); }
    }
}
