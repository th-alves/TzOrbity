using static TzOrbity.OrbInk;

namespace TzOrbity;

/// <summary>
/// O que o Mini Orb solta no ar: faíscas, notas, corações, confete, neve, morcegos. Um vetor fixo de partículas com
/// gravidade, vento e atrito; nada é criado por quadro além das transformações.
/// </summary>
sealed class MiniSparks(Random rng)
{
    enum Kind : byte { None, Dot, Star, Note, Heart, Paper, Ribbon, Flake, Drop, Puff, Bang, Ask, Zed, Bat, Egg, Petal, Ring, Flag }

    struct Bit { public Kind What; public double X, Y, Vx, Vy, Age, Life, Size, Turn, Spin, Fall, Drag, Sway, Phase; public byte Ink; }

    readonly Bit[] _bits = new Bit[72];
    int _next;
    public int Alive { get; private set; }

    static readonly Geometry Twinkle = Ice(Geometry.Parse("M0,-1 C.1,-.24 .24,-.1 1,0 C.24,.1 .1,.24 0,1 C-.1,.24 -.24,.1 -1,0 C-.24,-.1 -.1,-.24 0,-1 Z"));
    static readonly Geometry Tone = Ice(Geometry.Parse("F1 M-.2,.62 A.36,.28 -18 1 1 -.24,.36 L-.24,-.9 C.1,-.72 .62,-.66 .62,-.1 C.44,-.4 .12,-.44 -.04,-.44 L-.04,.58 Z"));
    static readonly Geometry Heart = Ice(Geometry.Parse("M0,.9 C-.26,.5 -1,.16 -1,-.42 C-1,-.82 -.7,-1 -.46,-1 C-.24,-1 -.08,-.88 0,-.68 C.08,-.88 .24,-1 .46,-1 C.7,-1 1,-.82 1,-.42 C1,.16 .26,.5 0,.9 Z"));
    static readonly Geometry Bang = Ice(Geometry.Parse("F1 M-.26,-1 L.26,-1 L.15,.28 L-.15,.28 Z M-.24,.72 A.24,.24 0 1 1 .24,.72 A.24,.24 0 1 1 -.24,.72 Z"));
    static readonly Geometry Query = Ice(Geometry.Parse("M-.46,-.52 C-.44,-1.06 .5,-1.1 .5,-.48 C.5,-.06 0,-.06 0,.34"));
    static readonly Geometry Zed = Ice(Geometry.Parse("M-.5,-.6 L.5,-.6 L-.5,.6 L.5,.6"));
    static readonly Geometry Tear = Ice(Geometry.Parse("M0,-1 C.3,-.42 .62,-.06 .62,.36 A.62,.62 0 1 1 -.62,.36 C-.62,-.06 -.3,-.42 0,-1 Z"));
    static readonly Geometry Wings = Ice(Geometry.Parse("M0,-.16 L.1,-.36 L.18,-.12 C.4,-.5 .72,-.56 1,-.42 C.84,-.26 .8,-.1 .82,.1 C.66,-.02 .5,.02 .42,.2 C.32,.06 .16,.1 0,.36 C-.16,.1 -.32,.06 -.42,.2 C-.5,.02 -.66,-.02 -.82,.1 C-.8,-.1 -.84,-.26 -1,-.42 C-.72,-.56 -.4,-.5 -.18,-.12 L-.1,-.36 Z"));
    static readonly Geometry Wave = Ice(Geometry.Parse("M-1,0 C-.75,-.6 -.5,-.6 -.25,0 S.25,.6 .5,0 S.85,-.4 1,0"));
    static readonly Geometry Shell = Ice(Geometry.Parse("M0,-1 C.52,-1 .76,-.2 .76,.24 A.76,.74 0 1 1 -.76,.24 C-.76,-.2 -.52,-1 0,-1 Z"));

    static readonly Geometry Pennant = Ice(Geometry.Parse("M-.8,-1.1 L.8,-1.1 L.8,1.2 L0,.5 L-.8,1.2 Z"));

    static readonly Brush White = Brushes.White, Outline = Flat(0x0A0D16, .44);
    static readonly Brush[] Party = [Flat(0xFF2E93), Flat(0xFFC52E), Flat(0x12D6C5), Flat(0x7B5CFF), Flat(0xFF7A2E), Flat(0x4CE06A)];
    static readonly Brush[] Jewel = [Flat(0xFFC23D), Flat(0x17C7A8), Flat(0x9A35F0), Flat(0xFF4FC0), Flat(0x3E8BFF)];
    static readonly Brush Rose = Flat(0xFF4D86), Water = Flat(0x7CCBFF), Steam = Flat(0xE8ECF4), Bat = Flat(0x2B1746), Danger = Flat(0xFF5A4A);
    static readonly Dictionary<(Brush, int), Pen> Pens = [];
    static Pen Stroke(Brush ink, double wide)
    {
        int level = (int)Math.Round(wide * 100);
        if (!Pens.TryGetValue((ink, level), out var pen)) Pens[(ink, level)] = pen = Line(ink, wide);
        return pen;
    }

