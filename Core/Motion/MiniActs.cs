namespace TzOrbity;

/// <summary>O que o Mini Orb sabe fazer. Cada gesto conta uma coisa só.</summary>
public enum MiniAct
{
    None,
    // por conta própria
    Glance, Wink, DoubleTake, Yawn, Hop, Flip, Sneeze, Hum, Sigh, Focus,
    // com a ilha
    Nuzzle, Dash, Hang, Peek,
    // com o mouse
    Startle, Recoil, Giggle, Huff, Shy, Sniff, Pounce, Search, Confused, Purr, Poked,
    // com o que acontece no PC
    Cheer, Alarm, Worry, Notice, Groove, Wake,
    // de cada skin
    Jingle, Samba, Bunny, Forro, Cupid, Spook
}

/// <summary>O que solta no meio de um gesto: faíscas, notas, corações, ou uma batida no corpo e na ilha.</summary>
public enum MiniCue { Land, Bump, Sparkle, Note, Puff, Spray, Exclaim, Question, Heart, Sweat, Steam, Confetti, Stars, Snow, Party, Flags, Eggs, Hearts, Bats, Crumbs }

/// <summary>O caminho em volta da ilha que um gesto percorre no lugar de ficar na posição de repouso.</summary>
public enum MiniRoute { None, Press, Lap, Hang, Peek }

/// <summary>
/// A pose de um gesto. Distâncias em raios do corpo (y para baixo), giros em graus. Zero = repouso.
/// </summary>
public readonly record struct MiniPose
{
    public double X { get; init; }
    public double Y { get; init; }
    /// <summary>Positivo estica para cima, negativo agacha.</summary>
    public double Tall { get; init; }
    public double Swell { get; init; }
    public double Tilt { get; init; }
    /// <summary>Volta inteira do rosto, sem passar pela mola da inclinação.</summary>
    public double Spin { get; init; }
    public MiniFace Face { get; init; }
    /// <summary>Quanto o gesto manda no rosto e no olhar.</summary>
    public double Hold { get; init; }
    public double Gaze { get; init; }
    public double LookX { get; init; }
    public double LookY { get; init; }
    public MiniRoute Route { get; init; }
    /// <summary>Quanto ele já saiu do repouso para o caminho, e onde está nele (0 a 1).</summary>
    public double Go { get; init; }
    public double Along { get; init; }
    public double Swing { get; init; }
    /// <summary>Quanto a skin capricha: penas e fitas balançam mais, neve gira.</summary>
    public double Show { get; init; }

    public MiniPose() { Face = MiniFace.Calm; }
}

/// <summary>
/// As coreografias do Mini Orb, com as regras do desenho animado: antecipação, exagero, passagem do ponto e assentamento.
/// Pura: gesto, tempo e lado dão a pose; a física do corpo (<see cref="Jelly"/>) soma inércia por cima.
/// </summary>
public static class MiniActs
{
    public static double Length(MiniAct act) => act switch
    {
        MiniAct.Glance => 1.8, MiniAct.Wink => 1.15, MiniAct.DoubleTake => 1.9, MiniAct.Yawn => 2.9, MiniAct.Hop => 1.25, MiniAct.Flip => 1.7,
        MiniAct.Sneeze => 2.3, MiniAct.Hum => 3.2, MiniAct.Sigh => 2.7, MiniAct.Focus => 2.4,
        MiniAct.Nuzzle => 2.1, MiniAct.Dash => 4.2, MiniAct.Hang => 5.4, MiniAct.Peek => 4.8,
        MiniAct.Startle => 1.35, MiniAct.Recoil => 1.1, MiniAct.Giggle => 1.6, MiniAct.Huff => 2.9, MiniAct.Shy => 2.4, MiniAct.Sniff => 2.3,
        MiniAct.Pounce => 1.6, MiniAct.Search => 2.3, MiniAct.Confused => 2.5, MiniAct.Purr => 2.6, MiniAct.Poked => .8,
        MiniAct.Cheer => 3, MiniAct.Alarm => 2.5, MiniAct.Worry => 3, MiniAct.Notice => 1.6, MiniAct.Groove => 1.9, MiniAct.Wake => 1.6,
        MiniAct.Jingle => 2.8, MiniAct.Samba => 4.2, MiniAct.Bunny => 3, MiniAct.Forro => 3.6, MiniAct.Cupid => 3, MiniAct.Spook => 3.4, _ => 0
    };

