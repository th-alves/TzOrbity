#if ORB_SKINS_LOCAL
using System.IO;
using System.Windows.Media.Imaging;
using static TzOrbity.OrbInk;

namespace TzOrbity;

// As skins festivas: cada uma é o corpo inteiro. As artes são recortadas em peças por tools/skins/recortar.cs, já sem os olhos
// pintados, e ficam em Assets/Skins; aqui cada skin diz quais peças usa, onde se apoiam, quanto balançam e onde ficam os olhos.

/// <summary>Uma peça recortada, com versões menores prontas: reduzir dez vezes de uma só vez deixaria o desenho serrilhado.</summary>
sealed class SkinArt
{
    static readonly Dictionary<string, SkinArt> Known = [];
    static readonly Dictionary<string, Rect> Places = Read();
    readonly BitmapSource[] _sizes;
    readonly double _dense;
    public Rect At { get; }

    static Stream Open(string file) => Application.GetResourceStream(new Uri("pack://application:,,,/TzOrbity;component/Assets/Skins/" + file)).Stream;

    static Dictionary<string, Rect> Read()
    {
        using var text = new StreamReader(Open("pecas.txt"));
        var all = new Dictionary<string, Rect>();
        while (text.ReadLine() is { } line)
            if (line.Split(' ') is [var name, var x, var y, var w, var h])
                all[name] = new Rect(N(x), N(y), N(w), N(h));
        return all;
        static double N(string s) => double.Parse(s, CultureInfo.InvariantCulture);
    }

    public static SkinArt Get(string name) => Known.TryGetValue(name, out var art) ? art : Known[name] = new SkinArt(name);

    SkinArt(string name)
    {
        At = Places[name];
        using var file = Open(name + ".png");
        BitmapSource b = Ice(new FormatConvertedBitmap(BitmapDecoder.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0], PixelFormats.Pbgra32, null, 0));
        _dense = b.PixelWidth / At.Width;
        var sizes = new List<BitmapSource> { b };
        while (sizes.Count < 5 && Math.Min(b.PixelWidth, b.PixelHeight) > 7) sizes.Add(b = Half(b));
        _sizes = [.. sizes];
    }

    static BitmapSource Half(BitmapSource b)
    {
        int w = b.PixelWidth, h = b.PixelHeight, nw = (w + 1) / 2, nh = (h + 1) / 2;
        byte[] from = new byte[w * h * 4], to = new byte[nw * nh * 4];
        b.CopyPixels(from, w * 4, 0);
        for (int y = 0; y < nh; y++)
            for (int x = 0; x < nw; x++)
                for (int c = 0; c < 4; c++)
                {
                    // Fora da imagem é transparente, para um lado ímpar não esticar a borda.
                    int P(int px, int py) => px < w && py < h ? from[(py * w + px) * 4 + c] : 0;
                    to[(y * nw + x) * 4 + c] = (byte)((P(2 * x, 2 * y) + P(2 * x + 1, 2 * y) + P(2 * x, 2 * y + 1) + P(2 * x + 1, 2 * y + 1) + 2) / 4);
                }
        return Ice(BitmapSource.Create(nw, nh, 96, 96, PixelFormats.Pbgra32, null, to, nw * 4));
    }

    /// <param name="scale">Pixels por unidade na tela.</param>
    public void Draw(DrawingContext dc, double scale)
    {
        int i = 0;
        while (i + 1 < _sizes.Length && _dense / (2 << i) >= scale) i++;
        var b = _sizes[i];
        double unit = (1 << i) / _dense;
        dc.DrawImage(b, new Rect(At.X, At.Y, b.PixelWidth * unit, b.PixelHeight * unit));
    }
}

/// <summary>Um valor preso por uma mola, que chega atrasado e balança.</summary>
struct Follow(double start, double k, double c)
{
    public double Value = start, Speed;
    public void Step(double to, double dt, double push = 0)
    {
        var (x, v) = Spring.Solve(Value - to, Speed + push * dt, k, c, dt);
        (Value, Speed) = (x + to, v);
    }
}

/// <summary>Uma peça do corpo: onde se apoia e como reage. Ângulos em graus, distâncias em unidades da cabeça.</summary>
sealed class Piece(string art, double x, double y)
{
    readonly SkinArt _art = SkinArt.Get(art);
    /// <summary>Quanto gira com a aceleração, com a inclinação da cabeça e sozinha.</summary>
    public double Sway { get; init; }
    public double Hang { get; init; }
    public double Idle { get; init; }
    public double Pace { get; init; } = 1.5;
    /// <summary>Giro máximo. Zero é uma peça fixa.</summary>
    public double Limit { get; init; }

    readonly double _phase = x * .7 + y * .3 + art.Length;
    Follow _angle = new(0, 120, 7);

