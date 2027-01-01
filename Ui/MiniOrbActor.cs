namespace TzOrbity;

/// <summary>Um lugar para morar ao lado da pílula: o ponto em que encosta, a direção para fora e a folga.</summary>
readonly record struct MiniDock(Point Edge, Vector Away, double Gap)
{
    /// <summary>
    /// Encaixado na borda de baixo da pílula: o centro dele, abaixo do topo dela. Metade fica dentro, e a ilha o envolve numa bolsa.
    /// </summary>
    public double? Seat { get; init; }
    public bool Docked => Seat != null;
}

/// <summary>O que há em volta dele neste quadro. Tudo no espaço da pílula (<see cref="MiniTrack"/>), em DIP.</summary>
readonly record struct MiniScene(MiniTrack Pill, Rect Area)
{
    /// <summary>A mini ilha do download, ou vazio.</summary>
    public Rect Download { get; init; } = Rect.Empty;
    /// <summary>A mini ilha do agente, ou vazio.</summary>
    public Rect Agent { get; init; } = Rect.Empty;
    /// <summary>Onde está a mini ilha da chamada do Discord.</summary>
    public Rect Call { get; init; } = Rect.Empty;
    /// <summary>O cursor, no espaço da pílula e em coordenadas que não andam com a ilha.</summary>
    public Point? Cursor { get; init; }
    public Point CursorFixed { get; init; }
    public bool Pressed { get; init; }
    /// <summary>Foco ou trabalho em primeiro plano: só pisca e olha.</summary>
    public bool Quiet { get; init; }
    public bool Night { get; init; }
    /// <summary>Ninguém mexe no PC há minutos: ele dorme, e dormindo pode até parar de ser desenhado.</summary>
    public bool Away { get; init; }
    public bool Music { get; init; }
    /// <summary>Grave do momento (0 a 1), ou negativo quando ninguém está medindo o som.</summary>
    public double Bass { get; init; } = -1;
    /// <summary>Andamento do download: null = nenhum; negativo = tamanho desconhecido.</summary>
    public double? Loading { get; init; }
    /// <summary>Tamanho dos gestos: menor no movimento discreto.</summary>
    public double Force { get; init; } = 1;
    /// <summary>De quanto em quanto tempo ele inventa alguma coisa.</summary>
    public double Lull { get; init; } = 1;
}

/// <summary>
/// O Mini Orb: junta temperamento (<see cref="OrbSoul"/>), gestos (<see cref="MiniActs"/>), corpo mole (<see cref="Jelly"/>),
/// skin e partículas num personagem só. Não sabe de janelas nem de relógio: recebe a cena e o tempo, e se desenha.
/// </summary>
sealed class MiniOrbActor
{
    public enum Phase { Hidden, Splitting, Free, Joining }
    public const double JoinTime = .3;
    const double SplitTime = (Goo.Pull + Goo.Settle) / DownloadDot.Slow;

    readonly Random _rng;
    readonly OrbSoul _soul;
    readonly PointerSense _sense = new();
    readonly MiniSparks _sparks;
    public MiniOrbBody Body { get; } = new();

    MiniScene _scene;
    MiniDock _home;
    Phase _phase;
    double _t, _time = 1.3, _flow = .4, _excited, _r = 14;
    Point _base, _at, _from;
    Vector _speed, _smooth, _force, _carry, _carryV, _lean, _baseV;
    double _pop, _popV;
    Jelly _jelly;
    MiniFace _face = MiniFace.Asleep;
    double _tilt, _tiltV, _spin, _lookX, _lookY, _lookVx, _lookVy, _swell, _show, _opacity = 1;
    double _carryTilt, _carryTall, _carrySwell;
    MiniAct _act;
    double _actT, _side = 1, _dip;
    bool _own;
    MiniPose _pose = new();
    double _nextIdea = 5, _nextBlink = 2.5, _lid = -1, _nextDart = 2, _dartX, _dartY, _snore;
    int _blinks;
    OrbNews? _news;
    double _newsFor;
    double _beat, _bassMean = .3, _sway = 1, _sinceBeat, _dance, _danced, _nextNote = 1;
    Point? _pivot;
    Brush _fill = K.Bg;
    bool _still = true;
    double _pouch, _pouchV;             // o quanto a bolsa está formada: 0 a 1, com um balanço
    Geometry? _bag;
    (double H, double C, double R, double Reach) _bagKey;

    public MiniOrbActor(Random? rng = null)
    {
        _rng = rng ?? new Random();
        _soul = new OrbSoul(_rng);
        _sparks = new MiniSparks(_rng);
    }

    public Phase State => _phase;
    public MiniAct Doing => _act;
    public OrbSoul Soul => _soul;
    public Point At => _at;
    public double Radius => _r;
    public MiniDock Home => _home;
    public double Opacity => _opacity;
    /// <summary>O quanto ele brilha agora.</summary>
    public double Energy { get; private set; } = .6;
    /// <summary>Bateu na ilha: -1 ou 1, para onde ela é empurrada.</summary>
    public event Action<double>? Bumped;

    /// <summary>
    /// Mais lento quando nada pede pressa: quem respira parado não precisa de 144 quadros. Encaixado, ele balança dois ou três pontos:
    /// até 45 DIP/s, de um quadro para outro a 60 por segundo o corpo anda menos de um pixel, e mais quadros não mudam a imagem.
    /// </summary>
    public double Pace =>
        _phase == Phase.Free && _soul.Asleep && _act == MiniAct.None && !_jelly.Shaking ? (_sparks.Alive > 0 ? 1 / 30d : 1 / 12d) :
        _phase != Phase.Free || _act != MiniAct.None && !MiniActs.Gentle(_act) || _scene.Pressed ? 0 :
        _speed.LengthSquared > (_home.Docked ? 45 * 45 : 90) || !_home.Docked && _dance > .6 || _sense.IsNear && _sense.Still < .8 || _jelly.Shaking ? 0 :
        _act != MiniAct.None || _sparks.Alive > 0 ? 1 / 60d :
        _home.Docked && (_dance > .6 || _speed.LengthSquared > 90) ? MotionHost.Even :
        _dance > .05 || _sense.Still < 1.2 && _scene.Cursor is { } c && (c - _at).LengthSquared < 260 * 260 ? 1 / 45d : 1 / 30d;

