namespace TzOrbity;

/// <summary>
/// A letra em tela cheia. O verso da vez ocupa o centro e as letras entram conforme são cantadas; o anterior e o próximo esperam fora
/// de foco nas bordas, e uma câmera passa de um para o outro. Tudo é função do tempo da música: voltar, pular ou pausar dá sempre a
/// mesma imagem. As palavras já chegam desenhadas (<see cref="LyricScene"/>); por quadro só mudam posição e opacidade.
/// </summary>
internal sealed class LyricStage : FrameworkElement, IFrameSink
{
    /// <summary>A câmera sai um pouco antes do verso, para ele já estar chegando na primeira palavra (s).</summary>
    const double Early = .26, Travel = .78, Letter = .46, Rest = 2.2;
    const double Peek = .46;                   // tamanho de quem espera na borda

    public Func<double>? Clock { get; set; }
    /// <summary>Graves de 0 a 1. O pulso é pequeno: nada pisca.</summary>
    public Func<double>? Pulse { get; set; }
    /// <summary>Movimento reduzido: os versos só trocam com um esmaecer.</summary>
    public bool Calm { get => _calm; set { if (_calm == value) return; _calm = value; Wake(); } }
    public bool Playing { get => _playing; set { if (_playing == value) return; _playing = value; Wake(); } }
    bool _calm, _playing;

    IReadOnlyList<LyricTake> _takes = [];
    IReadOnlyList<LyricLine>? _source;
    string _title = "", _artist = "", _detail = "";
    BitmapSource? _cover;
    double _reveal = 1, _wall, _beat, _shownAt = double.NaN;
    bool _dirty = true, _fast;
    Size _size;

    readonly VisualCollection _all;
    readonly ContainerVisual _back = new(), _verses = new(), _front = new();
    readonly DrawingVisual _base = new(), _grain = new(), _shade = new(), _mark = new(), _hero = new();
    /// <summary>Cada clarão guarda a luz de agora e, durante uma troca de capa, as que estão saindo.</summary>
    readonly ContainerVisual[] _blobs = [new(), new(), new(), new()];
    readonly Dictionary<int, View> _views = new();
    double _markWide;

    // ---- montagem fora do fio da tela ----
    System.Windows.Threading.Dispatcher? _shop;
    readonly HashSet<int> _asked = new();
    int _batch;

    internal LyricStage()
    {
        _all = new VisualCollection(this);
        IsHitTestVisible = false;
        ClipToBounds = true;
        foreach (var v in new Visual[] { _back, _mark, _verses, _front }) _all.Add(v);
        _back.Children.Add(_base);
        foreach (var b in _blobs) _back.Children.Add(b);
        _back.Children.Add(_grain);
        _front.Children.Add(_shade);
        _front.Children.Add(_hero);
        Loaded += (_, _) => Wake();
        Unloaded += (_, _) => Free();
        SizeChanged += (_, _) => { Clear(); Wake(); };
    }

    /// <summary>
    /// Saiu da tela: solta os desenhos na hora. São dezenas de MB, e o Windows ainda guarda a última janela fechada por um tempo.
    /// De volta à tela, tudo é refeito.
    /// </summary>
    internal void Free()
    {
        MotionHost.Detach(this);
        LyricScene.Forget();
        _shop?.BeginInvokeShutdown(DispatcherPriority.Background); _shop = null;
        Clear();
        foreach (var v in Drawn) v.RenderOpen().Close();
        Unlit();
        _signs++;                              // um nome de faixa ainda sendo desenhado já não serve
        _size = default;
    }

    /// <summary>Há desenho guardado.</summary>
    internal bool Heavy => _views.Count > 0 || _blobs.Any(b => b.Children.Count > 0) || Drawn.Any(v => v.Drawing != null);
    DrawingVisual[] Drawn => [_base, _grain, _shade, _mark, _hero];

    // O WPF pergunta pelos filhos já durante a construção da base.
    protected override int VisualChildrenCount => _all?.Count ?? 0;
    protected override Visual GetVisualChild(int index) => _all[index];
    protected override Size MeasureOverride(Size room) => new(double.IsInfinity(room.Width) ? 0 : room.Width, double.IsInfinity(room.Height) ? 0 : room.Height);

    internal void Track(string title, string artist, BitmapSource? cover)
    {
        (_title, _artist, _cover) = (Short(title, 60), Short(artist, 60), cover);
        _size = default;                       // marca e nome da faixa são refeitos; a luz só muda se a capa mudou
        Wake();
    }

    internal void Lines(IReadOnlyList<LyricLine> lines)
    {
        _detail = "";
        if (ReferenceEquals(lines, _source) && _takes.Count > 0) return;
        _source = lines;
        _takes = LyricBeat.Build(lines);
        Clear();
        _size = default;
        Wake();
    }

