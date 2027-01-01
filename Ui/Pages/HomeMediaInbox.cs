using System.Windows.Automation;
using Windows.Media;

namespace TzOrbity;

internal static class TrackTransition
{
    internal static void Update(Image cover, TextBlock title, TextBlock artist, ref bool ready, bool motion)
    {
        var m = Svc.Media;
        bool animate = ready && motion;
        if (ready && !motion) Reset(cover, title, artist);
        ready = motion;
        SetText(title, m.HasSession && m.Title.Length > 0 ? m.Title : "Nada tocando", animate, 0);
        SetText(artist, m.HasSession ? (m.Artist.Length > 0 ? m.Artist : m.App) : "Abra um reprodutor",
            animate, Tz.Delays.Content);

        // A arte pode chegar depois dos metadados.
        var next = m.Cover;
        if (ReferenceEquals(cover.Source, next)) return;
        cover.Source = next;
        if (animate && next != null) Reveal(cover, 0);
    }

    static void SetText(TextBlock block, string value, bool animate, double delay)
    {
        if (block.Text == value) return;
        block.Text = value;
        if (animate && block.IsVisible && value.Length > 0) Reveal(block, delay);
    }

    static void Reveal(UIElement element, double delay)
    {
        // Em sequência rápida, o conteúdo mais recente herda a mola em curso.
        if (MotionEngine.IsAnimating(element, UIElement.OpacityProperty)) return;
        MotionEngine.Jump(element, UIElement.OpacityProperty, .62);
        MotionEngine.To(element, UIElement.OpacityProperty, 1, Tz.Springs.Fade, delay);
    }

    internal static void Reset(Image cover, TextBlock title, TextBlock artist)
    {
        MotionEngine.Jump(cover, UIElement.OpacityProperty, 1);
        MotionEngine.Jump(title, UIElement.OpacityProperty, 1);
        MotionEngine.Jump(artist, UIElement.OpacityProperty, 1);
    }
}

