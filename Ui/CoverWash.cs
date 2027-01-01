using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TzOrbity;

/// <summary>
/// Fundo da página Mídia: a capa preenche a ilha inteira, nítida no meio e derretendo num desfoque até a beirada.
/// Sai pronta num bitmap só, para o desenho não precisar de OpacityMask nem de BlurEffect a cada quadro.
/// </summary>
static class CoverWash
{
    /// <param name="inset">Distância da beirada em que o desfoque já é total, em pixels.</param>
    /// <param name="melt">Largura da passagem do desfoque para a imagem nítida, em pixels.</param>
    internal static BitmapSource Make(BitmapSource cover, int w, int h, double inset, double melt, double radius)
    {
        var sharp = Fill(cover, w, h);
        int stride = w * 4;
        var a = new byte[stride * h];
        sharp.CopyPixels(a, stride, 0);
        var soft = GlassBlur.BoxBlur(sharp, radius, h, 1.2);
        // O desfoque volta menor quando o raio é grande: estica para casar com a imagem nítida.
        if (soft.PixelWidth != w || soft.PixelHeight != h)
            soft = Exact(new TransformedBitmap(soft, new ScaleTransform((double)w / soft.PixelWidth, (double)h / soft.PixelHeight)), w, h);
        var b = new byte[stride * h];
        soft.CopyPixels(b, stride, 0);

        for (int y = 0; y < h; y++)
        {
            double dy = Math.Max(0, inset + melt - Math.Min(y, h - 1 - y));
            for (int x = 0; x < w; x++)
            {
                double dx = Math.Max(0, inset + melt - Math.Min(x, w - 1 - x));
                double t = Math.Clamp(Math.Sqrt(dx * dx + dy * dy) / melt, 0, 1);
                int mix = (int)(t * t * (3 - 2 * t) * 256), p = y * stride + x * 4;
                for (int c = 0; c < 3; c++) a[p + c] = (byte)(a[p + c] + ((b[p + c] - a[p + c]) * mix >> 8));
                a[p + 3] = 255;
            }
        }
        var done = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, a, stride);
        done.Freeze();
        return done;
    }

    /// <summary>Corta pelo meio e ajusta à medida, como o UniformToFill.</summary>
    static BitmapSource Fill(BitmapSource cover, int w, int h)
    {
        double k = Math.Max((double)w / cover.PixelWidth, (double)h / cover.PixelHeight);
        int cw = Math.Clamp((int)Math.Round(w / k), 1, cover.PixelWidth), ch = Math.Clamp((int)Math.Round(h / k), 1, cover.PixelHeight);
        var cut = new CroppedBitmap(cover, new Int32Rect((cover.PixelWidth - cw) / 2, (cover.PixelHeight - ch) / 2, cw, ch));
        return Exact(new TransformedBitmap(new FormatConvertedBitmap(cut, PixelFormats.Bgr32, null, 0),
            new ScaleTransform((double)w / cw, (double)h / ch)), w, h);
    }

    /// <summary>A escala do WPF pode errar um pixel no arredondamento: repete a última linha ou coluna.</summary>
    static BitmapSource Exact(BitmapSource src, int w, int h)
    {
        int sw = src.PixelWidth, sh = src.PixelHeight;
        if (sw == w && sh == h) return src;
        var from = new byte[sw * 4 * sh];
        src.CopyPixels(from, sw * 4, 0);
        var to = new byte[w * 4 * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                Buffer.BlockCopy(from, (Math.Min(y, sh - 1) * sw + Math.Min(x, sw - 1)) * 4, to, (y * w + x) * 4, 4);
        return BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, to, w * 4);
    }
}