    /// <summary>Sem letra para acompanhar: o nome da faixa toma a cena, com o motivo embaixo.</summary>
    internal void Note(string title, string detail)
    {
        (title, detail) = (title.Length > 0 ? Short(title, 60) : _title, Short(detail, 140));
        if (_source == null && title == _title && detail == _detail) return;        // o player avisa várias vezes da mesma faixa
        (_title, _detail) = (title, detail);
        _source = null; _takes = [];
        Clear();
        _size = default;
        Wake();
    }

    internal void Reveal(double u) { if (_reveal == u) return; _reveal = Math.Clamp(u, 0, 1); Wake(); }
    internal void Wake() { _dirty = true; if (IsLoaded) MotionHost.Attach(this); }

    static string Short(string s, int max) { s = LyricBeat.Normalize(s); return s.Length <= max ? s : s[..(max - 1)].TrimEnd() + "…"; }

    // ---- relógio ----
    public double MinInterval => _fast || _reveal < 1 ? 0 : 1 / 60.0;

    public bool Step(double dt)
    {
        _wall += Math.Min(dt, .1);
        // O grave sobe depressa e desce devagar: o fundo respira em vez de tremer.
        double beat = _calm ? 0 : Math.Clamp(Pulse?.Invoke() ?? 0, 0, 1);
        _beat += (beat - _beat) * Math.Min(1, dt * (beat > _beat ? 14 : 3.5));
        double song = Clock?.Invoke() ?? 0;
        if (_turn < 1) _turn = Math.Min(1, _turn + Math.Min(dt, .1) / Turning);
        if (_dirty || _lit.Count > 1 || song != _shownAt || _playing && !_calm) Draw(song, false);
        return _playing || _asked.Count > 0 || _lit.Count > 1;
    }

    /// <summary>Desenha um instante de uma vez, montando na hora o que faltar. Para fotos e testes.</summary>
    internal void Render(double song, double wall) { _wall = wall; _beat = _calm ? 0 : Math.Clamp(Pulse?.Invoke() ?? 0, 0, 1); Draw(song, true); }

    // ---- câmera ----
    static double Soft(double u) { u = Math.Clamp(u, 0, 1); return u * u * (3 - 2 * u); }
    static double Glide(double u) { u = Math.Clamp(u, 0, 1); return u < .5 ? 8 * u * u * u * u : 1 - Math.Pow(-2 * u + 2, 4) / 2; }

    /// <summary>Em que verso a câmera está: 2 = parada no terceiro, 2,5 = no meio do caminho para o quarto. Antes do primeiro, -1.</summary>
    internal static double Camera(IReadOnlyList<LyricTake> takes, double t)
    {
        int at = LyricBeat.Current(takes, t + Early);
        if (at < 0) return -1;
        double start = takes[at].Start - Early, room = at + 1 < takes.Count ? takes[at + 1].Start - takes[at].Start : 9;
        return at - 1 + Glide((t - start) / Math.Min(Travel, Math.Max(.12, room * .8)));
    }

    /// <summary>O quanto a cena é do nome da faixa: antes do primeiro verso, em pausas longas e depois do último.</summary>
    internal static double Pause(IReadOnlyList<LyricTake> takes, double t)
    {
        if (takes.Count == 0) return 1;
        int at = LyricBeat.Current(takes, t);
        double from = at < 0 ? double.NegativeInfinity : takes[at].End + Rest, to = at + 1 < takes.Count ? takes[at + 1].Start - 1 : double.PositiveInfinity;
        if (to - from < 3) return 0;
        return Math.Min(Soft((t - from) / .9), Soft((to - t) / .7));
    }

    // ---- desenho ----
    void Draw(double song, bool now)
    {
        var size = new Size(ActualWidth, ActualHeight);
        if (size.Width < 2 || size.Height < 2) return;
        if (_size != size) { _size = size; Stage(now); }
        double t = double.IsFinite(song) ? song : 0;
        (_dirty, _shownAt) = (false, song);
        double w = size.Width, h = size.Height, pause = Pause(_takes, t);

        Blend();
        for (int i = 0; i < _blobs.Length; i++)
        {
            double phase = i * 1.9, slow = _calm ? 0 : _wall;
            var m = Matrix.Identity;
            double swell = 1 + .05 * Math.Sin(slow * .21 + phase) + .07 * _beat;
            m.ScaleAt(swell, swell, _blobAt[i].X, _blobAt[i].Y);
            m.Translate(Math.Sin(slow * .13 + phase) * w * .05, Math.Cos(slow * .11 + phase * 1.3) * h * .05);
            Move(_blobs[i], m);
            _blobs[i].Opacity = Math.Round(Math.Min(1, .8 + .2 * _beat) * (.35 + .65 * _reveal), 3);
        }
        Move(_mark, new Matrix(1, 0, 0, 1, _calm ? 0 : -(_markWide - w) * (.5 + .5 * Math.Sin(_wall * .035)) * (_markWide > w ? 1 : 0), 0));
        _mark.Opacity = _takes.Count == 0 ? 0 : Soft((_reveal - .4) / .6) * (1 - pause);

        double hero = pause * Soft((_reveal - .35) / .6);
        _hero.Opacity = Math.Round(hero, 3);
        double grow = _calm ? 1 : (.94 + .06 * hero) * (1 + .012 * _beat);
        Move(_hero, new Matrix(grow, 0, 0, grow, w / 2 * (1 - grow), h * .43 * (1 - grow)));

        _fast = false;
        double camera = _takes.Count == 0 ? -1 : _calm ? CalmCamera(t) : Camera(_takes, t);
        int near = (int)Math.Floor(camera);
        _fast = camera != near;
        foreach (int gone in _views.Keys.Where(k => k < near - 1 || k > near + 3).ToList()) { _verses.Children.Remove(_views[gone].Root); _views.Remove(gone); }
        for (int i = Math.Max(0, near - 1); i <= Math.Min(_takes.Count - 1, near + 2); i++)
        {
            var view = ViewOf(i, now || i == (int)Math.Round(camera) && !_views.ContainsKey(i) && !_asked.Contains(i));
            if (view == null) continue;
            Place(view, i - camera, t, pause);
        }
    }