    /// <summary>Dormindo, assentado e sem ninguém para ver: dá para parar o relógio até alguém voltar.</summary>
    public bool Resting => _phase == Phase.Free && _restFor > 3;      // saindo ou entrando, precisa do relógio mesmo que dormisse
    double _restFor;

    internal string Why => string.Create(CultureInfo.InvariantCulture, $"{_phase} {_act} faíscas {_sparks.Alive} apertado {_scene.Pressed} v {_speed.Length:0.0} dança {_dance:0.00} perto {_sense.IsNear} parado {_sense.Still:0.0} gelatina {_jelly.Calm} dorme {_soul.Asleep}");

    // ---------------- Entradas ----------------

    /// <summary>A cor da ilha mudou: a bolsa acompanha.</summary>
    public void Dress(Brush fill) => _fill = fill;

    public bool Wear(int skin) => Body.Wear(skin, _phase == Phase.Free && !_still);

    /// <summary>Algo aconteceu. Se ele estiver escondido ou ocupado, guarda por alguns segundos.</summary>
    public void Tell(OrbNews news) { _news = news; _newsFor = 12; }

    /// <summary>Raio para esta pílula. A skin precisa caber entre ele e o alto da tela.</summary>
    internal static (double R, double Y) Fit(double height, double top, double crown)
    {
        double r = Math.Clamp(height * .87, 20, 37) * .46;
        if (crown <= 0) return (r, height / 2);
        r = Math.Min(r, Math.Max(8, (height / 2 + 9 - 1 - top) / (1 + crown)));
        return (r, Math.Max(height / 2, top + 1 + r * (1 + crown)));
    }

    /// <summary>Raio e centro dele encaixado numa pílula desta altura: abaixo do horário, com ou sem chapéu.</summary>
    internal static (double R, double Y) Seat(double height, double crown)
    {
        double r = Math.Clamp(height * .355, 8.5, 20), clock = height / 2 + IslandWindow.ClockSize(height) * .37;
        return (r, Math.Max(height * 1.1, clock + 2 + r * (1 + crown)));
    }

    /// <summary>Quanto a bolsa desce abaixo da pílula.</summary>
    internal static double PouchDeep(double height, double r, double seat) => seat - height + r + height * .055;

    internal Point HomeAt => _home.Seat is { } seat ? new Point(_home.Edge.X, seat) : _home.Edge + _home.Away * (_home.Gap + _r);
    /// <summary>O tamanho dele enquanto a bolsa se forma: sai de dentro da ilha crescendo.</summary>
    double Grown => _home.Docked && !_still ? Goo.Ease((_pouch - .15) / .7) : 1;
    internal double Pouch => _pouch;

    /// <summary>Põe parado no lugar, sem animação nenhuma.</summary>
    public void Place(in MiniScene scene, MiniDock home, double radius)
    {
        (_scene, _home, _r) = (scene, home, Math.Max(1, radius));
        Reset();
        _phase = Phase.Free;
        _still = true;
        _pouch = _home.Docked ? 1 : 0;
        _base = _at = HomeAt;
        _face = MiniFace.Calm;
    }

    /// <summary>Nasce da pílula. <paramref name="fill"/>: a cor do pescoço, a mesma da ilha.</summary>
    public void Split(in MiniScene scene, MiniDock home, double radius, Brush fill)
    {
        bool again = _phase is not Phase.Hidden && !_still;
        if (!again) { Reset(); _face = MiniFace.Asleep; }
        _from = _at;
        (_scene, _home, _r, _fill) = (scene, home, Math.Max(1, radius), fill);
        Stop();
        _phase = Phase.Splitting;
        _still = false;
        _t = again ? Goo.Pull / DownloadDot.Slow + .001 : 0;
        if (!again) _at = _base = _home.Docked ? HomeAt : _home.Edge - _home.Away * _r;
        _fromLeft = again ? 1 : 0;
    }
    double _fromLeft;

    /// <summary>O lar andou (a pílula mudou de largura): ele vai atrás.</summary>
    public void Move(MiniDock home, double radius) { _home = home; _r += (Math.Max(1, radius) - _r) * (_still ? 1 : .35); if (_still) _base = _at = HomeAt; }

    public void Join(in MiniScene scene, Brush fill)
    {
        if (_phase is Phase.Hidden or Phase.Joining) return;
        _scene = scene;
        _fill = fill;
        // Quem está embaixo entra por baixo.
        if (!_home.Docked && _at.Y > scene.Pill.H && Math.Abs(_at.X) < scene.Pill.W / 2) _home = _home with { Edge = new Point(_at.X, scene.Pill.H), Away = new Vector(0, 1) };
        Stop();
        _from = _at;
        _phase = Phase.Joining;
        _t = 0;
    }

    public void Hide() { _phase = Phase.Hidden; Reset(); }

    void Stop() { _act = MiniAct.None; _pose = new(); _spin = 0; _dip = 0; _pivot = null; }

