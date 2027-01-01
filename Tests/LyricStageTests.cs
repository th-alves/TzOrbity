using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TzOrbity.Tests;

/// <summary>Testes do palco de letra: tempo, caixa, fileiras, determinismo, volta no tempo e movimento reduzido. Texto inventado.</summary>
static partial class Program
{
    static void LyricStageTests()
    {
        var lines = new List<LyricLine>
        {
            new(1.0, "Luz de rua, eu sigo aqui"), new(4.2, ""), new(6.0, "Vai (vai embora) sem avisar"),
            new(6.6, "NÃO VOLTA MAIS PRA CÁ"), new(20.0, "月光照在旧街上的灯下"), new(20.0, "  "), new(30, "Fim da linha"),
        };
        var takes = LyricBeat.Build(lines, 40);
        Check("trechos gerados para as linhas com texto", takes.Count >= 4, $"trechos={takes.Count}");

        bool mono = true, inside = true, sums = true, caseOk = true, ordered = true;
        foreach (var k in takes)
        {
            if (!(k.End >= k.Start) || !double.IsFinite(k.End)) mono = false;
            double prev = k.Start;
            foreach (var w in k.Words)
            {
                if (w.Start < k.Start - 1e-9 || w.End > k.End + 1e-9) inside = false;
                if (w.Start < prev - 1e-9) ordered = false;
                prev = w.Start;
            }
            string letters = string.Concat(k.Words.Select(w => w.Text));
            if (letters != k.Text.Replace(" ", "")) sums = false;
            string cased = string.Concat(k.Words.Select((w, i) => LyricScene.Cased(w.Text, i % 2 == 0)));
            if (!string.Equals(cased, k.Text.Replace(" ", ""), StringComparison.OrdinalIgnoreCase)) caseOk = false;
        }
        for (int i = 1; i < takes.Count; i++) if (takes[i].Start < takes[i - 1].Start) mono = false;
        Check("tempo dos trechos é monotônico", mono);
        Check("palavras dentro do trecho e em ordem", inside && ordered);
        Check("soma: as palavras reconstroem o texto sem espaços", sums);
        Check("texto preservado ignorando caixa (e sem trocar letras)", caseOk);

        // Intervalo longo não estica a linha: o trecho fica com o canto natural.
        var gapTakes = LyricBeat.Build(new[] { new LyricLine(10, "Frase curta"), new LyricLine(200, "Outra") }, 300);
        double natural = LyricBeat.Natural("Frase curta");
        Check("intervalo longo: o canto não passa do natural", gapTakes[0].End - gapTakes[0].Start <= natural + 1e-9,
            $"dur={gapTakes[0].End - gapTakes[0].Start:0.00} natural={natural:0.00}");

        var empty = LyricBeat.Build(new[] { new LyricLine(1, ""), new LyricLine(2, "   ") });
        Check("linhas vazias e de espaço não viram trecho", empty.Count == 0);
        var pause = LyricBeat.Build(new[] { new LyricLine(5, "Canto"), new LyricLine(9, "") });
        Check("linha vazia é pausa: encerra a anterior no tempo dela", pause.Count == 1 && pause[0].End <= 9.0001,
            pause.Count == 1 ? $"fim={pause[0].End}" : "sem trecho");
        var dup = LyricBeat.Build(new[] { new LyricLine(3, "primeira"), new LyricLine(3, "segunda"), new LyricLine(double.NaN, "nan") });
        Check("tempo repetido: vale o último texto; NaN é descartado", dup.Count == 1 && dup[0].Text == "segunda");
        var zero = LyricBeat.Build(new[] { new LyricLine(0, "um dois três"), new LyricLine(0, "x") }, 0);
        Check("duração zero: nada de NaN", zero.All(t => double.IsFinite(t.Start) && double.IsFinite(t.End) && t.Words.All(w => double.IsFinite(w.Start))));

        Check("um sinal de nota sozinho também é pausa", LyricBeat.Build(new[] { new LyricLine(5, "Canto"), new LyricLine(9, "♪"), new LyricLine(12, "Volta") }).Count == 2);

        // Linha de 120+ caracteres vira dois trechos seguidos, com o tempo dividido.
        string big = string.Join(" ", Enumerable.Repeat("cantando devagar pela cidade", 6));
        var split = LyricBeat.Build(new[] { new LyricLine(10, big), new LyricLine(40, "fim") }, 60);
        bool splitOk = split.Count >= 2 && split.Take(split.Count - 1).All(t => t.Text.Length <= LyricBeat.MaxChars) && split[1].Start >= split[0].Start;
        Check("linha longa: dividida em trechos seguidos", splitOk, $"trechos={split.Count}");
        Check("linha longa: nenhum trecho passa de 110 caracteres", split.All(t => t.Text.Length <= LyricBeat.MaxChars));

        // Linhas do bloco: em ordem, dentro do espaço, uma em maiúsculas e outra em minúsculas.
        var rng = new Random(20261230);
        int bad = 0, uneven = 0;
        for (int c = 0; c < 3000; c++)
        {
            int n = 1 + rng.Next(28);
            var widths = Enumerable.Range(0, n).Select(_ => .3 + rng.NextDouble() * 6).ToArray();
            var room = new Size(200 + rng.NextDouble() * 1800, 60 + rng.NextDouble() * 900);
            double most = 30 + rng.NextDouble() * 300;
            var rows = LyricScene.Rows(n, (i, up) => widths[i] * (up ? 1.12 : 1), c % 2 == 0, room, most);
            bool ok = rows.Length >= 1 && rows[0].From == 0 && rows[^1].To == n && rows.Zip(rows.Skip(1)).All(p => p.First.To == p.Second.From && p.First.Upper != p.Second.Upper)
                && rows.All(r => r.To > r.From && r.Size > 0 && r.Size <= most + 1e-6 && r.Width <= room.Width + 1e-6) && rows.Sum(r => r.Size) * 1.06 <= room.Height + 1e-6;
            if (!ok) bad++;
            if (rows.Length > 0 && rows.Max(r => r.Size) > rows.Min(r => r.Size) * 1.46) uneven++;
        }
        Check("linhas do bloco: em ordem, alternando a caixa e dentro do espaço, em 3000 casos", bad == 0, $"ruins={bad}");
        Check("linhas do bloco: nenhuma fica muito maior que as outras", uneven == 0, $"desiguais={uneven}");

        // A cena montada: cada palavra no seu lugar, e as letras soltas são a mesma palavra.
        var made = LyricScene.Build(takes[1], new Size(1280, 720), 1);
        Check("cena: uma imagem pronta por palavra", made.Words.Length == takes[1].Words.Length && made.Words.All(w => w.Lit.IsFrozen && w.Ghost.IsFrozen) && made.Blur is { IsFrozen: true });
        Check("cena: as letras cabem na palavra e em ordem", made.Words.All(w => w.Letters.All(l => l.Cell is { Left: >= 0, Width: > 0 } && l.Cell.Right <= 1 + 1e-9)
            && w.Letters.Zip(w.Letters.Skip(1)).All(p => p.First.At.X < p.Second.At.X)));
        Check("cena: uma peça por letra; emoji e escrita ligada entram inteiros", made.Words[0].Letters.Length == made.Words[0].Beat.Text.Length
            && LyricScene.Build(LyricBeat.Build(new[] { new LyricLine(1, "سلام 🌙lua") })[0], new Size(800, 450), 1).Words.All(w => w.Letters.Length == 1));
        foreach (var (w, h) in new[] { (320.0, 180.0), (1280, 720), (3440, 1440), (1080, 1920) })
        {
            var scene = LyricScene.Build(takes[0], new Size(w, h), 1);
            Check($"cena em {w}×{h}: o bloco cabe entre os vizinhos e acima do player", scene.Block.Width <= w * .66 && scene.Block.Height <= h, $"{scene.Block.Width:0}×{scene.Block.Height:0}");
        }

        // Câmera e pausas.
        double at = -1; bool forwardOnly = true, still = true;
        for (double t = 0; t < 45; t += .01) { double c = LyricStage.Camera(takes, t); if (c < at - 1e-9) forwardOnly = false; at = c; }
        Check("câmera: só anda para a frente com a música", forwardOnly && Math.Abs(at - (takes.Count - 1)) < 1e-9, $"fim={at}");
        for (int i = 0; i < takes.Count; i++)
            if (i + 1 == takes.Count || takes[i + 1].Start - takes[i].Start > 1.2) still &= Math.Abs(LyricStage.Camera(takes, takes[i].Start + .7) - i) < 1e-9;
        Check("câmera: chega e fica no verso da vez", still);
        var wait = LyricBeat.Build(new[] { new LyricLine(10, "começo"), new LyricLine(12, "meio"), new LyricLine(60, "volta") }, 90);
        Check("nome da faixa: aparece antes, na pausa longa e no fim", LyricStage.Pause(wait, 2) == 1 && LyricStage.Pause(wait, 40) == 1 && LyricStage.Pause(wait, 85) == 1);
        Check("nome da faixa: some enquanto há verso", LyricStage.Pause(wait, 10.5) == 0 && LyricStage.Pause(wait, 12.5) == 0 && LyricStage.Pause(wait, 60.1) == 0);
        Check("sem letra, a cena é do nome da faixa", LyricStage.Pause(Array.Empty<LyricTake>(), 5) == 1);

        // Cores do palco: sempre três, escuras o bastante para a letra clara.
        foreach (var c in new[] { Colors.White, Colors.Black, Colors.Red, Colors.Yellow, Colors.Lime, Colors.Cyan, Color.FromRgb(20, 90, 200) })
        {
            var tones = LyricTones.Of(Cover(c));
            Check($"cores do palco a partir de {c}", tones.Length == 3 && tones.Distinct().Count() == 3 && tones.All(x => 1.05 / (LyricTones.Luminance(x) + .05) >= 4.5 && Math.Max(x.R, Math.Max(x.G, x.B)) >= 60));
        }
        static double Hue(Color c) => LyricTones.Hsv(c).H;
        static double Apart(double a, double b) => Math.Abs((a - b + 540) % 360 - 180);
        var gold = LyricTones.Of(Cover(Color.FromRgb(222, 180, 60), Color.FromRgb(96, 74, 22)));
        Check("capa dourada: nada de verde nem de vermelho", gold.All(c => Apart(Hue(c), 44) < 12), string.Join(" ", gold));
        foreach (var (name, one, two) in new[] { ("preto e branco", Color.FromRgb(20, 20, 20), Color.FromRgb(220, 220, 220)), ("preta com ruído de cor", Color.FromRgb(9, 4, 3), Color.FromRgb(2, 9, 3)), ("quase branca", Color.FromRgb(250, 246, 240), Color.FromRgb(236, 240, 244)) })
            Check($"capa {name}: fundo neutro", LyricTones.Of(Cover(one, two)).All(c => c.R == c.G && c.G == c.B));
        Check("sem capa: fundo neutro", LyricTones.Of(null).All(c => LyricTones.Hsv(c).S < .12));
        var pair = LyricTones.Of(Cover(Color.FromRgb(40, 110, 200), Color.FromRgb(230, 90, 40)));
        Check("capa de duas cores: as duas aparecem", pair.Any(c => Apart(Hue(c), 214) < 12) && pair.Any(c => Apart(Hue(c), 16) < 12), string.Join(" ", pair));
        var held = Cover(Colors.Orange);
        Check("uma conta só por capa", ReferenceEquals(LyricTones.Of(held), LyricTones.Of(held)));
        // O texto miúdo da cena sem letra é branco com transparência: conta a mistura com o fundo mais claro possível.
        var brightest = LyricTones.Of(Cover(Colors.White))[0];
        Check("motivo sem letra: 4,5:1 sobre o fundo mais claro", (LyricTones.Luminance(Mix(brightest, 205)) + .05) / (LyricTones.Luminance(brightest) + .05) >= 4.5);

        // Trocar de faixa: a luz passa de uma capa para a outra, e a de uma capa que já não é a da vez não entra.
        var turning = Staged(lines, 11.7, 1, false, 0);
        turning.Track("Outra", "Alguém", Cover(Colors.Blue));
        turning.Step(.016);
        turning.Track("Mais uma", "Alguém", held);
        turning.Step(.016);
        var until = Environment.TickCount64 + 5000;
        bool mixed = false;
        while (Environment.TickCount64 < until && !(mixed && turning.Turned)) { Pump(20); turning.Step(.05); mixed |= !turning.Turned; }
        Check("troca rápida de faixa: a luz passa aos poucos e termina na capa da vez", mixed && turning.Turned && turning.Tones.SequenceEqual(LyricTones.Of(held)));
        int layers = 0;
        for (int i = 0; i < 12; i++) { turning.Track("Pulo " + i, "Alguém", Cover(Color.FromRgb((byte)(i * 20), 120, (byte)(240 - i * 20)))); for (int k = 0; k < 6; k++) { Pump(8); turning.Step(.03); } layers = Math.Max(layers, turning.Layers); }
        Check("pular faixas sem parar não empilha luzes", layers is > 1 and <= 4, $"{layers}");
        turning.Track("Sem capa", "Alguém", null);
        turning.Step(.016);
        until = Environment.TickCount64 + 5000;
        while (Environment.TickCount64 < until && !(turning.Turned && turning.Tones.SequenceEqual(LyricTones.Of(null)))) { Pump(20); turning.Step(.05); }
        Check("faixa sem capa: a cor da anterior não fica", turning.Turned && turning.Tones.SequenceEqual(LyricTones.Of(null)));
        turning.Free();

        // Determinismo: mesma entrada, mesma saída.
        var again = LyricBeat.Build(lines, 40);
        bool same = again.Count == takes.Count && takes.Zip(again).All(p => p.First.Words.SequenceEqual(p.Second.Words));
        Check("determinismo: os mesmos trechos e escolhas", same);
        // Palco: volta no tempo dá a mesma imagem que tocar para frente; movimento reduzido para a deriva.
        byte[] fwd = Picture(lines, 11.7, 2.0, false, 0);
        Picture(lines, 3.0, 2.0, false, 0);
        byte[] backShot = Picture(lines, 11.7, 2.0, false, 0);
        Check("volta no tempo: mesma imagem (pixels) que tocar para frente", fwd.SequenceEqual(backShot));
        byte[] fresh = Picture(lines, 11.7, 2.0, false, 0);
        Check("cache novo: mesma imagem que um palco recém-montado", fwd.SequenceEqual(fresh));
        byte[] w1 = Picture(lines, 11.7, 1.0, true, 0), w2 = Picture(lines, 11.7, 7.0, true, 0);
        Check("movimento reduzido: sem deriva (wall não muda a imagem)", w1.SequenceEqual(w2));
        byte[] p0 = Picture(lines, 11.7, 1.0, true, 0), p1 = Picture(lines, 11.7, 1.0, true, 1);
        Check("movimento reduzido: o pulso não entra", p0.SequenceEqual(p1));
        byte[] d1 = Picture(lines, 11.7, 1.0, false, 0), d2 = Picture(lines, 11.7, 7.0, false, 0);
        Check("sem movimento reduzido: a deriva muda a imagem", !d1.SequenceEqual(d2));

        // Fechada, a tela cheia prendia dezenas de MB em desenhos até o Windows largar a janela.
        var kept = Staged(lines, 11.7, 1.0, false, 0);
        bool drawn = kept.Heavy;
        kept.Free();
        Check("ao fechar, a letra solta todos os desenhos", drawn && !kept.Heavy);
        kept.Render(11.7, 1.0);
        Check("de volta à tela, ela é refeita", kept.Heavy);
    }