/// <summary>Vinil, informações da faixa e letra no mesmo espaço, sem redimensionar a ilha.</summary>
public sealed class MediaPage : PollingPage
{
    const double Diameter = 156;
    readonly Vinyl _disc = new();
    readonly Image _cover;
    // A capa passa das margens da página até a beirada da ilha, que a recorta: sem isso sobrava uma moldura preta
    // em volta. Bleed cobre as margens, a faixa dos olhos e os ombros do Clássico, com folga para o deslize da página.
    const double Bleed = 44, Melt = 56, Soft = 40;
    readonly ImageBrush _bgBrush = new() { Stretch = Stretch.Fill };
    readonly Border _bg = new() { Opacity = .28, Margin = new Thickness(-Bleed), IsHitTestVisible = false };
    BitmapSource? _washOf;
    (BitmapSource? Cover, int W, int H) _washed;
    // Véu escuro entre a capa e o conteúdo: garante contraste do cabeçalho, dos textos e dos botões
    // mesmo quando a miniatura de fundo é clara. Um pouco mais forte no topo (cabeçalho) e no pé (controles), mas
    // sem apagar o desfoque da beirada, que voltaria a parecer uma moldura.
    readonly Border _scrim = new() { Background = Scrim(), Margin = new Thickness(-Bleed), IsHitTestVisible = false };
    readonly AyaHeader _header = new("");
    readonly TextBlock _title = K.T("Nada tocando", 19, K.Fg, true);
    readonly TextBlock _artist = K.T("", 13, K.Dim);
    readonly Button _back = ActionButton("\uE892", "Anterior", () => Svc.Media.Prev(), 15, 34, 34, K.Fg),
        _next = ActionButton("\uE893", "Próxima", () => Svc.Media.Next(), 15, 34, 34, K.Fg);
    readonly TextBlock _cur = K.Num("00:00", 11, K.Fg), _dur = K.Num("--:--", 11, K.Fg);
    readonly PillSlider _prog = new PillSlider
    {
        ReadOnly = true, Fill = K.Fg, Height = 18, TrackHeight = 4, ThumbRadius = 5, Halo = false,
        Snake = true, Scrub = true
    }.Named("Progresso da música");
    readonly Button _play, _lyricsBtn, _volume, _full;
    internal Button LiveFull => _full;
    readonly Action _syncVolume, _syncOptions;
    readonly ContextMenu _options;
    readonly StackPanel _info = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly Grid _lyricsHost = new() { ClipToBounds = true, Visibility = Visibility.Collapsed };
    readonly LyricsPane _pane = new();
    readonly ScrollViewer _plain;
    readonly TextBlock _plainText = K.T("", 13, K.Fg);
    readonly DispatcherTimer _lt = new() { Interval = TimeSpan.FromMilliseconds(180) };
    readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromMilliseconds(500) };
    bool _lyricsOn;
    bool _trackReady;
    bool? _playing;
    void SyncSpin()
    {
        bool on = PillSlider.MediaMotionEnabled(Polling);
        _prog.Flowing = on;
        _disc.Spin(on);
    }
    public override FrameworkElement Hero => _disc.Label;
    public override bool KeepOpen => _options.IsOpen;

    static Brush Scrim()
    {
        var c = K.BgColor;
        var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        g.GradientStops.Add(new GradientStop(Color.FromArgb(0xB4, c.R, c.G, c.B), 0.0));
        g.GradientStops.Add(new GradientStop(Color.FromArgb(0xAE, c.R, c.G, c.B), 0.34));
        g.GradientStops.Add(new GradientStop(Color.FromArgb(0xB0, c.R, c.G, c.B), 0.62));
        g.GradientStops.Add(new GradientStop(Color.FromArgb(0xBC, c.R, c.G, c.B), 1.0));
        g.Freeze();
        return g;
    }

    static Button ActionButton(string glyph, string tip, Action click, double size, double w, double h, Brush fg, Brush? bg = null) =>
        MediaKit.Action(glyph, tip, click, size, w, h, fg, bg);

    public MediaPage()
    {
        _cover = _disc.Cover;
        (_options, _syncOptions) = MediaKit.Options();
        // Reduzida para o fundo: o modo HighQuality (Fant) evita o serrilhado da escala padrão.
        RenderOptions.SetBitmapScalingMode(_bgBrush, BitmapScalingMode.HighQuality);
        _bg.Background = _bgBrush;
        _bg.SizeChanged += (_, _) => Wash();
        Root.Children.Add(_bg);
        Root.Children.Add(_scrim);
        var layout = K.Cols("*", "2*");
        layout.ColumnDefinitions[0].MaxWidth = Diameter + K.Gap;
        Root.Children.Add(layout);

        var discButton = new Button
        {
            Style = K.Ghost, Padding = new Thickness(0), Background = K.Clear, Tag = new CornerRadius(Diameter / 2),
            Cursor = Cursors.Hand, Content = _disc, ContextMenu = _options, ToolTip = "Aleatório e repetição"
        };
        FK.Accessible(discButton, "Opções de reprodução");
        Interaction.Press(discButton, 0.97);
        discButton.Click += (_, _) => { _options.PlacementTarget = discButton; _options.IsOpen = true; };
        layout.Children.Add(new Viewbox { Child = discButton, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(0, 0, K.Gap, 0) });

        var right = K.Rows("auto", "*", "auto", "auto");
        right.Margin = new Thickness(4, 0, 4, 4);
        layout.Children.Add(right.At(col: 1));
        right.Children.Add(_header);
        _info.Children.Add(_title);
        _info.Children.Add(_artist.M(0, 4));
        right.Children.Add(_info.At(row: 1));
        _plainText.TextWrapping = TextWrapping.Wrap;
        _plainText.TextTrimming = TextTrimming.None;
        _plain = K.Scroll(_plainText);
        _lyricsHost.Children.Add(_pane);
        _lyricsHost.Children.Add(_plain);
        right.Children.Add(_lyricsHost.At(row: 1));

        var bar = K.Cols("auto", "*", "auto");
        bar.Children.Add(_cur);
        bar.Children.Add(_prog.At(col: 1).M(10, 0, 10, 0).Vc());
        bar.Children.Add(_dur.At(col: 2));
        SeekBar.Bind(_prog, ShowTime, Tick);
        right.Children.Add(bar.At(row: 2));

        var controls = K.Cols("auto", "*", "auto");
        _lyricsBtn = ActionButton("", "Buscar letra da música", () => SetLyrics(!_lyricsOn), 16, 34, 34, K.Fg);
        _lyricsBtn.Content = Bubble(K.Fg);
        // Do mesmo tamanho do outro lado, para o tocar ficar no meio.
        controls.Children.Add(new Border { Width = 76, Child = _lyricsBtn, Background = null });
        _lyricsBtn.HorizontalAlignment = HorizontalAlignment.Left;
        var transport = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        transport.Children.Add(_back);
        _play = ActionButton("\uE768", "Reproduzir ou pausar", () => Svc.Media.PlayPause(), 19, 44, 34, K.Ink, K.White);
        transport.Children.Add(_play.M(8, 0, 8, 0));
        transport.Children.Add(_next);
        controls.Children.Add(transport.At(col: 1));
        (_volume, _syncVolume) = MediaKit.Volume();
        _full = AyaKit.Circle("maximize", "Tela cheia", OpenFull, 34, K.CardStrong, K.Fg, 15);
        _full.Style = K.Fill;
        _full.BorderBrush = K.CardStroke;
        _full.BorderThickness = new Thickness(1);
        var ends = new StackPanel { Orientation = Orientation.Horizontal };
        ends.Children.Add(_volume);
        ends.Children.Add(_full.M(8));
        controls.Children.Add(ends.At(col: 2));
        right.Children.Add(controls.At(row: 3).M(0, 6));
        _lt.Tick += (_, _) => SyncLyrics();
        _t.Tick += (_, _) => Tick();
        Root.IsVisibleChanged += (_, _) => ReleaseHiddenCover();
    }

    static Grid Bubble(Brush ink)
    {
        var bubble = new Grid { Width = 22, Height = 20, IsHitTestVisible = false };
        bubble.Children.Add(new System.Windows.Shapes.Path
        {
            Stroke = ink, StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round,
            Data = Geometry.Parse("M7 2 H15 A6 6 0 0 1 21 8 V9 A6 6 0 0 1 15 15 H10 L5 18 L6 15 A6 6 0 0 1 1 9 V8 A6 6 0 0 1 7 2 Z")
        });
        foreach (int x in new[] { 6, 10, 14 })
            bubble.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = 2, Height = 2, Fill = ink, Margin = new Thickness(x, 7, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
            });
        return bubble;
    }

    internal void ShotLyrics()
    {
        // Letra sintética para conferir o painel sem consultar a rede.
        _lyricsOn = true;
        _lyricsBtn.Content = Bubble(K.Accent);
        _info.Visibility = _plain.Visibility = Visibility.Collapsed;
        _lyricsHost.Visibility = _pane.Visibility = Visibility.Visible;
        _pane.SetLines(LyricsService.ParseLrc("[00:00]Luzes na janela\n[00:05]A cidade acorda devagar\n[00:10]O céu já muda de cor"));
        _pane.Update(1);
    }

    internal bool Washed => _bgBrush.ImageSource != null;
    internal bool HasCoverReferences => _cover.Source != null || _bgBrush.ImageSource != null;

    internal bool ShotDiscOk()
    {
        if (_disc.ActualWidth <= 0 || Math.Abs(_disc.ActualWidth - _disc.ActualHeight) > .01 ||
            _cover.Source == null || _cover.ActualWidth <= 0 || _cover.ActualHeight <= 0) return false;
        var center = _cover.TranslatePoint(new Point(_cover.ActualWidth / 2, _cover.ActualHeight / 2), _disc);
        return Math.Abs(center.X - _disc.ActualWidth / 2) <= .4 && Math.Abs(center.Y - _disc.ActualHeight / 2) <= .4;
    }

    protected override void StartPolling()
    {
        Settings.Changed += OnSettings;
        Game.Changed += SyncSpin;
        _lyricsEnabled = Settings.Current.LyricsOn;
        _header.Start();
        Svc.Media.Changed += OnMedia;
        Svc.Lyrics.Changed += OnLyrics;
        Svc.Audio.VolumeChanged += OnVolume;
        OnVolume();
        OnMedia();
    }

    protected override void StopPolling()
    {
        if (_trackReady) TrackTransition.Reset(_cover, _title, _artist);
        _trackReady = false;
        Settings.Changed -= OnSettings;
        Game.Changed -= SyncSpin;
        SyncSpin();
        _options.IsOpen = false;
        _header.Stop();
        Svc.Media.Changed -= OnMedia;
        Svc.Lyrics.Changed -= OnLyrics;
        Svc.Audio.VolumeChanged -= OnVolume;
        _t.Stop();
        _lt.Stop();
        ReleaseHiddenCover();
    }

    bool _lyricsEnabled;

    // Opções de capa e letra valem na hora, sem esperar a próxima faixa.
    void OnSettings()
    {
        SyncSpin();
        Svc.Media.RefreshAccent();
        SyncLook();
        if (_lyricsEnabled == Settings.Current.LyricsOn) return;
        _lyricsEnabled = Settings.Current.LyricsOn;
        if (_lyricsOn) RequestLyrics();
    }

    void SyncLook()
    {
        var m = Svc.Media;
        var s = Settings.Current;
        _cover.Stretch = s.CoverContain ? Stretch.Uniform : Stretch.UniformToFill;
        _washOf = s.MediaBlurBackground ? m.Cover : null;
        Wash();
        _prog.Fill = s.DynamicCoverColor && m.Cover != null ? new SolidColorBrush(m.Accent) : K.Fg;
    }

    /// <summary>
    /// Refaz o fundo só quando a capa ou o tamanho mudam. A conta sai da thread da interface, para a abertura e a troca
    /// de faixa não perderem quadros; até ela acabar, fica o fundo anterior.
    /// </summary>
    async void Wash()
    {
        _scrim.Visibility = _washOf != null ? Visibility.Visible : Visibility.Collapsed;
        if (_washOf == null) { _bgBrush.ImageSource = null; _washed = default; return; }
        if (_bg.ActualWidth < 1 || _bg.ActualHeight < 1) return;      // ainda sem medida: o SizeChanged chama de novo
        double dpi = Math.Min(1.5, VisualTreeHelper.GetDpi(_bg).DpiScaleX);
        var want = (_washOf, (int)Math.Ceiling(_bg.ActualWidth * dpi), (int)Math.Ceiling(_bg.ActualHeight * dpi));
        if (_washed == want) return;
        _washed = want;
        BitmapSource Paint() => CoverWash.Make(want._washOf, want.Item2, want.Item3, Bleed * dpi, Melt * dpi, Soft * dpi);
        try
        {
            var made = want._washOf.IsFrozen && MotionOn ? await Task.Run(Paint) : Paint();
            if (_washed == want) _bgBrush.ImageSource = made;      // a capa ou a medida pode ter mudado nesse meio-tempo
        }
        catch (Exception e)
        {
            Log.Write(e);
            if (_washed == want) _bgBrush.ImageSource = null;
        }
    }

    void ReleaseHiddenCover()
    {
        if (Polling || Root.IsVisible) return;
        _cover.Source = null;
        _washOf = null;
        Wash();
    }

    void OnVolume() => _syncVolume();

    void OpenFull() => IslandWindow.Instance?.OpenStage();
    /// <summary>De onde o disco sai voando para a tela cheia.</summary>
    internal Vinyl Disc => _disc;

    void SetLyrics(bool on)
    {
        _lyricsOn = on;
        _lyricsBtn.Content = Bubble(on ? K.Accent : K.Fg);
        string tip = on ? "Voltar à faixa" : "Buscar letra da música";
        _lyricsBtn.ToolTip = tip;
        AutomationProperties.SetName(_lyricsBtn, tip);
        AutomationProperties.SetHelpText(_lyricsBtn, tip);
        _info.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        _lyricsHost.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (on) RequestLyrics();
        else _lt.Stop();
    }

    void RequestLyrics()
    {
        var m = Svc.Media;
        if (Settings.Current.LyricsOn && !Settings.Ephemeral)
        {
            var (_, d) = m.Timeline();
            Svc.Lyrics.Request(m.HasSession ? m.Title : "", m.Artist, m.Album, d);
        }
        OnLyrics();
    }

    void OnLyrics()
    {
        if (!_lyricsOn) return;
        _lt.Stop();
        var l = Svc.Lyrics;
        bool enabled = Settings.Current.LyricsOn && !Settings.Ephemeral;
        bool plain = enabled && l.State == LyricsState.Plain;
        _plain.Visibility = plain ? Visibility.Visible : Visibility.Collapsed;
        _pane.Visibility = plain ? Visibility.Collapsed : Visibility.Visible;
        if (!enabled)
        {
            _pane.SetMessage(Settings.Ephemeral ? "Letras indisponíveis no modo temporário" : "Ative as letras em Configurações, Mídia");
            return;
        }
        switch (l.State)
        {
            case LyricsState.Synced:
                _pane.SetLines(l.Lines);
                SyncLyrics();
                if (Svc.Media.Playing) _lt.Start();
                break;
            case LyricsState.Plain:
                if (_plainText.Text != l.Plain) { _plainText.Text = l.Plain; _plain.ScrollToTop(); }
                break;
            case LyricsState.Loading: _pane.SetMessage("Buscando letra…"); break;
            case LyricsState.Instrumental: _pane.SetMessage("Instrumental"); break;
            case LyricsState.NotFound: _pane.SetMessage("Letra não encontrada para esta faixa"); break;
            case LyricsState.Error: _pane.SetMessage("Sem conexão com o serviço de letras"); break;
            default: _pane.SetMessage(Svc.Media.HasSession ? "Faixa sem título" : "Nada tocando"); break;
        }
    }

    void SyncLyrics()
    {
        if (!_lyricsOn || Svc.Lyrics.State != LyricsState.Synced) return;
        var (p, _) = Svc.Media.Timeline();
        _pane.Update(Svc.Lyrics.IndexAt(p + .25));
    }

    void Tick()
    {
        SeekBar.Sync(_prog);
        _prog.ShowThumb = !_prog.ReadOnly;                 // a bolinha promete arrastar: só aparece quando dá
        var (p, d) = Svc.Media.Timeline();
        _prog.Value = d > 0 ? p / d : 0;
        if (_lyricsOn && !Svc.Media.Playing && Svc.Lyrics.State == LyricsState.Synced)
            _pane.Update(Svc.Lyrics.IndexAt(p + .25));
        if (!_prog.Dragging) ShowTime(p, d);
    }

    void ShowTime(double p, double d)
    {
        _cur.Text = K.Fmt(p);
        _dur.Text = d > 0 ? "−" + K.Fmt(Math.Max(0, d - p)) : "--:--";
    }

    void OnMedia()
    {
        if (!Polling) return;
        var m = Svc.Media;
        SyncLook();
        TrackTransition.Update(_cover, _title, _artist, ref _trackReady, Polling && MotionOn);
        _disc.Icon(m);
        SyncSpin();
        bool playing = m.Playing;
        // O SMTC pode mudar a posição em pausa sem avisar o serviço.
        _t.IsEnabled = Polling && m.HasSession && !m.HeardOnly;
        // O que não funcionaria não aparece; o lugar fica, para o tocar/pausar não sair do meio.
        _back.Visibility = _next.Visibility = _prog.Visibility = _cur.Visibility = _dur.Visibility = m.HeardOnly ? Visibility.Hidden : Visibility.Visible;
        if (_playing != playing)
        {
            bool animate = _playing.HasValue && Polling && MotionOn;
            _play.Content = K.Glyph(playing ? "\uE769" : "\uE768", 19, K.Ink);
            _playing = playing;
            if (animate && _play.Content is FrameworkElement playIcon) Motion.IconIn(playIcon);
        }
        _full.IsEnabled = m.HasSession;
        _syncOptions();
        Tick();
        if (_lyricsOn) RequestLyrics();
    }
}