    double CalmCamera(double t)
    {
        int at = LyricBeat.Current(_takes, t);
        return at < 0 ? -1 : at - 1 + Soft((t - _takes[at].Start) / .3);
    }

    static void Move(ContainerVisual v, Matrix m)
    {
        if (v.Transform is not MatrixTransform { IsFrozen: false } at) { v.Transform = new MatrixTransform(m); return; }
        if (at.Matrix != m) at.Matrix = m;
    }

    static void Fade(ContainerVisual v, double o) { o = o > .995 ? 1 : o < .005 ? 0 : Math.Round(o, 3); if (v.Opacity != o) v.Opacity = o; }

    /// <summary>Um verso no lugar dele. <paramref name="p"/>: 0 no centro, 1 esperando à direita, -1 já passou para a esquerda.</summary>
    void Place(View view, double p, double t, double pause)
    {
        double w = _size.Width, h = _size.Height, far = Math.Min(1, Math.Abs(p));
        double show = Soft((_reveal - .3) / .7) * (1 - pause * (far < 1 ? 1 : .55));
        if (Math.Abs(p) >= 2 || show <= .005) { Fade(view.Root, 0); return; }
        if (_calm)
        {
            Fade(view.Root, show);
            Move(view.Root, At(view.Scene, 1, w * .5, Middle(h), 0));
            Fade(view.Sharp, 1 - Soft(far)); Fade(view.Soft, 0);
            if (far < 1) Sing(view, t);
            return;
        }
        double block = view.Scene.Block.Width, small = Math.Min(Peek, w * .3 / block);
        double scale = 1 + (small - 1) * Soft(far);
        double edge = p > 0 ? w * .868 + block * small / 2 : w * .132 - block * small / 2;
        double x = w * .5 + (edge - w * .5) * far + Math.Sign(p) * w * .4 * Math.Max(0, Math.Abs(p) - 1);
        double y = Middle(h) + (p > 0 ? .03 : -.015) * h * far;
        // Em cena, a câmera chega devagar e a mão que a segura não fica parada.
        double life = Math.Clamp((t - view.Scene.Take.Start) / Math.Max(2, view.Scene.Take.End - view.Scene.Take.Start), 0, 1.5);
        scale *= 1 + (.028 * life + .012 * _beat) * (1 - far);
        x += Math.Sin(_wall * .37) * 7 * (1 - far); y += Math.Cos(_wall * .29) * 5 * (1 - far);
        double tilt = view.Tilt * (1 - far * .4) + p * -5 * (1 - far);
        Move(view.Root, At(view.Scene, scale, x, y, tilt));
        Fade(view.Root, show * (1 - Soft(Math.Abs(p) - 1)));
        Fade(view.Sharp, 1 - Soft((far - .08) / .5));
        Fade(view.Soft, Soft(far / .4) * (.62 - .34 * Soft((far - .4) / .6)));
        if (far < .6) Sing(view, t);
    }

    static double Middle(double h) => (h * .1 + h - Math.Min(176, h * .3)) / 2;

    static Matrix At(LyricScene scene, double scale, double x, double y, double tilt)
    {
        var m = Matrix.Identity;
        m.Translate(-scene.Block.Width / 2, -scene.Block.Height / 2);
        m.Scale(scale, scale);
        m.Rotate(tilt);
        m.Translate(x, y);
        return m;
    }

    // ---- as palavras ----
    void Sing(View view, double t)
    {
        foreach (var word in view.Words)
        {
            var beat = word.Data.Beat;
            double age = t - beat.Start, last = word.Data.Letters.Length - 1;
            double lag = Math.Min(.034, Math.Max(.05, beat.End - beat.Start) * .55 / Math.Max(1, last));
            double done = lag * last + Letter;
            if (age < 0) { word.Dark(); continue; }
            double bump = _calm ? 0 : Bump(age / .5);
            var box = word.Data.Box;
            var m = Matrix.Identity;
            m.ScaleAt(1 + .055 * bump, 1 + .055 * bump, box.X + box.Width / 2, box.Y + box.Height * .6);
            Move(word.Root, m);
            if (_calm) { word.Whole(Soft(age / .3)); _fast |= age < .3; continue; }
            if (age >= done) { word.Whole(1); _fast |= age < .5; continue; }
            _fast = true;
            word.Open();
            for (int i = 0; i <= last; i++) Enter(word, i, age - i * lag, view.Kind, view.Hand);
            Fade(word.Ghost, 1 - Soft(age / done));
        }
    }

