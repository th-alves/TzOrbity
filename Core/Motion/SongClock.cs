namespace TzOrbity;

/// <summary>
/// O tempo da música, liso. O player conta a posição aos trancos (e às vezes volta uns décimos): aqui ela anda sozinha entre uma
/// leitura e outra, corrige a diferença pequena aos poucos e só pula quando a pessoa pulou.
/// </summary>
internal sealed class SongClock
{
    internal const double Jump = .7, Every = .25;
    double _at, _since = double.MaxValue, _off;
    bool _known;

    internal double Now => _at;

    internal void Reset() { _known = false; _since = double.MaxValue; _off = 0; }

    /// <summary>Anda <paramref name="dt"/> segundos. <paramref name="read"/> pergunta ao player, e só é chamado de vez em quando.</summary>
    /// <param name="rate">A velocidade do player: num vídeo em 2x, a letra anda o dobro.</param>
    internal double Step(double dt, bool playing, Func<double> read, double rate = 1)
    {
        _since += dt;
        if (playing && _known) _at += dt * rate;
        if (!_known || _since >= Every)
        {
            _since = 0;
            double real = read();
            if (!_known || !playing || Math.Abs(real - _at) > Jump) { _at = real; _off = 0; _known = true; }
            else _off = real - _at;
        }
        if (playing && _off != 0)
        {
            // No máximo 12% mais rápido ou mais devagar: a letra nunca anda para trás.
            double fix = Math.Clamp(_off * Math.Min(1, dt * 2.5), -dt * rate * .12, dt * rate * .12);
            _at += fix;
            _off -= fix;
        }
        return _at;
    }
}