    void Reset()
    {
        Stop();
        _speed = _smooth = _force = _carry = _carryV = _lean = _baseV = default;
        _carryTilt = _carryTall = _carrySwell = _tilt = _tiltV = _lookX = _lookY = _lookVx = _lookVy = _swell = _show = _dance = _danced = _pop = _popV = 0;
        _opacity = 1; _lid = -1; _snore = _restFor = 0; _fromLeft = 0;
        _pouch = _pouchV = 0;
        _jelly.Rest(); _sparks.Clear(); _sense.Reset();
        _soul.Wake();
        _nextIdea = 3 + 4 * _rng.NextDouble();
    }

    // ---------------- Quadro ----------------

    /// <summary>Anda <paramref name="dt"/>. Devolve false quando terminou de entrar na ilha.</summary>
    public bool Step(double dt, in MiniScene scene)
    {
        if (_phase == Phase.Hidden || !(dt > 0)) return _phase != Phase.Hidden;
        dt = Math.Min(dt, .1);
        _scene = scene;
        _time += dt; _t += dt;
        _flow += dt * (.42 + .7 * _excited + .5 * _beat * _dance) * (_soul.Asleep ? .45 : 1);
        _news = (_newsFor -= dt) > 0 ? _news : null;
        // Nasce com um balanço; volta para a ilha sem ele.
        (_pouch, _pouchV) = _phase != Phase.Joining && _home.Docked ? Toward(_pouch, _pouchV, 1, 210, 17, dt) : Toward(_pouch, _pouchV, 0, 900, 60, dt);

        Point next;
        switch (_phase)
        {
            case Phase.Splitting: next = Splitting(dt); break;
            case Phase.Joining:
                if (_t >= JoinTime) { Hide(); return false; }
                next = Joining();
                break;
            default: Live(dt); next = Free(dt); break;
        }
        if (!_home.Docked) next.Y = Keep(next.Y);

        // A velocidade vem de onde ele realmente está, então vale para gestos, molas e empurrões da ilha.
        var speed = (next - _at) / dt / _r;
        if (speed.LengthSquared > 6400) speed *= 80 / speed.Length;
        double follow = 1 - Math.Exp(-dt * 42);
        var smooth = _smooth + (speed - _smooth) * follow;
        _force = (smooth - _smooth) / dt;
        _smooth = smooth;
        _speed = smooth * _r;
        _at = next;
        double soft = scene.Force;
        _jelly.Step(dt, smooth * soft, _force * soft, (_pose.Tall + _carryTall) * soft + .022 * Math.Sin(_time * (_soul.Asleep ? 1.1 : 1.8)) * (_soul.Asleep ? 1.7 : 1) - (scene.Pressed ? .16 : 0) + .05 * _beat * _dance);

        Face(dt);
        double energy = _soul.Asleep ? .3 : .62 + .3 * _excited + .1 * Math.Sin(_time * 1.3) + .15 * _beat * _dance;
        Energy += (Math.Clamp(energy, 0, 1) - Energy) * (1 - Math.Exp(-dt * 6));
        Body.Costume?.Advance(new RigInput(_time, _force, Turn - _spin, _lookX, _lookY, Energy, _beat * _dance, _show));
        _sparks.Step(dt);
        return true;
    }

    double Turn => _tilt + _pose.Tilt * _scene.Force + _carryTilt + _spin;

    /// <summary>Perto do alto da tela ele amassa contra a borda em vez de sair dela.</summary>
    double Keep(double y)
    {
        double top = _scene.Area.Top + _r * .96;
        return y >= top + 4 || _pivot != null ? y : top + 4 * Math.Exp((y - top - 4) / 4);
    }

    Point Splitting(double dt)
    {
        if (_home.Docked)
        {
            _fromLeft = Math.Max(0, _fromLeft - dt / .34);
            var seat = HomeAt + (_from - HomeAt) * Goo.Ease(_fromLeft);
            if (_t >= SplitTime) { _phase = Phase.Free; _base = seat; _baseV = default; _t = 0; if (_news == null) _nextIdea = 2.2 + 3 * _rng.NextDouble(); }
            return seat;
        }
        double t = _t * DownloadDot.Slow;
        var (gap, age) = Goo.Split(t, -2 * _r, _home.Gap);
        var p = _home.Edge + _home.Away * (gap + _r);
        if (_fromLeft > 0)
        {
            _fromLeft = Math.Max(0, _fromLeft - dt / .34);
            p = _from + (p - _from) * Goo.Ease(1 - _fromLeft);
        }
        _opacity += (1 - _opacity) * (1 - Math.Exp(-dt * 18));
        if (age >= 0 && age - dt * DownloadDot.Slow < 0)
        {
            // Rompeu: a borda chicoteia e ele abre os olhos.
            _jelly.Hit(_home.Away, 5.5 * _scene.Force);
            _sparks.Burst(MiniCue.Crumbs, _home.Edge + _home.Away * (_home.Gap / 2), _r, _home.Away.X);
            if (_home.Away.X != 0) Bumped?.Invoke(-_home.Away.X * .6);
        }
        if (_t >= SplitTime)
        {
            _phase = Phase.Free;
            _base = p; _baseV = default; _t = 0;
            if (_news == null) _nextIdea = 2.2 + 3 * _rng.NextDouble();
        }
        return p;
    }

    Point Joining()
    {
        double u = Math.Clamp(_t / JoinTime, 0, 1);
        // Encaixado, afunda no lugar enquanto a bolsa se desfaz.
        if (_home.Docked) { _opacity = 1 - Goo.Ease(u / .6); return _from; }
        // Recua um nada, e se joga.
        double go = u < .25 ? -.12 * Math.Sin(Math.PI * u / .25) : Math.Pow((u - .25) / .75, 1.7);
        var into = Gate - _home.Away * (_r * 1.15);
        _opacity = 1 - Goo.Ease((u - .72) / .28);
        return _from + (into - _from) * go;
    }

