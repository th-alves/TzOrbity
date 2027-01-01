namespace TzOrbity;

/// <summary>
/// A pílula vista pelo Mini Orb, em DIP: a origem é o meio do topo dela e y cresce para baixo. Ele anda em volta deste
/// contorno: dos lados, pelos cantos de baixo e por baixo.
/// </summary>
public readonly record struct MiniTrack(double W, double H, double Corner)
{
    /// <summary>A lateral na altura <paramref name="y"/>: nos cantos ela recua.</summary>
    public double Side(double y)
    {
        double c = Math.Clamp(Corner, 0, Math.Min(W, H) / 2), d = y - (H - c);
        return d <= 0 ? W / 2 : W / 2 - c + Math.Sqrt(Math.Max(0, c * c - Math.Min(d, c) * Math.Min(d, c)));
    }

    /// <summary>
    /// Um ponto do caminho por baixo, a <paramref name="off"/> do contorno. <paramref name="u"/>: 0 = ao lado esquerdo na altura
    /// <paramref name="y"/>, 1 = ao lado direito na mesma altura.
    /// </summary>
    public Point Under(double u, double y, double off)
    {
        double c = Math.Clamp(Corner, 0, Math.Min(W, H) / 2), arc = c + off, foot = H - c;
        // Altura abaixo do começo do canto já conta como parte dele.
        double a0 = y > foot ? Math.Asin(Math.Clamp((y - foot) / arc, 0, 1)) : 0, drop = Math.Max(0, foot - y);
        double bend = arc * (Math.PI / 2 - a0), flat = Math.Max(0, W - 2 * c), all = 2 * drop + 2 * bend + flat;
        double s = Math.Clamp(u, 0, 1) * all, mirror = -1;
        if (s > all / 2) { s = all - s; mirror = 1; }
        double x;
        if (s < drop) (x, y) = (W / 2 + off, y + s);
        else if (s < drop + bend)
        {
            double a = a0 + (s - drop) / arc;
            (x, y) = (W / 2 - c + arc * Math.Cos(a), foot + arc * Math.Sin(a));
        }
        else (x, y) = (W / 2 - c - (s - drop - bend), H + off);
        return new Point(mirror * x, y);
    }

    /// <summary>O comprimento desse caminho.</summary>
    public double Lap(double y, double off)
    {
        double c = Math.Clamp(Corner, 0, Math.Min(W, H) / 2), arc = c + off, foot = H - c;
        double a0 = y > foot ? Math.Asin(Math.Clamp((y - foot) / arc, 0, 1)) : 0;
        return 2 * Math.Max(0, foot - y) + 2 * arc * (Math.PI / 2 - a0) + Math.Max(0, W - 2 * c);
    }
}
