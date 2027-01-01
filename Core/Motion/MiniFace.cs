namespace TzOrbity;

/// <summary>
/// O rosto do Mini Orb num instante: são só os olhos. Cada campo é um músculo, não uma expressão: as emoções são misturas deles, então ir do
/// susto à risada passa por caras intermediárias em vez de trocar de desenho.
/// </summary>
public readonly record struct MiniFace
{
    /// <summary>Abertura dos dois olhos (1 = normal, até 1,4) e o quanto cada um foge do par.</summary>
    public double Open { get; init; }
    public double Left { get; init; }
    public double Right { get; init; }
    /// <summary>1 = risada malvada, 2 = meia-lua de alegria.</summary>
    public double Happy { get; init; }
    public double Squint { get; init; }
    /// <summary>Formas do olho, de 0 a 1: redondo, pidão, bravo, pálpebra pesada e dormindo.</summary>
    public double Round { get; init; }
    public double Sad { get; init; }
    public double Angry { get; init; }
    public double Bored { get; init; }
    public double Doze { get; init; }
    /// <summary>No lugar dos olhos: coração, estrela, espiral.</summary>
    public double Heart { get; init; }
    public double Star { get; init; }
    public double Dizzy { get; init; }
    /// <summary>A cor por dentro: raiva, paixão e sono.</summary>
    public double Heat { get; init; }
    public double Love { get; init; }
    public double Dim { get; init; }

    public MiniFace() { Open = 1; }

    public static MiniFace Mix(in MiniFace a, in MiniFace b, double k)
    {
        if (k <= 0) return a;
        if (k >= 1) return b;
        double M(double x, double y) => x + (y - x) * k;
        return new MiniFace
        {
            Open = M(a.Open, b.Open), Left = M(a.Left, b.Left), Right = M(a.Right, b.Right), Happy = M(a.Happy, b.Happy), Squint = M(a.Squint, b.Squint),
            Round = M(a.Round, b.Round), Sad = M(a.Sad, b.Sad), Angry = M(a.Angry, b.Angry), Bored = M(a.Bored, b.Bored), Doze = M(a.Doze, b.Doze),
            Heart = M(a.Heart, b.Heart), Star = M(a.Star, b.Star), Dizzy = M(a.Dizzy, b.Dizzy),
            Heat = M(a.Heat, b.Heat), Love = M(a.Love, b.Love), Dim = M(a.Dim, b.Dim)
        };
    }

    /// <summary>A maior diferença entre dois rostos, para saber se ainda há o que animar e se algum gesto dá salto.</summary>
    public static double Gap(in MiniFace a, in MiniFace b)
    {
        double top = 0;
        void N(double x, double y) => top = Math.Max(top, Math.Abs(x - y));
        N(a.Open, b.Open); N(a.Left, b.Left); N(a.Right, b.Right); N(a.Happy, b.Happy); N(a.Squint, b.Squint); N(a.Round, b.Round); N(a.Sad, b.Sad);
        N(a.Angry, b.Angry); N(a.Bored, b.Bored); N(a.Doze, b.Doze); N(a.Heart, b.Heart); N(a.Star, b.Star); N(a.Dizzy, b.Dizzy);
        N(a.Heat, b.Heat); N(a.Love, b.Love); N(a.Dim, b.Dim);
        return top;
    }

    // ---------------- Emoções ----------------

    public static readonly MiniFace Calm = new();
    public static readonly MiniFace Curious = new() { Open = 1.12, Round = .7, Right = .14, Left = -.12 };
    public static readonly MiniFace Glad = new() { Happy = 1.15 };
    public static readonly MiniFace Joy = new() { Happy = 2 };
    public static readonly MiniFace Smug = new() { Happy = .75, Squint = .5 };
    public static readonly MiniFace Tender = new() { Happy = 2, Love = .55 };
    public static readonly MiniFace InLove = new() { Heart = 1, Love = 1 };
    public static readonly MiniFace Thrilled = new() { Star = 1 };
    public static readonly MiniFace Scared = new() { Open = 1.38, Round = 1 };
    public static readonly MiniFace Wary = new() { Squint = 1 };
    public static readonly MiniFace Mad = new() { Angry = 1, Heat = 1 };
    public static readonly MiniFace Grumpy = new() { Angry = .65, Bored = .35, Heat = .35 };
    public static readonly MiniFace Shy = new() { Sad = .4, Round = .45, Open = .82, Love = .35 };
    public static readonly MiniFace Fret = new() { Sad = 1, Open = 1.08 };
    public static readonly MiniFace Bore = new() { Bored = 1, Open = .82, Dim = .2 };
    public static readonly MiniFace Drowsy = new() { Bored = .9, Open = .46, Dim = .45 };
    public static readonly MiniFace Asleep = new() { Doze = 1, Dim = 1 };
    public static readonly MiniFace Intent = new() { Angry = .3, Squint = .3, Open = .8 };
    public static readonly MiniFace Puzzled = new() { Round = .75, Open = 1.05, Left = -.45, Right = .22 };
    public static readonly MiniFace Woozy = new() { Dizzy = 1 };
    public static readonly MiniFace Yawning = new() { Doze = .9, Dim = .3 };

    // ---------------- Contornos ----------------
    // A mesma ordem de pontos de EyeBall: ponta de fora | sobrancelha, canto de dentro | barriga, fundo | lado. Assim toda
    // passagem entre formas é só a média dos pontos.

    static readonly Point[] RoundEye = Oval(14.2, -.6, 8.6, 10.6);
    static readonly Point[] SadEye = [new(26, 3.4), new(21.8, -5.4), new(11, -10.6), new(3.6, -7), new(1.8, .4), new(5.4, 9.2), new(14, 9.4), new(20.8, 9.4), new(25.6, 8.4)];
    static readonly Point[] AngryEye = [new(26.8, -6.4), new(19.4, -.4), new(11, 4.4), new(3, 8.2), new(6.2, 9), new(10, 9.2), new(14.6, 9), new(21.6, 8.6), new(25.4, 3)];
    static readonly Point[] HeavyEye = [new(26, -.6), new(19, -1.4), new(10, -1.4), new(3.4, .2), new(3.2, 5.6), new(8, 8.6), new(14.5, 8.6), new(21, 8.6), new(25.8, 5)];
    static readonly Point[] DozeEye = [new(25.4, .2), new(20.6, 5.2), new(9.2, 5.8), new(3.8, 1.8), new(8.4, 8.6), new(11.4, 8.9), new(14.6, 8.8), new(19.4, 8.5), new(23.4, 5.4)];

    /// <summary>Um oval com os mesmos três trechos dos outros olhos.</summary>
    static Point[] Oval(double cx, double cy, double rx, double ry)
    {
        double[] at = [-35, -200, -270, -395];
        Point On(double deg, double out_ = 0)
        {
            double a = deg * Math.PI / 180;
            return new Point(cx + rx * (Math.Cos(a) - out_ * Math.Sin(a)), cy + ry * (Math.Sin(a) + out_ * Math.Cos(a)));
        }
        var p = new Point[EyeBall.Points - 1];
        for (int i = 0; i < 3; i++)
        {
            double k = 4 / 3d * Math.Tan((at[i + 1] - at[i]) * Math.PI / 180 / 4);
            p[3 * i] = On(at[i]);
            p[3 * i + 1] = On(at[i], k);
            p[3 * i + 2] = On(at[i + 1], -k);
        }
        return p;
    }

    /// <summary>
    /// O contorno de um olho nesta expressão, relativo ao centro do rosto, na escala de <see cref="EyeBall"/>.
    /// <paramref name="lid"/>: a piscada, 0 fechado a 1 aberto.
    /// </summary>
    public void Contour(int side, double lookX, double lookY, double lid, Span<Point> into)
    {
        double mirror = side == 0 ? -1 : 1, open = Math.Clamp(Open + (side == 0 ? Left : Right), 0, 1.4);
        // A base vem de frente, sem giro: as formas são misturadas primeiro e só depois presas à esfera.
        EyeBall.Contour(side, 0, 0, open, Math.Clamp(Happy, 0, 2), Math.Clamp(Squint, 0, 1), into, EyeBall.Ball);
        double shut = 1 - Math.Clamp(lid, 0, 1);
        Span<Point> closed = stackalloc Point[EyeBall.Points];
        if (shut > 0) EyeBall.Contour(side, 0, 0, 0, 0, 0, closed, EyeBall.Ball);
        double tall = Math.Clamp(open, .12, 1.4);
        for (int i = 0; i < EyeBall.Points - 1; i++)
        {
            double x = mirror * into[i].X, y = into[i].Y;
            void To(Point[] shape, double k, double squash)
            {
                if (k <= 0) return;
                k = Math.Min(1, k);
                // Meio fechado, o olho encolhe em volta da linha de baixo, onde as pálpebras se encontram.
                x += (shape[i].X - x) * k;
                y += (4 + (shape[i].Y - 4) * squash - y) * k;
            }
            To(RoundEye, Round, tall);
            To(SadEye, Sad, tall);
            To(AngryEye, Angry, Math.Min(1, tall));
            To(HeavyEye, Bored, Math.Min(1.05, .35 + .75 * tall));
            To(DozeEye, Doze, 1);
            if (shut > 0)
            {
                double k = shut * (1 - .8 * Math.Clamp(Doze, 0, 1));
                x += (mirror * closed[i].X - x) * k * .6;
                y += (closed[i].Y - y) * k;
            }
            into[i] = EyeBall.Project(mirror * x, y, lookX, lookY, EyeBall.Ball);
        }
        into[EyeBall.Points - 1] = into[0];
    }
}