    /// <summary>Percorre a ilha em vez de ficar ao lado dela: precisa de espaço livre em volta.</summary>
    public static bool Travels(MiniAct act) => act is MiniAct.Dash or MiniAct.Hang or MiniAct.Peek;

    /// <summary>Quase só os olhos se mexem: 60 quadros bastam, e o processador descansa.</summary>
    public static bool Gentle(MiniAct act) => act is MiniAct.Glance or MiniAct.Wink or MiniAct.Yawn or MiniAct.Hum or MiniAct.Sigh or MiniAct.Focus or MiniAct.Shy or MiniAct.Purr or MiniAct.Worry;

    static readonly (double, MiniCue)[] Silent = [];
    static readonly Dictionary<MiniAct, (double At, MiniCue What)[]> Marks = new()
    {
        [MiniAct.Wink] = [(.42, MiniCue.Sparkle)],
        [MiniAct.DoubleTake] = [(.98, MiniCue.Exclaim)],
        [MiniAct.Hop] = [(.64, MiniCue.Land), (1.0, MiniCue.Land)],
        [MiniAct.Flip] = [(1.0, MiniCue.Land), (1.06, MiniCue.Sparkle)],
        [MiniAct.Sneeze] = [(1.36, MiniCue.Spray)],
        [MiniAct.Hum] = [(.5, MiniCue.Note), (1.2, MiniCue.Note), (1.9, MiniCue.Note)],
        [MiniAct.Sigh] = [(1.3, MiniCue.Puff)],
        [MiniAct.Nuzzle] = [(.62, MiniCue.Bump), (1.06, MiniCue.Bump), (1.3, MiniCue.Heart)],
        [MiniAct.Dash] = [(3.7, MiniCue.Sparkle)],
        [MiniAct.Hang] = [(4.75, MiniCue.Land)],
        [MiniAct.Startle] = [(.1, MiniCue.Exclaim), (.72, MiniCue.Land)],
        [MiniAct.Giggle] = [(.5, MiniCue.Sparkle)],
        [MiniAct.Huff] = [(.55, MiniCue.Steam), (.95, MiniCue.Steam), (1.35, MiniCue.Steam)],
        [MiniAct.Shy] = [(.9, MiniCue.Heart)],
        [MiniAct.Pounce] = [(1.0, MiniCue.Land)],
        [MiniAct.Search] = [(1.5, MiniCue.Question)],
        [MiniAct.Confused] = [(.4, MiniCue.Question), (1.2, MiniCue.Question)],
        [MiniAct.Purr] = [(.35, MiniCue.Heart), (.95, MiniCue.Heart), (1.6, MiniCue.Heart)],
        [MiniAct.Cheer] = [(.3, MiniCue.Confetti), (.66, MiniCue.Land), (1.24, MiniCue.Land), (1.3, MiniCue.Stars)],
        [MiniAct.Alarm] = [(.12, MiniCue.Exclaim), (1.0, MiniCue.Exclaim)],
        [MiniAct.Worry] = [(.5, MiniCue.Sweat), (1.3, MiniCue.Sweat)],
        [MiniAct.Notice] = [(.15, MiniCue.Exclaim)],
        [MiniAct.Groove] = [(.5, MiniCue.Note), (.9, MiniCue.Note), (1.25, MiniCue.Land)],
        [MiniAct.Wake] = [(.35, MiniCue.Puff)],
        [MiniAct.Jingle] = [(.35, MiniCue.Snow), (1.0, MiniCue.Snow), (1.6, MiniCue.Snow)],
        [MiniAct.Samba] = [(.4, MiniCue.Party), (1.5, MiniCue.Party), (2.6, MiniCue.Party), (3.7, MiniCue.Land)],
        [MiniAct.Bunny] = [(.62, MiniCue.Land), (.64, MiniCue.Eggs), (1.28, MiniCue.Land), (1.94, MiniCue.Land), (1.96, MiniCue.Eggs)],
        [MiniAct.Forro] = [(.35, MiniCue.Flags), (1.5, MiniCue.Flags), (3.02, MiniCue.Land), (3.04, MiniCue.Flags)],
        [MiniAct.Cupid] = [(.5, MiniCue.Hearts), (1.2, MiniCue.Heart), (1.7, MiniCue.Hearts)],
        [MiniAct.Spook] = [(1.3, MiniCue.Bats), (1.32, MiniCue.Exclaim), (2.4, MiniCue.Land)]
    };

