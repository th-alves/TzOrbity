namespace TzOrbity;

/// <summary>
/// As barras de tempo do Foco enchendo uma por vez. Há um número só, a frente: 3,4 quer dizer três barras cheias e a
/// quarta em 40%. Assim duas barras nunca enchem juntas, nem ao inverter no meio do caminho.
/// </summary>
public sealed class BarRun(int bars)
{
    const double Tick = 1 / 240d;            // passo fixo: o caminho é o mesmo em qualquer taxa de quadros
    double _speed, _left;

    public int Bars { get; } = bars;
    /// <summary>Onde a frente está, em barras.</summary>
    public double Head { get; private set; }
    /// <summary>Aonde ela vai.</summary>
    public double Target { get; private set; }
    public bool Moving { get; private set; }
    /// <summary>Velocidade da frente, em barras por segundo.</summary>
    public double Speed => _speed;

    /// <summary>Quanto da barra está cheio, de 0 a 1.</summary>
    public double Fill(int bar) => Math.Clamp(Head - bar, 0, 1);

    public void To(double target, bool animate)
    {
        Target = Math.Clamp(double.IsFinite(target) ? target : 0, 0, Bars);
        if (animate && Target != Head) { Moving = true; return; }
        Head = Target;
        _speed = _left = 0;
        Moving = false;
    }

    /// <summary>Anda o tempo; devolve true enquanto a frente não chegou.</summary>
    public bool Step(double dt)
    {
        if (!Moving) return false;
        _left += double.IsFinite(dt) ? Math.Clamp(dt, 0, .25) : 0;
        while (_left >= Tick)
        {
            _left -= Tick;
            double away = Target - Head;
            // O teto de velocidade é o que deixa ver cada barra. Ela sai e chega devagar, e muda de rumo sem tranco.
            _speed += (Math.Clamp(Tz.Bars.Rise * away, -Tz.Bars.Pace, Tz.Bars.Pace) - _speed) * Tz.Bars.Ease * Tick;
            double next = Head + _speed * Tick;
            if ((Target - next) * away <= 0 || (Math.Abs(Target - next) < .002 && Math.Abs(_speed) < .05)) { To(Target, false); return false; }
            Head = next;
        }
        return true;
    }
}
