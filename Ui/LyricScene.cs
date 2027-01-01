namespace TzOrbity;

/// <summary>
/// Um verso pronto para a tela: as palavras já viraram imagem, em linhas da mesma largura. Montar custa milissegundos por palavra, e
/// por isso acontece fora do fio da tela, um verso à frente; em cena só mudam posição e opacidade.
/// </summary>
internal sealed class LyricScene
{
    /// <summary>Uma letra acesa: o pedaço da tira (de 0 a 1) e o lugar dela no bloco.</summary>
    internal readonly record struct Letter(Rect Cell, Rect At);

    internal sealed record Word(LyricWord Beat, Rect Box, Rect Ink, BitmapSource Ghost, BitmapSource Lit, Letter[] Letters)
    {
        internal void Draw(DrawingContext dc, int letter, Vector by = default)
        {
            var brush = new ImageBrush(Lit) { Viewbox = Letters[letter].Cell, Stretch = Stretch.Fill };
            brush.Freeze();
            dc.DrawRectangle(brush, null, Rect.Offset(Letters[letter].At, by));
        }
    }

    internal LyricTake Take = null!;
    internal Word[] Words = [];
    internal Size Block;
    internal BitmapSource? Blur;
    /// <summary>Folga da imagem fora de foco em volta do bloco.</summary>
    internal double BlurPad;

    const double Body = 100;
    static readonly Typeface Big = new(K.Font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    static readonly Typeface Small = new(K.Font, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);

    static FormattedText Text(string s, bool upper, double body) =>
        new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, upper ? Big : Small, body, Brushes.White, 1);

    internal static string Cased(string s, bool upper) => upper ? s.ToUpperInvariant() : s.ToLowerInvariant();

    /// <summary>Uma linha do bloco: de que palavra até que palavra, a caixa e o corpo da letra.</summary>
    internal readonly record struct Row(int From, int To, bool Upper, double Size, double Width);

    /// <summary>
    /// As linhas do verso, uma em maiúsculas e outra em minúsculas, cada uma esticada até a largura do bloco. Escolhe a divisão em que a
    /// menor letra fica maior. <paramref name="wide"/>: largura de uma palavra com corpo 1; <paramref name="high"/>: altura de linha.
    /// </summary>
    internal static Row[] Rows(int words, Func<int, bool, double> wide, bool firstUpper, Size room, double most, double gap = .27, double high = 1.06)
    {
        Row[]? best = null;
        double score = -1;
        for (int n = 1; n <= Math.Min(5, words); n++)
        {
            var cuts = Even(words, i => (wide(i, true) + wide(i, false)) / 2 + gap, n);
            var unit = new double[n];
            for (int r = 0; r < n; r++)
                for (int i = cuts[r]; i < cuts[r + 1]; i++) unit[r] += wide(i, (r % 2 == 0) == firstUpper) + (i > cuts[r] ? gap : 0);
            var size = unit.Select(u => Math.Min(most, room.Width / Math.Max(.01, u))).ToArray();
            // Uma palavra sozinha não fica dez vezes maior que a linha de baixo: ela para antes da borda.
            double low = size.Min();
            for (int r = 0; r < n; r++) size[r] = Math.Min(size[r], low * 1.45);
            double tall = size.Sum() * high, fit = Math.Min(1, room.Height / tall);
            double points = low * fit * (1 + .06 * n);
            if (points <= score) continue;
            score = points;
            best = Enumerable.Range(0, n).Select(r => new Row(cuts[r], cuts[r + 1], (r % 2 == 0) == firstUpper, size[r] * fit, unit[r] * size[r] * fit)).ToArray();
        }
        return best ?? [];
    }

    /// <summary>Divide em <paramref name="parts"/> pedaços seguidos, com o maior deles o menor possível.</summary>
    static int[] Even(int n, Func<int, double> weight, int parts)
    {
        var sum = new double[n + 1];
        for (int i = 0; i < n; i++) sum[i + 1] = sum[i] + weight(i);
        var cost = new double[parts + 1, n + 1];
        var from = new int[parts + 1, n + 1];
        for (int j = 0; j <= n; j++) cost[0, j] = j == 0 ? 0 : double.PositiveInfinity;
        for (int k = 1; k <= parts; k++)
            for (int j = 0; j <= n; j++)
            {
                cost[k, j] = double.PositiveInfinity;
                for (int a = k - 1; a < j; a++)
                {
                    double w = sum[j] - sum[a], c = cost[k - 1, a] + w * w;
                    if (c < cost[k, j]) (cost[k, j], from[k, j]) = (c, a);
                }
            }
        var cuts = new int[parts + 1];
        cuts[parts] = n;
        for (int k = parts; k > 0; k--) cuts[k - 1] = from[k, cuts[k]];
        return cuts;
    }

