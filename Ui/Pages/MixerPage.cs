using System.Windows.Automation;

namespace TzOrbity;

/// <summary>Uma linha do Mixer: o ícone do app, o nome, a barra na cor dele com a porcentagem e o botão de silenciar.</summary>
sealed class MixerRow : Grid
{
    /// <summary>Altura de uma linha: aperta até o mínimo antes de a lista precisar rolar.</summary>
    public const double Tall = 46, Short = 34;
    static readonly Brush Seat = K.Hex("#FF17181B");

    readonly LevelBar _bar = new();
    readonly TextBlock _name = K.T("", 13, K.Fg);
    readonly SpeakerSign _sign = new(15);
    readonly Button _mute;
    readonly FrameworkElement _face;
    readonly ColumnDefinition _nameCol = new() { Width = K.GL("96") };
    readonly Spring _open = new Spring(1).Tune(.004, .02), _dim = new Spring(1).Tune(.004, .02);
    readonly MotionLoop _loop;
    double _tall = Tall;
    public MixerApp App { get; private set; }
    /// <summary>O app parou de usar o som: a linha está se fechando e já não responde.</summary>
    public bool Leaving { get; private set; }
    /// <summary>Terminou de se fechar.</summary>
    public event Action? Closed;

    public MixerRow(MixerApp app)
    {
        App = app;
        ClipToBounds = true;
        Background = Brushes.Transparent;
        ColumnDefinitions.Add(new ColumnDefinition { Width = K.GL("32") });
        ColumnDefinitions.Add(_nameCol);
        ColumnDefinitions.Add(new ColumnDefinition { Width = K.GL("*") });
        ColumnDefinitions.Add(new ColumnDefinition { Width = K.GL("36") });

        _face = Face(app);
        Children.Add(_face);
        _name.TextTrimming = TextTrimming.CharacterEllipsis;
        Children.Add(_name.At(col: 1).M(9, 0, 8, 0).Vc());
        Children.Add(_bar.At(col: 2).Vc());
        _mute = Round(_sign, 28);
        _mute.HorizontalAlignment = HorizontalAlignment.Right;
        _mute.Click += (_, _) => { if (Leaving) return; Svc.Mixer.SetMuted(App, !App.Muted); Sync(); };
        Children.Add(_mute.At(col: 3).Vc());

        _bar.Changed += v =>
        {
            if (Leaving) return;
            bool raise = _bar.Dragging || v > App.Volume;
            Svc.Mixer.SetVolume(App, (float)v);
            if (App.Muted && v > 0 && raise) Svc.Mixer.SetMuted(App, false);
            Sync();
        };
        _loop = new MotionLoop(() =>
        {
            Lay();
            _face.Opacity = .4 + .6 * _dim.Value;
            if (Leaving && _open.Value < .02) { _open.Snap(0); Dispatcher.InvokeAsync(() => { if (Leaving) Closed?.Invoke(); }); }
        });
        _loop.Add(_open); _loop.Add(_dim);
        GotKeyboardFocus += (_, _) => BringIntoView();
        Sync(false);
        Lay();
    }

    /// <summary>Botão redondo só com o contorno.</summary>
    internal static Button Round(UIElement content, double size)
    {
        var face = new Grid { Width = size, Height = size };
        face.Children.Add(new System.Windows.Shapes.Ellipse { Stroke = K.StrokeHi, StrokeThickness = 1, IsHitTestVisible = false });
        face.Children.Add(content);
        var b = new Button
        {
            Style = K.Ghost, Width = size, Height = size, Padding = new Thickness(0), Tag = new CornerRadius(size / 2),
            Background = Brushes.Transparent, Content = face, Cursor = Cursors.Hand
        };
        FK.Focusable(b, null);
        Interaction.Press(b);
        return b;
    }