    static double Bump(double u) => u <= 0 || u >= 1 ? 0 : Math.Sin(Math.PI * Math.Pow(u, .55));

    /// <summary>Mola: passa do lugar e volta. 0 no começo, 1 no fim.</summary>
    static double Spring(double u) => u <= 0 ? 0 : u >= 1 ? 1 : 1 - Math.Exp(-6.2 * u) * Math.Cos(9.2 * u) * (1 - u);

    /// <summary>Uma letra chegando. Cada verso tem um jeito só, para parecer montado por alguém, e não sorteado.</summary>
    static void Enter(WordView word, int i, double age, int kind, int hand)
    {
        var v = word.Letters[i];
        if (age <= 0) { Fade(v, 0); return; }
        double u = Math.Min(1, age / Letter), s = Spring(u), left = 1 - s, size = word.Data.Box.Height, turn = 0, dx = 0, dy = 0, sx = 1, sy = 1;
        switch (kind)
        {
            case 0: sx = sy = .35 + .65 * s; dy = .22 * size * left; break;                               // estoura de baixo
            case 1: dy = -.5 * size * left; turn = hand * 14 * left; break;                                 // cai girando
            case 2: dx = hand * .55 * size * left; sx = 1 + .35 * Math.Abs(left); break;                     // chega de lado, esticada
            case 3: double slam = 1 - Math.Pow(1 - Math.Min(1, u * 1.9), 3); sx = sy = 1 + 1.1 * (1 - slam) - .06 * Bump((u - .4) / .6); turn = hand * -8 * (1 - slam); break;   // bate na tela
            default: dy = .6 * size * left; sy = 1 + .5 * Math.Max(0, left); turn = hand * -5 * left; break;    // sobe esticando
        }
        var c = word.Centers[i];
        var m = Matrix.Identity;
        m.ScaleAt(sx, sy, c.X, c.Y);
        m.RotateAt(turn, c.X, c.Y);
        m.Translate(dx, dy);
        Move(v, m);
        Fade(v, Math.Min(1, age / .1));
    }

    // ---- versos em cena ----
    sealed class WordView
    {
        internal readonly LyricScene.Word Data;
        internal readonly ContainerVisual Root = new();
        internal readonly DrawingVisual Ghost = new(), Lit = new();
        internal DrawingVisual[] Letters = [];
        internal Point[] Centers = [];
        bool _open;

        internal WordView(LyricScene.Word data)
        {
            Data = data;
            using (var dc = Ghost.RenderOpen()) dc.DrawImage(data.Ghost, data.Ink);
            using (var dc = Lit.RenderOpen()) for (int i = 0; i < data.Letters.Length; i++) data.Draw(dc, i);
            Lit.Opacity = 0;
            Root.Children.Add(Ghost);
            Root.Children.Add(Lit);
        }

        internal void Dark() { Close(); Fade(Ghost, 1); Fade(Lit, 0); if (Root.Transform != null) Move(Root, Matrix.Identity); }
        internal void Whole(double lit) { Close(); Fade(Ghost, 1 - lit); Fade(Lit, lit); }

        /// <summary>As letras soltas só existem enquanto a palavra entra.</summary>
        internal void Open()
        {
            if (_open) return;
            _open = true;
            Fade(Lit, 0);
            if (Letters.Length == 0)
            {
                Letters = new DrawingVisual[Data.Letters.Length];
                Centers = new Point[Letters.Length];
                for (int i = 0; i < Letters.Length; i++)
                {
                    var at = Data.Letters[i].At;
                    Letters[i] = new DrawingVisual();
                    using (var dc = Letters[i].RenderOpen()) Data.Draw(dc, i);
                    Centers[i] = new Point(at.X + at.Width / 2, at.Y + at.Height * .58);
                }
            }
            foreach (var v in Letters) Root.Children.Add(v);
        }

        void Close()
        {
            if (!_open) return;
            _open = false;
            foreach (var v in Letters) Root.Children.Remove(v);
        }
    }

    sealed class View
    {
        internal readonly LyricScene Scene;
        internal readonly ContainerVisual Root = new(), Sharp = new();
        internal readonly DrawingVisual Soft = new();
        internal readonly WordView[] Words;
        internal readonly double Tilt;
        internal readonly int Kind, Hand;