    /// <summary>Onde a ilha está agora no lado em que ele encosta: ela cresce enquanto ele entra.</summary>
    Point Gate => _home.Away.X != 0
        ? new Point(_home.Away.X * _scene.Pill.Side(Math.Min(_home.Edge.Y, _scene.Pill.H)), _home.Edge.Y)
        : new Point(_home.Edge.X, _home.Away.Y > 0 ? _scene.Pill.H : 0);

    // ---------------- Cabeça ----------------

    bool Roams(bool lap)
    {
        if (_home.Away.X == 0 || _scene.Pill.W < 4.4 * _r) return false;
        double low = _scene.Pill.H + 2 * _r + 12;
        if (low > _scene.Area.Bottom) return false;
        var far = new Point(-HomeAt.X, HomeAt.Y);
        var box = new Rect(far.X - _r - 2, far.Y - _r - 2, 2 * _r + 4, 2 * _r + 4);
        return !lap || _scene.Area.Contains(box) && !_scene.Download.IntersectsWith(box);
    }

    void Live(double dt)
    {
        bool music = _scene.Music && !_scene.Quiet;
        _soul.Pass(dt, music, _scene.Night);
        Beat(dt, music);

        OrbNews? touch = null;
        if (_scene.Cursor is { } cursor && !_scene.Away) touch = _sense.Feel(cursor - _at, _scene.CursorFixed, _r, dt);
        else _sense.Reset();

        if (_act != MiniAct.None)
        {
            double was = _actT;
            _actT += dt;
            foreach (var (at, cue) in MiniActs.Cues(_act)) if (at > was && at <= _actT) Cue(cue);
            if (_actT >= MiniActs.Length(_act)) { Stop(); _nextIdea = _soul.NextIdea() * _scene.Lull; }
        }

        if (touch is { } t && !_scene.Quiet && !_scene.Pressed)
        {
            bool woke = _soul.Wake();
            if (woke) Begin(MiniAct.Wake, false);
            else if (_act == MiniAct.None || _own || t is OrbNews.Rush or OrbNews.Tease or OrbNews.Tickle && _act != MiniAct.Huff && _actT > .5)
                if (!(MiniActs.Travels(_act) && t is OrbNews.Approach or OrbNews.Linger) && _soul.Feel(t) is var act and not MiniAct.None) Begin(act, false);
        }
        if (_news is { } news && _phase == Phase.Free && _t > .25 && (_act == MiniAct.None || _own && !MiniActs.Travels(_act)))
        {
            _news = null;
            _soul.Wake();
            if (!_scene.Quiet && _soul.Feel(news) is var act and not MiniAct.None) Begin(act, false);
        }

        if (_scene.Away && _act == MiniAct.None) _soul.Sleep();
        _restFor = _scene.Away && _soul.Asleep && _sparks.Alive == 0 ? _restFor + dt : 0;
        if (_soul.Asleep)
        {
            if (!_scene.Away && (_snore += dt) > 2.7) { _snore = 0; _sparks.Snore(_at, _r, _home.Away.X == 0 ? 1 : _home.Away.X); }
            return;
        }
        if (_act != MiniAct.None || _scene.Quiet || _scene.Pressed) return;
        if (!music && !_sense.IsNear && _soul.WantsNap(_scene.Night)) { _soul.Sleep(); _snore = 1; return; }
        // Com o mouse por perto ele presta atenção em vez de inventar.
        if ((_nextIdea -= dt * (_sense.IsNear ? .35 : 1)) > 0) return;
        if (music && _rng.NextDouble() < .6) { _nextIdea = _soul.NextIdea(); return; }
        bool roam = Roams(false);
        var idea = _soul.Idle(roam, _home.Away.X != 0, Body.Costume?.Own ?? MiniAct.None);
        if (idea == MiniAct.Dash && !Roams(true)) idea = MiniAct.Hang;
        Begin(idea, true);
    }

    /// <summary>Começa um gesto. O que sobrou do anterior se desfaz por cima, sem salto.</summary>
    internal void Begin(MiniAct act, bool own)
    {
        if (act == MiniAct.None) { _nextIdea = 1.5; return; }
        var (offset, tilt) = (Offset(_pose), _pose.Tilt * _scene.Force + _spin);
        _carry += offset;
        // Leva o embalo do gesto interrompido, em vez de parar no ar.
        _carryV = _speed - _baseV;
        if (_carryV.Length > 260) _carryV *= 260 / _carryV.Length;
        _carryTilt += tilt - 360 * Math.Round(tilt / 360);
        _carryTall += _pose.Tall; _carrySwell += _pose.Swell;
        double toward = act switch
        {
            MiniAct.Nuzzle or MiniAct.Dash or MiniAct.Hang or MiniAct.Peek or MiniAct.Notice => -_home.Away.X,
            MiniAct.Focus when _scene.Download != Rect.Empty => Math.Sign(_scene.Download.X - _at.X),
            >= MiniAct.Startle and <= MiniAct.Search when _scene.Cursor is { } c => Math.Sign(c.X - _at.X),
            _ => 0
        };
        Stop();
        (_act, _actT, _own) = (act, 0, own);
        _side = toward != 0 ? toward : _rng.Next(2) == 0 ? -1 : 1;
        // Pulo precisa de altura: sem espaço em cima, ele desce antes de saltar.
        double room = HomeAt.Y - _r * (1 + .8 * (Body.Costume?.Crown ?? 0)) - _scene.Area.Top;
        _dip = Math.Clamp(Rise(act) * _r * _scene.Force - room, 0, 13);
    }

    static readonly Dictionary<MiniAct, double> Rises = [];
    /// <summary>Quanto o gesto sobe, em raios.</summary>
    static double Rise(MiniAct act)
    {
        if (Rises.TryGetValue(act, out double top)) return top;
        for (double t = 0; t < MiniActs.Length(act); t += .02) top = Math.Max(top, -MiniActs.Pose(act, t).Y);
        return Rises[act] = top;
    }