    public void Step(in RigInput k, double dt)
    {
        if (Limit == 0) return;
        double fx = Math.Clamp(k.Force.X, -90, 90), fy = Math.Clamp(k.Force.Y, -90, 90);
        // Quem está acima do apoio tomba para trás no arranque; quem pende dele fica para trás.
        double up = Math.Sign(y - (_art.At.Y + _art.At.Height / 2)), side = Math.Sign(_art.At.X + _art.At.Width / 2 - x);
        _angle.Step(Idle * (Math.Sin(k.Time * Pace + _phase) + k.Show * 1.6 * Math.Sin(k.Time * 9 + _phase) + .8 * k.Beat) - Hang * k.Tilt - 2 * Hang * k.LookX, dt, (-fx * 7 * up + fy * 3 * side) * Sway);
    }

    public void Draw(DrawingContext dc, double scale)
    {
        if (Limit > 0) dc.PushTransform(Ice(new RotateTransform(Math.Clamp(_angle.Value, -Limit, Limit), x, y)));
        _art.Draw(dc, scale);
        if (Limit > 0) dc.Pop();
    }
}

/// <summary>Uma skin feita de peças recortadas, na ordem do desenho, com pontos de luz que cintilam onde a arte tem brilho.</summary>
class CutoutSkin(OrbPalette colors, double crown, MiniAct own, FaceSpot face, Point[] glints, params Piece[] pieces) : OrbCostume
{
    static readonly Brush Glint = Glow((White, 1, 0), (White, .55, .3), (White, 0, 1));
    protected double Now, Energy = .7;
    Follow _size = new(1, 190, 11);

    public sealed override OrbPalette Colors => colors;
    public sealed override double Crown => crown;
    public sealed override MiniAct Own => own;
    public sealed override FaceSpot Face => face;
    public override void Wear() => _size.Value = .55;

    protected override void Step(in RigInput k, double dt)
    {
        Now = k.Time;
        Energy += (k.Energy - Energy) * (1 - Math.Exp(-dt * 5));
        _size.Step(1, dt);
        foreach (var p in pieces) p.Step(k, dt);
    }

    /// <summary>Quanto o corpo cresce sozinho agora.</summary>
    protected virtual double Pulse => 0;
    /// <summary>O que se mexe dentro da arte.</summary>
    protected virtual void Alive(DrawingContext dc) { }

    public sealed override void Draw(DrawingContext dc)
    {
        double size = Math.Clamp(_size.Value, .4, 1.2) + Pulse;
        bool sized = Math.Abs(size - 1) > .001;
        if (sized) dc.PushTransform(Ice(new ScaleTransform(size, size)));
        // Uma folga de densidade: a tela costuma ter mais de um pixel por DIP.
        foreach (var p in pieces) p.Draw(dc, Scale * 1.25);
        Alive(dc);
        for (int i = 0; i < glints.Length; i++)
        {
            // Cada ponto acende por um instante e some: nunca dois no mesmo compasso.
            double a = Math.Pow(Math.Max(0, Math.Sin(Now * (.9 + .17 * i) + i * 2.4)), 6) * (.5 + .5 * Energy);
            if (a < .04) continue;
            double r = (Scale > .5 ? 3 : 4.4) * (.5 + .5 * a);
            dc.DrawEllipse(Dim.Of(Glint, a), null, glints[i], r, r * .28);
            dc.DrawEllipse(Dim.Of(Glint, a), null, glints[i], r * .28, r);
        }
        if (sized) dc.Pop();
    }
}

/// <summary>Coração de cristal: bate de verdade, dois toques e uma pausa.</summary>
sealed class CrystalHeart() : CutoutSkin(new(C(0xFF1F4B), C(0xFF2BB0), C(0xFF7AA8), C(0x1A0206), C(0xFF3A3A), White), 0, MiniAct.Cupid, new(1.6, -10.2, .86, .5),
    [new(-26, -28), new(34, -27), new(12, 14), new(-18, 14), new(-36, 0), new(31, 4)], new Piece("namorados-corpo", 0, 0))
{
    protected override double Pulse
    {
        get
        {
            double t = Now * (.7 + .5 * Energy) % 1;
            double Beat(double at) => t > at && t < at + .16 ? Math.Sin((t - at) / .16 * Math.PI) : 0;
            return .035 * Beat(.05) + .022 * Beat(.24);
        }
    }
}

/// <summary>Balão de São João: a chama dentro do papel treme.</summary>
sealed class PaperLantern() : CutoutSkin(new(C(0xFFA31A), C(0x1F7DFF), C(0xFF4A1C), C(0x140404), C(0xFF9A2E), White), .02, MiniAct.Forro, new(0, 1.2, .74, .28),
    [new(0, -36), new(-30, -10), new(32, -8), new(-20, 14)],
    Ribbon("junina-fita1", -7.6), Ribbon("junina-fita2", -2.7), Ribbon("junina-fita3", 1.7), Ribbon("junina-fita4", 6.3), new Piece("junina-corpo", 0, 0))
{
    // As fitas descem bem abaixo da esfera e encostariam no texto da página.
    public override (double Size, double Y) Fit => (.8, -8);
    static readonly Brush Flame = Glow((C(0xFFF3B0), .85, 0), (C(0xFFB52E), .45, .5), (C(0xFF7A1E), 0, 1));
    static Piece Ribbon(string art, double x) => new(art, x, 47.3) { Sway = .9, Hang = .35, Idle = 3.4, Pace = 2.1, Limit = 16 };
    protected override void Alive(DrawingContext dc)
    {
        double k = .55 + .2 * Math.Sin(Now * 7.3) * Math.Sin(Now * 4.1 + 1) + .25 * Energy;
        dc.DrawEllipse(Dim.Of(Flame, k), null, new Point(.5 * Math.Sin(Now * 5), 31 - 2 * k), 8 + 2 * k, 13 + 3 * k);
    }
}

