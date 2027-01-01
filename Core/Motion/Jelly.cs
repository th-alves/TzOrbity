namespace TzOrbity;

/// <summary>
/// Corpo mole do Mini Orb. O contorno é a soma de dois modos de vibração, como numa gota de verdade: o oval (dois lados) e o
/// de três pontas, que dá o tremor. Cada um é uma mola própria: velocidade estica, freada e batida deixam tremendo.
/// Tudo em raios do corpo e segundos, para a mesma gelatina valer em qualquer tamanho.
/// </summary>
public struct Jelly
{
    const double OvalK = 430, OvalC = 15.5, TriK = 980, TriC = 17;
    /// <summary>Quanto o corpo pode esticar e quanto a borda pode ondular (fração do raio).</summary>
    public const double MostOval = .42, MostTri = .085;

    double _ox, _oy, _ovx, _ovy, _tx, _ty, _tvx, _tvy;

    /// <summary>Um passo. <paramref name="tall"/>: quanto a pose pede de altura (positivo) ou achatamento (negativo).</summary>
    public void Step(double dt, Vector speed, Vector force, double tall)
    {
        double v = speed.Length, s = .30 * Math.Tanh(v * .034), gx = 0, gy = 0;
        if (v > .01)
        {
            // Ângulo dobrado: esticar para a direita e para a esquerda são a mesma forma.
            double c = speed.X / v, n = speed.Y / v;
            gx = s * (c * c - n * n);
            gy = s * 2 * c * n;
        }
        gx -= tall;
        (_ox, _ovx) = Toward(_ox, _ovx, gx, OvalK, OvalC, dt);
        (_oy, _ovy) = Toward(_oy, _ovy, gy, OvalK, OvalC, dt);
        _tvx += Math.Clamp(force.X, -160, 160) * .022 * dt * 10;
        _tvy += Math.Clamp(force.Y, -160, 160) * .022 * dt * 10;
        (_tx, _tvx) = Toward(_tx, _tvx, 0, TriK, TriC, dt);
        (_ty, _tvy) = Toward(_ty, _tvy, 0, TriK, TriC, dt);
    }

    static (double, double) Toward(double x, double v, double to, double k, double c, double dt)
    {
        var (value, velocity) = Spring.Solve(x - to, v, k, c, dt);
        return (value + to, velocity);
    }

    /// <summary>Uma batida: amassa no sentido de <paramref name="along"/> e deixa a borda tremendo.</summary>
    public void Hit(Vector along, double force)
    {
        if (along.LengthSquared < 1e-9) return;
        along.Normalize();
        double a = Math.Atan2(along.Y, along.X);
        _ovx -= force * Math.Cos(2 * a);
        _ovy -= force * Math.Sin(2 * a);
        _tvx += .55 * force * Math.Cos(3 * a);
        _tvy += .55 * force * Math.Sin(3 * a);
    }

    public void Rest() => this = default;
    /// <summary>Tremendo a ponto de se notar: a respiração não conta.</summary>
    public readonly bool Shaking => Math.Abs(_ovx) + Math.Abs(_ovy) + Math.Abs(_tvx) + Math.Abs(_tvy) > .5;
    public readonly bool Calm => Math.Abs(_ox) + Math.Abs(_oy) + Math.Abs(_tx) + Math.Abs(_ty) < .002 && Math.Abs(_ovx) + Math.Abs(_ovy) + Math.Abs(_tvx) + Math.Abs(_tvy) < .02;

    /// <summary>A deformação oval, quase sem mudar a área.</summary>
    public readonly Matrix Oval()
    {
        double s = Math.Sqrt(_ox * _ox + _oy * _oy);
        if (s < 1e-6) return Matrix.Identity;
        double a = .5 * Math.Atan2(_oy, _ox), c = Math.Cos(a), n = Math.Sin(a);
        double g = 1 + MostOval * Math.Tanh(s / MostOval), h = 1 / (1 + .88 * (g - 1));
        return new Matrix(g * c * c + h * n * n, (g - h) * n * c, (g - h) * n * c, g * n * n + h * c * c, 0, 0);
    }

    /// <summary>Quanto a borda sai do círculo no ângulo dado (fração do raio).</summary>
    public readonly double Edge(double angle)
    {
        double m = Math.Sqrt(_tx * _tx + _ty * _ty);
        if (m < 1e-5) return 0;
        double k = MostTri * Math.Tanh(m / MostTri) / m;
        return k * (_tx * Math.Cos(3 * angle) + _ty * Math.Sin(3 * angle));
    }
}