    void Cue(MiniCue cue)
    {
        double side = _side;
        switch (cue)
        {
            case MiniCue.Land:
                _jelly.Hit(new Vector(0, 1), 5.5 * _scene.Force);
                _sparks.Burst(MiniCue.Puff, _at, _r, side);
                return;
            case MiniCue.Bump:
                _jelly.Hit(new Vector(1, 0), 7 * _scene.Force);
                Bumped?.Invoke(side);
                break;
            case MiniCue.Exclaim or MiniCue.Question:
                // Do lado de fora: o da pílula fica atrás dela.
                if (_home.Away.X != 0) side = _home.Away.X;
                break;
        }
        _sparks.Burst(cue, _at, _r, side);
    }

    /// <summary>Acha a batida no grave; sem medição, inventa um compasso calmo.</summary>
    void Beat(double dt, bool music)
    {
        _danced = music ? _danced + dt : 0;
        // Dança para valer no começo da música e depois só acompanha.
        double want = !music || _soul.Asleep ? 0 : _danced < 16 ? 1 : .5;
        if (_act != MiniAct.None) want *= .25;
        _dance += (want - _dance) * (1 - Math.Exp(-dt * 3));
        _beat *= Math.Exp(-dt * 6.5);
        _sinceBeat += dt;
        if (_dance < .02) return;
        bool hit;
        if (_scene.Bass >= 0)
        {
            hit = _scene.Bass > _bassMean * 1.22 + .03 && _sinceBeat > .27;
            _bassMean += (_scene.Bass - _bassMean) * (1 - Math.Exp(-dt * 2.2));
        }
        else hit = _sinceBeat >= 60 / 108d;
        if (!hit) return;
        _sinceBeat = 0; _beat = 1; _sway = -_sway;
        if ((_nextNote -= 1) <= 0 && _act == MiniAct.None) { _nextNote = 4 + _rng.Next(4); _sparks.Burst(MiniCue.Note, _at, _r, _home.Away.X != 0 ? _home.Away.X : _sway); }
    }

    // ---------------- Corpo ----------------

    Point Free(double dt)
    {
        double r = _r, force = _scene.Force;
        _pose = MiniActs.Pose(_act, _actT, _side);
        bool route = _pose.Route != MiniRoute.None, asleep = _soul.Asleep;

        // Atração pelo cursor: estica-se até ele. Irritado, foge.
        var want = new Vector();
        if (_scene.Cursor is { } cursor && !asleep)
        {
            var (x, y) = EyeBall.Aim(cursor.X - _at.X, cursor.Y - _at.Y, Math.Max(34, r * 3.7));
            double fade = _sense.IsNear ? 1 : 1 - .82 * Math.Clamp((_sense.Still - 2.5) / 3.5, 0, 1);
            want = new Vector(x, y) * fade * (1 - 2.1 * Math.Clamp((_soul.Annoyance - .35) / .5, 0, 1));
        }
        if (_act != MiniAct.None) want *= route ? 0 : .35;
        _lean += (want - _lean) * (1 - Math.Exp(-dt * 9));
        double outward = _lean * _home.Away;
        var pull = _home.Docked ? _lean * (r * .22) : (_lean - _home.Away * outward) * (r * .8) + _home.Away * Math.Max(1.5 - _home.Gap, outward * r * .76);

        // Flutua devagar, em dois compassos que nunca se encontram. Dormindo, encosta na ilha.
        double calm = asleep ? .35 : 1;
        var drift = new Vector(.55 * Math.Sin(_time * .93) * calm, 1.15 * Math.Sin(_time * 1.7) * calm);
        if (asleep && !_home.Docked) drift -= _home.Away * (_home.Gap - 1);
        drift += new Vector(1.7 * _sway * _dance, -r * .16 * _beat * _dance) * force;
        var target = HomeAt + pull + drift;
        target.X = Math.Clamp(target.X, _scene.Area.Left + r, Math.Max(_scene.Area.Left + r, _scene.Area.Right - r));
        target.Y = Math.Clamp(target.Y, _scene.Area.Top + r, Math.Max(_scene.Area.Top + r, _scene.Area.Bottom - r));
        if (_scene.Download.IntersectsWith(new Rect(target.X - r, target.Y - r, 2 * r, 2 * r))) target = HomeAt + drift * .5;
        double k = asleep ? 60 : 210, c = asleep ? 13 : 17;
        // Com o botão apertado ele espera quieto: o clique não pode fugir do dedo.
        if (_scene.Pressed) target = _base;
        (_base.X, _baseV.X) = Toward(_base.X, _baseV.X, target.X, k, c, dt);
        (_base.Y, _baseV.Y) = Toward(_base.Y, _baseV.Y, target.Y, k, c, dt);
        // A ilha cresceu para cima dele: é empurrado.
        if (_home.Away.X != 0 && !route)
        {
            double wall = _home.Away.X * (_scene.Pill.Side(Math.Clamp(_base.Y, 0, _scene.Pill.H)) + r * .9);
            if (_home.Away.X * (_base.X - wall) < 0) { _base.X = wall; if (_baseV.X * _home.Away.X < 0) { _jelly.Hit(new Vector(1, 0), Math.Min(4, Math.Abs(_baseV.X) * .03)); _baseV.X *= -.3; } }
        }

        double off = Math.Exp(-dt * 13);
        // Interrompido do outro lado da ilha, ele volta correndo; um decaimento puro daria um puxão no primeiro quadro.
        (_carry.X, _carryV.X) = Toward(_carry.X, _carryV.X, 0, 169, 26, dt);
        (_carry.Y, _carryV.Y) = Toward(_carry.Y, _carryV.Y, 0, 169, 26, dt);
        _carryTilt *= off; _carryTall *= off; _carrySwell *= off;
        _swell = (_pose.Swell + _carrySwell) * force;
        _show += (_pose.Show - _show) * (1 - Math.Exp(-dt * 14));

        double lean = 4 * _lookX + 6 * _sway * _dance * (1 - .4 * Math.Min(1, _sinceBeat)) - Math.Clamp(_smooth.X * .9, -14, 14) * (_act == MiniAct.None ? 1 : .3) + (asleep ? -11 * _home.Away.X : 0);
        (_tilt, _tiltV) = Toward(_tilt, _tiltV, lean * force, 120, 12, dt);
        var at = _base + Offset(_pose) + _carry;
        return _home.Docked ? HomeAt + Held(at - HomeAt, r) : at;
    }