    static FrameworkElement Face(MixerApp app)
    {
        FrameworkElement face;
        if (app.Icon != null)
        {
            face = new Image { Source = app.Icon, Width = 26, Height = 26, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(face, BitmapScalingMode.HighQuality);
        }
        else
        {
            var sign = Ico.Make(app.IsSystem ? "bell" : "volume", 15, K.Fg, 1.8);
            sign.HorizontalAlignment = HorizontalAlignment.Center; sign.VerticalAlignment = VerticalAlignment.Center;
            face = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = Seat, BorderBrush = K.StrokeHi, BorderThickness = new Thickness(1), Child = sign };
        }
        face.HorizontalAlignment = HorizontalAlignment.Center; face.VerticalAlignment = VerticalAlignment.Center;
        return face;
    }

    /// <summary>Troca o objeto do app (nova leitura das sessões) mantendo a linha (sem piscar). Se ela estava saindo, volta.</summary>
    public void Rebind(MixerApp app, bool animate)
    {
        App = app;
        if (Leaving) { Leaving = false; IsHitTestVisible = true; Turn(_open, 1, animate); }
        Sync(animate);
    }

    /// <summary>Linha nova: abre espaço e aparece.</summary>
    public void Enter() { _open.Snap(0); Lay(); Turn(_open, 1, true); }

    /// <summary>O app saiu: a linha encolhe e depois avisa que terminou.</summary>
    public void Leave(bool animate)
    {
        if (Leaving) return;
        Leaving = true; IsHitTestVisible = false;
        _bar.Rest();
        if (animate) Turn(_open, 0, true); else { _open.Snap(0); Closed?.Invoke(); }
    }

    /// <summary>Página fechada: nada fica pela metade.</summary>
    public void Rest()
    {
        _loop.Stop(); _open.Snap(_open.Target); _dim.Snap(_dim.Target); _face.Opacity = .4 + .6 * _dim.Value;
        _bar.Rest(); Lay();
    }

    void Turn(Spring s, double to, bool animate)
    {
        if (s.Target == to && s.Settled) return;
        if (!animate) { s.Snap(to); Lay(); _face.Opacity = .4 + .6 * _dim.Value; return; }
        s.To(to, 0, Tz.Springs.Settle);
        _loop.Kick();
    }

    /// <summary>Altura e largura do nome iguais em todas as linhas, para as barras alinharem.</summary>
    public void Fit(double tall, double name)
    {
        if (_tall == tall && _nameCol.Width.Value == name) return;
        _tall = tall; _nameCol.Width = new GridLength(name);
        Lay();
    }

    void Lay()
    {
        double open = Math.Clamp(_open.Value, 0, 1);
        Height = _tall * open;
        Opacity = open * open;
    }

    /// <summary>A largura que o nome inteiro pede, com as margens.</summary>
    public double NameWidth { get; private set; }

    public void Sync(bool animate = true)
    {
        string name = App.IsSystem ? "Sistema" : App.Name;
        if (_name.Text != name)
        {
            _name.Text = name; _name.ToolTip = App.Name; AutomationProperties.SetName(_bar, "Volume de " + App.Name);
            var probe = K.T(name, 13, K.Fg); probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            NameWidth = Math.Ceiling(probe.DesiredSize.Width) + 18;
        }
        _name.Foreground = App.Muted ? K.Label : K.Fg;
        _bar.Tint = App.Tint;
        _bar.Value = App.Volume;
        _bar.Muted = App.Muted;
        _sign.Set(App.Muted);
        Turn(_dim, App.Muted ? 0 : 1, animate && Settings.Current.Animate);
        string act = (App.Muted ? "Ativar som de " : "Silenciar ") + App.Name;
        if (_mute.ToolTip as string == act) return;
        _mute.ToolTip = act;
        AutomationProperties.SetName(_mute, act);
    }

    public void Meter() { if (!Leaving) _bar.PushLevel(App.Muted ? 0 : Svc.Mixer.Peak(App)); }

    internal LevelBar Bar => _bar;
    internal Button Mute => _mute;
    internal SpeakerSign Sign => _sign;
    internal double Openness => _open.Value;
}

/// <summary>
/// Mixer de volume: uma linha por app que está usando o som, na cor do ícone dele, e ao lado o volume geral num dial com o
/// seletor da saída de áudio embaixo. Atualiza só enquanto a página está aberta.
/// </summary>
public sealed class MixerPage : PollingPage
{
    const double SideWidth = 196, SideSlim = 140, DialMax = 168;
    static MixerService M => Svc.Mixer;

