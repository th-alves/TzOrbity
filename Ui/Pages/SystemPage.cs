using System.Windows.Automation;

namespace TzOrbity;

/// <summary>
/// Sistema: em cima, uma miniatura por tela com brilho e frequência; embaixo, rede, Bluetooth e microfone. Abrir uma das três
/// põe os detalhes dela no lugar das telas. O que o PC não tem dá lugar a outra coisa: sem Bluetooth, a luz noturna; sem
/// microfone, o Não perturbe.
/// </summary>
public sealed class SystemPage : PollingPage
{
    enum Part { None, Net, Bluetooth, Mic }

    bool RenderOnly => (Window.GetWindow(View) as IslandWindow ?? IslandWindow.Instance) is { RenderOnly: true };
    public override bool KeepOpen => Svc.Screens.Trial != null || Svc.Screens.Busy || _cards.Any(c => c.MenuOpen);
    public override IEnumerable<FrameworkElement> RevealTargets => new FrameworkElement[] { _header, _stage, _base };

    /// <summary>Medida em que a página foi desenhada; numa ilha maior tudo cresce junto.</summary>
    const double DrawnWidth = 606, DrawnHeight = 174;

    readonly AyaHeader _header = AyaKit.Header("monitor", "Sistema");
    readonly Grid _body = K.Rows("*", "auto", "auto");
    readonly Grid _stage = new();
    readonly Grid _screens = new();
    readonly Border _detail = new() { Visibility = Visibility.Collapsed };
    readonly Border _ask = new() { Visibility = Visibility.Collapsed };
    readonly Grid _base = K.Cols("*", "auto", "*", "auto", "*");
    readonly ConnRow _net = new(), _second = new(), _third = new();
    readonly List<ScreenCard> _cards = new();
    readonly Button _link;
    readonly TextBlock _askTitle = K.T("", 15, K.Fg, true), _askText = K.T("", 12, K.Dim);
    string _drawn = "";
    bool _lightRead, _refused;
    Part _open;
    int _btCount = -1, _loadVersion;
    readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromSeconds(20) }, _tick = new() { Interval = TimeSpan.FromSeconds(1) };

    // Rede
    readonly NetMeter _meter = new();
    readonly NetGraph _graph = new();
    readonly TextBlock _down = K.Num("", 13, K.Fg), _up = K.Num("", 13, K.Fg);
    TextBlock? _ip, _speed, _which;
    bool _air;                      // aba do Wi-Fi aberta (senão, a do cabo)
    bool _picked;                   // a pessoa escolheu a aba
    string _metered = "";
    bool _busyWifi, _busyBt;

    public SystemPage()
    {
        Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Root.RowDefinitions.Add(new RowDefinition { Height = K.GL("*") });
        _header.SizeChanged += (_, e) => { if (e.WidthChanged) _header.ShowDate(e.NewSize.Width >= 440); };
        Root.Children.Add(_header);

        _link = AyaKit.Circle("link", "", ToggleLink, 32, K.Hex("#FF1B1C20"), K.Fg, 16);
        _stage.Children.Add(_screens);
        _stage.Children.Add(_detail);
        _stage.Children.Add(_ask);
        BuildAsk();
        _body.Children.Add(_stage);
        _body.Children.Add(new Border { Height = 1, Background = K.Stroke, Margin = new Thickness(0, 5, 0, 4) }.At(row: 1));
        int col = 0;
        foreach (var row in new[] { _net, _second, _third })
        {
            if (col > 0) _base.Children.Add(new Border { Width = 1, Height = 32, Background = K.Stroke, Margin = new Thickness(8, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center }.At(col: col - 1));
            _base.Children.Add(row.At(col: col));
            col += 2;
        }
        _body.Children.Add(_base.At(row: 2));
        var host = new Grid();
        host.Children.Add(_body);
        host.SizeChanged += (_, e) =>
        {
            double k = Math.Clamp(Math.Min(e.NewSize.Width / DrawnWidth, e.NewSize.Height / DrawnHeight), 1, 1.6);
            _body.LayoutTransform = k < 1.02 ? Transform.Identity : new ScaleTransform(k, k);
        };
        Root.Children.Add(host.At(row: 1).M(6, 4, 6, 2));

        _net.More += () => Toggle(Part.Net);
        _net.Disc += () => { if (Svc.Network.Kind == NetKind.Wifi && Svc.Network.WifiOn is bool on) _ = SetWifiAsync(!on); else Toggle(Part.Net); };
        _second.More += () => { if (NoBluetooth) OpenWindows("nightlight"); else Toggle(Part.Bluetooth); };
        _second.Disc += () => { if (NoBluetooth) FlipNight(); else if (Svc.Bluetooth.RadioOn is bool on) _ = SetBluetoothAsync(!on); else Toggle(Part.Bluetooth); };
        _third.More += () => { if (NoMic) IslandWindow.Instance?.OpenSettings("naoperturbe"); else Toggle(Part.Mic); };
        _third.Disc += () => { if (NoMic) { Dnd.Toggle(); SyncRows(); _third.Pulse(); } else Toggle(Part.Mic); };
        _t.Tick += async (_, _) => { try { await LoadAsync(); } catch (Exception e) { Log.Write(e); } };
        _tick.Tick += (_, _) => Measure();
        SyncRows();
    }

    // Antes da primeira resposta do Windows ainda não se sabe: fica o Bluetooth, para a linha não trocar na cara da pessoa.
    static bool NoBluetooth => Svc.Bluetooth.Missing;
    static bool NoMic => Svc.Audio.MicName == "";

    protected override async void StartPolling()
    {
        _header.Start();
        BuildScreens();
        SyncRows();
        if (RenderOnly) { _t.Stop(); return; }
        Svc.Screens.Changed += OnScreens;
        Svc.Brightness.Changed += OnLight;
        Svc.Audio.MicChanged += SyncRows;
        Svc.Bluetooth.RadioRead += OnRadio;
        Dnd.Changed += SyncRows;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplays;
        try { await LoadAsync(); }
        catch (Exception e) { Log.Write(e); }
    }

    protected override void StopPolling()
    {
        _header.Stop();
        Svc.Screens.Changed -= OnScreens;
        Svc.Brightness.Changed -= OnLight;
        Svc.Audio.MicChanged -= SyncRows;
        Svc.Bluetooth.RadioRead -= OnRadio;
        Dnd.Changed -= SyncRows;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplays;
        _t.Stop();
        _loadVersion++;
        // Fechada, a página não vê monitor novo nem brilho mudado pelo teclado: a próxima abertura lê de novo.
        _lightRead = false;
        Show(Part.None);
    }

    async Task LoadAsync()
    {
        if (RenderOnly || !Polling) return;
        _t.Stop();
        int version = _loadVersion;
        try
        {
            // Nenhum espera o outro: a leitura do brilho pelo cabo do monitor leva centenas de ms.
            var light = _lightRead ? Task.CompletedTask : ReadLightAsync();
            var screens = Svc.Screens.RefreshAsync();
            var mic = Svc.Audio.ReadMicNameAsync();
            await Svc.Network.RefreshAsync();
            if (version != _loadVersion) return;
            SyncRows();
            await Svc.Bluetooth.RefreshAsync();
            await mic;
            if (version != _loadVersion) return;
            SyncRows();
            await Task.WhenAll(screens, light);
        }
        finally { if (Polling && version == _loadVersion) _t.Start(); }
    }

    async Task ReadLightAsync()
    {
        await Svc.Brightness.RefreshAsync();
        _lightRead = true;
        BuildScreens();
    }

    // Vem de uma thread do Windows. Um monitor ligado ou desligado também troca os que aceitam brilho.
    void OnDisplays(object? sender, EventArgs e) => View.Dispatcher.InvokeAsync(async () =>
    {
        if (!Polling) return;
        try { await Svc.Screens.RefreshAsync(); await ReadLightAsync(); }
        catch (Exception x) { Log.Write(x); }
    });

    void OnScreens() { if (Svc.Screens.Trial != null) _refused = false; BuildScreens(); }
    void OnLight() => BuildScreens();
    // A releitura também parte do supervisor, em outra thread.
    void OnRadio() => View.Dispatcher.InvokeAsync(() => { if (Polling) SyncRows(); });

    // ---------------- telas ----------------

    /// <summary>As telas do Windows; se ele não respondeu, pelo menos as que aceitam brilho.</summary>
    static List<ScreenInfo> Known()
    {
        if (Svc.Screens.All.Count > 0) return Svc.Screens.All.ToList();
        return Svc.Brightness.Devices.Select(d => new ScreenInfo { Name = d.IsInternal ? "Tela do notebook" : d.Name, Key = d.Key, Laptop = d.IsInternal, Primary = d.Primary, Width = 16, Height = 9 }).ToList();
    }

    static DisplayDevice? LightOf(ScreenInfo s) =>
        s.Key.Length == 0 ? null : Svc.Brightness.Devices.FirstOrDefault(d => d.Key.Equals(s.Key, StringComparison.OrdinalIgnoreCase));

    void BuildScreens()
    {
        SyncAsk();
        var now = Known();
        string face = string.Join("/", now.Select(s => s.Key + "|" + s.Device));
        if (face != _drawn || _screens.Children.Count == 0)
        {
            // Trocar a barra embaixo do mouse soltaria o que a pessoa está segurando.
            if (_cards.Any(c => c.Held) && _drawn.Length > 0) return;
            _drawn = face;
            Place(now);
        }
        for (int i = 0; i < _cards.Count; i++) _cards[i].Set(now[i], LightOf(now[i]), !_lightRead && !RenderOnly && !Demo.On);
        SyncLink();
    }

    void Place(List<ScreenInfo> now)
    {
        _cards.Clear();
        _screens.Children.Clear();
        _screens.ColumnDefinitions.Clear();
        (_link.Parent as Panel)?.Children.Remove(_link);
        if (now.Count == 0)
        {
            _screens.Children.Add(AyaKit.EmptyState(Ico.Make("monitor", 26, K.Dim, 1.4), "Procurando telas", "Perguntando ao Windows quais estão ligadas."));
            return;
        }
        foreach (var s in now)
        {
            var c = new ScreenCard(s);
            c.Moved += OnMoved;
            c.Picked += async (card, hz) => { try { _refused = !await Svc.Screens.TryAsync(card.Screen, hz); SyncAsk(card.Screen, hz); } catch (Exception e) { Log.Write(e); } };
            _cards.Add(c);
        }
        if (_cards.Count == 1)
        {
            _cards[0].MaxWidth = 420;
            _screens.Children.Add(_cards[0]);
            return;
        }
        // Três ou mais andam para o lado com a roda; sempre duas por vez, no tamanho do desenho.
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        for (int i = 0; i < _cards.Count; i++)
        {
            if (i > 0) row.Children.Add(Joint(i == 1));
            row.Children.Add(_cards[i]);
        }
        var sv = new ScrollViewer { Content = row, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        if (_cards.Count > 2) SmoothScroll.Attach(sv, sideways: true);
        void Fit() { foreach (var c in _cards) c.Width = Math.Max(120, Math.Floor((sv.ActualWidth - JointWidth) / 2)); }
        sv.SizeChanged += (_, e) => { if (e.WidthChanged) Fit(); };
        _screens.Children.Add(sv);
    }

    const double JointWidth = 52;

    /// <summary>O fio entre duas telas; no primeiro mora o botão que junta o brilho.</summary>
    FrameworkElement Joint(bool button)
    {
        var g = new Grid { Width = JointWidth };
        if (!button) { g.Children.Add(new Border { Width = 1, Background = K.Stroke, Margin = new Thickness(0, 10, 0, 10), HorizontalAlignment = HorizontalAlignment.Center }); return g; }
        foreach (var r in new[] { "*", "auto", "*" }) g.RowDefinitions.Add(new RowDefinition { Height = K.GL(r) });
        foreach (int r in new[] { 0, 2 }) g.Children.Add(new Border { Width = 1, Background = K.StrokeHi, Margin = new Thickness(0, r == 0 ? 2 : 5, 0, r == 0 ? 5 : 2), HorizontalAlignment = HorizontalAlignment.Center }.At(row: r));
        g.Children.Add(_link.At(row: 1));
        return g;
    }

    /// <summary>Juntas, mexer numa muda todas para a mesma porcentagem.</summary>
    void OnMoved(ScreenCard from, double v)
    {
        foreach (var c in _cards)
            if ((c == from || Settings.Current.LinkScreens) && c.Light is { } d) Svc.Brightness.SetBrightness(d, ScreenCard.Raw(v, d.Min, d.Max));
    }

    void ToggleLink()
    {
        Settings.Current.LinkScreens = !Settings.Current.LinkScreens;
        Settings.Save();
        // Juntar já iguala as outras à primeira: o botão promete brilho sincronizado, não um aviso de que vai sincronizar.
        if (Settings.Current.LinkScreens && _cards.FirstOrDefault(c => c.Light != null) is { } first) OnMoved(first, first.Level);
        SyncLink();
        if (MotionOn) Motion.Pulse(_link, 1.18);
    }

    void SyncLink()
    {
        bool on = Settings.Current.LinkScreens;
        _link.IsEnabled = _cards.Count(c => c.Light != null) > 1;
        _link.Opacity = _link.IsEnabled ? 1 : .45;
        _link.Background = on && _link.IsEnabled ? K.Accent : K.Hex("#FF1B1C20");
        ((IconHost)_link.Content).Stroke = on && _link.IsEnabled ? K.Ink : K.Fg;
        _link.ToolTip = on ? "Brilho sincronizado. Clique para separar" : "Sincronizar o brilho das telas";
        AutomationProperties.SetName(_link, (string)_link.ToolTip);
        ToolTipService.SetShowOnDisabled(_link, true);
        if (!_link.IsEnabled) _link.ToolTip = "Para sincronizar, pelo menos duas telas precisam aceitar o brilho pelo PC";
    }

    // ---------------- confirmação da frequência ----------------

    void BuildAsk()
    {
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        _askTitle.TextAlignment = _askText.TextAlignment = TextAlignment.Center;
        _askText.TextWrapping = TextWrapping.Wrap;
        words.Children.Add(_askTitle);
        words.Children.Add(_askText.M(0, 3, 0, 10));
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.Add(AyaKit.Pill("Voltar agora", () => _ = Svc.Screens.UndoAsync(), K.Fg, K.CardStrong));
        row.Children.Add(AyaKit.Pill("Manter", () => _ = Svc.Screens.KeepAsync(), K.Ink, K.Accent).M(8, 0, 0, 0));
        words.Children.Add(_askRow = row);
        _ask.Child = words;
    }
    StackPanel _askRow = null!;
    readonly DispatcherTimer _refusal = new() { Interval = TimeSpan.FromSeconds(4) };

    void SyncAsk(ScreenInfo? asked = null, int hz = 0)
    {
        var t = Svc.Screens.Trial;
        if (t != null)
        {
            _askTitle.Text = $"Manter {t.To} Hz em {t.Name}?";
            _askText.Text = $"Sem resposta, volta para {t.From} Hz em {Svc.Screens.SecondsLeft} s.";
        }
        else if (_refused && asked != null)
        {
            _askTitle.Text = $"{asked.Name} não aceitou {hz} Hz";
            _askText.Text = "Nada mudou. Tente outra frequência da lista.";
            _refusal.Stop();
            _refusal.Tick -= EndRefusal; _refusal.Tick += EndRefusal;
            _refusal.Start();
        }
        bool ask = t != null || _refused;
        if (ask && _open != Part.None) Show(Part.None);
        _askRow.Visibility = t != null ? Visibility.Visible : Visibility.Collapsed;
        _ask.Visibility = ask ? Visibility.Visible : Visibility.Collapsed;
        _screens.Visibility = ask || _open != Part.None ? Visibility.Collapsed : Visibility.Visible;
    }

    void EndRefusal(object? s, EventArgs e) { _refusal.Stop(); _refused = false; SyncAsk(); }

    // ---------------- linhas de baixo ----------------

    void SyncRows()
    {
        var n = Svc.Network;
        bool? Open(Part p) => _open == p;
        string air = n.WifiOn == false ? "Desligado" : n.Ssid.Length > 0 && n.Connected ? n.Ssid : n.WifiOn == null && n.Wireless == null ? "Indisponível" : "Sem conexão";
        bool wired = n.Wired?.Id.Equals(n.InUse, StringComparison.OrdinalIgnoreCase) == true;
        switch (n.Kind)
        {
            case NetKind.Both: _net.Set("globe", "Rede", wired ? "Cabo em uso" : "Wi-Fi em uso", K.Accent, "", Open(Part.Net)); break;
            case NetKind.Ethernet: _net.Set("ethernet", "Ethernet", n.Wired is { Up: true } ? n.Connected ? "Conectado" : "Sem internet" : "Cabo desconectado", n.Wired is { Up: true } ? K.Accent : null, "", Open(Part.Net)); break;
            default: _net.Set(n.WifiOn == false ? "wifi-off" : "wifi", "Wi-Fi", air, n.WifiOn == true || n.Wireless is { Up: true } ? K.Accent : null, n.WifiOn is bool w ? w ? "Desligar o Wi-Fi" : "Ligar o Wi-Fi" : "", Open(Part.Net)); break;
        }

        var b = Svc.Bluetooth;
        if (NoBluetooth)
        {
            bool? night = NightLight.On;
            _second.Set("moon", "Luz noturna", night == null ? "Abrir no Windows" : night == true ? "Ligada" : "Desligada", night == true ? K.Orange : null, night == true ? "Desligar a luz noturna" : night == false ? "Ligar a luz noturna" : "Abrir a luz noturna no Windows", null);
            if (_open == Part.Bluetooth) Show(Part.None);
        }
        else
        {
            int count = b.Devices.Count;
            _second.Set("bluetooth", "Bluetooth", b.RadioOn == null ? b.Asked ? "Indisponível" : "Verificando…" : b.RadioOn == false ? "Desligado" : count == 0 ? "Ligado" : count == 1 ? b.Devices[0].Name : $"{count} conectados",
                b.RadioOn == true ? K.Accent : null, b.RadioOn is bool on ? on ? "Desligar o Bluetooth" : "Ligar o Bluetooth" : "", Open(Part.Bluetooth));
            if (_btCount >= 0 && count > _btCount && MotionOn) _second.Pulse();
            _btCount = count;
        }

        if (NoMic)
        {
            _third.Set("moon", "Não Perturbe", Dnd.Active ? Dnd.Why() is { Length: > 0 } why ? why : "Ligado" : "Desligado", Dnd.Active ? K.Accent : null, Dnd.Active ? "Desligar o Não Perturbe" : "Ligar o Não Perturbe", null);
            if (_open == Part.Mic) Show(Part.None);
        }
        else
        {
            var a = Svc.Audio;
            bool watched = Settings.Current.MonitorMicrophone, use = watched && a.MicInUse;
            _third.Set("mic", "Microfone", !watched ? "Sem monitoramento" : use ? string.Join(", ", a.MicApps) : "Livre", !watched ? null : use ? K.Orange : Free, "", Open(Part.Mic));
        }
        SyncDetail();
    }
    static readonly Brush Free = K.Hex("#FF7EF29A");

    async Task SetWifiAsync(bool on)
    {
        if (_busyWifi) return;
        _busyWifi = true;
        try
        {
            await Svc.Network.SetWifiAsync(on);
            SyncRows();
            if (MotionOn) _net.Pulse();
            await Task.Delay(700);
            if (!Polling) return;
            await Svc.Network.RefreshAsync();
            if (Polling) { SyncRows(); if (_open == Part.Net) Show(Part.Net); }
        }
        catch (Exception e) { Log.Write(e); }
        finally { _busyWifi = false; }
    }

    async Task SetBluetoothAsync(bool on)
    {
        if (_busyBt) return;
        _busyBt = true;
        try
        {
            await Svc.Bluetooth.SetAsync(on);
            SyncRows();
            if (MotionOn) _second.Pulse();
            await Task.Delay(500);
            if (!Polling) return;
            await Svc.Bluetooth.RefreshAsync();
            if (Polling) SyncRows();
        }
        catch (Exception e) { Log.Write(e); }
        finally { _busyBt = false; }
    }

    async void FlipNight()
    {
        if (!NightLight.Toggle()) { OpenWindows("nightlight"); return; }
        if (MotionOn) _second.Pulse();
        SyncRows();
        await Task.Delay(400);
        if (Polling) SyncRows();
    }

    static void OpenWindows(string page)
    {
        if (Settings.Ephemeral) return;
        try { Process.Start(new ProcessStartInfo("ms-settings:" + page) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) { Log.Write(e); }
    }

    // ---------------- detalhes ----------------

    void Toggle(Part p)
    {
        // Com a frequência em prova, a pergunta não pode sumir atrás de outra coisa.
        if (Svc.Screens.Trial != null) return;
        Show(_open == p ? Part.None : p);
        SyncRows();
    }

    void Show(Part p)
    {
        _open = p;
        _tick.Stop();
        _ip = _speed = _which = null;
        _devices = null;
        if (p == Part.None) _picked = false;
        _detail.Child = p switch { Part.Net => NetDetail(), Part.Bluetooth => BluetoothDetail(), Part.Mic => MicDetail(), _ => null };
        _detail.Visibility = p == Part.None ? Visibility.Collapsed : Visibility.Visible;
        _screens.Visibility = p != Part.None || _ask.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (p != Part.None && MotionOn && Polling) K.FadeIn(_detail, 0, 6);
        SyncDetail();
        if (p == Part.Net && Polling && !RenderOnly) { _meter.Reset(); _metered = ""; Measure(); _tick.Start(); }
    }

    void SyncDetail()
    {
        if (_open == Part.Net) SyncNet();
        else if (_open == Part.Bluetooth) SyncDevices();
        else if (_open == Part.Mic) SyncMic();
    }

    static Grid Titled(string title, string windows, UIElement body)
    {
        var g = K.Rows("auto", "*");
        var top = K.Cols("*", "auto");
        top.Children.Add(K.T(title, 13, K.Fg, true).Vc());
        top.Children.Add(AyaKit.Circle("gear", "Abrir no Windows", () => OpenWindows(windows), 24, Brushes.Transparent, K.Dim, 14).At(col: 1));
        g.Children.Add(top);
        g.Children.Add(body.At(row: 1));
        return g;
    }

    NetLink? Link => _air ? Svc.Network.Wireless : Svc.Network.Wired;

    FrameworkElement NetDetail()
    {
        var n = Svc.Network;
        bool both = n.Wired != null && (n.Wireless != null || n.WifiOn != null);
        if (!_picked) _air = n.Wired is not { Up: true } || n.Kind == NetKind.Both && n.Wireless?.Id.Equals(n.InUse, StringComparison.OrdinalIgnoreCase) == true;
        if (n.Wired == null) _air = true;
        if (n.Wired != null && n.Wireless == null && n.WifiOn == null) _air = false;

        var g = K.Cols("212", "*");
        var left = new StackPanel { Margin = new Thickness(0, 0, 18, 0) };
        if (both)
        {
            var tabs = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
            foreach (var (name, air) in new[] { ("Cabo", false), ("Wi-Fi", true) })
            {
                bool on = air == _air;
                var tab = new Button { Style = K.Ghost, Height = 22, Padding = new Thickness(8, 0, 8, 0), Tag = new CornerRadius(11), Content = K.T(name, 11.5, on ? K.Fg : K.Label, on), Background = on ? K.Hex("#24FFFFFF") : K.Clear, Cursor = Cursors.Hand };
                FK.Accessible(tab, "Detalhes do " + name);
                AutomationProperties.SetItemStatus(tab, on ? "selecionado" : "");
                tab.Click += (_, _) => { if (_air == air) return; _air = air; _picked = true; Show(Part.Net); };
                tabs.Children.Add(tab);
            }
            left.Children.Add(new Border { Height = 28, CornerRadius = new CornerRadius(14), Background = K.Hex("#12FFFFFF"), Padding = new Thickness(3), Child = tabs });
        }
        else left.Children.Add(K.T(_air ? "Wi-Fi" : "Ethernet", 13, K.Fg, true).M(0, 3, 0, 3));
        TextBlock Row(string label)
        {
            var row = K.Cols("auto", "*");
            row.Children.Add(K.T(label, 11.5, K.Label));
            var v = K.T("", 12, K.Fg, true);
            v.HorizontalAlignment = HorizontalAlignment.Right;
            v.TextTrimming = TextTrimming.CharacterEllipsis;
            row.Children.Add(v.At(col: 1).M(10, 0, 0, 0));
            left.Children.Add(row.M(0, 6, 0, 0));
            return v;
        }
        _which = Row(_air ? "Rede" : "Estado");
        _ip = Row("Endereço IP");
        // "Velocidade" é a combinada com o roteador, não a do plano: a dica explica sem alongar a linha.
        _speed = Row("Velocidade");
        _speed.ToolTip = "Velocidade combinada entre o PC e o roteador. A da internet depende do seu plano.";
        g.Children.Add(left);

        FrameworkElement right;
        if (_air && n.WifiOn == false)
        {
            var off = AyaKit.EmptyState(Ico.Make("wifi-off", 24, K.Dim, 1.5), "Wi-Fi desligado", "");
            off.IsHitTestVisible = true;
            var turn = AyaKit.Pill("Ligar", () => _ = SetWifiAsync(true), K.Ink, K.Accent, 28);
            turn.HorizontalAlignment = HorizontalAlignment.Center;
            off.Children.RemoveAt(2);
            off.Children.Add(turn.M(0, 6, 0, 0));
            right = off;
        }
        else
        {
            var r = K.Rows("auto", "*");
            var head = K.Cols("auto", "auto", "*", "auto");
            StackPanel Flow(string icon, Brush ink, TextBlock value, string tip)
            {
                Detach(value);
                var s = new StackPanel { Orientation = Orientation.Horizontal, ToolTip = tip, Background = Brushes.Transparent };
                s.Children.Add(new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Fill = ink, VerticalAlignment = VerticalAlignment.Center });
                s.Children.Add(K.T(icon, 11.5, K.Label).M(6, 0, 6, 0).Vc());
                s.Children.Add(value.Vc());
                return s;
            }
            head.Children.Add(Flow("Download", K.Accent, _down, "O que está chegando agora"));
            head.Children.Add(Flow("Upload", K.Sky, _up, "O que está saindo agora").At(col: 1).M(18, 0, 0, 0));
            // Com cabo no PC o disco abre os detalhes, então o Wi-Fi se desliga por aqui.
            if (_air && both && n.WifiOn == true)
            {
                var stop = AyaKit.Pill("Desligar", () => _ = SetWifiAsync(false), K.Fg, K.CardStrong, 24);
                stop.HorizontalAlignment = HorizontalAlignment.Right;
                AutomationProperties.SetName(stop, "Desligar o Wi-Fi");
                head.Children.Add(stop.At(col: 2).M(0, 0, 6, 0));
            }
            head.Children.Add(AyaKit.Circle("gear", "Abrir no Windows", () => OpenWindows(_air ? "network-wifi" : "network-ethernet"), 24, Brushes.Transparent, K.Dim, 14).At(col: 3));
            r.Children.Add(head);
            Detach(_graph);
            r.Children.Add(_graph.At(row: 1).M(0, 6, 0, 2));
            AutomationProperties.SetName(_graph, "Uso da rede no último minuto");
            right = r;
        }
        g.Children.Add(right.At(col: 1));
        return g;
    }

    static void Detach(FrameworkElement el) => (el.Parent as Panel)?.Children.Remove(el);

    void SyncNet()
    {
        if (_ip == null || _speed == null || _which == null) return;
        var n = Svc.Network;
        var l = Link;
        bool up = l is { Up: true }, used = l != null && l.Id.Equals(n.InUse, StringComparison.OrdinalIgnoreCase);
        _which.Text = _air ? up && n.Ssid.Length > 0 ? n.Ssid : n.WifiOn == false ? "Desligado" : "Sem conexão" : !up ? "Desconectado" : used ? "Em uso" : "Conectado";
        _ip.Text = l is { Ip.Length: > 0 } ? l.Ip : "Nenhum";
        _speed.Text = up && l!.Speed > 0 ? NetMeter.Text(l.Speed) : "Nenhuma";
        _down.Text = NetMeter.Text(_meter.Now.Down);
        _up.Text = NetMeter.Text(_meter.Now.Up);
        _graph.Set(_meter);
    }

    bool _measuring;
    async void Measure()
    {
        if (_measuring || _open != Part.Net || Link is not { Up: true } l) return;
        _measuring = true;
        try
        {
            if (_metered != l.Id) { _meter.Reset(); _metered = l.Id; }
            var c = await Task.Run(() => NetworkService.Count(l.Id));
            if (c is { } v && _metered == l.Id && _open == Part.Net) { _meter.Add(v.Down, v.Up, Environment.TickCount64); SyncNet(); }
        }
        catch (Exception e) { Log.Write(e); }
        finally { _measuring = false; }
    }

    StackPanel? _devices;

    FrameworkElement BluetoothDetail()
    {
        _devices = new StackPanel { Orientation = Orientation.Horizontal };
        var sc = new ScrollViewer { Content = _devices, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalAlignment = VerticalAlignment.Center, Focusable = false };
        SmoothScroll.Attach(sc, sideways: true);
        return Titled("Aparelhos conectados", "bluetooth", sc);
    }

    void SyncDevices()
    {
        if (_devices == null) return;
        var list = Svc.Bluetooth.Devices;
        if (list.Count == 0 || Svc.Bluetooth.RadioOn != true)
        {
            _devices.Children.Clear();
            _devices.Children.Add(Ico.Make("headphones", 18, K.Muted, 1.7).Vc());
            _devices.Children.Add(K.T(Svc.Bluetooth.RadioOn == false ? "Bluetooth desligado" : "Nenhum aparelho conectado", 12, K.Label).M(10, 0, 0, 0).Vc());
            return;
        }
        foreach (var x in _devices.Children.OfType<FrameworkElement>().Where(x => x is not DeviceTile t || list.All(d => d.Id != t.Id)).ToList()) _devices.Children.Remove(x);
        int i = 0;
        foreach (var d in list)
        {
            var tile = _devices.Children.OfType<DeviceTile>().FirstOrDefault(t => t.Id == d.Id);
            if (tile != null) tile.Update(d, false, 0);
            else
            {
                tile = new DeviceTile(d);
                tile.SetLook(DeviceLook.Row);
                _devices.Children.Insert(Math.Min(i, _devices.Children.Count), tile);
                tile.Update(d, true, .05 + i * .05);
            }
            i++;
        }
    }

    TextBlock _micName = null!, _micUse = null!;

    FrameworkElement MicDetail()
    {
        _micName = K.T("", 14, K.Fg, true);
        _micName.TextTrimming = TextTrimming.CharacterEllipsis;
        _micUse = K.T("", 12, K.Label);
        _micUse.TextWrapping = TextWrapping.Wrap;
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(_micName);
        words.Children.Add(_micUse.M(0, 3, 0, 0));
        return Titled("Microfone", "privacy-microphone", words);
    }

    void SyncMic()
    {
        var a = Svc.Audio;
        _micName.Text = a.MicName is { Length: > 0 } name ? name : "Microfone padrão";
        _micUse.Text = !Settings.Current.MonitorMicrophone ? "O aviso de microfone em uso está desligado nas Configurações."
            : a.MicInUse ? "Em uso agora por " + string.Join(", ", a.MicApps) + "." : "Nenhum programa está usando agora.";
        _micUse.Foreground = Settings.Current.MonitorMicrophone && a.MicInUse ? K.Orange : K.Label;
    }

    // ---------------- conferências ----------------

    internal IReadOnlyList<ScreenCard> Cards => _cards;
    internal (string Net, string NetSub, string Second, string SecondSub, string Third, string ThirdSub) Rows => (_net.Title, _net.Sub, _second.Title, _second.Sub, _third.Title, _third.Sub);
    internal string? Asking => _ask.Visibility == Visibility.Visible ? _askTitle.Text : null;
    internal int Samples => _meter.Past.Count;
    internal void OpenNet(bool air) { _air = air; _picked = true; Show(Part.Net); }
    internal void MoveFirst(double v) => OnMoved(_cards[0], v);
    internal void Rebuild() { _lightRead = true; BuildScreens(); SyncRows(); }

    /// <summary>Foto do harness: abre "net", "bt" ou "mic" com uma rede de mentira passando.</summary>
    internal void Pose(string tab)
    {
        var p = tab switch { "net" => Part.Net, "bt" => Part.Bluetooth, "mic" => Part.Mic, _ => Part.None };
        if (p == Part.Net)
        {
            _meter.Reset();
            long down = 0, up = 0;
            for (int i = 0; i <= NetMeter.Room; i++)
            {
                _meter.Add(down, up, i * 1000L);
                down += (long)(1.2e6 + 9e5 * Math.Sin(i * .31) + 6e5 * Math.Sin(i * .83 + 1));
                up += (long)(2.2e5 + 1.4e5 * Math.Sin(i * .5));
            }
        }
        Show(p);
        SyncRows();
    }
}