    /// <summary>
    /// Encaixado, todo gesto cabe na bolsa: quanto maior, mais ela segura. Para cima quase nada, porque ali está o horário.
    /// </summary>
    static Vector Held(Vector d, double r)
    {
        static double Soft(double v, double most) => most * Math.Tanh(v / most);
        return new Vector(Soft(d.X, r * .24), d.Y < 0 ? Soft(d.Y, r * .1) : Soft(d.Y, r * .2));
    }

    static (double Value, double Speed) Toward(double x, double v, double to, double k, double c, double dt)
    {
        var (value, speed) = Spring.Solve(x - to, v, k, c, dt);
        return (value + to, speed);
    }

    /// <summary>Quanto o gesto tira ele do lugar, já com o caminho em volta da ilha.</summary>
    Vector Offset(in MiniPose pose)
    {
        double r = _r, force = _scene.Force;
        _pivot = null;
        _spin = pose.Spin;
        if (_act == MiniAct.None) return default;
        double end = MiniActs.Length(_act), hold = Goo.Ease(_actT / .2) * Goo.Ease((end - _actT) / .3);
        var d = new Vector(pose.X * r * force, pose.Y * r * force + _dip * hold);
        var home = HomeAt;
        var pill = _scene.Pill;
        double from = _home.Away.X;
        switch (pose.Route)
        {
            case MiniRoute.Press:
                // Um pouco além do contato: quem cede é o corpo.
                d -= _home.Away * ((_home.Gap + r * .16) * pose.Along);
                break;
            case MiniRoute.Lap:
            {
                double u = Math.Clamp(pose.Along, 0, 1), near = Goo.Ease(Math.Min(u, 1 - u) / .1);
                var p = Lap(u, home, r + _home.Gap * (1 - near) + 1.5 * near, from);
                d += p - home;
                // Rola de verdade, e chega do outro lado de cabeça para cima.
                double turns = Math.Max(1, Math.Round(pill.Lap(home.Y, r) / (2 * Math.PI * r)));
                _spin = from * 360 * turns * u;
                if (pose.Along < 0) d += _home.Away * (-pose.Along * 60);
                break;
            }
            case MiniRoute.Hang:
            {
                double strand = r + 7, px = from * Math.Max(0, pill.W / 2 - Math.Max(pill.Corner, r) - r * .5);
                // Até onde ir no caminho para ficar embaixo do ponto em que se pendura.
                double all = pill.Lap(home.Y, r + 2), stop = Math.Clamp(.5 - Math.Abs(px) / Math.Max(1, all), 0, .5), u = Math.Clamp(pose.Along, 0, 1), near = Goo.Ease(u / .25);
                var p = Lap(stop * u, home, r + _home.Gap * (1 - near) + 2 * near, from);
                double down = Goo.Ease((u - .75) / .25), a = pose.Swing * Math.PI / 180;
                p += new Vector(strand * Math.Sin(a), strand * Math.Cos(a) - (r + 2)) * down;
                if (down > .02) { _pivot = new Point(px, pill.H); }
                _spin = -pose.Swing * down;
                d += p - home;
                break;
            }
            case MiniRoute.Peek:
            {
                double span = Math.Max(0, pill.W / 2 - pill.Corner - r), hidden = Math.Min(pill.H / 2, pill.H - r - 1.5);
                var spot = new Point(from * span * (.55 - 1.25 * pose.Along), hidden + (pill.H + r * .42 - hidden) * pose.Swing);
                d += (spot - home) * pose.Go;
                break;
            }
        }
        return d;
    }

    /// <summary>O caminho por baixo saindo do lar, espelhado conforme o lado, começando e terminando exatamente nele.</summary>
    Point Lap(double u, Point home, double off, double from)
    {
        var pill = _scene.Pill;
        Point p = pill.Under(u, home.Y, off), start = pill.Under(0, home.Y, _r + _home.Gap);
        // O contorno é do lado esquerdo; morando à direita, espelha.
        double gapX = Math.Abs(home.X) - Math.Abs(start.X);
        return new Point(-from * (p.X - gapX * (1 - 2 * u)), p.Y + (home.Y - start.Y) * Math.Abs(1 - 2 * u));
    }

    // ---------------- Rosto ----------------

