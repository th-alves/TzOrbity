using static TzOrbity.OrbInk;

namespace TzOrbity;

/// <summary>O Mini Orb num quadro. Giro em graus, olhar de -1 a 1, <paramref name="Lid"/> 0 fechado a 1 aberto.</summary>
readonly record struct MiniLook(double Time, double Flow, double Energy, Jelly Jelly, double Swell, double Turn, double LookX, double LookY, MiniFace Face, double Lid, double Beat = 0)
{
    /// <summary>O salto dos olhos ao mudar de expressão: positivo estica, negativo achata.</summary>
    public double Pop { get; init; }
}

/// <summary>
/// O corpo do Mini Orb: uma gota de vidro com plasma correndo por dentro. A luz de cima fica parada enquanto o rosto
/// gira, que é o que faz parecer uma esfera e não um adesivo. Desenhado na escala de <see cref="OrbBody.R"/>;
/// pincéis e geometrias são refeitos só quando a cor muda.
/// </summary>
sealed class MiniOrbBody
{
    const double R = OrbBody.R, EyeScale = R / Tz.Eyes.BallRadius * 1.02;
    const int Knots = 12;
    static readonly Point Mid = new(0, 0);

    // Vetor mutável, como nos olhos da ilha: os pontos andam, as figuras são sempre as mesmas.
    readonly PathGeometry _blob = new();
    readonly PathFigure _ring = new() { IsClosed = true };
    readonly BezierSegment[] _bends = new BezierSegment[Knots];
    readonly PathGeometry[] _eyes = [new(), new()];
    readonly PathFigure[] _eyeRing = [new() { IsClosed = true }, new() { IsClosed = true }];
    readonly BezierSegment[][] _eyeBends = [new BezierSegment[3], new BezierSegment[3]];
    readonly RotateTransform _sheen = new(0, .5, .5);

    OrbPalette _worn;
    Brush[] _lobes = [];
    Brush _deep = null!, _fresnel = null!, _caustic = null!, _shade = null!, _eye = null!;
    Pen _rim = null!;
    Pen[] _ember = [];

    static readonly Brush Heat = Glow((C(0xFF5A2A), .95, 0), (C(0xF0182C), .85, .55), (C(0x8C0420), .8, 1));
    static readonly Brush Love = Glow((C(0xFF9CC8), .85, 0), (C(0xFF3E8E), .7, .6), (C(0xB8146A), .65, 1));
    static readonly Brush Night = Glow((C(0x1A2050), .55, 0), (C(0x070A1E), .8, 1));
    static readonly Brush Shine = Ice(new LinearGradientBrush(Color.FromArgb(0xD8, 255, 255, 255), Color.FromArgb(0x0A, 255, 255, 255), 90));
    static readonly Brush Spark = Flat(0xFFFFFF, .9);
    static readonly Brush HeartInk = Ice(new LinearGradientBrush(C(0xFF86B4), C(0xFF1F5E), 80)), StarInk = Ice(new LinearGradientBrush(C(0xFFF7B8), C(0xFFB21E), 80));
    static readonly Pen Edge = Line(Brushes.White, 1.5), Curl = Line(Brushes.White, 2.9);
    static readonly Geometry Gleam = Ice(Geometry.Parse("M-36,-17 C-33,-33 -18,-43.5 0,-43.5 C15,-43.5 27,-37 33,-26 C24,-33.5 13,-36.5 1,-35.5 C-15,-34.5 -27,-28 -36,-17 Z"));
    static readonly Geometry HeartEye = Ice(Geometry.Parse("M0,10.4 C-3,6.4 -11.6,2.6 -11.6,-4 C-11.6,-8.6 -8.4,-10.8 -5.5,-10.8 C-2.9,-10.8 -.9,-9.4 0,-7 C.9,-9.4 2.9,-10.8 5.5,-10.8 C8.4,-10.8 11.6,-8.6 11.6,-4 C11.6,2.6 3,6.4 0,10.4 Z"));
    static readonly Geometry StarEye = Star(11.8, 5.6);
    static readonly Geometry Spiral = Swirl();