    static T Cold<T>(T f) where T : Freezable { f.Freeze(); return f; }
    static Pen Line(byte alpha, double width) => Cold(new Pen(Cold(new SolidColorBrush(Color.FromArgb(alpha, 255, 255, 255))), width) { LineJoin = PenLineJoin.Round });

    // A folha de desenho é uma por fio e só cresce: criar uma por palavra enchia a memória e travava a tela para limpá-la.
    [ThreadStatic] static RenderTargetBitmap? _sheet;

    internal static BitmapSource Paint(double w, double h, double scale, Action<DrawingContext> draw)
    {
        int wide = Math.Clamp((int)Math.Ceiling(w * scale), 1, 16000), high = Math.Clamp((int)Math.Ceiling(h * scale), 1, 8000);
        var visual = new DrawingVisual { Transform = new ScaleTransform(scale, scale) };
        using (var dc = visual.RenderOpen()) draw(dc);
        if (_sheet == null || _sheet.PixelWidth < wide || _sheet.PixelHeight < high)
            _sheet = new RenderTargetBitmap(Math.Max(wide, _sheet?.PixelWidth ?? 0), Math.Max(high, _sheet?.PixelHeight ?? 0), 96, 96, PixelFormats.Pbgra32);
        else _sheet.Clear();
        _sheet.Render(visual);
        // Em pixels próprios: a folha é reaproveitada, e uma imagem comum atravessa de um fio para outro.
        var image = new WriteableBitmap(wide, high, 96 * scale, 96 * scale, PixelFormats.Pbgra32, null);
        image.Lock();
        try
        {
            var all = new Int32Rect(0, 0, wide, high);
            _sheet.CopyPixels(all, image.BackBuffer, image.BackBufferStride * high, image.BackBufferStride);
            image.AddDirtyRect(all);
        }
        finally { image.Unlock(); }
        return Cold(image);
    }

    /// <summary>Acabou a letra: a folha pode ir embora.</summary>
    internal static void Forget() => _sheet = null;

    /// <summary>Letra por letra só onde cada uma tem o seu lugar. Escritas que se ligam, e emojis, entram como uma peça só.</summary>
    static bool Loose(string s) => s.All(c => c < 0x590 || c is >= '\u1E00' and < '\u2100' or >= '\u3040' and <= '\u9FFF' or >= '\uAC00' and <= '\uD7A3');

    internal static LyricScene Build(LyricTake take, Size stage, double scale)
    {
        var words = take.Words;
        double foot = Math.Min(176, stage.Height * .3), top = stage.Height * .1;
        var room = new Size(stage.Width * .655, Math.Max(40, stage.Height - foot - top));
        var unit = new Dictionary<(int, bool), double>();
        double Wide(int i, bool upper)
        {
            if (!unit.TryGetValue((i, upper), out double w)) unit[(i, upper)] = w = Text(Cased(words[i].Text, upper), upper, Body).WidthIncludingTrailingWhitespace / Body;
            return w;
        }
        var rows = Rows(words.Length, Wide, LyricBeat.Hash(take.Index, 7, take.Text) % 2 == 0, room, Math.Min(stage.Height * .27, 420));
        var list = new Word[words.Length];
        double y = 0, widest = 0;
        foreach (var row in rows)
        {
            double x = 0;
            for (int i = row.From; i < row.To; i++)
            {
                list[i] = Draw(words[i], Cased(words[i].Text, row.Upper), row, new Point(x, y), scale);
                x += list[i].Box.Width + .27 * row.Size;
            }
            widest = Math.Max(widest, row.Width);
            y += row.Size * 1.06;
        }
        var scene = new LyricScene { Take = take, Words = list, Block = new Size(Math.Max(1, widest), Math.Max(1, y)) };
        scene.Soften();
        return scene;
    }