        internal View(LyricScene scene)
        {
            Scene = scene;
            uint h = LyricBeat.Hash(scene.Take.Index, 3, scene.Take.Text);
            Kind = (int)((h + (uint)scene.Take.Index) % 5);
            Hand = (h >> 8) % 2 == 0 ? 1 : -1;
            Tilt = (scene.Take.Index % 2 == 0 ? -1 : 1) * (.7 + (h >> 12) % 100 / 100.0 * .9);
            Words = scene.Words.Select(w => new WordView(w)).ToArray();
            foreach (var w in Words) Sharp.Children.Add(w.Root);
            if (scene.Blur is { } blur)
                using (var dc = Soft.RenderOpen()) dc.DrawImage(blur, new Rect(-scene.BlurPad, -scene.BlurPad, scene.Block.Width + 2 * scene.BlurPad, scene.Block.Height + 2 * scene.BlurPad));
            Root.Children.Add(Soft);
            Root.Children.Add(Sharp);
        }
    }

    void Clear() { _batch++; _asked.Clear(); _views.Clear(); _verses.Children.Clear(); }

    View? ViewOf(int i, bool now)
    {
        if (_views.TryGetValue(i, out var view)) return view;
        double scale = Scale;
        if (now) return Add(i, LyricScene.Build(_takes[i], _size, scale));
        if (!_asked.Add(i)) return null;
        var (take, size, batch) = (_takes[i], _size, _batch);
        Later(() => LyricScene.Build(take, size, scale), scene =>
        {
            if (batch != _batch) return;
            _asked.Remove(i);
            if (scene == null || _views.ContainsKey(i)) return;
            Add(i, scene);
            Wake();
        });
        return null;
    }

    double Scale => Math.Clamp(VisualTreeHelper.GetDpi(this).DpiScaleX, 1, 1.5);

    /// <summary>Faz o desenho pesado em outro fio e entrega o resultado neste.</summary>
    void Later<T>(Func<T> make, Action<T?> done)
    {
        if (_shop == null)
        {
            using var ready = new ManualResetEventSlim();
            var thread = new Thread(() => { _shop = System.Windows.Threading.Dispatcher.CurrentDispatcher; ready.Set(); System.Windows.Threading.Dispatcher.Run(); }) { IsBackground = true, Name = "letra", Priority = ThreadPriority.BelowNormal };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            ready.Wait();
        }
        _shop!.BeginInvoke(() =>
        {
            T? made = default;
            try { made = make(); } catch (Exception e) { Log.Write(e); }
            Dispatcher.BeginInvoke(() => done(made), DispatcherPriority.Background);
        });
    }

    View Add(int i, LyricScene scene)
    {
        _asked.Remove(i);
        var view = _views[i] = new View(scene);
        view.Root.Opacity = 0;
        _verses.Children.Add(view.Root);
        return view;
    }

    // ---- fundo, marca e nome da faixa ----
    readonly Point[] _blobAt = new Point[4];

    // Faixas altas de cor no meio da tela e as bordas no escuro: a letra fica na frente da luz.
    static readonly (double X, double Y, double Rx, double Ry, int Tone, byte Alpha)[] Spots =
        [(.35, .46, .27, 1.35, 0, 225), (.61, .4, .25, 1.25, 1, 215), (.47, .78, .4, .8, 0, 105), (.86, .16, .22, .8, 2, 80)];

    const double Turning = .9;                 // quanto dura a passagem de uma capa para outra (s)
    sealed record Light(Color[] Tones, BitmapSource[] Glows);
    /// <summary>As luzes em cena, da mais velha para a atual, e com quanta força cada uma estava quando a atual chegou.</summary>
    readonly List<(Light Light, double From)> _lit = new();
    double _turn = 1;
    Size _lightSize;
    BitmapSource? _tintOf;
    bool _tinted;
    int _tint;

    /// <summary>As cores que o fundo mostra, ou para as quais está indo.</summary>
    internal IReadOnlyList<Color> Tones => _lit.Count > 0 ? _lit[^1].Light.Tones : [];
    internal bool Turned => _lit.Count == 1;
    internal int Layers => _lit.Count;

    /// <summary>A luz da capa de agora. As cores saem uma vez por capa, fora do fio da tela; enquanto isso fica a luz que já estava.</summary>
    void Tint(bool now)
    {
        if (_lightSize != _size)
        {
            _lightSize = _size;
            for (int i = 0; i < Spots.Length; i++) _blobAt[i] = new Point(Spots[i].X * _size.Width, Spots[i].Y * _size.Height);
            if (_lit.Count > 0) { var last = _lit[^1].Light; _lit.Clear(); Shine(last, true); }
        }
        if (_tinted && ReferenceEquals(_cover, _tintOf)) return;
        (_tinted, _tintOf) = (true, _cover);
        int ask = ++_tint;
        var cover = _cover;
        if (now || cover is { IsFrozen: false }) { Shine(Lit(cover), now); return; }
        Later(() => Lit(cover), light => { if (ask == _tint && light != null) { Shine(light, false); Wake(); } });      // a faixa pode já ser outra
    }

    static Light Lit(BitmapSource? cover)
    {
        var tones = LyricTones.Of(cover);
        return new(tones, Spots.Select(s => Glow(tones[s.Tone], s.Alpha)).ToArray());
    }