    void Face(double dt)
    {
        bool asleep = _soul.Asleep;
        var mood = _phase switch
        {
            Phase.Joining => MiniFace.Joy,
            Phase.Splitting when _t * DownloadDot.Slow < Goo.Pull => MiniFace.Asleep with { Dim = .3 },
            Phase.Splitting => MiniFace.Curious with { Open = 1.25 },
            _ => _soul.Mood(_scene.Night)
        };
        if (_phase == Phase.Free && !asleep)
        {
            if (_dance > .1) mood = MiniFace.Mix(mood, MiniFace.Glad with { Happy = 1.55 + .45 * _beat }, .85 * _dance);
            else if (_sense.IsNear) mood = MiniFace.Mix(mood, MiniFace.Curious, .5 * (1 - Math.Clamp(_soul.Annoyance * 1.5, 0, 1)));
            if (_scene.Loading is { } done && done > .9) mood = MiniFace.Mix(mood, MiniFace.Curious, .6);
            mood = MiniFace.Mix(mood, _pose.Face, _pose.Hold);
            if (_scene.Pressed) mood = MiniFace.Mix(mood, MiniFace.Glad with { Happy = 2 }, .9);
        }
        var was = _face;
        _face = MiniFace.Mix(_face, mood, 1 - Math.Exp(-dt * (asleep ? 4 : 17)));
        // Sem boca, são os olhos que contam a mudança: saltam com ela, passam do ponto e assentam.
        _popV += (asleep ? 0 : 3.4) * Math.Min(.5, MiniFace.Gap(was, _face)) * _scene.Force;
        (_pop, _popV) = Toward(_pop, _popV, 0, 330, 15, dt);
        double excited = Math.Clamp(Math.Max(Math.Max(_face.Star, _face.Heart), Math.Max((_face.Happy - 1) * .8, (_face.Open - 1) * 2)), 0, 1);
        _excited += (Math.Max(excited, _dance * .6) - _excited) * (1 - Math.Exp(-dt * 6));

        // Olhar: o gesto manda; senão o cursor; parado, olhadelas soltas.
        if ((_nextDart -= dt) < 0)
        {
            _nextDart = 1.2 + 3.2 * _rng.NextDouble();
            double old = _dartX;
            bool rest = _rng.NextDouble() < .45;
            (_dartX, _dartY) = rest ? (0, 0) : (-.55 + 1.1 * _rng.NextDouble(), -.35 + .6 * _rng.NextDouble());
            // Quem vira o olhar de longe costuma piscar no caminho.
            if (Math.Abs(_dartX - old) > .4) _nextBlink = Math.Min(_nextBlink, .03);
        }
        double seen = Math.Min(1, _lean.Length * 1.6), lx = _dartX * (1 - seen), ly = _dartY * (1 - seen);
        if (_scene.Cursor is { } c)
        {
            var (x, y) = EyeBall.Aim(c.X - _at.X, c.Y - _at.Y, Math.Max(34, _r * 3.7));
            (lx, ly) = (lx + x * seen, ly + y * seen);
        }
        if (_scene.Download != Rect.Empty && !_sense.IsNear) (lx, ly) = (lx * .4 + .55 * Math.Sign(_scene.Download.X - _at.X), ly * .5);
        if (_phase == Phase.Splitting) (lx, ly) = (-_home.Away.X * .6, -_home.Away.Y * .5);
        if (_phase == Phase.Joining) (lx, ly) = (-_home.Away.X * .8, -_home.Away.Y * .6);
        if (asleep) (lx, ly) = (0, .25);
        lx += (_pose.LookX - lx) * Math.Clamp(_pose.Gaze, 0, 1); ly += (_pose.LookY - ly) * Math.Clamp(_pose.Gaze, 0, 1);
        (_lookX, _lookVx) = Toward(_lookX, _lookVx, Math.Clamp(lx, -1, 1), 340, 30, dt);
        (_lookY, _lookVy) = Toward(_lookY, _lookVy, Math.Clamp(ly, -1, 1), 340, 30, dt);

        if (_lid >= 0 && (_lid += dt) >= Tz.Eyes.BlinkTime) { _lid = -1; if (_blinks > 0) { _blinks--; _nextBlink = .07; } }
        if (!asleep && (_nextBlink -= dt) < 0 && _lid < 0)
        {
            _lid = 0;
            if (_nextBlink > -.5 && _blinks == 0 && _rng.NextDouble() < .2) _blinks = 1;      // às vezes duas seguidas
            _nextBlink = (_scene.Quiet ? 2 : 1) * (2 + 3.6 * _rng.NextDouble());
        }
    }

    // ---------------- Desenho ----------------

    public void Draw(DrawingContext dc)
    {
        if (_phase == Phase.Hidden) return;
        bool live = !_still;
        if (_home.Docked && Bag() is { } bag) dc.DrawGeometry(_fill, null, bag);
        double r = _r * Grown;
        if (r < .5) return;
        var colors = Body.Colors;
        if (_sparkFor != colors) (_sparkFor, _tint, _light) = (colors, OrbInk.Flat(colors.A), OrbInk.Flat(FK.Lerp(colors.A, Colors.White, .55)));
        if (live)
        {
            if (Bridge() is { } bridge) dc.DrawGeometry(_fill, null, bridge);
            Sparks(dc, true);
            if (_opacity < 1) dc.PushOpacity(Math.Max(0, _opacity));
        }
        double lid = _lid < 0 ? 1 : EyeBall.Lid(_lid);
        // O rosto escorrega no vidro contra o movimento e alcança o corpo quando ele para.
        double slip = .02 * _scene.Force, lookX = Math.Clamp(_lookX - Math.Clamp(_smooth.X * slip, -.24, .24), -1, 1), lookY = Math.Clamp(_lookY - Math.Clamp(_smooth.Y * slip, -.24, .24), -1, 1);
        Body.Draw(dc, _at, r, new MiniLook(_time, _flow, Energy, _jelly, _swell, live ? Turn : 0, lookX, lookY, _face, lid, _beat * _dance) { Pop = Math.Clamp(_pop, -.2, .28) });
        if (!live) return;
        if (_opacity < 1) dc.Pop();
        Sparks(dc, false);
    }

    /// <summary>Encaixado, o que ele solta só aparece abaixo da pílula: nada passa por cima do horário.</summary>
    void Sparks(DrawingContext dc, bool behind)
    {
        if (_home.Docked) dc.PushClip(new RectangleGeometry(new Rect(-2000, _scene.Pill.H, 4000, 2000)));
        _sparks.Draw(dc, _tint, _light, behind);
        if (_home.Docked) dc.Pop();
    }