    double Rand(double a, double b) => a + (b - a) * rng.NextDouble();

    void Add(Kind what, double x, double y, double vx, double vy, double life, double size, double fall = 0, double drag = 1.6, double sway = 0, double spin = 0, double turn = 0, int ink = 0)
    {
        _bits[_next] = new Bit { What = what, X = x, Y = y, Vx = vx, Vy = vy, Life = life, Size = size, Fall = fall, Drag = drag, Sway = sway, Spin = spin, Turn = turn, Phase = Rand(0, 6.28), Ink = (byte)ink };
        _next = (_next + 1) % _bits.Length;
    }

    /// <summary>Solta o que o gesto pediu. <paramref name="at"/> e <paramref name="r"/>: o corpo, em DIP.</summary>
    public void Burst(MiniCue cue, Point at, double r, double side)
    {
        double x = at.X, y = at.Y;
        switch (cue)
        {
            case MiniCue.Sparkle:
                for (int i = 0; i < 5; i++) { double a = Rand(0, 6.28); Add(Kind.Star, x + Math.Cos(a) * r, y + Math.Sin(a) * r, Math.Cos(a) * Rand(18, 42), Math.Sin(a) * Rand(18, 42), Rand(.45, .8), r * Rand(.16, .34), drag: 3); }
                break;
            case MiniCue.Note: Add(Kind.Note, x + side * r * .8, y - r * .7, side * Rand(6, 16), -Rand(16, 24), 1.5, r * .5, drag: .6, sway: 16, turn: Rand(-14, 14), ink: rng.Next(6)); break;
            case MiniCue.Puff:
                // Poeira nos pés, abrindo para os lados.
                for (int i = 0; i < 6; i++) { int s = i % 2 == 0 ? 1 : -1; Add(Kind.Puff, x + s * Rand(.3, .8) * r, y + r * Rand(.72, .95), s * Rand(14, 44), Rand(-9, 2), Rand(.35, .6), r * Rand(.13, .25), drag: 4); }
                break;
            case MiniCue.Spray:
                for (int i = 0; i < 9; i++) Add(Kind.Drop, x + side * r * .8, y + r * .4, side * Rand(50, 120), Rand(-26, 26), Rand(.3, .55), r * Rand(.07, .13), 60, 3.4);
                Add(Kind.Puff, x + side * r * 1.2, y + r * .4, side * 34, 4, .5, r * .42, drag: 3);
                break;
            case MiniCue.Exclaim: Add(Kind.Bang, x + side * r * 1.2, y - r * .5, side * 7, -9, .85, r * .46, drag: 2.4, turn: side * 14); break;
            case MiniCue.Question: Add(Kind.Ask, x + side * r * 1.2, y - r * .45, side * 6, -10, 1.2, r * .46, drag: 1.8, sway: 6, turn: side * 12); break;
            case MiniCue.Heart: Add(Kind.Heart, x + Rand(-.5, .5) * r, y - r * .8, Rand(-7, 7), -Rand(18, 26), 1.35, r * Rand(.26, .38), drag: .8, sway: 13, turn: Rand(-14, 14)); break;
            case MiniCue.Hearts:
                for (int i = 0; i < 7; i++) { double a = Rand(-2.8, -.35); Add(Kind.Heart, x + Math.Cos(a) * r * .8, y + Math.Sin(a) * r * .8, Math.Cos(a) * Rand(22, 48), Math.Sin(a) * Rand(20, 44), Rand(.9, 1.6), r * Rand(.18, .4), drag: 1.8, sway: 12, turn: Rand(-20, 20)); }
                break;
            case MiniCue.Sweat: Add(Kind.Drop, x + side * r * .7, y - r * .72, side * 12, -16, .95, r * .24, 66, .6); break;
            case MiniCue.Steam:
                for (int s = -1; s <= 1; s += 2) for (int i = 0; i < 3; i++) Add(Kind.Puff, x + s * r * .8, y - r * .62, s * Rand(18, 38), -Rand(14, 32), Rand(.4, .7), r * Rand(.16, .3), -18, 2.6);
                break;
            case MiniCue.Confetti or MiniCue.Party:
                for (int i = 0; i < (cue == MiniCue.Party ? 12 : 16); i++)
                {
                    double a = Rand(-2.9, -.25);
                    Add(i % 6 == 0 && cue == MiniCue.Party ? Kind.Ribbon : Kind.Paper, x, y - r * .4, Math.Cos(a) * Rand(40, 105), Math.Sin(a) * Rand(40, 95), Rand(1, 1.7), r * Rand(.12, .2) * (i % 6 == 0 && cue == MiniCue.Party ? 2.6 : 1), 105, 2.2, 22, Rand(-420, 420), Rand(0, 360), rng.Next(6));
                }
                break;
            case MiniCue.Stars:
                for (int i = 0; i < 7; i++) { double a = i * 6.28 / 7; Add(Kind.Star, x + Math.Cos(a) * r, y + Math.Sin(a) * r, Math.Cos(a) * 58, Math.Sin(a) * 58, Rand(.5, .85), r * Rand(.22, .36), drag: 3.4); }
                break;
            case MiniCue.Flags:
                // Bandeirinhas caindo e fagulhas da fogueira subindo.
                for (int i = 0; i < 7; i++) { double a = Rand(-2.9, -.25); Add(Kind.Flag, x, y - r * .4, Math.Cos(a) * Rand(40, 95), Math.Sin(a) * Rand(40, 85), Rand(1.1, 1.8), r * Rand(.16, .24), 95, 2.2, 24, Rand(-120, 120), Rand(-30, 30), rng.Next(6)); }
                for (int i = 0; i < 6; i++) Add(Kind.Dot, x + Rand(-.9, .9) * r, y + r * .8, Rand(-10, 10), -Rand(30, 62), Rand(.7, 1.3), r * Rand(.05, .1), -20, 1.2, 14);
                break;
            case MiniCue.Snow:
                for (int i = 0; i < 8; i++) Add(Kind.Flake, x + Rand(-1, 1) * r, y - r * Rand(.5, 1.2), Rand(-34, 34), Rand(-30, 4), Rand(1.2, 2), r * Rand(.09, .19), 26, 1.8, 18, Rand(-90, 90));
                break;
            case MiniCue.Eggs:
                for (int i = 0; i < 3; i++) Add(Kind.Egg, x + Rand(-.6, .6) * r, y + r * .8, Rand(-60, 60), -Rand(24, 44), 1.15, r * Rand(.2, .28), 150, .8, 0, Rand(-260, 260), 0, rng.Next(5));
                for (int i = 0; i < 6; i++) Add(Kind.Petal, x + Rand(-1, 1) * r, y, Rand(-40, 40), -Rand(10, 40), Rand(1, 1.7), r * Rand(.1, .16), 34, 2, 20, Rand(-200, 200), Rand(0, 360), rng.Next(5));
                break;
            case MiniCue.Bats:
                for (int i = 0; i < 5; i++) { double a = Rand(-3, -.15); Add(Kind.Bat, x, y - r * .4, Math.Cos(a) * Rand(40, 80), Math.Sin(a) * Rand(26, 52), Rand(1.1, 1.7), r * Rand(.36, .56), -14, 1.4, 26); }
                Add(Kind.Ring, x, y, 0, 0, .5, r * 1.1);
                break;
            case MiniCue.Bump:
                for (int i = 0; i < 4; i++) Add(Kind.Star, x + side * r, y + Rand(-.6, .6) * r, -side * Rand(14, 40), Rand(-34, 34), Rand(.3, .5), r * Rand(.12, .22), drag: 3);
                break;
            case MiniCue.Crumbs:
                for (int i = 0; i < 2; i++) Add(Kind.Dot, x + Rand(-.5, .5) * r, y, -side * Rand(4, 18), Rand(-6, 10), Rand(.3, .55), r * Rand(.07, .13), drag: 2);
                break;
        }
    }