/// <summary>Recicla cinco linhas, inclusive em saltos longos e arquivos LRC extensos.</summary>
public sealed class LyricsPane : Grid
{
    const double Slot = 24;
    readonly TextBlock[] _rows = new TextBlock[5];
    readonly TextBlock _msg = K.T("", 12.5, K.Dim);
    readonly StackPanel _stack = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly TranslateTransform _offset = new();
    int _cur = -2;
    IReadOnlyList<LyricLine>? _lines;

    public LyricsPane()
    {
        ClipToBounds = true;
        MaxHeight = Slot * 3;
        _stack.RenderTransform = _offset;
        var viewport = new Canvas { ClipToBounds = true };
        viewport.SizeChanged += (_, _) =>
        {
            _stack.Width = viewport.ActualWidth;
            Canvas.SetTop(_stack, (viewport.ActualHeight - Slot * _rows.Length) / 2);
        };
        viewport.Children.Add(_stack);
        Children.Add(viewport);
        for (int i = 0; i < _rows.Length; ++i)
        {
            var line = K.T("", 14, K.Fg, true);
            line.TextTrimming = TextTrimming.CharacterEllipsis;
            _rows[i] = line;
            _stack.Children.Add(new Border { Height = Slot, Child = line.Vc() });
        }
        _msg.VerticalAlignment = VerticalAlignment.Center;
        _msg.TextWrapping = TextWrapping.Wrap;
        Children.Add(_msg);
    }