    static Word Draw(LyricWord beat, string text, Row row, Point at, double scale)
    {
        double s = row.Size;
        var ft = Text(text, row.Upper, s);
        double wide = ft.WidthIncludingTrailingWhitespace, high = ft.Height, pad = Math.Ceiling(s * .16) + 3;
        // A linha é mais justa que a altura da fonte: o que sobra em cima e embaixo se divide.
        var box = new Rect(at.X, at.Y + (s * 1.06 - high) / 2, Math.Max(1, wide), high);
        double line = Math.Max(1, s * .009), h = high + 2 * pad;
        var shape = Cold(ft.BuildGeometry(new Point(pad, pad)));
        var ghost = Paint(wide + 2 * pad, h, scale, dc => dc.DrawGeometry(Cold(new SolidColorBrush(Color.FromArgb(9, 255, 255, 255))), Line(46, line), shape));
        // Vidro: mais claro nas pontas, transparente no meio, contorno fino e aceso, e um resto de luz em volta.
        var glass = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, pad + high * .2), EndPoint = new Point(s * .12, pad + high * .84) };
        glass.GradientStops.Add(new GradientStop(Color.FromArgb(172, 255, 255, 255), 0));
        glass.GradientStops.Add(new GradientStop(Color.FromArgb(98, 255, 255, 255), .55));
        glass.GradientStops.Add(new GradientStop(Color.FromArgb(140, 255, 255, 255), 1));
        glass.Freeze();

        // Cada letra tem o seu quadro inteiro numa tira, com folga: cortar a palavra pronta deixaria um pedaço da vizinha junto.
        var parts = Parts(text);
        var wides = parts.Select(p => Text(p.Text, row.Upper, s).WidthIncludingTrailingWhitespace).ToArray();
        double strip = wides.Sum(w => Math.Ceiling(w + 2 * pad));
        var letters = new Letter[parts.Length];
        var cuts = new (Geometry Shape, double X)[parts.Length];
        double x = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            double w = Math.Ceiling(wides[i] + 2 * pad);
            // O fim do trecho menos a própria letra: assim entra o ajuste entre pares, como no texto corrido.
            double from = Text(text[..(parts[i].At + parts[i].Text.Length)], row.Upper, s).WidthIncludingTrailingWhitespace - wides[i];
            letters[i] = new Letter(new Rect(x / strip, 0, w / strip, 1), new Rect(box.X - pad + from, box.Y - pad, w, h));
            cuts[i] = (Cold(Text(parts[i].Text, row.Upper, s).BuildGeometry(new Point(pad, pad))), x);
            x += w;
        }
        void Each(DrawingContext dc, Action<Geometry> draw)
        {
            foreach (var (one, left) in cuts) { dc.PushTransform(new TranslateTransform(left, 0)); draw(one); dc.Pop(); }
        }
        double small = Math.Min(1, 40 / s);
        var halo = Blurred(Paint(strip, h, small, dc => Each(dc, g => dc.DrawGeometry(Cold(new SolidColorBrush(Color.FromArgb(80, 255, 255, 255))), null, g))), 2);
        var lit = Paint(strip, h, scale, dc =>
        {
            dc.DrawImage(halo, new Rect(0, 0, halo.PixelWidth / small, halo.PixelHeight / small));
            Each(dc, g => dc.DrawGeometry(glass, Line(222, line * 1.2), g));
        });
        return new Word(beat, box, new Rect(box.X - pad, box.Y - pad, wide + 2 * pad, h), ghost, lit, letters);
    }

    static (string Text, int At)[] Parts(string text)
    {
        var marks = Loose(text) ? StringInfo.ParseCombiningCharacters(text) : [];
        if (marks.Length is < 2 or > 24) return [(text, 0)];
        return marks.Select((m, i) => (text[m..(i + 1 < marks.Length ? marks[i + 1] : text.Length)], m)).ToArray();
    }

    /// <summary>O bloco inteiro fora de foco, para a borda da tela. Pequeno: ampliado, o desfoque é o mesmo.</summary>
    void Soften()
    {
        double part = Math.Min(1, 420 / Block.Width);
        BlurPad = Block.Height * .1 + 24;
        double w = Block.Width + 2 * BlurPad, h = Block.Height + 2 * BlurPad;
        var sharp = Paint(w, h, part, dc =>
        {
            foreach (var word in Words) for (int i = 0; i < word.Letters.Length; i++) word.Draw(dc, i, new Vector(BlurPad, BlurPad));
        });
        int radius = Math.Max(1, (int)Math.Round(Block.Width * part * .009));
        Blur = Blurred(sharp, radius);
    }

    /// <summary>Três médias seguidas: na prática, um desfoque suave.</summary>
    internal static BitmapSource Blurred(BitmapSource source, int radius)
    {
        int w = source.PixelWidth, h = source.PixelHeight, stride = w * 4;
        var a = new byte[stride * h];
        source.CopyPixels(a, stride, 0);
        var b = new byte[a.Length];
        for (int pass = 0; pass < 3; pass++) { Pass(a, b, w, h, 4, stride, radius); Pass(b, a, h, w, stride, 4, radius); }
        return Cold(BitmapSource.Create(w, h, source.DpiX, source.DpiY, PixelFormats.Pbgra32, null, a, stride));

        static void Pass(byte[] from, byte[] to, int along, int across, int step, int jump, int r)
        {
            int span = 2 * r + 1;
            for (int line = 0; line < across; line++)
                for (int c = 0; c < 4; c++)
                {
                    int at = line * jump + c, sum = 0;
                    for (int i = -r; i <= r; i++) sum += i < 0 || i >= along ? 0 : from[at + i * step];
                    for (int i = 0; i < along; i++)
                    {
                        to[at + i * step] = (byte)(sum / span);
                        if (i - r >= 0) sum -= from[at + (i - r) * step];
                        if (i + r + 1 < along) sum += from[at + (i + r + 1) * step];
                    }
                }
        }
    }
}
