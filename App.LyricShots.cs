namespace TzOrbity;

/// <summary>Folhas do palco de letra (<c>--lyric-stage</c>): estados, quadros de uma troca e medição. Tudo offscreen, com texto inventado.</summary>
public partial class App
{
    const string SongTitle = "Noite de exemplo", SongArtist = "Banda Fictícia";

    static LyricLine[] Lines(params (double T, string S)[] l) => l.Select(x => new LyricLine(x.T, x.S)).ToArray();

    // Letra inventada (pt-BR e inglês): nenhuma música real.
    const string Long = "Pela janela do ônibus a cidade passa devagar e eu conto cada poste até a esquina onde você ainda espera sem saber que eu voltei";
    const string VeryLong = "Pela janela do ônibus a cidade passa devagar e eu conto cada poste até a esquina onde você ainda espera sem saber que eu voltei, " +
        "e o café esfriou na mesa da cozinha enquanto a chuva desenhava linhas tortas no vidro da sala, lembrando de nomes que a gente não disse em voz alta";

    /// <summary>Capa sintética (nunca arte real): fundo liso, cores de teste.</summary>
    static BitmapSource? SyntheticCover(string kind)
    {
        if (kind == "sem") return null;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            switch (kind)
            {
                // Retratos de capas comuns. As três primeiras têm uma cor só, com luz e sombra dela.
                case "dourada": Scene(dc, Color.FromRgb(222, 180, 60), Color.FromRgb(96, 74, 22), Color.FromRgb(240, 214, 130)); break;
                case "quente": Scene(dc, Color.FromRgb(232, 96, 40), Color.FromRgb(90, 22, 16), Color.FromRgb(250, 190, 90)); break;
                case "fria": Scene(dc, Color.FromRgb(40, 110, 200), Color.FromRgb(10, 26, 70), Color.FromRgb(120, 210, 230)); break;
                case "pb": Scene(dc, Color.FromRgb(120, 120, 120), Color.FromRgb(14, 14, 14), Color.FromRgb(225, 225, 225)); break;
                case "preta": Scene(dc, Color.FromRgb(9, 6, 5), Color.FromRgb(3, 5, 3), Color.FromRgb(20, 21, 19)); break;
                case "muito clara": Scene(dc, Color.FromRgb(250, 246, 240), Color.FromRgb(236, 240, 244), Color.FromRgb(255, 250, 235)); break;
                case "verde e rosa": Scene(dc, Color.FromRgb(60, 150, 90), Color.FromRgb(230, 90, 150), Color.FromRgb(70, 170, 110)); break;
                case "clara":
                    dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 256, 256));
                    dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(200, 200, 205)), null, new Point(128, 128), 70, 70);
                    break;
                case "colorida":
                    dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, 256, 256));
                    dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(255, 0, 170)), null, new Point(60, 70), 90, 90);
                    dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0, 220, 255)), null, new Point(200, 60), 80, 80);
                    dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(255, 230, 0)), null, new Point(150, 200), 90, 90);
                    break;
                default:   // vermelho à esquerda, dourado à direita: a paleta da referência, só como cor.
                    dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(190, 30, 28), Color.FromRgb(214, 160, 52), 0), null, new Rect(0, 0, 256, 256));
                    break;
            }
        }
        var rtb = new RenderTargetBitmap(256, 256, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    static void Scene(DrawingContext dc, Color ground, Color low, Color light)
    {
        dc.DrawRectangle(new LinearGradientBrush(ground, low, 70), null, new Rect(0, 0, 256, 256));
        dc.DrawEllipse(new SolidColorBrush(light), null, new Point(150, 96), 46, 46);
        dc.DrawRectangle(new SolidColorBrush(low), null, new Rect(40, 150, 90, 106));
    }

    /// <summary>Como a capa chega de verdade: comprimida, com o ruído de cor que isso deixa.</summary>
    static BitmapSource Jpeg(BitmapSource image)
    {
        var data = new MemoryStream();
        new JpegBitmapEncoder { QualityLevel = 70, Frames = { BitmapFrame.Create(image) } }.Save(data);
        data.Position = 0;
        var back = BitmapFrame.Create(data, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        back.Freeze();
        return back;
    }

    static readonly string[] CoverKinds = ["dourada", "quente", "fria", "pb", "preta", "muito clara", "verde e rosa", "sem"];

    /// <summary>O fundo que cada tipo de capa dá, com a capa no canto.</summary>
    static void RunCoverSheet(string dir)
    {
        const int W = 1920, H = 1080;
        var cells = new List<(BitmapSource, string)>();
        foreach (var kind in CoverKinds)
        {
            var cover = SyntheticCover(kind) is { } made ? Jpeg(made) : null;
            var scene = StageScene(W, H, 12.6, SongTitle, SongArtist, cover, Lines((10, "Luz de rua, eu sigo aqui"), (13.5, "Vai sem avisar")));
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen()) { dc.DrawImage(scene, new Rect(0, 0, W, H)); if (cover != null) dc.DrawImage(cover, new Rect(40, 40, 300, 300)); }
            var cell = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32); cell.Render(dv); cell.Freeze();
            cells.Add((cell, "capa " + kind));
            Console.WriteLine($"capa {kind}: " + string.Join(" ", LyricTones.Of(cover).Select(c => $"#{c.R:X2}{c.G:X2}{c.B:X2}")));
        }
        Shot.ContactSheet(cells, Path.Combine(dir, "letra-capas.png"), 620, 2, Colors.White);

        // Contraste medido nos pixels: o verso já cantado contra o mesmo ponto sem ele.
        static byte[] Px(BitmapSource b) { var c = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0); var px = new byte[c.PixelWidth * c.PixelHeight * 4]; c.CopyPixels(px, c.PixelWidth * 4, 0); return px; }
        foreach (var kind in CoverKinds)
        {
            var cover = SyntheticCover(kind) is { } made ? Jpeg(made) : null;
            byte[] with = Px(StageScene(W, H, 13, "", "", cover, Lines((10, "Luz de rua")))), bare = Px(StageScene(W, H, 13, "", "", cover, null));
            var all = new List<double>();
            for (int i = 0; i < with.Length; i += 4)
            {
                double a = LyricTones.Luminance(Color.FromRgb(with[i + 2], with[i + 1], with[i])), b = LyricTones.Luminance(Color.FromRgb(bare[i + 2], bare[i + 1], bare[i]));
                if (with[i + 1] - bare[i + 1] > 60) all.Add((a + .05) / (b + .05));
            }
            all.Sort();
            Console.WriteLine($"contraste {kind}: miolo mais fraco {all[all.Count / 20]:0.0}, mediana {all[all.Count / 2]:0.0}, contorno {all[all.Count * 98 / 100]:0.0}");
        }
    }

    /// <summary>Uma cena inteira: palco do tamanho pedido, já desenhado no instante <paramref name="t"/>.</summary>
    const string Sung = "[00:10.00]<00:10.00>Eu <00:10.30>vou <00:12.00>devagar <00:14.50>\n[00:12.90]<00:12.90>e <00:13.00>você <00:13.40>vem<00:14.00>";

    static BitmapSource StageScene(int w, int h, double t, string title, string artist, BitmapSource? cover, LyricLine[]? lines,
        string? note = null, bool calm = false, double scale = 1)
    {
        var stage = new LyricStage { Width = w, Height = h, Playing = true, Calm = calm };
        stage.Track(title, artist, cover);
        if (lines != null) stage.Lines(lines);
        if (note != null) stage.Note(title, note);
        stage.Measure(new Size(w, h));
        stage.Arrange(new Rect(0, 0, w, h));
        stage.UpdateLayout();
        stage.Render(t, 1.5);
        stage.UpdateLayout();
        return Shot.Rasterize(stage, w, h, scale);
    }

    /// <summary>Encaixa uma imagem de outra proporção num quadro 16:9 preto, para a folha ter células iguais.</summary>
    static BitmapSource Frame16x9(BitmapSource img)
    {
        const double FW = 1920, FH = 1080;
        double s = Math.Min(FW / img.PixelWidth, FH / img.PixelHeight);
        double dw = img.PixelWidth * s, dh = img.PixelHeight * s;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, FW, FH));
            dc.DrawImage(img, new Rect((FW - dw) / 2, (FH - dh) / 2, dw, dh));
        }
        var rtb = new RenderTargetBitmap((int)FW, (int)FH, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    static void SavePng(BitmapSource img, string path)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(img));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    async void RunLyricCost()
    {
        int code = 1;
        try
        {
            var covers = new[] { SyntheticCover("vermelha"), SyntheticCover("colorida") };
            var watch = Stopwatch.StartNew();
            var stage = new LyricStage { Playing = true, Clock = () => watch.Elapsed.TotalSeconds, Pulse = () => .5 + .5 * Math.Sin(watch.Elapsed.TotalSeconds * 6) };
            stage.Track(SongTitle, SongArtist, covers[0]);
            stage.Lines(Lines(Enumerable.Range(0, 30).Select(i => (i * 2.5, i % 2 == 0 ? "Luz de rua, eu sigo aqui" : "Vai (vai embora) sem avisar")).ToArray()));
            var win = new Window { Content = stage, Width = 1536, Height = 864, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize };
            win.Show();
            await Task.Delay(3000);
            async Task<double> Cost(int seconds, Action? each = null)
            {
                using var me = Process.GetCurrentProcess();
                var cpu = me.TotalProcessorTime; var wall = Stopwatch.StartNew();
                while (wall.Elapsed.TotalSeconds < seconds) { await Task.Delay(1500); each?.Invoke(); }
                me.Refresh();
                return (me.TotalProcessorTime - cpu).TotalSeconds / wall.Elapsed.TotalSeconds * 100;
            }
            int turn = 0;
            double calm = await Cost(9), busy = await Cost(6, () => stage.Track(SongTitle + ++turn, SongArtist, covers[turn % 2]));
            Console.WriteLine($"letra: {calm:0.0}% de um núcleo; trocando de faixa a cada 1,5 s: {busy:0.0}%");
            win.Close();
            code = 0;
        }
        catch (Exception ex) { Log.Write(ex); Console.WriteLine(ex); }
        ExitHarness(code);
    }

    static string RunLyricStageSheet(string dir, double scale)
    {
        Directory.CreateDirectory(dir);
        const int W = 1920, H = 1080;
        RunCoverSheet(dir);
        var cover = SyntheticCover("vermelha");
        var chorus = Lines((10, "Luz de rua, eu sigo aqui"), (13.5, "Vai (vai embora) sem avisar"), (17, "Café à meia-noite, açúcar e lua 🌙"));
        var states = new List<(BitmapSource, string)>
        {
            (StageScene(W, H, 10.8, SongTitle, SongArtist, cover, Lines((10, "Luz de rua"), (14, "Outra linha"))), "curta"),
            // Tempo real de cada palavra, com a segunda linha entrando antes de a primeira acabar.
            (StageScene(W, H, 11.6, SongTitle, SongArtist, cover, LyricsService.ParseLrc(Sung).ToArray()), "palavra a palavra"),
            (StageScene(W, H, 13.1, SongTitle, SongArtist, cover, LyricsService.ParseLrc(Sung).ToArray()), "palavra a palavra, linhas cruzadas"),
            (StageScene(W, H, 12.6, SongTitle, SongArtist, cover, Lines((10, "Eu sigo aqui")), null), "três palavras"),
            (StageScene(W, H, 11.6, SongTitle, SongArtist, cover, Lines((10, Long))), "longa"),
            (StageScene(W, H, 11.6, SongTitle, SongArtist, cover, Lines((10, VeryLong))), "muito longa (120+)"),
            (StageScene(W, H, 14.2, SongTitle, SongArtist, cover, chorus), "parênteses"),
            (StageScene(W, H, 18.4, SongTitle, SongArtist, cover, Lines((18, "Coração à toa, açúcar e lua 🌙"))), "acento e emoji"),
            (StageScene(W, H, 20.6, SongTitle, SongArtist, cover, Lines((20, "月光照在旧街上的灯下"))), "CJK"),
            (StageScene(W, H, 20.4, SongTitle, SongArtist, cover, Lines((20, "NÃO VOLTA MAIS PRA CÁ"))), "caixa-alta na fonte"),
            (StageScene(W, H, 9.7, SongTitle, SongArtist, cover, chorus), "primeira linha chegando"),
            (StageScene(W, H, 30, SongTitle, SongArtist, cover, Lines((10, "Primeira frase do refrão"), (48, "Segunda"))), "pausa longa"),
            (StageScene(W, H, 200, SongTitle, SongArtist, cover, chorus), "fim da música"),
            (StageScene(W, H, 12, SongTitle, SongArtist, cover, null, "Letra indisponível agora"), "nota"),
            (StageScene(W, H, 12, SongTitle, SongArtist, SyntheticCover("sem"), chorus), "sem capa"),
            (StageScene(W, H, 12.6, SongTitle, SongArtist, SyntheticCover("clara"), chorus), "capa clara"),
            (StageScene(W, H, 12.6, SongTitle, SongArtist, SyntheticCover("colorida"), chorus), "capa muito colorida"),
            (StageScene(W, H, 12.6, SongTitle, SongArtist, cover, chorus, calm: true), "movimento reduzido"),
            (Frame16x9(StageScene(560, 200, 12.6, SongTitle, SongArtist, cover, chorus)), "560×200"),
            (Frame16x9(StageScene(3440, 1440, 12.6, SongTitle, SongArtist, cover, chorus)), "3440×1440"),
        };
        var cells = states.Select(s => (s.Item1, s.Item2)).ToList();
        Shot.ContactSheet(cells, Path.Combine(dir, "letra-estados.png"), 480, 4, Colors.White);

        var fr = new List<(BitmapSource, string)>();
        var swap = Lines((10, "Primeira frase"), (11.2, "Segunda frase, outra cor"));
        for (int i = 0; i < 18; i++)
        {
            double t = 10.9 + i * 0.058;
            fr.Add((StageScene(W, H, t, SongTitle, SongArtist, cover, swap), $"{t:0.000} s"));
        }
        Shot.ContactSheet(fr, Path.Combine(dir, "letra-quadros.png"), 360, 6, Colors.White);

        SavePng(StageScene(W, H, 12.6, SongTitle, SongArtist, cover, chorus), Path.Combine(dir, "letra-tela-1.png"));
        SavePng(StageScene(W, H, 14.2, SongTitle, SongArtist, cover, chorus), Path.Combine(dir, "letra-tela-2.png"));

        // Medição: custo de montar um quadro e alocações por passo, 300 passos a 60 fps simulados.
        var stage = new LyricStage { Width = W, Height = H, Playing = true };
        stage.Track(SongTitle, SongArtist, cover);
        stage.Lines(chorus);
        stage.Measure(new Size(W, H)); stage.Arrange(new Rect(0, 0, W, H)); stage.UpdateLayout();
        double clockNow = 9.0;
        stage.Clock = () => clockNow;
        stage.Pulse = () => .5 + .5 * Math.Sin(clockNow * 6);
        stage.Render(clockNow, 0);
        var sw = Stopwatch.StartNew();
        long alloc0 = GC.GetAllocatedBytesForCurrentThread();
        int steps = 300;
        for (int i = 0; i < steps; i++) { clockNow += 1.0 / 60; stage.Step(1.0 / 60); }
        long alloc = GC.GetAllocatedBytesForCurrentThread() - alloc0;
        double ms = sw.Elapsed.TotalMilliseconds / steps;
        string perf = $"palco: {ms:0.000} ms por passo (média de {steps}), {alloc / (double)steps:0} bytes alocados por passo";
        File.WriteAllText(Path.Combine(dir, "letra-medida.txt"), perf + Environment.NewLine);
        return dir + " · " + perf;
    }
}