    public void SetMessage(string text)
    {
        _lines = null;
        _cur = -2;
        _msg.Text = text;
        _stack.Visibility = Visibility.Collapsed;
    }

    public void SetLines(IReadOnlyList<LyricLine> lines)
    {
        if (ReferenceEquals(lines, _lines)) return;
        _lines = lines;
        _msg.Text = "";
        _stack.Visibility = Visibility.Visible;
        _cur = -2;
    }

    public void Update(int idx)
    {
        if (_lines == null || idx == _cur) return;
        int delta = Math.Max(0, idx) - Math.Max(0, _cur);
        bool slide = _cur != -2 && Math.Abs(delta) == 1 && Settings.Current.Animations && !SystemMotion.Reduced;
        _cur = idx;
        for (int i = 0; i < _rows.Length; ++i)
        {
            int n = Math.Max(0, idx) + i - 2;
            var row = _rows[i];
            row.Text = n >= 0 && n < _lines.Count ? _lines[n].Text : "";
            double opacity = n == idx ? 1 : .62;
            if (slide)
            {
                MotionEngine.Jump(row, OpacityProperty, n == idx - delta ? 1 : .62);
                MotionEngine.To(row, OpacityProperty, opacity, Tz.Springs.Fade);
            }
            else MotionEngine.Jump(row, OpacityProperty, opacity);
        }
        MotionEngine.Jump(_offset, TranslateTransform.YProperty, slide ? delta * Slot : 0);
        if (slide) MotionEngine.To(_offset, TranslateTransform.YProperty, 0, Tz.Springs.Content);
    }
}