    void Shine(Light light, bool now)
    {
        if (_lit.Count > 0 && _lit[^1].Light.Tones.SequenceEqual(light.Tones)) { if (now) _turn = 1; return; }
        // Trocada no meio de uma passagem, cada luz sai a partir da força que tinha.
        for (int i = 0; i < _lit.Count; i++) _lit[i] = (_lit[i].Light, Strength(i));
        // Pulando faixas sem parar, a que já quase não se vê sai, para não empilhar camadas.
        for (int i = _lit.Count - 1; i >= 0 && _lit.Count > 1; i--)
            if (_lit[i].From < .08 || _lit.Count > 3 && i == 0) { _lit.RemoveAt(i); foreach (var b in _blobs) b.Children.RemoveAt(i); }
        now |= _lit.Count == 0;
        if (now) { _lit.Clear(); foreach (var b in _blobs) b.Children.Clear(); }
        _lit.Add((light, 1));
        _turn = now ? 1 : 0;
        for (int i = 0; i < _blobs.Length; i++)
        {
            var (x, y, rx, ry, _, _) = Spots[i];
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen()) dc.DrawImage(light.Glows[i], new Rect((x - rx) * _size.Width, (y - ry) * _size.Height, 2 * rx * _size.Width, 2 * ry * _size.Height));
            _blobs[i].Children.Add(v);
        }
        Blend();
    }

    double Strength(int i) => i == _lit.Count - 1 ? Soft(_turn) : _lit[i].From * (1 - Soft(_turn));

    void Blend()
    {
        if (_lit.Count > 1 && _turn >= 1)
        {
            _lit.RemoveRange(0, _lit.Count - 1);
            foreach (var b in _blobs) b.Children.RemoveRange(0, b.Children.Count - 1);
        }
        for (int i = 0; i < _lit.Count; i++) { double o = Strength(i); foreach (var b in _blobs) Fade((ContainerVisual)b.Children[i], o); }
    }

    void Unlit()
    {
        _tint++; _tinted = false; _tintOf = null; _lightSize = default; _turn = 1;
        _lit.Clear();
        foreach (var b in _blobs) b.Children.Clear();
    }

    void Stage(bool now)
    {
        double w = _size.Width, h = _size.Height;
        var all = new Rect(0, 0, w, h);
        using (var dc = _base.RenderOpen()) dc.DrawRectangle(Frozen(new SolidColorBrush(Color.FromRgb(8, 7, 10))), null, all);
        Tint(now);
        using (var dc = _grain.RenderOpen()) dc.DrawRectangle(Grain, null, all);
        var foot = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        foreach (var (at, a) in new[] { (0.0, 90), (.16, 0), (.6, 0), (.82, 90), (1, 190) }) foot.GradientStops.Add(new GradientStop(Color.FromArgb((byte)a, 4, 3, 6), at));
        foot.Freeze();
        using (var dc = _shade.RenderOpen()) dc.DrawRectangle(foot, null, all);
        _front.Children.Remove(_shade); if (!_back.Children.Contains(_shade)) _back.Children.Add(_shade);
        // Nome gigante e nome da faixa em imagem: como texto, o Windows refaria os traços a cada quadro em que eles andam.
        double scale = Scale;
        var (size, batch, title, artist, detail) = (_size, ++_signs, _title, _artist, _detail);
        void Show((BitmapSource? Mark, double Wide, BitmapSource? Hero) made)
        {
            if (batch != _signs) return;
            _markWide = made.Wide;
            using (var dc = _mark.RenderOpen()) if (made.Mark != null) dc.DrawImage(made.Mark, new Rect(0, h * .5, made.Mark.Width, made.Mark.Height));
            using (var dc = _hero.RenderOpen()) if (made.Hero != null) dc.DrawImage(made.Hero, new Rect(0, 0, w, h));
        }
        if (now) { Show(Signs(size, scale, title, artist, detail)); return; }
        Later(() => Signs(size, scale, title, artist, detail), made => { Show(made); Wake(); });
    }

    static FormattedText Text(string s, double body, FontWeight weight, Brush ink) =>
        new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(K.Font, FontStyles.Normal, weight, FontStretches.Normal), body, ink, 1);

    int _signs;

    static (BitmapSource? Mark, double Wide, BitmapSource? Hero) Signs(Size size, double scale, string title, string artist, string detail)
    {
        if (title.Length == 0) return default;
        double w = size.Width, h = size.Height;
        // Atrás de tudo, só o contorno. Nome muito longo fica no que cabe em pouco mais de duas telas.
        string big = title.ToUpperInvariant();
        var mark = Text(big, h * .46, FontWeights.SemiBold, Brushes.White);
        while (mark.Width > w * 2.2 && big.Length > 4)
        {
            big = big.LastIndexOf(' ', big.Length - 2) is > 3 and var cut ? big[..cut] : big[..(big.Length * 2 / 3)];
            mark = Text(big, h * .46, FontWeights.SemiBold, Brushes.White);
        }
        double wide = mark.Width + w * .08;
        var shape = Frozen(mark.BuildGeometry(new Point(wide < w ? (w - mark.Width) / 2 : w * .04, h * .45 - mark.Baseline)));
        var pen = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromArgb(22, 255, 255, 255))), Math.Max(1, h * .0016)));
        return (LyricScene.Paint(Math.Max(w, wide), h * .5, scale, dc => dc.DrawGeometry(null, pen, shape)), wide,
            LyricScene.Paint(w, h, scale, dc => Hero(dc, w, h, title, artist, detail)));
    }

    static void Hero(DrawingContext dc, double w, double h, string title, string artist, string detail)
    {
        var ink = Frozen(new LinearGradientBrush(Color.FromArgb(245, 255, 255, 255), Color.FromArgb(150, 255, 255, 255), 90));
        double body = Math.Min(h * .19, 230);
        FormattedText ft;
        do
        {
            ft = Text(title, body, FontWeights.SemiBold, ink);
            ft.MaxTextWidth = w * .78; ft.TextAlignment = TextAlignment.Center; ft.MaxLineCount = 3; ft.LineHeight = body * 1.08;
            body *= .92;
        } while (body > 14 && (ft.Height > h * .42 || ft.MinWidth > w * .78));
        var by = Text(artist, Math.Max(13, h * .034), FontWeights.Medium, Frozen(new SolidColorBrush(Color.FromArgb(215, 255, 255, 255))));
        var why = Text(detail, Math.Max(12, h * .024), FontWeights.Medium, Frozen(new SolidColorBrush(Color.FromArgb(205, 255, 255, 255))));
        foreach (var small in new[] { by, why }) { small.MaxTextWidth = w * .7; small.TextAlignment = TextAlignment.Center; small.MaxLineCount = 2; }
        double gap = h * .022, tall = ft.Height + (artist.Length > 0 ? gap + by.Height : 0) + (detail.Length > 0 ? gap * 1.6 + why.Height : 0);
        double y = Middle(h) - tall / 2;
        dc.DrawText(ft, new Point(w * .11, y)); y += ft.Height;
        if (artist.Length > 0) { dc.DrawText(by, new Point(w * .15, y + gap)); y += gap + by.Height; }
        if (detail.Length > 0) dc.DrawText(why, new Point(w * .15, y + gap * 1.6));
    }

    /// <summary>
    /// Um clarão que some em curva de sino. Em imagem pequena: esticá-la custa menos que um degradê do tamanho da tela.
    /// </summary>
    static BitmapSource Glow(Color c, byte alpha)
    {
        const int n = 128;
        var px = new byte[n * n * 4];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                double dx = (x + .5) / n * 2 - 1, dy = (y + .5) / n * 2 - 1, u = Math.Min(1, Math.Sqrt(dx * dx + dy * dy)), a = alpha / 255.0 * Math.Pow(Math.Cos(u * Math.PI / 2), 2);
                int at = (y * n + x) * 4;
                (px[at], px[at + 1], px[at + 2], px[at + 3]) = ((byte)Math.Round(c.B * a), (byte)Math.Round(c.G * a), (byte)Math.Round(c.R * a), (byte)Math.Round(255 * a));
            }
        return Frozen(BitmapSource.Create(n, n, 96, 96, PixelFormats.Pbgra32, null, px, n * 4));
    }

    static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    /// <summary>Grão quase invisível: sem ele, o degradê escuro aparece em degraus.</summary>
    static readonly Brush Grain = MakeGrain();
    static Brush MakeGrain()
    {
        const int n = 128;
        var random = new Random(11);
        var px = new byte[n * n * 4];
        for (int i = 0; i < px.Length; i += 4)
        {
            byte a = (byte)random.Next(0, 9), c = random.Next(2) == 0 ? (byte)0 : a;
            (px[i], px[i + 1], px[i + 2], px[i + 3]) = (c, c, c, a);
        }
        var image = BitmapSource.Create(n, n, 96, 96, PixelFormats.Pbgra32, null, px, n * 4);
        image.Freeze();
        var brush = new ImageBrush(image) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, n, n) };
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// As três cores do palco, tiradas da capa. Só entram cores que existem nela: faltando uma segunda ou terceira, vale a mesma cor mais
/// escura, e nunca uma vizinha na roda de cores (era o que punha verde e vermelho atrás de uma capa dourada).
/// </summary>
internal static class LyricTones
{
    /// <summary>Claridade máxima do fundo: com ela, texto branco cheio passa de 4,5:1 com folga. O miolo de vidro dos versos é mais baixo que isso.</summary>
    internal const double Bright = .10;
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BitmapSource, Color[]> Known = new();