    readonly AyaHeader _header;
    readonly StackPanel _list = new() { Background = Brushes.Transparent };
    readonly Grid _area = new(), _side = new();
    readonly ScrollViewer _sc;
    readonly Dictionary<string, MixerRow> _rows = new();
    readonly TextBlock _count = K.T("", 11.5, K.Label), _devName = K.T("", 12.5, K.Fg);
    readonly LevelDial _master = new LevelDial().Named("Volume geral");
    readonly SpeakerSign _masterSign = new(15);
    readonly Button _masterMute, _device;
    readonly FrameworkElement _chevron;
    readonly RotateTransform _flip = new();
    readonly OutputMenu _menu;
    readonly UIElement _noApps, _noDevice;
    string? _shownDevice;
    bool _read;        // a primeira leitura já entrou: daí em diante, linha nova abre com animação
    // 20 Hz lia o medidor COM de cada app 20 vezes por segundo; a 10 Hz a onda, que é suavizada, ainda parece contínua
    readonly DispatcherTimer _meter = new() { Interval = TimeSpan.FromMilliseconds(100) };
    readonly DispatcherTimer _scan = new() { Interval = TimeSpan.FromMilliseconds(1500) };
    // Ligar um fone dispara vários avisos do Windows: uma leitura só, logo depois do último.
    readonly DispatcherTimer _outs = new() { Interval = TimeSpan.FromMilliseconds(200) };
    readonly DispatcherTimer _said = new() { Interval = TimeSpan.FromSeconds(4) };     // o aviso de que a troca falhou
    int _scanTicks;

    public override IEnumerable<FrameworkElement> RevealTargets => new FrameworkElement[] { _header, _area, _side };

