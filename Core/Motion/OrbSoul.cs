namespace TzOrbity;

/// <summary>O que o Mini Orb percebe à volta dele.</summary>
public enum OrbNews
{
    // mouse
    Rush, Approach, Linger, Tickle, Tease, Pet, Lost, Click,
    // PC
    MusicOn, MusicOff, DownloadOn, DownloadDone, TimerDone, TaskDone, BatteryLow, Notice, UserBack
}

/// <summary>
/// O temperamento do Mini Orb: energia, alegria, curiosidade, irritação e apego sobem e descem com o que acontece e voltam
/// devagar ao normal. Dele saem o que fazer sozinho, como reagir e a cara de fundo. Lembra dos últimos gestos para não se
/// repetir. Sem relógio nem tela: quem chama diz quanto tempo passou. Nada disso é gravado.
/// </summary>
public sealed class OrbSoul(Random rng)
{
    public double Energy { get; private set; } = .8;
    public double Joy { get; private set; } = .35;
    public double Curiosity { get; private set; } = .5;
    public double Annoyance { get; private set; }
    public double Fondness { get; private set; } = .3;
    /// <summary>Tempo sem ninguém por perto (s).</summary>
    public double Alone { get; private set; }
    public bool Asleep { get; private set; }

    readonly MiniAct[] _recent = new MiniAct[6];
    int _at;
    double _clock, _quietUntil;

    /// <summary>Acorda, dorme e esfria com o passar do tempo. <paramref name="night"/>: de madrugada ele cansa antes.</summary>
    public void Pass(double dt, bool music = false, bool night = false)
    {
        if (!(dt > 0)) return;
        _clock += dt;
        Alone += dt;
        double Toward(double x, double to, double seconds) => to + (x - to) * Math.Exp(-dt / seconds);
        Energy = Asleep ? Math.Min(1, Energy + dt / 150) : music ? Toward(Energy, .85, 60) : Math.Max(0, Energy - dt / (night ? 200 : 420));
        Joy = Toward(Joy, music ? .7 : .35, 70);
        Curiosity = Toward(Curiosity, .5, 45);
        Annoyance = Toward(Annoyance, 0, 9);
        Fondness = Toward(Fondness, .3, 900);
    }

    /// <summary>Cansado e sozinho: hora de cochilar.</summary>
    public bool WantsNap(bool night) => !Asleep && Alone > (night ? 45 : 75) && Energy < (night ? .75 : .6) || !Asleep && Alone > 150;
    public void Sleep() => Asleep = true;
    public bool Wake() { bool was = Asleep; Asleep = false; Alone = 0; if (was) Energy = Math.Max(.45, Energy); return was; }

