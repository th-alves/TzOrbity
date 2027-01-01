namespace TzOrbity;

/// <summary>
/// As fotos de quem está na chamada, do endereço público de fotos do Discord. Ficam só na memória. Sem foto, a tela mostra a inicial
/// e nada é pedido à internet.
/// </summary>
internal static class DiscordFaces
{
    const int Kept = 512;       // acima da maior sala: esvaziar com todos à vista faria buscar tudo de novo, sem fim
#pragma warning disable CA5399 // consultar a revogação atrasaria a foto, e isto é só uma foto
    static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 1 << 20 };
#pragma warning restore CA5399
    static readonly Dictionary<string, ImageSource?> Known = new();     // vazio = a caminho, ou não veio

    /// <summary>Uma foto chegou. Vem na interface.</summary>
    public static event Action? Arrived;

    /// <summary>O endereço da foto; vazio = sem foto ou com um código que não parece um.</summary>
    internal static Uri? Address(string id, string code)
    {
        string plain = code.StartsWith("a_", StringComparison.Ordinal) ? code[2..] : code;
        return id.Length is >= 5 and <= 22 && id.All(char.IsAsciiDigit) && plain.Length == 32 && plain.All(char.IsAsciiHexDigit)
            ? new Uri($"https://cdn.discordapp.com/avatars/{id}/{code}.png?size=128") : null;
    }

    /// <summary>A foto, se já veio. Na primeira vez, manda buscar. Só na interface.</summary>
    public static ImageSource? Of(CallPerson p)
    {
        string key = p.Id + "/" + p.Avatar;
        if (Known.TryGetValue(key, out var image)) return image;
        if (Address(p.Id, p.Avatar) is not { } address) return null;
        if (Known.Count >= Kept) Known.Clear();
        Known[key] = null;
        _ = LoadAsync(key, address);
        return null;
    }

    static async Task LoadAsync(string key, Uri address)
    {
        try
        {
            var image = await Task.Run(async () => ToastPhoto.Decode(await Http.GetByteArrayAsync(address)));
            Known[key] = image;
            Arrived?.Invoke();
        }
        catch (Exception e)
        {
            Log.Write($"discord: uma foto não veio ({e.GetType().Name})");     // o endereço identifica a pessoa: não vai para o registro
            await Task.Delay(TimeSpan.FromMinutes(2));
            Known.Remove(key);
        }
    }

    /// <summary>Fotos de mentira, para as capturas.</summary>
    internal static void Put(CallPerson p, ImageSource image) => Known[p.Id + "/" + p.Avatar] = image;
}
