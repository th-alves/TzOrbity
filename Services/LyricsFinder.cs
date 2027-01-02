using System.Net;
using System.Text;

namespace TzOrbity;

/// <summary>O que a busca achou. <paramref name="Kind"/>: synced, plain, instrumental ou none.</summary>
/// <param name="Text">Letra em LRC (com o tempo de cada palavra, quando há) ou o texto corrido.</param>
/// <param name="Duration">Duração da gravação de onde a letra veio; 0 quando o serviço não diz.</param>
/// <param name="Sure">Falso quando um dos serviços falhou: vale agora, mas não se guarda como resposta final.</param>
/// <param name="More">O LRCMux respondeu a esta busca (com a letra ou dizendo que não tem).</param>
internal sealed record FoundLyrics(string Kind, string Text, double Duration, bool Sure, bool More);

/// <summary>
/// Procura a letra em dois serviços gratuitos e sem chave: o LRCMux (lrcmux.dev), que junta várias fontes e traz o tempo de cada palavra,
/// e o LRCLIB (lrclib.net), aberto e mantido pela comunidade. O LRCMux só entra com o sim da pessoa. Um cobre a falta do outro.
/// </summary>
internal sealed class LyricsFinder : IDisposable
{
    /// <summary>Até aqui a gravação é a mesma e a letra acompanha; além disso ela sairia fora do tempo.</summary>
    internal const double Tolerance = 8;
    const double Good = 3;                          // tão perto que não vale procurar outra
    static readonly TimeSpan Total = TimeSpan.FromSeconds(16);
    readonly HttpClient _http;
#if !LOJA
    readonly Source _mux = new("LRCMux", TimeSpan.FromMinutes(3));
#endif
    readonly Source _lib = new("LRCLIB", TimeSpan.FromSeconds(30));

    internal LyricsFinder(HttpMessageHandler? handler = null)
    {
        _http = handler == null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(8);
        _http.MaxResponseContentBufferSize = 2 << 20;
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("TzOrbity/4 (app pessoal para Windows)");
    }

    public void Dispose() => _http.Dispose();

    /// <summary>Serviço que falhou descansa um pouco: sem isso, cada música esperaria por ele de novo.</summary>
    sealed class Source(string name, TimeSpan rest)
    {
        long _until;
        internal bool Failed;
        internal bool Resting => Environment.TickCount64 < Volatile.Read(ref _until);
        internal void Fail(string why, TimeSpan? wait = null)
        {
            Failed = true;
            var pause = wait is { } w && w > rest ? w : rest;
            Volatile.Write(ref _until, Environment.TickCount64 + (long)Math.Min(pause.TotalMilliseconds, 3_600_000));
            Log.Write($"letra: {name} {why}");
        }
    }

    sealed record Hit(string Kind, string Text, double Duration);