    /// <summary>Como reage ao que percebeu. <see cref="MiniAct.None"/>: percebeu, mas não se mexe por isso.</summary>
    public MiniAct Feel(OrbNews news)
    {
        void Add(double joy = 0, double anger = 0, double curiosity = 0, double fond = 0, double energy = 0)
        {
            Joy = Math.Clamp(Joy + joy, -1, 1); Annoyance = Math.Clamp(Annoyance + anger, 0, 1.2); Curiosity = Math.Clamp(Curiosity + curiosity, 0, 1);
            Fondness = Math.Clamp(Fondness + fond, 0, 1); Energy = Math.Clamp(Energy + energy, 0, 1);
        }
        bool pc = news >= OrbNews.MusicOn, reflex = news is OrbNews.Rush or OrbNews.Tease or OrbNews.Tickle or OrbNews.Pet or OrbNews.Click;
        if (!pc) Alone = 0;
        // Irritação, carinho e sustos passam na frente; o resto espera a vez para ele não virar um boneco de mola.
        bool busy = _clock < _quietUntil && !reflex && !pc;
        MiniAct act = MiniAct.None;
        switch (news)
        {
            case OrbNews.Rush:
                Add(anger: .34, curiosity: -.1);
                act = Annoyance > .85 ? MiniAct.Huff : _recent[Prior] is MiniAct.Startle ? MiniAct.Recoil : MiniAct.Startle;
                break;
            case OrbNews.Approach:
                Add(curiosity: .18);
                act = busy ? MiniAct.None : Annoyance > .5 ? MiniAct.Recoil : Fondness > .65 && rng.NextDouble() < .35 ? MiniAct.Shy : rng.NextDouble() < .45 ? MiniAct.Notice : MiniAct.None;
                break;
            case OrbNews.Linger:
                Add(curiosity: .2, fond: .02);
                act = busy ? MiniAct.None : Annoyance > .5 ? MiniAct.Huff : Joy > .4 && Energy > .4 && rng.NextDouble() < .45 ? MiniAct.Pounce : MiniAct.Sniff;
                break;
            case OrbNews.Tickle: Add(joy: .22, anger: .12, fond: .03, energy: .05); act = MiniAct.Giggle; break;
            case OrbNews.Tease: Add(joy: -.3, anger: .8); act = MiniAct.Huff; break;
            case OrbNews.Pet: Add(joy: .3, anger: -.6, fond: .1); act = Annoyance > .55 ? MiniAct.Shy : MiniAct.Purr; break;
            case OrbNews.Lost: act = busy || Curiosity < .55 ? MiniAct.None : MiniAct.Search; Add(curiosity: -.25); break;
            case OrbNews.Click: Add(joy: .15, fond: .04, energy: .1); act = MiniAct.Poked; break;
            case OrbNews.MusicOn: Add(joy: .3, energy: .3); act = MiniAct.Groove; break;
            case OrbNews.MusicOff: Add(joy: -.12); act = MiniAct.Confused; break;
            case OrbNews.DownloadOn: Add(curiosity: .2); act = MiniAct.Focus; break;
            case OrbNews.DownloadDone: Add(joy: .4, energy: .15); act = MiniAct.Cheer; break;
            case OrbNews.TaskDone: Add(joy: .4); act = MiniAct.Cheer; break;
            case OrbNews.TimerDone: Add(energy: .3); act = MiniAct.Alarm; break;
            case OrbNews.BatteryLow: Add(joy: -.3, energy: -.3); act = MiniAct.Worry; break;
            case OrbNews.Notice: Add(curiosity: .1); act = MiniAct.Notice; break;
            case OrbNews.UserBack: Add(joy: .2, energy: .2); act = MiniAct.Hop; break;
        }
        if (act != MiniAct.None) Did(act);
        return act;
    }

    int Prior => (_at + _recent.Length - 1) % _recent.Length;
    /// <summary>Guarda o gesto na memória curta e dá um respiro antes do próximo.</summary>
    public void Did(MiniAct act)
    {
        _recent[_at] = act;
        _at = (_at + 1) % _recent.Length;
        _quietUntil = _clock + MiniActs.Length(act) + 2.2;
        Energy = Math.Max(0, Energy - (MiniActs.Travels(act) ? .035 : .012));
    }

    /// <summary>O que dá vontade de fazer agora, sem ninguém pedir.</summary>
    /// <param name="roam">Há espaço para dar voltas na ilha.</param>
    /// <param name="own">O gesto da skin, se houver.</param>
    public MiniAct Idle(bool roam, bool island, MiniAct own = MiniAct.None)
    {
        Span<(MiniAct Act, double Want)> some =
        [
            (MiniAct.Glance, 2.2 + Curiosity), (MiniAct.Wink, .4 + 1.2 * Fondness + .4 * Joy), (MiniAct.DoubleTake, .3 + .9 * Curiosity),
            (MiniAct.Hop, 1.6 * Energy * (.4 + Joy)), (MiniAct.Flip, 1.3 * Energy * Energy * (.4 + Joy)), (MiniAct.Hum, 1.6 * Math.Max(0, Joy)),
            (MiniAct.Sneeze, .3), (MiniAct.Focus, .7), (MiniAct.Yawn, 2.6 * Math.Max(0, .55 - Energy)), (MiniAct.Sigh, Alone > 25 ? 1.1 * (1.1 - Energy) : 0),
            (MiniAct.Nuzzle, island ? .7 + 1.2 * Fondness : 0), (MiniAct.Dash, roam ? 1.5 * Energy : 0), (MiniAct.Hang, roam ? .5 + .9 * Energy : 0),
            (MiniAct.Peek, roam ? .5 + .9 * Curiosity : 0), (own, own == MiniAct.None ? 0 : 2.6)
        ];
        double sum = 0;
        for (int i = 0; i < some.Length; i++)
        {
            // Quanto mais recente, menos vontade; o último nunca se repete.
            for (int back = 1; back <= _recent.Length; back++)
                if (_recent[(_at + _recent.Length - back) % _recent.Length] == some[i].Act) { some[i].Want *= back == 1 ? 0 : .12 * back; break; }
            sum += some[i].Want = Math.Max(0, some[i].Want);
        }
        double roll = rng.NextDouble() * sum;
        foreach (var (act, want) in some)
            if ((roll -= want) < 0 && want > 0) { Did(act); return act; }
        return MiniAct.None;
    }