    public MixerPage()
    {
        Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Root.RowDefinitions.Add(new RowDefinition { Height = K.GL("*") });

        var title = new StackPanel { Orientation = Orientation.Horizontal };
        title.Children.Add(AyaKit.TitleLeft("sliders", "Mixer de volume"));
        title.Children.Add(_count.M(9, 0, 0, 0));
        _header = new AyaHeader("", title);
        _header.Margin = new Thickness(0, 0, 0, K.Gap / 2);
        _header.SizeChanged += (_, e) => { if (e.WidthChanged) _header.ShowDate(e.NewSize.Width >= 480); };
        Root.Children.Add(_header);

        var body = K.Cols("*", "auto", "auto");

        // ---------- Uma linha por app
        _sc = K.Scroll(_list);
        _sc.VerticalContentAlignment = VerticalAlignment.Center;
        _list.VerticalAlignment = VerticalAlignment.Center;
        _noApps = AyaKit.EmptyState(Ico.Make("volume", 28, K.Dim, 1.4),
            "Nenhum app reproduzindo áudio", "Reproduza uma música ou um vídeo para ver o app aqui.");
        _noDevice = AyaKit.EmptyState(Ico.Make("volume-off", 28, K.Dim, 1.4),
            "Sem saída de áudio", "Conecte fones ou caixas de som.");
        _area.Children.Add(_sc);
        _area.Children.Add(_noApps);
        _area.Children.Add(_noDevice);
        _area.SizeChanged += (_, _) => FitRows();
        body.Children.Add(_area);

        body.Children.Add(AyaKit.Divider().At(col: 1).M(14, 2, 12, 6));

        // ---------- Geral: o dial do volume e a saída atual, que abre a lista das outras
        // O nome fica colado no dial: numa ilha alta a sobra vai para cima e para baixo do conjunto.
        _side.RowDefinitions.Add(new RowDefinition { Height = K.GL("0.001*") });
        _side.RowDefinitions.Add(new RowDefinition { Height = K.GL("1*"), MaxHeight = DialMax });
        _side.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _side.RowDefinitions.Add(new RowDefinition { Height = K.GL("0.001*") });
        _side.Width = SideWidth;
        _masterMute = MixerRow.Round(_masterSign, 30);
        _masterMute.Click += (_, _) => { M.MasterMuted = !M.MasterMuted; SyncMaster(); };
        _masterMute.HorizontalAlignment = HorizontalAlignment.Center;
        _masterMute.VerticalAlignment = VerticalAlignment.Bottom;
        var dial = new Grid();
        dial.Children.Add(_master);
        dial.Children.Add(_masterMute);
        // O botão mora na abertura do arco, também quando o dial é menor que o espaço dele.
        dial.SizeChanged += (_, e) => _masterMute.Margin = new Thickness(0, 0, 0, Math.Max(0, (e.NewSize.Height - e.NewSize.Width) / 2));
        _side.Children.Add(dial.At(row: 1));

        _chevron = Ico.Make("chevron-down", 13, K.Fg, 2);
        _chevron.RenderTransform = _flip; _chevron.RenderTransformOrigin = new Point(.5, .5);
        _devName.TextTrimming = TextTrimming.CharacterEllipsis;
        var line = K.Cols("auto", "auto");
        line.Children.Add(_devName.Vc());
        line.Children.Add(_chevron.At(col: 1).M(5, 1, 0, 0).Vc());
        _device = new Button
        {
            Style = K.Ghost, Height = 26, Padding = new Thickness(9, 0, 8, 0), Tag = new CornerRadius(13), Background = Brushes.Transparent,
            Content = line, HorizontalAlignment = HorizontalAlignment.Center, Cursor = Cursors.Hand
        };
        FK.Focusable(_device, null);
        _device.Click += (_, _) => Open(!_menu!.IsOpen);
        _side.SizeChanged += (_, e) => _devName.MaxWidth = Math.Max(40, e.NewSize.Width - 40);
        _side.Children.Add(_device.At(row: 2).M(0, 1, 0, 0));

        _menu = new OutputMenu(Choose);
        _side.Children.Add(_menu.At(row: 0, rowSpan: 3).M(0, 0, 0, 30));
        body.Children.Add(_side.At(col: 2));
        body.SizeChanged += (_, e) => { if (e.WidthChanged) _side.Width = e.NewSize.Width < 520 ? SideSlim : SideWidth; };
        Root.Children.Add(body.At(row: 1));

        // Clicar fora ou apertar Esc fecha a lista de saídas.
        Root.Background = Brushes.Transparent;
        Root.PreviewMouseDown += (_, _) => { if (_menu.IsOpen && !_menu.IsMouseOver && !_device.IsMouseOver) Open(false); };
        Root.KeyDown += (_, e) => { if (e.Key == Key.Escape && _menu.IsOpen) { e.Handled = true; CloseList(); } };

        _master.Changed += v => { M.MasterVolume = (float)v; if (M.MasterMuted && v > 0) M.MasterMuted = false; SyncMaster(); };
        _meter.Tick += (_, _) => Meter();
        _scan.Tick += (_, _) => Scan();
        _outs.Tick += (_, _) => { _outs.Stop(); ReadOutputs(); };
        _said.Tick += (_, _) => { _said.Stop(); SyncName(); };
    }

    /// <summary>Com a lista aberta a ilha não se recolhe.</summary>
    public override bool KeepOpen => _menu.IsOpen;
    internal bool ListOpen => _menu.IsOpen;
    internal void CloseList()
    {
        bool typed = _menu.IsKeyboardFocusWithin;
        Open(false);
        if (typed) _device.Focus();
    }

    void OutputsMoved() { _outs.Stop(); _outs.Start(); }

    void ReadOutputs() => M.ReadAside(() =>
    {
        if (!Polling) return;
        M.Refresh(devices: false);
        Rebuild(); SyncDevices(); SyncMaster();
    });

    protected override void StartPolling()
    {
        _header.Start();
        Svc.Audio.VolumeChanged += SyncMaster;
        Svc.Audio.OutputsChanged += OutputsMoved;
        _scanTicks = 0;
        _read = false; _shownDevice = null;
        _meter.Start();
        // A página aparece na hora, com o que já se sabe; a leitura do som chega logo depois, sem segurar a troca de aba.
        // Na primeira vez ainda não se sabe nada: nem linhas, nem o aviso de "sem som".
        if (M.Known) { Rebuild(); SyncMaster(); SyncDevices(); }
        else { _noApps.Visibility = _noDevice.Visibility = Visibility.Collapsed; _side.Visibility = Visibility.Hidden; }
        M.ReadAside(() =>
        {
            if (!Polling) return;
            M.Refresh(devices: false);
            Rebuild(); SyncMaster(); SyncDevices();
            _side.Visibility = Visibility.Visible;
            _read = true;
            _scan.Start();
        });
    }