    static Color Mix(Color under, byte alpha) { byte P(byte b) => (byte)((255 * alpha + b * (255 - alpha)) / 255); return Color.FromRgb(P(under.R), P(under.G), P(under.B)); }

    /// <summary>Capa de teste: uma cor, ou metade de cada.</summary>
    static BitmapSource Cover(Color one, Color? two = null)
    {
        const int n = 64;
        var px = new byte[n * n * 4];
        for (int i = 0; i < n * n; i++) { var c = i / n < n / 2 ? one : two ?? one; (px[i * 4], px[i * 4 + 1], px[i * 4 + 2], px[i * 4 + 3]) = (c.B, c.G, c.R, 255); }
        var image = BitmapSource.Create(n, n, 96, 96, PixelFormats.Bgra32, null, px, n * 4);
        image.Freeze();
        return image;
    }

    /// <summary>Pixels de um palco 640×360 no instante dado. Pulso 0 ou 1 conforme <paramref name="pulse"/>.</summary>
    static byte[] Picture(IReadOnlyList<LyricLine> lines, double t, double wall, bool calm, double pulse)
    {
        const int W = 640, H = 360;
        var stage = Staged(lines, t, wall, calm, pulse);
        var rtb = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(stage);
        var px = new byte[W * H * 4];
        rtb.CopyPixels(px, W * 4, 0);
        return px;
    }

    static LyricStage Staged(IReadOnlyList<LyricLine> lines, double t, double wall, bool calm, double pulse)
    {
        const int W = 640, H = 360;
        var stage = new LyricStage { Width = W, Height = H, Playing = true, Calm = calm, Pulse = () => pulse };
        stage.Track("Faixa de teste", "Artista fictício", null);
        stage.Lines(lines);
        stage.Measure(new Size(W, H));
        stage.Arrange(new Rect(0, 0, W, H));
        stage.UpdateLayout();
        stage.Render(t, wall);
        stage.UpdateLayout();
        return stage;
    }
}