    /// <summary>Uma conta por capa: voltar à mesma faixa ou mudar o tamanho da tela não a refaz.</summary>
    internal static Color[] Of(BitmapSource? cover) => cover == null ? Gray(.08) : Known.GetValue(cover, Make);

    static Color[] Make(BitmapSource cover)
    {
        List<(double H, double S, double V)> found;
        double gray;
        try { (found, gray) = Pick(cover); } catch (Exception e) { Log.Write(e); return Gray(.08); }
        if (found.Count == 0) return Gray(0);
        var (h, s, v) = found[0];
        v = Math.Clamp(v, .38, .52);
        if (found.Count < 3 && gray > .55) found.Insert(1, (h, 0, .33));                     // capa quase toda cinza com um detalhe de cor
        if (found.Count < 2) found.Add((h, s * .85, v * .68));
        if (found.Count < 3) found.Add((h, s * .7, v * .82));
        return found.Take(3).Select(c => Tone(c.H, c.S == 0 ? 0 : Math.Min(.92, c.S * 1.15 + .08), Math.Clamp(c.V, .25, .52))).ToArray();
    }

    /// <summary>Sem capa, ou com capa em preto e branco: cinzas, sem cor inventada.</summary>
    static Color[] Gray(double tint) => [Tone(232, tint, .35), Tone(232, tint, .27), Tone(232, tint, .31)];