    static Geometry Star(double far, double near)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
            for (int i = 0; i < 10; i++)
            {
                double a = -Math.PI / 2 + i * Math.PI / 5, r = i % 2 == 0 ? far : near;
                var p = new Point(r * Math.Cos(a), r * Math.Sin(a));
                if (i == 0) c.BeginFigure(p, true, true); else c.LineTo(p, true, true);
            }
        return Ice(g);
    }
    static Geometry Swirl()
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
            for (int i = 0; i <= 44; i++)
            {
                double a = i * .29, r = .5 + i * .215;
                var p = new Point(r * Math.Cos(a), r * Math.Sin(a));
                if (i == 0) c.BeginFigure(p, false, false); else c.LineTo(p, true, true);
            }
        return Ice(g);
    }

    public OrbCostume? Costume { get; private set; }
    int _skin;
    /// <summary>A cor do brilho dos olhos e das partículas.</summary>
    public OrbPalette Colors => Costume?.Colors ?? OrbPalette.Own;

    public MiniOrbBody()
    {
        for (int i = 0; i < Knots; i++) _ring.Segments.Add(_bends[i] = new BezierSegment());
        _blob.Figures.Add(_ring);
        for (int side = 0; side < 2; side++)
        {
            for (int i = 0; i < 3; i++) _eyeRing[side].Segments.Add(_eyeBends[side][i] = new BezierSegment());
            _eyes[side].Figures.Add(_eyeRing[side]);
        }
    }

    /// <summary>Vira a skin; devolve true se trocou. <paramref name="drop"/>: ela salta no lugar.</summary>
    public bool Wear(int skin, bool drop)
    {
        if (skin == _skin) return false;
        _skin = skin;
#if ORB_SKINS_LOCAL
        Costume = OrbSkinLab.Create(skin);
#endif
        if (drop) Costume?.Wear();
        return true;
    }

    void Dress()
    {
        var p = Colors;
        if (_lobes.Length > 0 && p == _worn) return;
        _worn = p;
        Brush Lobe(Color c) => Glow((FK.Lerp(c, White, .16), 1, 0), (c, .86, .36), (c, .3, .72), (c, 0, 1));
        // Vizinhos na roda são vizinhos na cor: acento e céu nunca se encostam, porque misturados viram cinza.
        _lobes = [Lobe(p.A), Lobe(FK.Lerp(p.A, p.C, .5)), Lobe(p.C), Lobe(FK.Lerp(p.C, p.B, .55)), Lobe(p.B)];
        _deep = Glow((FK.Lerp(p.Deep, p.B, .12), 1, 0), (p.Deep, 1, .7), (FK.Lerp(p.Deep, C(0), .45), 1, 1));
        // A luz rasante: a borda do vidro acende na cor de dentro.
        _fresnel = Glow((p.B, 0, 0), (p.B, 0, .68), (FK.Lerp(p.A, p.B, .5), .30, .86), (FK.Lerp(p.A, White, .35), .85, 1));
        _caustic = Glow((FK.Lerp(p.A, White, .55), .9, 0), (p.A, .5, .38), (p.A, 0, 1));
        _shade = Glow((p.Deep, .6, 0), (p.Deep, .42, .5), (p.Deep, .06, .85), (p.Deep, 0, 1));
        _eye = Ice(new LinearGradientBrush(p.Eye, FK.Lerp(p.Eye, p.Ember, .16), 90));
        var edge = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, 1), RelativeTransform = _sheen };
        edge.GradientStops.Add(new GradientStop(FK.Lerp(p.A, White, .62), 0));
        edge.GradientStops.Add(new GradientStop(p.B with { A = 0xA0 }, .34));
        edge.GradientStops.Add(new GradientStop(FK.Lerp(p.C, White, .2), .68));
        edge.GradientStops.Add(new GradientStop(p.A, 1));
        _rim = new Pen(edge, 2.3);
        double[] wide = [13, 9.4, 6.4, 3.8], alpha = [.07, .11, .17, .26];
        _ember = [.. wide.Select((w, i) => Line(Flat(p.Ember with { A = (byte)(255 * alpha[i]) }), w))];
    }

    public void Draw(DrawingContext dc, Point at, double radius, in MiniLook k)
    {
        Dress();
        double s = radius / R * (1 + k.Swell);
        var oval = k.Jelly.Oval();
        oval.Scale(s, s);
        oval.Translate(at.X, at.Y);
        dc.PushTransform(new MatrixTransform(oval));
        var turn = Matrix.Identity;
        turn.Rotate(k.Turn);
        var head = Ice(new MatrixTransform(turn));
        if (Costume is { } skin)
        {
            // A skin é o corpo inteiro: nada da esfera aparece, só os olhos dele por cima da arte.
            skin.Scale = s;
            var spot = skin.Face;
            dc.PushTransform(head);
            skin.Draw(dc);
            dc.PushTransform(Ice(new MatrixTransform(spot.Size, 0, 0, spot.Size * spot.Tall, spot.X, spot.Y)));
            DrawFace(dc, k with { LookX = spot.Gaze * k.LookX, LookY = spot.Gaze * k.LookY });
            dc.Pop(); dc.Pop(); dc.Pop();
            return;
        }

        Bend(k.Jelly);
        var face = k.Face;
        dc.PushClip(_blob);
        dc.DrawEllipse(_deep, null, Mid, R * 1.1, R * 1.1);
        // O plasma anda no sentido contrário ao olhar: está no fundo do vidro, atrás do rosto.
        double awake = 1 - .55 * Math.Clamp(face.Dim, 0, 1), px = -7 * k.LookX, py = -6 * k.LookY;
        double bright = Math.Clamp((.66 + .34 * k.Energy) * awake, 0, 1);
        for (int i = 0; i < _lobes.Length; i++)
        {
            double a = k.Flow * .8 + i * 1.02 + .3 * Math.Sin(k.Flow * .7 + i * 1.9) + 1.1;
            double far = R * (.66 + .15 * Math.Sin(k.Flow * .9 + i * 1.7)), r = R * (.66 + .13 * Math.Sin(k.Flow * 1.2 + i * 2.3) + .08 * k.Beat);
            dc.DrawEllipse(Dim.Of(_lobes[i], bright), null, new Point(px + Math.Cos(a) * far, py + Math.Sin(a) * far), r, r * .92);
        }
        Wash(dc, Heat, face.Heat * .82); Wash(dc, Love, face.Love * .6); Wash(dc, Night, face.Dim * .75);
        dc.DrawEllipse(_shade, null, new Point(3 * k.LookX, 1 + 3 * k.LookY), R * .98, R * .86);
        dc.DrawEllipse(Dim.Of(_caustic, .55 + .35 * k.Energy * awake), null, new Point(-6 * k.LookX, R * .98), R * .78, R * .34);
        dc.DrawEllipse(_fresnel, null, Mid, R * 1.04, R * 1.04);
        // O rosto divide o recorte com o plasma: recortar duas vezes custava uma camada a mais por quadro.
        dc.PushTransform(head);
        DrawFace(dc, k);
        dc.Pop();
        dc.Pop();
        _sheen.Angle = k.Flow * 34 % 360;
        dc.DrawGeometry(null, _rim, _blob);
        // O brilho de cima é da luz do ambiente: não gira com o corpo.
        dc.PushTransform(new TranslateTransform(-1.6 * k.LookX, -1 * k.LookY));
        dc.DrawGeometry(Dim.Of(Shine, .62 + .2 * awake), null, Gleam);
        dc.DrawEllipse(Dim.Of(Spark, .8), null, new Point(28.5, 27), 2.3, 2.3);
        dc.Pop();
        dc.Pop();
    }

    void Wash(DrawingContext dc, Brush ink, double k) { if (k > .01) dc.DrawEllipse(Dim.Of(ink, k), null, Mid, R * 1.1, R * 1.1); }

    void Bend(in Jelly jelly)
    {
        Span<Point> p = stackalloc Point[Knots];
        for (int i = 0; i < Knots; i++)
        {
            double a = i * 2 * Math.PI / Knots, r = (R - .9) * (1 + jelly.Edge(a));
            p[i] = new Point(r * Math.Cos(a), r * Math.Sin(a));
        }
        _ring.StartPoint = p[0];
        for (int i = 0; i < Knots; i++)
        {
            Point from = p[i], to = p[(i + 1) % Knots];
            var s = _bends[i];
            s.Point1 = from + (to - p[(i + Knots - 1) % Knots]) / 5.7;
            s.Point2 = to - (p[(i + 2) % Knots] - from) / 5.7;
            s.Point3 = to;
        }
    }

    // ---------------- Rosto ----------------

    void DrawFace(DrawingContext dc, in MiniLook k)
    {
        var f = k.Face;
        double symbol = Math.Clamp(Math.Max(f.Heart, Math.Max(f.Star, f.Dizzy)), 0, 1);
        Span<Point> p = stackalloc Point[EyeBall.Points];
        double shown = 1 - Math.Clamp(symbol * 1.35, 0, 1);
        if (shown > .02)
        {
            for (int side = 0; side < 2; side++)
            {
                f.Contour(side, k.LookX, k.LookY, k.Lid, p);
                var mid = On(side == 0 ? -14 : 14, 0, k);
                for (int i = 0; i < EyeBall.Points; i++) { p[i] = new Point(p[i].X * EyeScale, p[i].Y * EyeScale); var d = (p[i] - mid) * shown; p[i] = mid + new Vector(d.X * (1 - .35 * k.Pop), d.Y * (1 + k.Pop)); }
                _eyeRing[side].StartPoint = p[0];
                for (int i = 0; i < 3; i++) { var b = _eyeBends[side][i]; b.Point1 = p[1 + 3 * i]; b.Point2 = p[2 + 3 * i]; b.Point3 = p[3 + 3 * i]; }
            }
            double ember = .5 + .5 * k.Lid * (1 - .6 * Math.Clamp(f.Dim, 0, 1));
            if (ember < .99) dc.PushOpacity(ember);
            foreach (var pen in _ember) foreach (var eye in _eyes) dc.DrawGeometry(null, pen, eye);
            if (ember < .99) dc.Pop();
            foreach (var eye in _eyes) dc.DrawGeometry(_eye, Edge, eye);
        }
        if (symbol > .02)
            for (int side = -1; side <= 1; side += 2)
            {
                var at = On(side * 14.2, -1, k with { LookX = .5 * k.LookX, LookY = .6 * k.LookY });
                // Passa do tamanho e volta: os corações saltam para fora dos olhos.
                double pop = symbol * (1 + .35 * Math.Sin(Math.PI * Math.Min(1, symbol))) * (1 + .1 * Math.Sin(k.Time * 11) + k.Pop) * EyeScale * Math.Max(.12, k.Lid);
                double narrow = 1 - .3 * Math.Abs(k.LookX + side * .25);
                if (f.Dizzy >= f.Heart && f.Dizzy >= f.Star)
                {
                    dc.PushTransform(new MatrixTransform(OrbGlow.Bend(at.X, at.Y, side * k.Time * 420, pop * .95, pop * .95)));
                    dc.DrawGeometry(null, Curl, Spiral);
                }
                else
                {
                    bool heart = f.Heart >= f.Star;
                    dc.PushTransform(new MatrixTransform(OrbGlow.Bend(at.X, at.Y, side * -6 + (heart ? 0 : 7 * Math.Sin(k.Time * 6)), pop * narrow * .98, pop * .98)));
                    dc.DrawGeometry(heart ? HeartInk : StarInk, Edge, heart ? HeartEye : StarEye);
                }
                dc.Pop();
            }
    }

    /// <summary>Um ponto do rosto preso à esfera, já na escala do corpo.</summary>
    static Point On(double x, double y, in MiniLook k)
    {
        var p = EyeBall.Project(x, y, k.LookX, k.LookY, EyeBall.Ball);
        return new Point(p.X * EyeScale, p.Y * EyeScale);
    }
}