    /// <summary>Os instantes em que o gesto solta alguma coisa, em ordem.</summary>
    public static ReadOnlySpan<(double At, MiniCue What)> Cues(MiniAct act) => Marks.TryGetValue(act, out var m) ? m : Silent;

    // ---------------- Curvas ----------------

    static double Ease(double t, double a, double b) { double x = Math.Clamp((t - a) / (b - a), 0, 1); return x * x * (3 - 2 * x); }
    static double Hold(double t, double a, double b, double c, double d) => Ease(t, a, b) * (1 - Ease(t, c, d));
    static double Arc(double t, double a, double b) { double x = (t - a) / (b - a); return x is <= 0 or >= 1 ? 0 : 4 * x * (1 - x); }
    static double Wave(double t, double period) => Math.Sin(2 * Math.PI * t / period);
    /// <summary>Um tremor que nasce em <paramref name="a"/> e se desfaz.</summary>
    static double Shiver(double t, double a, double period, double fade) => t <= a ? 0 : Wave(t - a, period) * Math.Exp(-fade * (t - a)) * Math.Min(1, (t - a) / .05);

    /// <summary>Agacha, salta e amassa ao cair. Tempos relativos ao começo do pulo.</summary>
    static (double Y, double Tall) Jump(double t, double at, double air, double high)
    {
        double crouch = Hold(t, at, at + .16, at + .16, at + .26), up = Arc(t, at + .2, at + .2 + air), land = Hold(t, at + .17 + air, at + .25 + air, at + .25 + air, at + .5 + air);
        return (.16 * crouch - high * up + .1 * land, -.26 * crouch + .16 * Arc(t, at + .16, at + .2 + air * .6) - .24 * land);
    }

