using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace TzOrbity;

/// <summary>
/// O que aparece na mídia em tela cheia: a letra ocupando tudo e, embaixo, o mesmo player da página Mídia (disco, cobrinha, tempo e
/// controles). Não sabe em que janela está: quem a abre diz de onde o disco vem e quanto da passagem já andou.
/// </summary>
internal sealed class MediaStage : Grid, IFrameSink
{
    const double DiscSize = 128, DockWidth = 760, LevelWidth = 110;
    readonly LyricStage _lyrics = new();
    readonly SongClock _clock = new();
    readonly Vinyl _disc = new(DiscSize, true);
    readonly Grid _discSeat = new() { Width = DiscSize, Height = DiscSize, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
    readonly ScaleTransform _discScale = new(1, 1);
    readonly TranslateTransform _discMove = new(), _dockMove = new(), _closeMove = new();
    readonly Grid _dock = new() { Width = DockWidth, Height = 132, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 30) };
    readonly Grid _panel = new();
    readonly TextBlock _title = K.T("Nada tocando", 19, K.Fg, true), _artist = K.T("", 13, K.Dim);
    readonly TextBlock _cur = K.Num("00:00", 11.5, K.Fg), _dur = K.Num("--:--", 11.5, K.Fg);
    readonly PillSlider _prog = new PillSlider
    {
        ReadOnly = true, Fill = K.Fg, Height = 20, TrackHeight = 4.5, ThumbRadius = 6, Halo = false, Snake = true, Scrub = true
    }.Named("Progresso da música");
    readonly Button _back, _next, _play, _volume, _close;
    readonly ContextMenu _options;
    readonly PillSlider _level;
    readonly Action _syncVolume, _syncLevel, _syncOptions;
    readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromMilliseconds(500) }, _idle = new() { Interval = TimeSpan.FromSeconds(3) };
    bool _live, _trackReady, _pulse, _awake = true, _covered;
    bool? _playing;
    object? _shown;
    Rect? _from;
    double _grown = 1;
    Point _mouse;

    internal event Action? Exit;
    internal Vinyl Disc => _disc;
    internal LyricStage Lyrics => _lyrics;
    internal string Said { get; private set; } = "";
    static bool Calm => !Settings.Current.Animate || Eco.Active || Game.QuietAnimations;

    internal MediaStage()
    {
        Background = Brushes.Black;
        Focusable = true;
        FocusVisualStyle = null;
        _lyrics.Clock = () => _clock.Now;
        _lyrics.Pulse = Beat;
        Children.Add(_lyrics);

        // Um véu só embaixo, para o player ler bem com a letra passando atrás.
        var floor = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        floor.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0));
        floor.GradientStops.Add(new GradientStop(Color.FromArgb(150, 0, 0, 0), 1));
        floor.Freeze();
        Children.Add(new Border { Height = 240, VerticalAlignment = VerticalAlignment.Bottom, Background = floor, IsHitTestVisible = false });

        var glass = new LinearGradientBrush(Color.FromArgb(0x8C, 0x2A, 0x2A, 0x30), Color.FromArgb(0xA8, 0x12, 0x12, 0x16), 90);
        glass.Freeze();
        var rim = new LinearGradientBrush(Color.FromArgb(0x48, 255, 255, 255), Color.FromArgb(0x14, 255, 255, 255), 90);
        rim.Freeze();
        _panel.Children.Add(new Border { CornerRadius = new CornerRadius(34), Background = glass, BorderBrush = rim, BorderThickness = new Thickness(1) });

        _back = MediaKit.Action("\uE892", "Anterior", () => Svc.Media.Prev(), 16, 38, 38, K.Fg);
        _next = MediaKit.Action("\uE893", "Próxima", () => Svc.Media.Next(), 16, 38, 38, K.Fg);
        _play = MediaKit.Action("\uE768", "Reproduzir ou pausar", () => Svc.Media.PlayPause(), 20, 50, 38, K.Ink, K.White);
        (_volume, _syncVolume) = MediaKit.Volume(38, wheel: false);
        (_level, _syncLevel) = MediaKit.VolumeBar(LevelWidth);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 0, 0, 0) };
        foreach (var b in new[] { _back, _play, _next, _volume }) buttons.Children.Add(b.M(b == _back ? 0 : 8));
        buttons.Children.Add(_level.M(10).Vc());

        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(_title);
        names.Children.Add(_artist.M(0, 2));
        var top = K.Cols("*", "auto");
        top.Children.Add(names);
        top.Children.Add(buttons.At(col: 1).Vc());
        var bar = K.Cols("44", "*", "48");
        bar.Children.Add(_cur.Vc());
        bar.Children.Add(_prog.At(col: 1).M(4, 0, 8).Vc());
        _dur.HorizontalAlignment = HorizontalAlignment.Right;
        bar.Children.Add(_dur.At(col: 2).Vc());
        SeekBar.Bind(_prog, ShowTime, Tick);
        var right = K.Rows("*", "auto");
        right.Margin = new Thickness(DiscSize + 28, 18, 24, 18);
        right.Children.Add(top);
        right.Children.Add(bar.At(row: 1));
        _panel.Children.Add(right);
        _panel.RenderTransform = _dockMove;
        _dock.Children.Add(_panel);

        (_options, _syncOptions) = MediaKit.Options();
        var disc = new Button
        {
            Style = K.Ghost, Padding = new Thickness(0), Background = K.Clear, Tag = new CornerRadius(DiscSize / 2), Cursor = Cursors.Hand,
            Content = _disc, ContextMenu = _options, ToolTip = "Aleatório e repetição"
        };
        FK.Accessible(disc, "Opções de reprodução");
        disc.Click += (_, _) => { _options.PlacementTarget = disc; _options.IsOpen = true; };
        _discSeat.Children.Add(disc);
        _discSeat.Margin = new Thickness(8, 0, 0, 0);
        _discSeat.RenderTransformOrigin = new Point(.5, .5);
        _discSeat.RenderTransform = new TransformGroup { Children = { _discScale, _discMove } };
        _dock.Children.Add(_discSeat);
        Children.Add(_dock);

        _close = AyaKit.Circle("x", "Sair da tela cheia (Esc)", () => Exit?.Invoke(), 42, new SolidColorBrush(Color.FromArgb(0x59, 0x20, 0x20, 0x26)), K.Fg, 18);
        _close.HorizontalAlignment = HorizontalAlignment.Right;
        _close.VerticalAlignment = VerticalAlignment.Top;
        _close.Margin = new Thickness(0, 24, 26, 0);
        _close.RenderTransform = _closeMove;
        Children.Add(_close);

        _t.Tick += (_, _) => Tick();
        _idle.Tick += (_, _) => Doze();
        PreviewMouseMove += (_, e) =>
        {
            var at = e.GetPosition(this);
            if ((at - _mouse).Length < 3) return;        // a tela se mexe embaixo do mouse parado
            _mouse = at;
            Wake();
        };
        KeyDown += OnKey;
        SizeChanged += (_, _) =>
        {
            _dock.Width = Math.Max(420, Math.Min(DockWidth, ActualWidth - 40));
            _level.Width = _dock.Width < 600 ? 64 : LevelWidth;      // tela estreita: o nome da música não pode sumir
        };
    }

    // ---- teclado e mouse ----
    void OnKey(object sender, KeyEventArgs e)
    {
        var m = Svc.Media;
        // Segurar a tecla só repete nas setas: as outras ficariam pausando e tocando, ou pulando uma faixa atrás da outra.
        if (e.IsRepeat && e.Key is (Key.Space or Key.MediaPlayPause or Key.N or Key.P)) { e.Handled = true; return; }
        switch (e.Key)
        {
            case Key.Space: case Key.MediaPlayPause: m.PlayPause(); break;
            case Key.Left or Key.Right when m.CanSeek: m.Seek(m.Timeline().pos + (e.Key == Key.Left ? -5 : 5)); break;
            case Key.N: m.Next(); break;
            case Key.P: m.Prev(); break;
            default: return;
        }
        e.Handled = true;
        Wake();
    }

    void Wake()
    {
        _idle.Stop();
        if (_live) _idle.Start();
        if (_awake) return;
        _awake = true;
        Cursor = null;
        MotionEngine.To(_close, OpacityProperty, 1, Tz.Springs.Fade);
        MotionEngine.To(_dock, OpacityProperty, 1, Tz.Springs.Fade);
    }

    /// <summary>Ninguém mexendo: o mouse some e o player recua, para sobrar a letra.</summary>
    void Doze()
    {
        _idle.Stop();
        if (!_live || !Svc.Media.Playing || _options.IsOpen || _prog.Dragging || _level.Dragging || _dock.IsKeyboardFocusWithin || _dock.IsMouseOver || _close.IsMouseOver) return;
        _awake = false;
        Cursor = Cursors.None;
        MotionEngine.To(_close, OpacityProperty, 0, Tz.Springs.Fade);
        MotionEngine.To(_dock, OpacityProperty, .62, Tz.Springs.Fade);
    }

    // ---- vida ----
    internal void Start()
    {
        if (_live) return;
        _live = true;
        Svc.Media.Changed += OnMedia;
        Svc.Lyrics.Changed += OnLyrics;
        Svc.Audio.VolumeChanged += OnVolume;
        Settings.Changed += OnSettings;
        Game.Changed += OnSettings;
        Eco.Changed += OnEco;
        OnVolume();
        OnMedia();
        MotionHost.Attach(this);
        Wake();
    }

    internal void Stop()
    {
        if (!_live) return;
        _live = false;
        Svc.Media.Changed -= OnMedia;
        Svc.Lyrics.Changed -= OnLyrics;
        Svc.Audio.VolumeChanged -= OnVolume;
        Settings.Changed -= OnSettings;
        Game.Changed -= OnSettings;
        Eco.Changed -= OnEco;
        _t.Stop(); _idle.Stop();
        _options.IsOpen = false;
        _prog.CancelDrag();
        _level.CancelDrag();
        Listen(false);
        _disc.Spin(false);
        _prog.Flowing = false;
        _lyrics.Playing = false;
        Awake(false);
        MotionHost.Detach(this);
        _lyrics.Free();
    }

    /// <summary>Outra janela cobriu a tela: nada disto se vê, e nada disto anda.</summary>
    internal bool Covered
    {
        get => _covered;
        set { if (_covered == value) return; _covered = value; Visibility = value ? Visibility.Collapsed : Visibility.Visible; if (_live) OnMedia(); }
    }

    void OnEco() => Dispatcher.InvokeAsync(OnSettings);
    void OnSettings() { if (!_live) return; Svc.Media.RefreshAccent(); OnMedia(); }
    void OnVolume() { _syncVolume(); _syncLevel(); }
    internal PillSlider Level => _level;

    void OnMedia()
    {
        if (!_live) return;
        var m = Svc.Media;
        var s = Settings.Current;
        bool motion = !Calm && !_covered;
        _disc.Cover.Stretch = s.CoverContain ? Stretch.Uniform : Stretch.UniformToFill;
        _prog.Fill = s.DynamicCoverColor && m.Cover != null ? new SolidColorBrush(m.Accent) : K.Fg;
        TrackTransition.Update(_disc.Cover, _title, _artist, ref _trackReady, motion && _grown >= 1);
        _disc.Icon(m);
        bool turn = PillSlider.MediaMotionEnabled(!_covered);
        _prog.Flowing = turn;
        _disc.Spin(turn);
        _back.Visibility = _next.Visibility = _prog.Visibility = _cur.Visibility = _dur.Visibility = m.HeardOnly ? Visibility.Hidden : Visibility.Visible;
        if (_playing != m.Playing) { _playing = m.Playing; _play.Content = K.Glyph(m.Playing ? "\uE769" : "\uE768", 20, K.Ink); if (!m.Playing) Wake(); else { _idle.Stop(); _idle.Start(); } }
        _syncOptions();
        _t.IsEnabled = m.HasSession && !m.HeardOnly && !_covered;
        var track = (m.Title, m.Artist, m.Cover);
        if (!Equals(_shown, track))
        {
            if (_shown is not ValueTuple<string, string, BitmapImage?> was || was.Item1 != m.Title || was.Item2 != m.Artist) _clock.Reset();
            _shown = track;
            _lyrics.Track(m.HasSession ? m.Title : "", m.HasSession ? m.Artist : "", m.Cover);
        }
        _lyrics.Calm = Calm;
        _lyrics.Playing = m.Playing && !_covered;
        Listen(m.Playing && motion && s.SoundBars && s.IsOn("media"));
        Awake(m.Playing && !_covered);
        if (Reading) Svc.Lyrics.Request(m.HasSession ? m.Title : "", m.Artist, m.Album, m.Timeline().dur);
        OnLyrics();
        Tick();
        if (!_covered) MotionHost.Attach(this);
    }

    static bool Reading => Settings.Current.LyricsOn && !Settings.Ephemeral;

    void OnLyrics()
    {
        if (!_live) return;
        var l = Svc.Lyrics;
        var m = Svc.Media;
        if (l.State == LyricsState.Synced && !m.HeardOnly && (Reading || l.Fixed)) { Said = "letra"; _lyrics.Lines(l.Lines); return; }
        Said = !m.HasSession ? "Toque uma música para a letra aparecer aqui"
            : m.HeardOnly ? "Este player não informa o tempo da música, então a letra não tem como acompanhar"
            : !Settings.Current.LyricsOn ? "Ative as letras em Configurações, Mídia"
            : l.State switch
            {
                LyricsState.Loading => "Buscando a letra…",
                LyricsState.Instrumental => "Instrumental",
                LyricsState.Plain => "Esta letra veio sem os tempos. Ela está na página Mídia",
                LyricsState.Error => "Sem conexão com o serviço de letras",
                LyricsState.NotFound => "Não achei a letra desta faixa",
                _ => ""
            };
        _lyrics.Note(m.HasSession ? (m.Title.Length > 0 ? m.Title : "Faixa sem título") : "Nada tocando", Said);
    }

    void Tick()
    {
        SeekBar.Sync(_prog);
        _prog.ShowThumb = !_prog.ReadOnly;
        var (p, d) = Svc.Media.Timeline();
        _prog.Value = d > 0 ? p / d : 0;
        if (!_prog.Dragging) ShowTime(p, d);
        // Pausada, ninguém pede quadros: o player pode ter pulado de lugar sem avisar.
        if (!Svc.Media.Playing && Math.Abs(p - _clock.Now) > .05) MotionHost.Attach(this);
    }

    void ShowTime(double p, double d)
    {
        _cur.Text = K.Fmt(p);
        _dur.Text = d > 0 ? "−" + K.Fmt(Math.Max(0, d - p)) : "--:--";
    }

    /// <summary>Com a letra na tela, o tempo anda a cada quadro dela; sem letra, ninguém está olhando para ele.</summary>
    public double MinInterval => Said == "letra" ? 0 : 1 / 20.0;

    /// <summary>O relógio da música. Sem ele correndo, a letra também para.</summary>
    public bool Step(double dt)
    {
        if (!_live || _covered) return false;
        bool playing = Svc.Media.Playing;
        double was = _clock.Now;
        if (!playing) _clock.Step(SongClock.Every, false, () => Svc.Media.Timeline().pos);
        else _clock.Step(dt, true, () => Svc.Media.Timeline().pos, Svc.Media.Rate);
        return playing || Math.Abs(was - _clock.Now) > .001;
    }

    // ---- som e tela ----
    void Listen(bool on)
    {
        if (on == _pulse) return;
        _pulse = on;
        if (on) Svc.Spectrum.Acquire(); else Svc.Spectrum.Release();
    }

    double Beat() => _pulse && Svc.Spectrum.Live ? Math.Max(Svc.Spectrum.Levels[0], Svc.Spectrum.Levels[1]) : 0;

    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
    bool _keep;
    /// <summary>Com a música tocando em tela cheia, a tela não apaga sozinha, como num vídeo.</summary>
    void Awake(bool on)
    {
        if (on == _keep) return;
        _keep = on;
        SetThreadExecutionState(on ? 0x80000002u : 0x80000000u);
    }

    // ---- passagem ----
    /// <summary>De onde o disco vem (ou para onde volta), em DIPs desta tela.</summary>
    internal void FlyFrom(Rect? disc) { _from = disc; Grow(_grown); }

    static double Part(double u, double from, double to) { u = Math.Clamp((u - from) / (to - from), 0, 1); return 1 - Math.Pow(1 - u, 3); }

    /// <summary>0: ainda é a ilha. 1: a tela é toda daqui.</summary>
    internal void Grow(double u)
    {
        _grown = u;
        _lyrics.Reveal(u);
        double dock = Part(u, .42, 1), close = Part(u, .7, 1);
        _panel.Opacity = dock;
        _dockMove.Y = (1 - dock) * 60;
        _closeMove.Y = (1 - close) * -20;
        if (u < 1) _close.Opacity = close; else if (_awake) _close.Opacity = 1;
        double fly = Part(u, .12, .9);
        if (_from is not { } from || ActualWidth < 1)
        {
            _discScale.ScaleX = _discScale.ScaleY = .6 + .4 * fly;
            _discSeat.Opacity = fly;
            (_discMove.X, _discMove.Y) = (0, (1 - fly) * 60);
            return;
        }
        // O lugar dele sai das contas, e não da tela: no primeiro quadro ela ainda não foi montada.
        double left = (ActualWidth - _dock.Width) / 2 + _discSeat.Margin.Left, top = ActualHeight - _dock.Margin.Bottom - _dock.Height + (_dock.Height - DiscSize) / 2;
        Vector away = new(from.X + from.Width / 2 - left - DiscSize / 2, from.Y + from.Height / 2 - top - DiscSize / 2);
        // Desce em arco: primeiro para o lado, depois para baixo.
        double x = Part(u, .16, .8), y = Math.Clamp((u - .16) / .8, 0, 1), size = from.Width / DiscSize;
        y = y * y * y * (y * (6 * y - 15) + 10);
        _discScale.ScaleX = _discScale.ScaleY = size + (1 - size) * fly + Math.Sin(Math.PI * fly) * .25;
        (_discMove.X, _discMove.Y) = (away.X * (1 - x), away.Y * (1 - y));
        _discSeat.Opacity = 1;
    }
}