    static Color Tone(double h, double s, double v)
    {
        var c = Rgb(h, s, v);
        for (int i = 0; i < 4 && Luminance(c) > Bright; i++) c = Rgb(h, s, v *= Math.Pow(Bright / Luminance(c), 1 / 2.2) * .995);
        return c;
    }

    internal static double Luminance(Color c)
    {
        static double Part(byte b) { double u = b / 255.0; return u <= .04045 ? u / 12.92 : Math.Pow((u + .055) / 1.055, 2.4); }
        return .2126 * Part(c.R) + .7152 * Part(c.G) + .0722 * Part(c.B);
    }

    /// <summary>As cores com mais área e vida, a pelo menos 20 graus uma da outra, e quanto da capa é cinza.</summary>
    static (List<(double, double, double)> Found, double Gray) Pick(BitmapSource cover)
    {
        const int n = 40, slices = 36;
        BitmapSource small = new TransformedBitmap(cover, new ScaleTransform((double)n / cover.PixelWidth, (double)n / cover.PixelHeight));
        small = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
        int w = small.PixelWidth, h = small.PixelHeight, seen = 0, colored = 0;
        var px = new byte[w * h * 4];
        small.CopyPixels(px, w * 4, 0);
        var bins = new (double Weight, double X, double Y, double S, double V)[slices];
        for (int i = 0; i < px.Length; i += 4)
        {
            if (px[i + 3] < 128) continue;
            seen++;
            var (hue, s, v) = Hsv(Color.FromRgb(px[i + 2], px[i + 1], px[i]));
            double life = s * v;
            if (life < .08 || s < .12) continue;           // cinza, ou só o ruído de cor que a compressão deixa no preto e no branco
            colored++;
            int k = (int)(hue / 360 * slices) % slices;
            var b = bins[k];
            bins[k] = (b.Weight + life, b.X + life * Math.Cos(hue * Math.PI / 180), b.Y + life * Math.Sin(hue * Math.PI / 180), b.S + life * s, b.V + life * v);
        }
        var all = new List<(double, double, double)>();
        if (seen == 0 || colored < seen * .03) return (all, 1);
        double most = 0;
        while (all.Count < 3)
        {
            (double Weight, double X, double Y, double S, double V) best = default;
            for (int k = 0; k < slices; k++)
            {
                var (a, b, c) = (bins[(k + slices - 1) % slices], bins[k], bins[(k + 1) % slices]);
                double sum = a.Weight + b.Weight + c.Weight;
                if (sum > best.Weight) best = (sum, a.X + b.X + c.X, a.Y + b.Y + c.Y, a.S + b.S + c.S, a.V + b.V + c.V);
            }
            most = Math.Max(most, best.Weight);
            if (best.Weight <= 0 || best.Weight < most * .08) break;
            double hue = (Math.Atan2(best.Y, best.X) * 180 / Math.PI + 360) % 360;
            all.Add((hue, best.S / best.Weight, best.V / best.Weight));
            for (int k = 0; k < slices; k++)
                if (Math.Abs(((k + .5) * 360 / slices - hue + 540) % 360 - 180) < 20) bins[k] = default;
        }
        return (all, 1 - colored / (double)seen);
    }

    internal static (double H, double S, double V) Hsv(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, max = Math.Max(r, Math.Max(g, b)), d = max - Math.Min(r, Math.Min(g, b));
        double h = d == 0 ? 0 : max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return ((h * 60 + 360) % 360, max == 0 ? 0 : d / max, max);
    }

    static Color Rgb(double h, double s, double v)
    {
        // Amarelo escuro vira verde-oliva: puxado para o dourado, continua parecendo a cor da capa.
        if (h is > 40 and < 76 && s > .25) h = 40 + (h - 40) * .12;
        double F(double n) { double k = (n + h / 60) % 6; return v - v * s * Math.Max(0, Math.Min(Math.Min(k, 4 - k), 1)); }
        return Color.FromRgb((byte)Math.Round(F(5) * 255), (byte)Math.Round(F(3) * 255), (byte)Math.Round(F(1) * 255));
    }
}
