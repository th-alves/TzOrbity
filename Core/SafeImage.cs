namespace TzOrbity;

/// <summary>
/// Imagem que veio de fora (um download, a capa de um site, a foto de um aviso, um backup). Poucos bytes podem abrir gigantes na
/// memória, e por dois caminhos: pontos demais no arquivo, ou uma tira de 2 pontos de largura e milhares de altura, que
/// "abrir com 120 de largura" esticaria até milhões. O tamanho é lido no cabeçalho, antes de abrir.
/// </summary>
internal static class SafeImage
{
    internal const long Most = 100_000_000;

    /// <summary>A imagem com o lado maior em até <paramref name="edge"/> pontos; menor que isso, fica como é.</summary>
    /// <exception cref="NotSupportedException">Grande demais para abrir.</exception>
    internal static BitmapImage Open(Stream data, int edge, bool plain = false)
    {
        long start = data.Position;
        var (width, height) = Size(data);
        data.Position = start;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        if (plain) image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        if (Math.Max(width, height) > edge)
        {
            if (width >= height) image.DecodePixelWidth = edge;
            else image.DecodePixelHeight = edge;
        }
        image.StreamSource = data;
        image.EndInit();
        image.Freeze();
        return image;
    }

    internal static BitmapImage Open(byte[] bytes, int edge, bool plain = false)
    {
        using var data = new MemoryStream(bytes, false);
        return Open(data, edge, plain);
    }

    /// <summary>O tamanho, sem abrir a imagem.</summary>
    /// <param name="all">Conta todos os quadros, para quem vai abrir todos (um .ico traz vários).</param>
    /// <exception cref="NotSupportedException">Grande demais para abrir.</exception>
    internal static (int Width, int Height) Size(Stream data, bool all = false)
    {
        var frames = BitmapDecoder.Create(data, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames;
        if (frames.Take(all ? int.MaxValue : 1).Sum(f => (long)f.PixelWidth * f.PixelHeight) > Most) throw new NotSupportedException("imagem grande demais");
        return (frames[0].PixelWidth, frames[0].PixelHeight);
    }
}
