using System.Text;

namespace TzOrbity;

/// <summary>
/// Como a ilha consegue a permissão para falar com o Discord. É a única parte que depende do método: trocar o StreamKit por outro
/// (um aplicativo próprio, por exemplo) é escrever outra classe destas e mudar uma linha em <see cref="DiscordService"/>.
/// </summary>
internal interface IDiscordAuth
{
    /// <summary>O número público do aplicativo que se apresenta ao Discord.</summary>
    string ClientId { get; }
    IReadOnlyList<string> Scopes { get; }
    /// <summary>Troca o código que o Discord deu, depois do sim da pessoa, pela chave de acesso.</summary>
    Task<string> ExchangeAsync(string code, CancellationToken stop);
}

/// <summary>
/// O StreamKit é a ferramenta do próprio Discord para transmissões. O número dele é público e o site dele faz a troca do código. O
/// Discord não promete isso a outros programas: se um dia parar, esta classe é o que se troca. A chave não se renova sozinha.
/// </summary>
internal sealed class StreamKitAuth : IDiscordAuth
{
    const string Exchange = "https://streamkit.discord.com/overlay/token";
    readonly HttpClient _http;

    public StreamKitAuth() : this(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { }     // redirecionar levaria o código a outro endereço
    internal StreamKitAuth(HttpMessageHandler handler)
    {
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 64 << 10 };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
    }

    public string ClientId => "207646673902501888";
    public IReadOnlyList<string> Scopes { get; } = ["rpc", "rpc.voice.read", "rpc.voice.write"];

    public async Task<string> ExchangeAsync(string code, CancellationToken stop)
    {
        using var body = new StringContent(JsonSerializer.Serialize(new Dictionary<string, string> { ["code"] = code }), Encoding.UTF8, "application/json");
        using var response = await _http.PostAsync(Exchange, body, stop).ConfigureAwait(false);
        // O corpo pode repetir o código ou a chave: no erro fica só o número.
        if (!response.IsSuccessStatusCode) throw new DiscordAuthException($"a troca do código respondeu {(int)response.StatusCode}");
        try
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(stop).ConfigureAwait(false));
            if (DiscordCall.Text(json.RootElement, "access_token") is { Length: > 0 } token) return token;
        }
        catch (JsonException) { }
        throw new DiscordAuthException("a troca do código não trouxe a chave");
    }
}

/// <summary>O método de ligação não funcionou. O texto vai para o registro: nunca leva código nem chave.</summary>
internal sealed class DiscordAuthException(string message) : Exception(message);

/// <summary>
/// O que a ilha guarda da ligação: a chave de acesso e se o microfone foi silenciado por aqui. Cifrado pelo Windows (DPAPI) em
/// discord.bin, fora dos ajustes e dos backups.
/// </summary>
internal sealed class DiscordVault(string? file = null)
{
    public const string FileName = TzOrbity.Settings.CallKey;
    readonly string _file = file ?? Path.Combine(TzOrbity.Settings.DataDir, FileName);
    readonly object _gate = new();
    sealed record Kept(string Token, bool MutedHere);
    Kept? _kept;

    Kept Now
    {
        get
        {
            lock (_gate)
            {
                if (_kept != null) return _kept;
                try
                {
                    if (File.Exists(_file)) _kept = JsonSerializer.Deserialize<Kept>(Dpapi.Unprotect(File.ReadAllBytes(_file)));
                }
                catch (Exception e) { Log.Write("discord: a ligação guardada não abriu: " + e.GetType().Name); }
                return _kept ??= new("", false);
            }
        }
    }

    public string Token => Now.Token;
    /// <summary>A pessoa silenciou o microfone pela ilha e ainda não o reabriu. Sobrevive a uma queda, para avisar depois.</summary>
    public bool MutedHere => Now.MutedHere;

    public void Save(string token) => Write(k => k with { Token = token });
    public void Mark(bool muted) { if (Now.MutedHere != muted) Write(k => k with { MutedHere = muted }); }

    public void Clear()
    {
        lock (_gate)
        {
            _kept = new("", false);
            try { File.Delete(_file); File.Delete(_file + ".bak"); }
            catch (Exception e) { Log.Write("discord: não consegui apagar a ligação guardada: " + e.GetType().Name); }
        }
    }

    // Lê e grava na mesma trava: a marca do microfone não pode trazer de volta uma chave que acabou de ser apagada.
    void Write(Func<Kept, Kept> change)
    {
        lock (_gate)
        {
            var next = _kept = change(Now);
            if (next == new Kept("", false)) { Clear(); return; }
            try { AtomicFile.Write(_file, Dpapi.Protect(JsonSerializer.SerializeToUtf8Bytes(next))); }
            catch (Exception e) { Log.Write("discord: não consegui guardar a ligação: " + e.GetType().Name); }
        }
    }
}