    /// <summary>Um Z do sono, que sobe crescendo.</summary>
    public void Snore(Point at, double r, double side) => Add(Kind.Zed, at.X + side * r * .7, at.Y - r * .5, side * 7, -11, 2.4, r * .34, drag: .2, sway: 7, turn: side * 10);

    public bool Step(double dt)
    {
        Alive = 0;
        for (int i = 0; i < _bits.Length; i++)
        {
            ref var b = ref _bits[i];
            if (b.What == Kind.None) continue;
            if ((b.Age += dt) >= b.Life) { b.What = Kind.None; continue; }
            double keep = Math.Exp(-b.Drag * dt);
            b.Vx *= keep; b.Vy = b.Vy * keep + b.Fall * dt;
            b.X += (b.Vx + b.Sway * Math.Cos(b.Age * 4.4 + b.Phase)) * dt;
            b.Y += b.Vy * dt;
            b.Turn += b.Spin * dt;
            Alive++;
        }
        return Alive > 0;
    }

    public void Clear() { Array.Clear(_bits); Alive = 0; }

    /// <param name="behind">A poeira passa por trás do corpo; o resto, na frente.</param>
    public void Draw(DrawingContext dc, Brush tint, Brush light, bool behind)
    {
        if (Alive == 0) return;
        for (int i = 0; i < _bits.Length; i++)
        {
            ref readonly var b = ref _bits[i];
            if (b.What == Kind.None || behind != (b.What is Kind.Puff or Kind.Ring)) continue;
            double u = b.Age / b.Life, born = Math.Min(1, u * 7), a = born * Math.Min(1, (1 - u) * 2.6), pop = born * (1.25 - .25 * born), s = b.Size;
            double sx = s * pop, sy = sx, turn = b.Turn;
            switch (b.What)
            {
                case Kind.Star: sx = sy = s * Math.Sin(Math.PI * Math.Min(1, u * 1.1 + .05)); a = 1; if (sx <= 0) continue; break;
                case Kind.Paper or Kind.Flag: sx = s * (.25 + .75 * Math.Abs(Math.Cos(b.Age * 8 + b.Phase))); sy = s; break;
                case Kind.Petal: sx = s * (.4 + .6 * Math.Abs(Math.Cos(b.Age * 4 + b.Phase))); sy = s; break;
                case Kind.Bat: sy = s * (.55 + .6 * Math.Sin(b.Age * 26 + b.Phase)); sx = s * (1.05 - .15 * Math.Sin(b.Age * 26 + b.Phase)); turn = b.Vx * .12; break;
                case Kind.Zed: sx = sy = s * (.5 + .7 * u); turn += 8 * Math.Sin(b.Age * 3); break;
                case Kind.Puff: sx = sy = s * (.6 + .9 * u); a *= .6; break;
                case Kind.Ring: sx = sy = s * (1 + 1.3 * u); a = 1 - u; break;
                case Kind.Bang or Kind.Ask: turn += 9 * Math.Sin(b.Age * 22) * Math.Exp(-5 * b.Age); break;
            }
            dc.PushOpacity(a);
            dc.PushTransform(new MatrixTransform(OrbGlow.Bend(b.X, b.Y, turn, sx, sy)));
            switch (b.What)
            {
                case Kind.Dot: dc.DrawEllipse(light, null, default, 1, 1); break;
                case Kind.Star: dc.DrawGeometry(b.Ink == 0 && i % 2 == 0 ? White : light, null, Twinkle); break;
                case Kind.Note: dc.DrawGeometry(Party[b.Ink], Stroke(Outline, .12), Tone); break;
                case Kind.Heart: dc.DrawGeometry(Rose, Stroke(White, .16), Heart); break;
                case Kind.Paper: dc.DrawRectangle(Party[b.Ink], null, new Rect(-1, -1.35, 2, 2.7)); break;
                case Kind.Flag: dc.DrawGeometry(Party[b.Ink], null, Pennant); break;
                case Kind.Ribbon: dc.DrawGeometry(null, Stroke(Party[b.Ink], .3), Wave); break;
                case Kind.Flake: dc.DrawEllipse(White, Stroke(Outline, .1), default, 1, 1); break;
                case Kind.Drop: dc.DrawGeometry(Water, Stroke(White, .22), Tear); break;
                case Kind.Puff: dc.DrawEllipse(Steam, null, default, 1, 1); break;
                case Kind.Bang: dc.DrawGeometry(Danger, Stroke(White, .26), Bang); dc.DrawGeometry(Danger, null, Bang); break;
                case Kind.Ask: dc.DrawGeometry(null, Stroke(Outline, .62), Query); dc.DrawGeometry(null, Stroke(light, .38), Query); dc.DrawEllipse(light, Stroke(Outline, .12), new Point(0, .86), .23, .23); break;
                case Kind.Zed: dc.DrawGeometry(null, Stroke(Outline, .56), Zed); dc.DrawGeometry(null, Stroke(White, .32), Zed); break;
                case Kind.Bat: dc.DrawGeometry(Bat, Stroke(tint, .1), Wings); break;
                case Kind.Egg: dc.DrawGeometry(Jewel[b.Ink], Stroke(White, .16), Shell); dc.DrawLine(Stroke(White, .24), new Point(-.6, .1), new Point(.6, .1)); break;
                case Kind.Petal: dc.DrawEllipse(Jewel[b.Ink], null, default, .7, 1.2); break;
                case Kind.Ring: dc.DrawEllipse(null, Stroke(tint, .09), default, 1, 1); break;
            }
            dc.Pop();
            dc.Pop();
        }
    }
}