    /// <summary>Nulo quando nenhum serviço respondeu.</summary>
    internal async Task<FoundLyrics?> Find(IReadOnlyList<SongName> songs, string album, double dur, bool more, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(Total);
        _lib.Failed = false;
#if LOJA
        more = false;
        const bool muxFailed = false;
#else
        _mux.Failed = false;
        bool muxFailed = false;
#endif
        Hit? best = null;
        bool Enough() => best is { Kind: "synced" } b && Gap(b.Duration, dur) <= Good || best?.Kind == "instrumental";
        void Take(Hit? hit) { if (hit != null && (best == null || Rank(hit, dur) < Rank(best, dur))) best = hit; }

        bool late = false;
        try
        {
#if !LOJA
            if (more) foreach (var song in songs.Take(3)) { if (Enough() || best?.Kind == "plain") break; Take(await AskMux(song, dur, limit.Token)); }
#endif
            if (!Enough()) Take(await AskLibExact(songs[0], album, dur, limit.Token));
            foreach (var song in songs) { if (Enough()) break; Take(await AskLib(song, dur, $"track_name={Esc(song.Title)}&artist_name={Esc(song.Artist)}", limit.Token)); }
            // A busca geral aceita o artista e o título em qualquer campo do cadastro.
            if (!Enough() && songs[0].Artist.Length > 0) Take(await AskLib(songs[0], dur, "q=" + Esc(songs[0].Artist + " " + songs[0].Title), limit.Token));
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { late = true; }     // o tempo total acabou: vale o que já veio
#if !LOJA
        muxFailed = _mux.Failed;
#endif
        bool heard = more && !muxFailed && !late;
        bool sure = !late && !_lib.Failed && !(more && muxFailed);
        if (best != null)
        {
            // Outra gravação da mesma música: a letra serve para ler, mas o tempo dela não acompanha o som.
            if (best.Kind == "synced" && Gap(best.Duration, dur) > Tolerance) best = new Hit("plain", LyricsService.StripTimes(best.Text), best.Duration);
            return new(best.Kind, best.Text, best.Duration, sure || best.Kind is "synced" or "instrumental", heard);
        }
        return late || _lib.Failed && (!more || muxFailed) ? null : new("none", "", 0, sure, heard);
    }

    static double Gap(double found, double dur) => dur > 0 && found > 0 ? Math.Abs(found - dur) : 0;

    /// <summary>Sincronizada na duração certa, depois instrumental, texto, e por último a sincronizada de outra gravação.</summary>
    static double Rank(Hit h, double dur) => h.Kind switch
    {
        "synced" when Gap(h.Duration, dur) <= Tolerance => Gap(h.Duration, dur),
        "instrumental" => 20,
        "plain" => 30,
        _ => 40
    };

    static string Esc(string s) => Uri.EscapeDataString(s);

    /// <summary>Texto da resposta, ou nulo se não há a música. Falha do serviço o põe para descansar.</summary>
    async Task<string?> Get(Source source, string url, CancellationToken token)
    {
        if (source.Resting) { source.Failed = true; return null; }
        try
        {
            using var answer = await _http.GetAsync(url, token);
            if (answer.IsSuccessStatusCode) return await answer.Content.ReadAsStringAsync(token);
            // 400 e 404: o serviço está de pé e só não tem (ou não aceita) este nome.
            if (answer.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity) return null;
            var after = answer.Headers.RetryAfter;
            source.Fail(((int)answer.StatusCode).ToString(CultureInfo.InvariantCulture), after?.Delta ?? (after?.Date is { } at ? at - DateTimeOffset.UtcNow : null));
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { source.Fail("demorou"); }
        catch (HttpRequestException e) { source.Fail(e.HttpRequestError.ToString()); }
        return null;
    }

    static T? Read<T>(string? json) where T : class
    {
        if (json == null) return null;
        try { return JsonSerializer.Deserialize<T>(json, Json); }
        catch (JsonException) { return null; }
    }
    static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    // ---------------- LRCLIB ----------------
    sealed class Lib
    {
        public string? TrackName { get; set; } public string? ArtistName { get; set; } public double? Duration { get; set; }
        public bool Instrumental { get; set; } public string? PlainLyrics { get; set; } public string? SyncedLyrics { get; set; }
    }

    async Task<Hit?> AskLibExact(SongName song, string album, double dur, CancellationToken token)
    {
        if (dur < 1 || song.Artist.Length == 0) return null;
        string q = $"track_name={Esc(song.Title)}&artist_name={Esc(song.Artist)}&duration={(int)Math.Round(dur)}" + (album.Length > 0 ? "&album_name=" + Esc(album) : "");
        return Read<Lib>(await Get(_lib, "https://lrclib.net/api/get?" + q, token)) is { } one ? Pick([one], song, dur) : null;
    }

    async Task<Hit?> AskLib(SongName song, double dur, string query, CancellationToken token) =>
        song.Artist.Length > 0 && Read<List<Lib>>(await Get(_lib, "https://lrclib.net/api/search?" + query, token)) is { } list ? Pick(list, song, dur) : null;

    static Hit? Pick(List<Lib> list, SongName song, double dur) => list.Where(x => x != null && song.Fits(x.TrackName, x.ArtistName))
        .Select(x => !string.IsNullOrWhiteSpace(x.SyncedLyrics) ? new Hit("synced", x.SyncedLyrics!, x.Duration ?? 0)
            : !string.IsNullOrWhiteSpace(x.PlainLyrics) ? new Hit("plain", x.PlainLyrics!, x.Duration ?? 0)
            : x.Instrumental && Gap(x.Duration ?? 0, dur) <= Tolerance ? new Hit("instrumental", "", x.Duration ?? 0) : null)
        .OfType<Hit>().OrderBy(h => Rank(h, dur)).FirstOrDefault();

#if !LOJA
    // ---------------- LRCMux ----------------
    sealed class Mux { public MuxTrack? Track { get; set; } public MuxMeta? Meta { get; set; } public List<MuxLine>? Lines { get; set; } }
    sealed class MuxTrack { public string? Title { get; set; } public string? Artist { get; set; } public double? Duration { get; set; } }
    sealed class MuxMeta { public string? Level { get; set; } public bool Instrumental { get; set; } }
    sealed class MuxLine { public string? Text { get; set; } public double? Start { get; set; } public double? End { get; set; } public List<MuxLine>? Words { get; set; } }

    async Task<Hit?> AskMux(SongName song, double dur, CancellationToken token)
    {
        if (song.Artist.Length == 0) return null;
        string q = $"title={Esc(song.Title)}&artist={Esc(song.Artist)}" + (dur >= 1 ? "&duration=" + (int)Math.Round(dur) : "");
        if (Read<Mux>(await Get(_mux, "https://api.lrcmux.dev/get?" + q, token)) is not { Track: { } track, Meta: { } meta } found || !song.Fits(track.Title, track.Artist)) return null;
        double length = track.Duration ?? 0;
        if (meta.Instrumental) return Gap(length, dur) <= Tolerance ? new Hit("instrumental", "", length) : null;
        var lines = (found.Lines ?? []).Where(l => l != null).Take(2000).ToList();
        if (!lines.Any(l => !string.IsNullOrWhiteSpace(l.Text))) return null;
        return meta.Level is "word" or "line" ? new Hit("synced", ToLrc(lines), length) : new Hit("plain", string.Join("\n", lines.Select(l => Flat(l.Text))), length);
    }

    /// <summary>Uma linha é uma linha: quebra e controle no meio dela virariam outra, sem tempo.</summary>
    static string Flat(string? s)
    {
        s ??= "";
        if (s.Length > 600) s = s[..600];
        return s.Any(char.IsControl) ? new string(s.Select(c => char.IsControl(c) ? ' ' : c).ToArray()) : s;
    }

    static string At(double ms)
    {
        long m = (long)Math.Clamp(double.IsFinite(ms) ? ms : 0, 0, 5_900_000);
        return $"{m / 60000:00}:{m / 1000 % 60:00}.{m % 1000:000}";
    }

    /// <summary>LRC com o tempo de cada palavra entre &lt; &gt;, o mesmo formato que o LRCLIB e outros programas usam.</summary>
    static string ToLrc(List<MuxLine> lines)
    {
        var b = new StringBuilder();
        double last = 0;
        foreach (var l in lines)
        {
            double start = l.Start ?? last;
            b.Append('[').Append(At(start)).Append(']');
            var words = l.Words?.Where(w => w is { Start: not null } && !string.IsNullOrEmpty(w.Text)).Take(200).ToList();
            if (words is { Count: > 0 } && words.All(w => !w.Text!.Contains('<')))
            {
                foreach (var w in words) b.Append('<').Append(At(w.Start!.Value)).Append('>').Append(Flat(w.Text));
                if (words[^1].End is { } end) b.Append('<').Append(At(end)).Append('>');
            }
            else b.Append(Flat(l.Text));
            b.Append('\n');
            last = l.End ?? start;
        }
        return b.ToString();
    }
#endif
}