    /// <summary>
    /// A bolsa em que ele fica: a borda de baixo da ilha desce em curva, abraça o corpo e volta. Acompanha os movimentos dele. Com a
    /// ilha crescendo, ela a alcança e a bolsa some dentro.
    /// </summary>
    internal Geometry? Bag()
    {
        double h = _home.Edge.Y, seat = _home.Seat ?? h, room = PouchDeep(h, _r, seat) * _pouch - Math.Max(0, _scene.Pill.H - h);
        if (room < .4) return null;
        double c = seat - h, bowl = _r + h * .055, reach = Math.Max(bowl + 3, Math.Min(h * .82, _scene.Pill.W / 2 - _scene.Pill.Corner * .5));
        if (_bag == null || _bagKey != (h, c, bowl, reach)) (_bag, _bagKey) = (Bowl(c, bowl, reach), (h, c, bowl, reach));
        var off = _still ? default : _at - HomeAt;
        double deep = c + bowl;
        if (room + off.Y < .4) return null;       // no alto de um pulo com a ilha abrindo, ela viraria de cabeça para baixo
        var shape = _bag.Clone();
        shape.Transform = new MatrixTransform(1, 0, off.X * .8 / deep, (room + off.Y) / deep, _home.Edge.X, _scene.Pill.H);
        shape.Freeze();
        return shape;
    }

    /// <summary>
    /// Uma tigela de raio <paramref name="bowl"/> com o centro <paramref name="c"/> abaixo da borda (y = 0), ligada a ela por duas curvas
    /// tangentes que começam a <paramref name="reach"/> do meio. Sobe um nada acima da borda, para cobrir a linha de baixo da ilha.
    /// </summary>
    internal static Geometry Bowl(double c, double bowl, double reach)
    {
        double f = Math.Max(1, (reach * reach - bowl * bowl + c * c) / (2 * (bowl + c))), k = bowl / (bowl + f), tx = reach * k, ty = c + (f - c) * k;
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(-reach, -1.2), true, true);
            ctx.LineTo(new Point(-reach, 0), true, true);
            ctx.ArcTo(new Point(-tx, ty), new Size(f, f), 0, false, SweepDirection.Clockwise, true, true);
            ctx.ArcTo(new Point(tx, ty), new Size(bowl, bowl), 0, ty < c, SweepDirection.Counterclockwise, true, true);
            ctx.ArcTo(new Point(reach, 0), new Size(f, f), 0, false, SweepDirection.Clockwise, true, true);
            ctx.LineTo(new Point(reach, -1.2), true, true);
        }
        g.Freeze();
        return g;
    }
    OrbPalette _sparkFor;
    Brush _tint = Brushes.White, _light = Brushes.White;

    /// <summary>O chiclete entre ele e a ilha: ao nascer, ao voltar, na cabeçada e quando se pendura.</summary>
    Geometry? Bridge()
    {
        if (_home.Docked) return null;
        if (_pivot is { } pivot) return Strand(pivot);
        Point edge; double gap, age = -1;
        if (_phase == Phase.Splitting && _fromLeft <= 0)
        {
            (_, age) = Goo.Split(_t * DownloadDot.Slow, -2 * _r, _home.Gap);
            edge = _home.Edge;
        }
        else if (_phase == Phase.Joining || _act == MiniAct.Nuzzle || _soul.Asleep) edge = Gate;
        else return null;
        gap = (_at - edge) * _home.Away - _r;
        bool rejoins = _phase != Phase.Splitting;
        if (gap < .25 || rejoins && gap >= Goo.Snap * .6 || age >= Goo.Recoil) return null;
        var shape = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var ctx = shape.Open())
        {
            double thick = _r * .8 * (rejoins ? Goo.Ease(1 - gap / (Goo.Snap * .6)) : 1);
            if (thick < .5) return null;
            if (age < 0) Goo.Neck(ctx, -.5, gap + .8, 0, thick);
            else { Goo.Tip(ctx, -.5, 0, thick, 1, age); Goo.Tip(ctx, gap + .8, 0, thick, -1, age); }
        }
        var d = _home.Away;
        shape.Transform = new MatrixTransform(d.X, d.Y, -d.Y, d.X, edge.X, edge.Y);
        shape.Freeze();
        return shape;
    }

    /// <summary>O fio de que ele se pendura, mais fino no meio.</summary>
    Geometry Strand(Point pivot)
    {
        var way = _at - pivot;
        double far = Math.Max(1, way.Length);
        way /= far;
        var n = new Vector(-way.Y, way.X);
        Point a = pivot - way * 1.5, b = _at - way * (_r * .8);
        double top = 7, waist = Math.Clamp(26 / far, 1.1, 5), foot = _r * (Body.Costume == null ? .42 : .14);      // uma skin não é redonda: o pé largo sobraria dos lados
        var mid = a + (b - a) * .5;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(a + n * top, true, true);
            c.BezierTo(a + n * waist * 1.1 + way * 1.5, mid + n * waist - way, mid + n * waist, true, true);
            c.BezierTo(mid + n * waist + way, b + n * foot * .7 - way * 2, b + n * foot, true, true);
            c.LineTo(b - n * foot, true, true);
            c.BezierTo(b - n * foot * .7 - way * 2, mid - n * waist + way, mid - n * waist, true, true);
            c.BezierTo(mid - n * waist - way, a - n * waist * 1.1 + way * 1.5, a - n * top, true, true);
        }
        g.Freeze();
        return g;
    }

    /// <summary>Folhas e testes: põe um gesto em andamento sem sorteio.</summary>
    internal void Direct(MiniAct act, double side) { Begin(act, false); _side = side; _nextIdea = 99; }
    internal void Nap() { Stop(); _soul.Sleep(); }
}