    /// <param name="side">-1 ou 1. Nos gestos com a ilha e com o mouse, o lado do outro; nos demais, um sorteio.</param>
    public static MiniPose Pose(MiniAct act, double t, double side = 1)
    {
        double end = Length(act);
        if (t <= 0 || t >= end) return new();
        double on = Hold(t, 0, .16, end - .3, end);
        switch (act)
        {
            case MiniAct.Glance:      // um lado, uma piscada no caminho, o outro
            {
                double one = Hold(t, .06, .2, .7, .86), two = Hold(t, .78, .94, 1.45, end), wink = Arc(t, .7, .92);
                return new() { LookX = side * (.95 * one - .8 * two), LookY = -.25 * one + .1 * two, Gaze = Math.Max(one, two), Tilt = side * (6 * one - 5 * two), X = side * (.12 * one - .1 * two),
                    Face = MiniFace.Curious with { Open = 1.05 - .95 * wink, Round = .35 }, Hold = on };
            }
            case MiniAct.Wink:        // toma impulso para trás e joga a piscada
            {
                double back = Hold(t, 0, .16, .2, .34), k = Hold(t, .28, .4, .72, end);
                double shut = -1.02 * k;
                return new() { Tilt = side * (-7 * back + 13 * k), Y = -.14 * k, Tall = -.08 * back + .07 * k, LookX = side * .25 * k, Gaze = k,
                    Face = MiniFace.Glad with { Happy = .35, Left = side < 0 ? shut : 0, Right = side < 0 ? 0 : shut }, Hold = on };
            }
            case MiniAct.DoubleTake:  // olha, volta desinteressado... e olha de novo, arregalado
            {
                double first = Hold(t, .05, .2, .5, .64), snap = Hold(t, .86, .96, 1.45, end), jump = Arc(t, .9, 1.2);
                return new() { LookX = side * (.8 * first + .9 * snap), Gaze = Math.Max(first, snap), Tilt = side * (4 * first + 9 * snap), Y = -.42 * jump, Tall = .16 * Hold(t, .88, .98, 1.1, 1.4),
                    Face = MiniFace.Mix(MiniFace.Calm, MiniFace.Scared, snap), Hold = on };
            }
            case MiniAct.Yawn:        // enche, boceja comprido, sacode e pisca pesado
            {
                double fill = Hold(t, .1, .8, 1.35, 1.7), open = Hold(t, .3, .85, 1.3, 1.65), after = Hold(t, 1.6, 1.8, 2.5, end), blink = Arc(t, 2.0, 2.2) + Arc(t, 2.28, 2.46);
                return new() { Tall = .2 * fill - .12 * Hold(t, 1.6, 1.75, 1.8, 2.1), Y = -.2 * fill, Tilt = side * 9 * fill + 5 * Shiver(t, 1.7, .12, 6), LookY = -.55 * fill, Gaze = fill,
                    Face = MiniFace.Mix(MiniFace.Mix(MiniFace.Drowsy, MiniFace.Yawning, open), MiniFace.Drowsy with { Open = .7 - .6 * blink }, after), Hold = on };
            }
            case MiniAct.Hop:
            {
                var (y, tall) = Jump(t, 0, .44, .95);
                var (y2, tall2) = Jump(t, .6, .2, .22);
                double smile = Hold(t, .15, .35, .95, end);
                return new() { Y = y + y2, Tall = tall + tall2 * .5, Tilt = side * 7 * Arc(t, .2, .64), LookY = -.4 * Arc(t, .15, .6), Gaze = Arc(t, .15, .6), Face = MiniFace.Joy, Hold = smile };
            }
            case MiniAct.Flip:        // cambalhota: agacha fundo, gira no ar e crava
            {
                var (y, tall) = Jump(t, .08, .72, 1.2);
                double turn = Ease(t, .3, .98), proud = Hold(t, 1.0, 1.14, 1.45, end);
                return new() { Y = y, Tall = tall * 1.15, Spin = side * 360 * turn, Tilt = side * 6 * proud, Face = MiniFace.Mix(MiniFace.Intent, MiniFace.Thrilled, proud), Hold = on };
            }
            case MiniAct.Sneeze:      // ah... ah... atchim, e a vergonha
            {
                double one = Hold(t, .1, .4, .45, .62), two = Hold(t, .62, 1.05, 1.24, 1.34), blow = Hold(t, 1.3, 1.37, 1.42, 1.75), shy = Hold(t, 1.7, 1.9, 2.05, end);
                double back = .6 * one + two;
                return new() { Tilt = side * (-13 * back + 17 * blow), Y = -.14 * back + .2 * blow, X = side * (-.12 * back + .3 * blow), Tall = .14 * back - .26 * blow, LookY = -.6 * back + .3 * blow, Gaze = Math.Max(back, blow),
                    Face = MiniFace.Mix(MiniFace.Mix(MiniFace.Fret with { Open = .55 }, MiniFace.Asleep with { Dim = 0 }, blow), MiniFace.Shy, shy), Hold = on };
            }
            case MiniAct.Hum:         // cantarola balançando
            {
                double k = Hold(t, 0, .4, end - .5, end), beat = Wave(t, .92);
                return new() { Tilt = side * 11 * k * beat, X = side * .16 * k * beat, Y = -.12 * k * Math.Abs(beat), Tall = .06 * k * Wave(t, .46), Face = MiniFace.Glad with { Happy = 1.75 + .25 * Wave(t, .46) }, Hold = k };
            }
            case MiniAct.Sigh:        // tédio: olha o teto, enche e murcha
            {
                double k = Hold(t, 0, .35, end - .4, end), fill = Hold(t, .5, 1.05, 1.15, 1.45), sag = Hold(t, 1.25, 1.6, 2.1, end);
                return new() { Tall = .1 * fill - .18 * sag, Y = -.06 * fill + .2 * sag, Tilt = side * 7 * k, LookX = side * .55 * k, LookY = -.7 * k * (1 - sag) + .35 * sag, Gaze = k, Face = MiniFace.Bore with { Open = .82 - .3 * sag, Dim = .2 + .25 * sag }, Hold = k };
            }
            case MiniAct.Focus:       // aperta os olhos e lê alguma coisa
            {
                double k = Hold(t, 0, .25, end - .3, end), line = t < 1.15 ? Ease(t, .25, 1.0) : Ease(t, 1.2, 1.95);
                return new() { LookX = side * (-.7 + 1.4 * line) * k, LookY = .2 * k, Gaze = k, Tilt = side * 4 * k, Tall = -.05 * k, Face = MiniFace.Intent, Hold = k };
            }

            case MiniAct.Nuzzle:      // duas cabeçadinhas na ilha, e carinho
            {
                double back = Hold(t, .1, .36, .4, .56), hit = Hold(t, .46, .62, .66, .84), hit2 = Hold(t, .92, 1.06, 1.45, 1.8);
                return new() { Route = MiniRoute.Press, Go = 1, Along = -.35 * back + hit + hit2, Tilt = side * (-8 * back + 10 * hit + 13 * hit2 + 4 * hit2 * Wave(t, .3)), LookX = side * .7 * on, Gaze = on,
                    Face = MiniFace.Mix(MiniFace.Smug, MiniFace.Tender, Ease(t, .95, 1.1)), Hold = on };
            }
            case MiniAct.Dash:        // rola por baixo da ilha até o outro lado, comemora e volta
            {
                double back = Hold(t, .05, .32, .34, .5), go = Ease(t, .34, 1.7), home = Ease(t, 2.35, 3.6), rest = Hold(t, 1.65, 1.8, 2.2, 2.4), done = Hold(t, 3.55, 3.7, 3.95, end);
                return new() { Route = MiniRoute.Lap, Go = 1, Along = go - home - .03 * back, Tall = -.2 * back - .12 * Hold(t, 1.66, 1.74, 1.76, 1.95) + .1 * rest, Y = -.3 * Arc(t, 1.85, 2.2), LookX = side * .5 * (Hold(t, .3, .4, 1.6, 1.8) - Hold(t, 2.3, 2.45, 3.5, 3.6)), Gaze = .7 * on,
                    Face = MiniFace.Mix(MiniFace.Intent, MiniFace.Joy, Math.Max(rest, done)), Hold = on };
            }
            case MiniAct.Hang:        // escorrega pela lateral, pendura-se embaixo e balança
            {
                double slip = Ease(t, .25, 1.35), hang = Hold(t, 1.2, 1.6, 4.0, 4.4), back = Ease(t, 4.1, 4.75), scare = Hold(t, .1, .4, 1.1, 1.5);
                double swing = hang * (26 * Wave(t - 1.3, 1.25) * Math.Exp(-.28 * Math.Max(0, t - 1.6)));
                return new() { Route = MiniRoute.Hang, Go = 1, Along = slip - back, Swing = swing, Tilt = 0, Tall = .1 * scare + .1 * hang, LookX = side * -.2 * scare + .5 * hang * Wave(t - 1.3, 1.25), LookY = .75 * scare - .1 * hang, Gaze = on,
                    Face = MiniFace.Mix(MiniFace.Mix(MiniFace.Fret, MiniFace.Joy, hang), MiniFace.Intent, Hold(t, 4.1, 4.3, 4.6, end)), Hold = on };
            }
            case MiniAct.Peek:        // some atrás da ilha e espia por baixo dela, em dois lugares
            {
                double hide = Hold(t, .2, .75, 3.85, 4.5), one = Hold(t, 1.0, 1.25, 1.95, 2.12), two = Hold(t, 2.6, 2.76, 3.4, 3.6), move = Ease(t, 2.12, 2.6);
                double dart = one * Wave(t - 1.1, .8);
                return new() { Route = MiniRoute.Peek, Go = hide, Along = move, Swing = Math.Max(one, two), Tilt = side * (8 * one - 10 * two), LookX = .8 * dart + side * -.6 * two, LookY = .35 * (one + two), Gaze = Math.Max(Math.Max(one, two), .6 * hide),
                    Face = MiniFace.Mix(MiniFace.Mix(MiniFace.Smug, MiniFace.Curious, one), MiniFace.Joy, Math.Max(two, Hold(t, 4.1, 4.3, 4.5, end))), Hold = on };
            }

            case MiniAct.Startle:     // salta para longe, treme e confere
            {
                var (y, tall) = Jump(t, -.12, .56, .85);
                double k = Hold(t, 0, .07, .85, end), away = Hold(t, 0, .16, .7, end);
                return new() { X = -side * .55 * away + .05 * k * Wave(t, .07), Y = y * Math.Min(1, t / .05), Tall = tall * Math.Min(1, t / .06) + .1 * k, Tilt = -side * 12 * away, LookX = side * .8 * k, Gaze = k,
                    Face = MiniFace.Mix(MiniFace.Scared, MiniFace.Wary, Ease(t, .75, 1)), Hold = k };
            }
            case MiniAct.Recoil:      // desvia de lado, desconfiado
            {
                double k = Hold(t, 0, .12, .6, end);
                return new() { X = -side * .62 * k, Tilt = -side * 14 * k, Tall = -.12 * Hold(t, .02, .12, .16, .4), LookX = side * .9 * k, Gaze = k, Face = MiniFace.Mix(MiniFace.Scared, MiniFace.Wary, Ease(t, .25, .5)), Hold = k };
            }
            case MiniAct.Giggle:      // cócegas
            {
                double k = Hold(t, 0, .1, end - .35, end), shake = Wave(t, .17);
                return new() { X = .1 * k * shake, Y = -.16 * k * Math.Abs(Wave(t, .34)), Tilt = side * 10 * k * Wave(t, .52), Tall = .09 * k * shake, Face = MiniFace.Joy with { Squint = .3 + .3 * shake, Left = .12 * shake, Right = -.12 * shake }, Hold = k };
            }
            case MiniAct.Huff:        // chega: incha, fica vermelho e vira a cara
            {
                double k = Hold(t, 0, .22, end - .5, end), puff = Hold(t, .1, .5, 1.5, 1.9), turn = Hold(t, 1.5, 1.75, 2.3, end);
                return new() { Swell = .14 * puff, X = .035 * puff * Wave(t, .06), Tall = -.06 * puff, Y = -.06 * puff, Tilt = -side * 10 * turn, LookX = side * (.35 * puff * (1 - turn) - .95 * turn), LookY = -.35 * turn, Gaze = k,
                    Face = MiniFace.Mix(MiniFace.Mad, MiniFace.Grumpy, turn), Hold = k };
            }
            case MiniAct.Shy:         // encolhe, olha para o chão e dá uma espiadinha
            {
                double k = Hold(t, 0, .3, end - .4, end), peek = Hold(t, 1.1, 1.24, 1.6, 1.75);
                return new() { X = -side * .22 * k, Y = .1 * k, Tall = -.13 * k, Tilt = -side * 9 * k + 2.5 * k * Wave(t, .7), LookX = side * (-.6 * k + 1.3 * peek), LookY = .6 * k - .55 * peek, Gaze = k, Face = MiniFace.Shy, Hold = k };
            }
            case MiniAct.Sniff:       // estica-se até o cursor, cheira e inclina a cabeça
            {
                double k = Hold(t, 0, .35, end - .5, end), sniff = Hold(t, .4, .5, 1.1, 1.25) * Math.Max(0, Wave(t, .22)), tip = Hold(t, 1.2, 1.4, 1.8, end);
                return new() { X = side * (.5 * k + .08 * sniff), Tilt = side * (8 * k - 20 * tip), Tall = -.05 * k + .05 * sniff, Y = -.06 * sniff, LookX = side * .7 * k, Gaze = .35 * k, Face = MiniFace.Curious, Hold = k };
            }
            case MiniAct.Pounce:      // rebola, mira e pula no cursor
            {
                double aim = Hold(t, 0, .22, .5, .6), leap = Hold(t, .56, .84, 1.0, end), up = Arc(t, .58, 1.0);
                return new() { X = side * (-.22 * aim + .95 * leap) + .07 * aim * Wave(t, .13), Y = .14 * aim - .75 * up, Tall = -.24 * aim + .14 * up - .2 * Hold(t, .96, 1.04, 1.05, 1.3), Tilt = side * (-5 * aim + 13 * leap), LookX = side * .8 * on, Gaze = .5 * on,
                    Face = MiniFace.Mix(MiniFace.Intent, MiniFace.Joy, Ease(t, .6, .85)), Hold = on };
            }
            case MiniAct.Search:      // cadê?
            {
                double k = Hold(t, 0, .2, end - .35, end);
                return new() { LookX = side * .95 * k * Wave(t, 1.05), LookY = -.15 * k, Gaze = k, X = side * .2 * k * Wave(t, 1.05), Tall = .09 * k, Tilt = side * 6 * k * Wave(t - .1, 1.05) * Math.Min(1, t / .3), Face = MiniFace.Mix(MiniFace.Curious, MiniFace.Fret with { Sad = .6 }, Ease(t, 1.3, 1.6)), Hold = k };
            }
            case MiniAct.Confused:
            {
                double k = Hold(t, 0, .25, end - .4, end), turn = Ease(t, 1.05, 1.35);
                return new() { Tilt = side * 17 * k * (1 - 2 * turn), LookX = side * .4 * k * (1 - 2 * turn), LookY = -.45 * k, Gaze = k, Y = -.06 * k, Face = MiniFace.Puzzled, Hold = k };
            }
            case MiniAct.Purr:        // carinho
            {
                double k = Hold(t, 0, .25, end - .5, end);
                return new() { Tilt = side * 9 * k * Wave(t, 1.3), Tall = -.08 * k + .035 * k * Wave(t, .16), X = side * .08 * k * Wave(t, 1.3), Face = MiniFace.Tender, Hold = k };
            }
            case MiniAct.Poked:
            {
                double k = Hold(t, 0, .06, .3, end);
                return new() { Tall = -.1 * Hold(t, 0, .06, .1, .3) + .1 * Arc(t, .2, .55), Face = MiniFace.Mix(MiniFace.Scared, MiniFace.Glad, Ease(t, .15, .35)), Hold = k };
            }

            case MiniAct.Cheer:       // dois pulos altos com giro e estrelas nos olhos
            {
                var (y1, h1) = Jump(t, 0, .46, 1.05);
                var (y2, h2) = Jump(t, .58, .48, 1.25);
                double k = Hold(t, .1, .28, end - .4, end), sway = Hold(t, 1.4, 1.55, 2.4, 2.8) * Wave(t, .46);
                return new() { Y = y1 + y2 - .12 * Math.Abs(sway), Tall = h1 + h2 * .9, Spin = -side * 360 * Ease(t, .76, 1.24), Tilt = side * (9 * Arc(t, .2, .66) + 10 * sway), X = side * .14 * sway,
                    Face = MiniFace.Mix(MiniFace.Joy, MiniFace.Thrilled, Hold(t, 1.1, 1.3, 2.3, 2.6)), Hold = k, Show = k };
            }
            case MiniAct.Alarm:       // toca feito despertador
            {
                double ring = Hold(t, .05, .12, .72, .85) + Hold(t, .95, 1.02, 1.62, 1.8), k = Hold(t, 0, .08, end - .5, end);
                return new() { X = .13 * ring * Wave(t, .075), Tilt = 9 * ring * Wave(t, .15), Y = -.22 * ring, Tall = .07 * ring, Swell = .04 * ring, Face = MiniFace.Mix(MiniFace.Scared, MiniFace.Glad, Ease(t, 1.75, 2)), Hold = k };
            }
            case MiniAct.Worry:       // bateria no fim
            {
                double k = Hold(t, 0, .3, end - .5, end);
                return new() { X = .03 * k * Wave(t, .09), Tall = -.1 * k, Y = .08 * k, LookX = side * .4 * k * Wave(t, 1.5), LookY = .2 * k, Gaze = .8 * k, Tilt = side * 5 * k * Wave(t, 1.5), Face = MiniFace.Fret, Hold = k };
            }
            case MiniAct.Notice:      // algo chegou na ilha
            {
                double k = Hold(t, 0, .1, end - .45, end), up = Arc(t, .04, .36);
                return new() { X = side * .2 * k, Y = -.5 * up, Tall = .14 * up, Tilt = side * 9 * k, LookX = side * .9 * k, Gaze = k, Face = MiniFace.Curious with { Open = 1.25 }, Hold = k };
            }
            case MiniAct.Groove:      // reconheceu a música
            {
                var (y, tall) = Jump(t, .5, .5, .7);
                double hear = Hold(t, 0, .15, .4, .55), k = Hold(t, .5, .7, end - .35, end);
                return new() { Y = y, Tall = tall, Tilt = side * (10 * hear), Spin = side * 360 * Ease(t, .66, 1.2), LookX = side * .7 * hear, LookY = -.5 * hear, Gaze = hear, Face = MiniFace.Mix(MiniFace.Curious, MiniFace.Joy, Ease(t, .45, .6)), Hold = Math.Max(hear, k) };
            }
            case MiniAct.Wake:        // acorda no susto, sacode e se situa
            {
                double jolt = Arc(t, .05, .4), k = Hold(t, 0, .12, end - .35, end), blink = Arc(t, .62, .78) + Arc(t, .84, 1.0);
                return new() { Y = -.3 * jolt, Tall = .15 * jolt, Tilt = 9 * Shiver(t, .3, .13, 5), LookX = side * .5 * Hold(t, .95, 1.05, 1.2, 1.35), Gaze = k * .8, Face = MiniFace.Mix(MiniFace.Asleep, MiniFace.Curious with { Open = 1.2 - 1.1 * blink }, Ease(t, .06, .22)), Hold = k };
            }

            case MiniAct.Jingle:      // Natal: sacode o globo de neve
            {
                double k = Hold(t, 0, .2, end - .5, end), shake = Hold(t, .15, .3, 1.7, 2.0);
                return new() { Tilt = side * 15 * shake * Wave(t, .42), X = side * .17 * shake * Wave(t, .42), Y = -.2 * shake * Math.Abs(Wave(t, .42)), Tall = .07 * shake * Wave(t, .21), LookY = -.6 * Hold(t, 1.8, 2, 2.4, end), Gaze = Hold(t, 1.8, 2, 2.4, end),
                    Face = MiniFace.Mix(MiniFace.Joy, MiniFace.Curious, Ease(t, 1.8, 2)), Hold = k, Show = k };
            }
            case MiniAct.Samba:       // Carnaval: passo no pé, quadril e giro
            {
                double k = Hold(t, 0, .25, end - .5, end), step = Wave(t, .5), hip = Wave(t, 1), turn = Hold(t, 2.4, 2.41, 9, 10);
                return new() { X = side * .42 * k * hip, Y = -.26 * k * Math.Abs(step), Tall = .11 * k * Wave(t, .25), Tilt = side * 15 * k * Wave(t + .12, .5) * Math.Min(1, t / .3), Spin = side * 360 * Ease(t, 2.4, 3.0) * turn, LookX = side * .5 * k * hip, Gaze = .7 * k,
                    Face = MiniFace.Joy with { Left = .1 * step, Right = -.1 * step }, Hold = k, Show = k };
            }
            case MiniAct.Bunny:       // Páscoa: três pulinhos de coelho
            {
                double y = 0, tall = 0;
                foreach (double at in (ReadOnlySpan<double>)[0, .66, 1.32]) { var (a, b) = Jump(t, at, .42, .85); y += a; tall += b; }
                double k = Hold(t, .1, .3, end - .5, end), wiggle = Hold(t, 2.0, 2.15, 2.4, 2.7);
                return new() { Y = y, Tall = tall, X = side * (.45 * Ease(t, .2, .62) - .9 * Ease(t, .86, 1.28) + .45 * Ease(t, 1.52, 1.94)) + .06 * wiggle * Wave(t, .12), Tilt = side * (8 * Arc(t, .2, .62) - 8 * Arc(t, .86, 1.28) + 8 * Arc(t, 1.52, 1.94)),
                    Face = MiniFace.Joy, Hold = k, Show = k };
            }
            case MiniAct.Forro:       // Festa Junina: dois pra lá, dois pra cá, cumprimenta com o chapéu e salta a fogueira
            {
                double k = Hold(t, 0, .25, end - .4, end), dance = Hold(t, .1, .35, 1.75, 1.95), bow = Hold(t, 1.8, 2.05, 2.25, 2.45), step = Wave(t, .42);
                var (y, tall) = Jump(t, 2.4, .42, 1.05);
                return new() { X = side * .4 * dance * Wave(t, 1.68), Y = y - .16 * dance * Math.Abs(step) + .1 * bow, Tall = tall + .07 * dance * Wave(t, .21) - .12 * bow, Tilt = side * (11 * dance * step + 20 * bow), LookX = side * .5 * dance * Wave(t, 1.68), LookY = .55 * bow, Gaze = Math.Max(.7 * dance, bow),
                    Face = MiniFace.Mix(MiniFace.Joy, MiniFace.Smug, bow), Hold = k, Show = k };
            }
            case MiniAct.Cupid:       // Namorados: suspira, os olhos viram corações e ele flutua
            {
                double k = Hold(t, .1, .35, end - .5, end), lift = Hold(t, .3, .9, 2.0, 2.6), beat = lift * Math.Max(0, Wave(t, .5));
                return new() { Y = -.5 * lift - .08 * lift * Wave(t, 1), Swell = .09 * beat, Tilt = side * 9 * lift * Wave(t, 1.5), LookY = -.2 * k, Gaze = .4 * k, Face = MiniFace.InLove, Hold = k, Show = k };
            }
            case MiniAct.Spook:       // Halloween: apaga, encolhe... e BU
            {
                double low = Hold(t, .1, .6, 1.14, 1.26), boo = Hold(t, 1.22, 1.32, 1.7, 2.05), laugh = Hold(t, 1.9, 2.05, 2.8, end);
                return new() { Swell = -.14 * low + .26 * boo, Y = .24 * low - .3 * boo - .1 * laugh * Math.Abs(Wave(t, .36)), Tall = -.18 * low + .14 * boo, X = .04 * low * Wave(t, .1) + .05 * boo * Wave(t, .08), Tilt = side * (-9 * low + 7 * laugh * Wave(t, .72)), LookX = side * .5 * low, LookY = .2 * low, Gaze = low,
                    Face = MiniFace.Mix(MiniFace.Mix(MiniFace.Mad with { Heat = 0, Dim = 1, Open = .55 }, MiniFace.Scared with { Round = .3, Angry = .8, Heat = .5 }, Ease(t, 1.2, 1.3)), MiniFace.Joy with { Happy = 1 }, Ease(t, 1.85, 2.05)), Hold = Hold(t, 0, .2, end - .4, end), Show = Math.Max(boo, laugh) };
            }
        }
        return new();
    }
}