/// <summary>Globo de neve: os flocos caem devagar e se agitam quando ele é sacudido.</summary>
sealed class SnowGlobe : CutoutSkin
{
    static readonly Point Middle = new(0, -5.7);
    static readonly Brush Snow = Flat(0xFFFFFF, .92);
    const double Inner = 38, Floor = 18;
    readonly double[] _x = new double[18], _y = new double[18], _v = new double[18];
    double _stir;

    public SnowGlobe() : base(new(C(0x5CC8FF), C(0xFF4A4A), C(0xFFD36B), C(0x04101F), C(0x35B4FF), White), .04, MiniAct.Jingle, new(.4, -16.2, .72, .45),
        [new(-24, -33), new(22, -30), new(36, -4), new(0, 38), new(-31, 39)], new Piece("natal-corpo", 0, 0))
    {
        for (int i = 0; i < _x.Length; i++) { _x[i] = 70 * (i * .618 % 1) - 35; _y[i] = -40 + 56 * (i * .381 % 1); }
    }

    protected override void Step(in RigInput k, double dt)
    {
        base.Step(k, dt);
        double push = Math.Min(90, k.Force.Length);
        _stir += (Math.Min(1, push / 45 + k.Show) - _stir) * (1 - Math.Exp(-dt * (push > 20 ? 9 : .9)));
        for (int i = 0; i < _x.Length; i++)
        {
            double wind = Math.Sin(k.Time * (1.1 + .13 * i) + i * 2.1);
            _v[i] += (-Math.Clamp(k.Force.X, -90, 90) * 1.6 + (9 + 95 * _stir) * wind - _v[i]) * (1 - Math.Exp(-dt * 3));
            _x[i] += _v[i] * dt;
            _y[i] += dt * (5 + i % 5 * 1.4 - 60 * _stir * Math.Sin(k.Time * 2.3 + i * 1.7));
            // Chegou ao chão ou saiu pelo vidro: volta lá de cima.
            if (_y[i] > Floor) { _y[i] = -40; _x[i] = 40 * (i * .618 % 1) - 20; }
            _y[i] = Math.Max(_y[i], -42);
            _x[i] = Math.Clamp(_x[i], -Inner, Inner);
        }
    }

    protected override void Alive(DrawingContext dc)
    {
        bool rich = Scale > .5;
        for (int i = 0; i < (rich ? _x.Length : 9); i++)
        {
            double edge = 1 - (new Point(_x[i], _y[i]) - Middle).Length / Inner, a = Math.Clamp(edge * 6, 0, 1);
            if (a < .05) continue;
            double r = (rich ? .75 : 1.5) * (.8 + .25 * (i % 3));
            dc.DrawEllipse(Dim.Of(Snow, a), null, new Point(_x[i], _y[i]), r, r);
        }
    }
}

static class FestiveSkins
{
    static readonly Color Fire = C(0xFF7A1E);

    public static OrbCostume Carnaval()
    {
        Piece Plume(string art, double x, double y, double pace) => new("carnaval-" + art, x, y) { Sway = .3, Hang = .1, Idle = 1.5, Pace = pace, Limit = 6 };
        return new CutoutSkin(new(C(0xFFC53A), C(0x12C27A), C(0xFF2E93), C(0x080604), C(0xFF8A1E), White), 0, MiniAct.Samba, new(1.5, 14.2, .76, .3) { Tall = .8 },
            [new(1.6, -2), new(-47, -11), new(48, -11), new(-22.6, 29.3), new(25.4, 29.3)],
            Plume("penas1", -3.4, -3.2, 1.9), Plume("penas2", 6.7, -3.2, 2.1), Plume("pena", 1.9, -4.3, 1.6), new("carnaval-corpo", 0, 0));
    }

    public static OrbCostume Pascoa() => new CutoutSkin(new(C(0x12C9D6), C(0xC23BFF), C(0xFFC24A), C(0x120502), Fire, White), .19, MiniAct.Bunny, new(.4, -13, .68, .28),
        [new(-9, -42), new(19, -30), new(-33, 16), new(34, 13), new(-12, 41), new(20, 36)], new Piece("pascoa-corpo", 0, 0));

    public static OrbCostume Halloween() => new CutoutSkin(new(C(0xFF8A14), C(0x9A2BFF), C(0x5DBB2E), C(0x120500), C(0xFF8A14), White), .24, MiniAct.Spook, new(1.6, -6.8, .84, .5),
        [new(18, -17), new(-28, 9), new(24, 14), new(4, 28), new(-38, -14)],
        new("halloween-corpo", 0, 0), new("halloween-talo", -.4, -34.8) { Sway = .4, Hang = .12, Idle = 1.2, Limit = 8 });
}
#endif