    protected override void StopPolling()
    {
        _header.Stop();
        Svc.Audio.VolumeChanged -= SyncMaster;
        Svc.Audio.OutputsChanged -= OutputsMoved;
        _outs.Stop(); _said.Stop();
        _meter.Stop(); _scan.Stop();
        _menu.Open(false, false); _flip.Angle = 0;
        _master.Rest();
        foreach (var row in _rows.Values.ToList()) { if (row.Leaving) Drop(row); else row.Rest(); }
    }

    void Scan()
    {
        string before = M.DeviceName;
        M.Refresh(devices: false);
        foreach (var a in M.Apps) M.Reread(a);
        Rebuild();
        // Saídas: a cada ~6 s, ou já, se a padrão mudou; apps: a cada 1,5 s.
        if (++_scanTicks % 4 == 0 || before != M.DeviceName) M.ReadAside(() => { if (Polling) { SyncDevices(); SyncMaster(); } });
    }

    void Meter()
    {
        foreach (var row in _rows.Values) row.Meter();
        _master.PushLevel(M.MasterMuted ? 0 : M.MasterPeak);
        WatchList();
    }

    DateTime _pointed;
    /// <summary>
    /// A lista segura a ilha aberta, então não pode ficar esquecida: um clique em outro programa a fecha, e uns segundos sem o ponteiro
    /// também. O clique de fora não chega à ilha; daí perguntar.
    /// </summary>
    void WatchList()
    {
        if (!_menu.IsOpen || M.Pretend) return;
        // Pela posição de verdade: IsMouseOver às vezes fica preso quando o ponteiro sai depressa.
        bool over = Native.GetCursorPos(out var at) && Root.IsVisible && new Rect(Root.RenderSize).Contains(Root.PointFromScreen(new Point(at.X, at.Y)));
        bool pressed = Pressed();                          // perguntado sempre: o clique que abriu a lista se gasta aqui
        if (over) { _pointed = DateTime.UtcNow; return; }
        if (Forgotten(over, pressed, _menu.IsKeyboardFocusWithin, DateTime.UtcNow - _pointed)) Open(false);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    /// <summary>Um botão do mouse está apertado, ou foi desde a última pergunta, em qualquer programa.</summary>
    static bool Pressed() { int all = 0; foreach (int button in (int[])[1, 2, 4]) all |= GetAsyncKeyState(button) & 0x8001; return all != 0; }

    internal static bool Forgotten(bool over, bool pressed, bool typing, TimeSpan away) => !over && (pressed || !typing && away > TimeSpan.FromSeconds(8));

    void Drop(MixerRow row)
    {
        _list.Children.Remove(row);
        foreach (var key in _rows.Where(p => ReferenceEquals(p.Value, row)).Select(p => p.Key).ToList()) _rows.Remove(key);
    }

    /// <summary>Atualiza a lista mantendo as linhas que já existem (a barra que você está arrastando não some).</summary>
    internal void Rebuild()
    {
        var apps = M.Apps;
        bool animate = _read && MotionOn;
        var keys = apps.Select(a => a.Key).ToHashSet();
        foreach (var gone in _rows.Where(p => !keys.Contains(p.Key)).Select(p => p.Value).ToList()) gone.Leave(animate);
        for (int i = 0; i < apps.Count; i++)
        {
            var a = apps[i];
            if (_rows.TryGetValue(a.Key, out var row)) row.Rebind(a, animate);
            else
            {
                row = _rows[a.Key] = new MixerRow(a);
                row.Closed += () => { Drop(row); SyncEmpty(); FitRows(); };
                if (animate) row.Enter();
            }
            // As linhas que estão se fechando continuam onde estavam e não contam na ordem.
            var there = _list.Children.OfType<MixerRow>().Where(r => !r.Leaving).ToList();
            if (i < there.Count && ReferenceEquals(there[i], row)) continue;
            _list.Children.Remove(row);
            there.Remove(row);
            _list.Children.Insert(i < there.Count ? _list.Children.IndexOf(there[i]) : _list.Children.Count, row);
        }
        int n = apps.Count(a => !a.IsSystem);
        _count.Text = !M.HasDevice || n == 0 ? "" : n == 1 ? "1 app" : $"{n} apps";
        SyncEmpty();
        FitRows();
    }

    void SyncEmpty()
    {
        _noDevice.Visibility = !M.HasDevice ? Visibility.Visible : Visibility.Collapsed;
        _noApps.Visibility = M.HasDevice && _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>As linhas se aproximam para caberem todas; só abaixo do mínimo a lista passa a rolar.</summary>
    internal static double PitchFor(double room, int count) =>
        Math.Clamp(Math.Floor(room / Math.Max(1, count)), MixerRow.Short, MixerRow.Tall);

    /// <summary>A coluna dos nomes tem a largura do maior deles, até o ponto em que ele cede para a barra.</summary>
    internal static double NameFor(double room, double longest) => Math.Round(Math.Min(longest, Math.Clamp(room * .32, 56, 150)));

    void FitRows()
    {
        double w = _area.ActualWidth, h = _area.ActualHeight;
        if (w <= 0 || h <= 0) return;
        double tall = PitchFor(h, _rows.Values.Count(r => !r.Leaving)), name = NameFor(w, _rows.Values.Select(r => r.NameWidth).DefaultIfEmpty(56).Max());
        foreach (var row in _rows.Values) row.Fit(tall, name);
    }

    void SyncMaster()
    {
        bool has = M.HasDevice, mute = M.MasterMuted;
        float v = M.MasterVolume;
        _master.Value = v;
        _master.Muted = mute;
        _master.IsEnabled = _masterMute.IsEnabled = has;
        _masterSign.Set(mute, v >= .5);
        string act = mute ? "Ativar som" : "Silenciar tudo";
        if (_masterMute.ToolTip as string != act) { _masterMute.ToolTip = act; AutomationProperties.SetName(_masterMute, act); }
        SyncName();
    }

    static readonly string[] GenericOutputs =
    {
        "Headset", "Headphones", "Headset Earphone", "Speakers", "Speaker", "Alto-falantes", "Alto-falante", "Fones de ouvido", "Fones",
        "Fone de ouvido", "Auscultadores", "Digital Audio", "Áudio Digital", "Digital Output", "Saída digital"
    };
    static readonly string[] GenericDrivers = { "High Definition Audio Device", "USB Audio Device", "Dispositivo de High Definition Audio" };

    /// <summary>Sem o número que o driver põe na frente: "(3- High..." vira "(High...".</summary>
    static string CleanName(string name) => System.Text.RegularExpressions.Regex.Replace(name, @"(^|\()\s*\d+-\s*", "$1");

    /// <summary>
    /// No Windows o nome é "tipo (modelo)": se o tipo é genérico ("Headset (BBH621)"), o que identifica está dentro
    /// dos parênteses; se não é ("Edifier (... Audio Device)"), está fora.
    /// </summary>
    static string CoreName(string name)
    {
        string s = CleanName(name);
        int i = s.IndexOf(" (", StringComparison.Ordinal);
        if (i <= 0 || !s.EndsWith(')')) return s;
        string outer = s[..i].Trim(), inner = s[(i + 2)..^1].Trim();
        return inner.Length > 0 && GenericOutputs.Contains(outer, StringComparer.OrdinalIgnoreCase)
            && !GenericDrivers.Contains(inner, StringComparer.OrdinalIgnoreCase) ? inner : outer;
    }

    /// <summary>O nome curto, a menos que outra saída fique com o mesmo: aí vale o completo.</summary>
    internal static string ShortName(string name, IEnumerable<string> all)
    {
        string core = CoreName(name);
        return all.Count(n => string.Equals(CoreName(n), core, StringComparison.OrdinalIgnoreCase)) > 1 ? CleanName(name) : core;
    }

    void SyncName()
    {
        string name = M.DeviceName;
        _devName.Text = !M.HasDevice ? "Nenhuma saída de áudio" : _said.IsEnabled ? "A troca falhou" : ShortName(name, M.Devices.Select(d => d.Name));
        _device.ToolTip = name.Length > 0 ? name : null;
        AutomationProperties.SetName(_device, M.HasDevice ? "Saída de áudio: " + _devName.Text : _devName.Text);
        // Com uma saída só a lista abre do mesmo jeito e diz como ter outra: sem a seta, parecia que a troca não existia.
        bool any = M.HasDevice && M.Devices.Count > 0;
        _chevron.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        _device.IsHitTestVisible = _device.Focusable = any;
        // Trocada aqui ou no Windows, o dial mostra a passagem.
        if (_shownDevice != null && _shownDevice != name && name.Length > 0 && _read) _master.Renew();
        if (name.Length > 0) _shownDevice = name;
    }

    void SyncDevices()
    {
        if (M.Devices.Count == 0) Open(false);
        _menu.Fill(M.Devices, d => ShortName(d.Name, M.Devices.Select(x => x.Name)));
        SyncName();
    }

    void Open(bool open)
    {
        if (open == _menu.IsOpen) return;
        if (open) { SyncDevices(); _pointed = DateTime.UtcNow; Pressed(); }
        bool typed = open && _device.IsKeyboardFocused;
        _menu.Open(open, MotionOn);
        if (open) _menu.ShowCurrent(typed);
        if (MotionOn) MotionEngine.To(_flip, RotateTransform.AngleProperty, open ? 180 : 0, Tz.Springs.Lens);
        else MotionEngine.Jump(_flip, RotateTransform.AngleProperty, open ? 180 : 0);
    }

    /// <summary>
    /// A seleção muda já no clique; o Windows troca a saída fora da interface, e se falhar a seleção volta.
    /// </summary>
    void Choose(string id)
    {
        CloseList();
        string was = M.Devices.FirstOrDefault(d => d.IsDefault)?.Id ?? "";
        if (id == was) return;
        M.MarkDefault(id);
        SyncDevices();
        M.SetDefaultAside(id, ok =>
        {
            if (!ok) M.MarkDefault(was);
            M.Refresh(devices: false);
            if (Polling && !ok) { _said.Stop(); _said.Start(); }
            if (Polling) { Rebuild(); SyncDevices(); SyncMaster(); }
        });
    }

    internal LevelDial Dial => _master;
    internal Button MasterMute => _masterMute;
    internal Button DeviceButton => _device;
    internal OutputMenu Menu => _menu;
    internal string Said => _devName.Text;
    internal FrameworkElement Chevron => _chevron;
    internal IReadOnlyList<MixerRow> Rows => _list.Children.OfType<MixerRow>().ToList();
    internal void ShotMenu(bool open) { SyncDevices(); _menu.Open(open, false); _flip.Angle = open ? 180 : 0; }
}

/// <summary>A lista das saídas de áudio, dentro da própria ilha: cresce de baixo para cima, por cima do dial.</summary>
sealed class OutputMenu : Border
{
    readonly StackPanel _items = new();
    readonly Action<string> _choose;
    readonly TranslateTransform _slide = new();
    readonly Spring _open = new Spring(0).Tune(.004, .02);
    readonly MotionLoop _loop;
    string _state = "", _current = "";
    public bool IsOpen { get; private set; }

    public OutputMenu(Action<string> choose)
    {
        _choose = choose;
        Background = K.CardStrong; BorderBrush = K.StrokeHi; BorderThickness = new Thickness(1); CornerRadius = new CornerRadius(14);
        Padding = new Thickness(5); VerticalAlignment = VerticalAlignment.Bottom; Visibility = Visibility.Collapsed;
        RenderTransform = _slide;
        Child = K.Scroll(_items);
        KeyboardNavigation.SetTabNavigation(_items, KeyboardNavigationMode.Cycle);
        PreviewKeyDown += (_, e) => { if (Step(e.Key)) e.Handled = true; };
        AutomationProperties.SetName(this, "Saídas de áudio");
        _loop = new MotionLoop(Lay);
        _loop.Add(_open);
    }

    /// <summary>Setas, Home e End andam na lista e dão a volta. Enter e Espaço são do próprio botão.</summary>
    internal bool Step(Key key)
    {
        var all = Items.ToList();
        int at = all.FindIndex(b => b.IsFocused), to = key switch
        {
            Key.Down => at + 1, Key.Up => at < 0 ? all.Count - 1 : at - 1 + all.Count, Key.Home => 0, Key.End => all.Count - 1, _ => -1
        };
        if (to < 0 || all.Count == 0) return false;
        all[to % all.Count].Focus();
        return true;
    }

    /// <summary>A saída atual à vista, também numa lista longa. Aberta pelo teclado, o foco já começa nela.</summary>
    public void ShowCurrent(bool focus) => Dispatcher.InvokeAsync(() =>
    {
        if (!IsOpen || _items.Children.OfType<Button>().FirstOrDefault(b => b.Uid == _current) is not { } b) return;
        b.BringIntoView();
        if (focus) b.Focus();
    }, DispatcherPriority.Input);

    public void Open(bool open, bool animate)
    {
        IsOpen = open; IsHitTestVisible = open;
        if (open) Visibility = Visibility.Visible;
        if (animate) { _open.To(open ? 1 : 0, 0, Tz.Springs.Fade); _loop.Kick(); }
        else { _loop.Stop(); _open.Snap(open ? 1 : 0); Lay(); }
    }

    void Lay()
    {
        double v = Math.Clamp(_open.Value, 0, 1);
        Opacity = v; _slide.Y = (1 - v) * 10;
        if (!IsOpen && v < .01) Visibility = Visibility.Collapsed;
    }

    /// <summary>Só refaz quando a lista muda: recriar os botões perdia o mouse e o foco.</summary>
    public void Fill(IReadOnlyList<MixerDevice> list, Func<MixerDevice, string> name)
    {
        string state = string.Join("|", list.Select(d => $"{d.Id};{d.Icon};{d.IsDefault};{name(d)}"));
        if (state == _state) return;
        _state = state;
        string? focused = Items.FirstOrDefault(b => b.IsKeyboardFocusWithin)?.Uid;
        _current = list.FirstOrDefault(d => d.IsDefault)?.Id ?? "";
        _items.Children.Clear();
        foreach (var d in list)
        {
            var ink = d.IsDefault ? (Brush)K.Accent : K.Fg;
            var line = K.Cols("22", "*", "auto");
            line.Children.Add(Ico.Make(d.Icon, 14, ink, 1.8).Vc());
            var text = K.T(name(d), 12, ink);
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            line.Children.Add(text.At(col: 1).M(3, 0, 6, 0).Vc());
            if (d.IsDefault) line.Children.Add(Ico.Make("check", 13, ink, 2.2).At(col: 2).Vc());
            var b = new Button
            {
                Style = K.Ghost, Height = 30, Padding = new Thickness(8, 0, 8, 0), Tag = new CornerRadius(10), Background = Brushes.Transparent,
                Content = line, HorizontalContentAlignment = HorizontalAlignment.Stretch, ToolTip = d.Name, Cursor = Cursors.Hand
            };
            FK.Focusable(b, null);
            AutomationProperties.SetName(b, d.Name);
            AutomationProperties.SetItemStatus(b, d.IsDefault ? "selecionado" : "");
            string id = d.Id;
            b.Uid = id;
            b.Click += (_, _) => _choose(id);
            _items.Children.Add(b);
        }
        if (list.Count == 1)
        {
            var hint = K.T("Para trocar, conecte um fone ou uma caixa de som.", 11, K.Label);
            hint.TextWrapping = TextWrapping.Wrap;
            _items.Children.Add(hint.M(8, 2, 8, 5));
        }
        if (focused != null) (Items.FirstOrDefault(b => b.Uid == focused) ?? Items.FirstOrDefault())?.Focus();
    }

    internal IEnumerable<Button> Items => _items.Children.OfType<Button>();
}