    /// <summary>A cara de quando não está fazendo nada em especial.</summary>
    public MiniFace Mood(bool night = false)
    {
        if (Asleep) return MiniFace.Asleep;
        var face = MiniFace.Calm;
        double tired = Math.Clamp((.42 - Energy) / .42, 0, 1) * (night ? 1 : .85), glad = Math.Clamp((Joy - .5) / .5, 0, 1), cross = Math.Clamp((Annoyance - .3) / .6, 0, 1);
        face = MiniFace.Mix(face, MiniFace.Curious, .22 * Math.Clamp((Curiosity - .5) / .4, 0, 1));
        face = MiniFace.Mix(face, MiniFace.Glad, .55 * glad);
        face = MiniFace.Mix(face, MiniFace.Drowsy, .7 * tired);
        return MiniFace.Mix(face, MiniFace.Grumpy, .85 * cross);
    }

    /// <summary>Quanto falta para a próxima ideia (s), já com a disposição dele.</summary>
    public double NextIdea() => (5.5 + 6.5 * rng.NextDouble()) * (1.35 - .5 * Energy);
}

/// <summary>
/// Entende o que o mouse está fazendo com ele: chegou devagar, veio correndo, ficou parado, faz cócegas, provoca ou faz
/// carinho. Distâncias em DIP a partir do centro do corpo.
/// </summary>
public sealed class PointerSense
{
    const double Near = 3.3, Over = 1.08;      // raios do corpo
    Point _last;
    double _t, _seenAt = -1, _still, _stroke, _nearFor, _speed;
    bool _near, _over, _asked;
    readonly double[] _passes = new double[8];
    int _pass;

    public bool IsNear => _near;
    /// <summary>Velocidade do cursor, suavizada (DIP/s), e há quanto tempo ele não se mexe.</summary>
    public double Speed => _speed;
    public double Still => _still;

    public void Reset() { _seenAt = -1; _near = _over = _asked = false; _still = _stroke = _nearFor = _speed = 0; Array.Clear(_passes); }

    /// <param name="at">Cursor em relação ao centro do corpo.</param>
    /// <param name="move">Cursor em coordenadas fixas: o corpo se mexe sozinho, e isso não conta como movimento do mouse.</param>
    public OrbNews? Feel(Vector at, Point move, double radius, double dt)
    {
        _t += dt;
        double gone = _seenAt < 0 ? 0 : (move - _last).Length;
        bool first = _seenAt < 0;
        _last = move; _seenAt = _t;
        double now = gone / Math.Max(dt, .004);
        _speed += (now - _speed) * (1 - Math.Exp(-dt / .05));
        _still = gone > .4 ? 0 : _still + dt;
        double d = at.Length / Math.Max(1, radius);
        bool wasNear = _near, wasOver = _over;
        // Sair pede um pouco mais de distância que entrar: na beirada ele não fica em dúvida.
        _near = d < Near * (wasNear ? 1.2 : 1);
        _over = d < Over * (wasOver ? 1.15 : 1);
        if (first) return null;
        if (!_near)
        {
            _asked = false; _stroke = 0;
            double stayed = _nearFor;
            _nearFor = 0;
            return wasNear && stayed > 1.3 ? OrbNews.Lost : null;
        }
        _nearFor += dt;
        if (_over && !wasOver)
        {
            _passes[_pass++ % _passes.Length] = _t;
            int n = 0;
            foreach (double p in _passes) if (p > 0 && _t - p < 3.2) n++;
            if (n >= 7) { Array.Clear(_passes); return OrbNews.Tease; }
            if (n is 3 or 5) return OrbNews.Tickle;
        }
        if (!wasNear) return Math.Max(now, _speed) > 1250 ? OrbNews.Rush : Math.Max(now, _speed) > 120 ? OrbNews.Approach : null;
        if (_over && gone > 0 && _speed is > 25 and < 700 && (_stroke += gone) > 95) { _stroke = 0; return OrbNews.Pet; }
        if (!_over) _stroke = 0;
        if (!_asked && _still > 1.3) { _asked = true; return OrbNews.Linger; }
        if (_asked && _still == 0 && _nearFor > 9) { _asked = false; _nearFor = 1.4; }
        return null;
    }
}
