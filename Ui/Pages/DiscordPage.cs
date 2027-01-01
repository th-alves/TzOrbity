using System.Windows.Automation;
using System.Windows.Automation.Peers;

namespace TzOrbity;

/// <summary>Como as pessoas se arrumam na seção, pela quantidade delas.</summary>
/// <param name="Face">Diâmetro da foto.</param>
/// <param name="Slot">Largura de cada um.</param>
/// <param name="Glide">Mais gente do que cabe: a fila corre para os lados.</param>
internal readonly record struct CallLayout(double Face, double Slot, bool Glide)
{
    internal const double NameHigh = 21;

    /// <summary>Uma ou duas pessoas grandes; de três a cinco, médias; de seis a oito, pequenas; nove ou mais correm em fila.</summary>
    internal static CallLayout For(int people, double wide, double high)
    {
        double most = Math.Max(24, (high - NameHigh) / CallArt.Reach);       // o anel inteiro cabe na altura
        double grow = Math.Clamp(high / 150, 1, 1.6);                         // ilha alta: todos crescem juntos
        double wish = grow * people switch { <= 2 => 92, <= 5 => 78, <= 8 => 58, _ => 56 };
        if (people >= 9)
        {
            double face = Math.Min(wish, most), slot = Math.Max(face * 1.5, 84);
            return new(face, slot, slot * people > wide);
        }
        double room = Math.Max(1, wide) / Math.Max(1, people), size = Math.Min(Math.Min(wish, most), room / 1.36);
        // Pouca gente fica junta no meio, em vez de uma em cada ponta.
        return new(Math.Max(20, size), Math.Min(room, grow * (people <= 2 ? 190 : people <= 5 ? 146 : 104)), false);
    }
}

/// <summary>Uma pessoa da chamada: a foto, o anel, o selo de mudo e o nome, que acende enquanto ela fala.</summary>
internal sealed class CallTile : FrameworkElement, IFrameSink
{
    readonly VoiceRing _ring = new();
    double _face = 60;
    bool _on;
    public CallPerson Who { get; private set; }

    public CallTile(CallPerson who)
    {
        Who = who;
        Focusable = true; FocusVisualStyle = K.Ring;
        KeyboardNavigation.SetIsTabStop(this, true);
        Unloaded += (_, _) => { MotionHost.Detach(this); };
        Tell();
    }

    public bool Speaking => Who.Speaking;
    internal VoiceRing Ring => _ring;

    public void Show(CallPerson who, double face, bool live)
    {
        bool same = Who == who && _face == face && _on == live;
        (Who, _face, _on) = (who, face, live);
        if (!same) { Tell(); InvalidateMeasure(); }
        Wake();
    }

    void Tell()
    {
        string tip = Who.Name + (Who.Deaf ? "\nSom desligado" : Who.Muted ? "\nMicrofone mudo" : "")
            + (Who.Me ? " (você)" : Who.Hushed ? "\nSilenciado para você. Clique para ajustar" : $"\nVolume {Who.Volume}%. Clique para ajustar");
        if (!Equals(ToolTip, tip)) ToolTip = tip;
        AutomationProperties.SetName(this, Who.Name + (Who.Me ? ", você" : "") + (Who.Muted ? ", microfone mudo" : "") + (Who.Speaking ? ", falando" : ""));
        Cursor = Who.Me ? Cursors.Arrow : Cursors.Hand;
    }

    public void Wake()
    {
        if (_on && !CallArt.Calm && (Who.Speaking || _ring.Energy > .01)) MotionHost.Attach(this);
        else { MotionHost.Detach(this); _ring.Rest(Who.Speaking); }
        InvalidateVisual();
    }
    public void Rest() { _on = false; MotionHost.Detach(this); }

    public double MinInterval => 1 / 30.0;
    public bool Step(double dt)
    {
        bool more = _ring.Step(dt, Who.Speaking, CallArt.LevelOf(Who));
        InvalidateVisual();
        return more && _on && !CallArt.Calm;
    }

    protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);
    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, r = _face / 2, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (w <= 0 || h <= 0) return;
        // O conjunto (anel inteiro e nome) fica centrado na altura.
        double tall = 2 * r * CallArt.Reach + CallLayout.NameHigh, top = Math.Max(0, (h - tall) / 2);
        var c = new Point(w / 2, top + r * CallArt.Reach);
        CallArt.Ring(dc, _ring, c, r);
        CallArt.Face(dc, Who, c, r, dpi);
        if (_ring.Energy < .99) dc.DrawEllipse(null, CallArt.Rim, c, r, r);
        if (Who.Muted) CallArt.MutedBadge(dc, Who, c, r, Math.Clamp(_face * .3, 15, 24));
        else if (Who.Hushed) CallArt.Badge(dc, c, r, Math.Clamp(_face * .3, 15, 24), K.Track, at => CallArt.Glyph(dc, "volume-off", at, Math.Clamp(_face * .18, 9, 14), Brushes.White, 2.4));

        double font = _face >= 70 ? 13 : 12, waves = _ring.Energy > .01 ? 15 : 0, y = top + tall - CallLayout.NameHigh / 2 + 1;
        var name = CallArt.Write(Who.Name, font, CallArt.Lit(_ring.Energy), dpi, w - 6 - (waves > 0 ? waves + 4 : 0));
        double wide = name.Width, x = (w - wide) / 2 + (waves > 0 ? (waves + 4) / 2 : 0);
        dc.DrawText(name, new Point(x, y - CallArt.Middle(name)));
        if (waves <= 0) return;
        CallArt.Bars(dc, _ring, x - waves - 4, y, waves, 13, 5, CallArt.VoiceInk);
    }
}

/// <summary>As três barras de sinal da voz.</summary>
internal sealed class SignalBars : FrameworkElement
{
    int _on; Brush _ink = CallArt.VoiceInk;
    public SignalBars() { Width = 13; Height = 11; }
    public void Show(int on, Brush ink) { if (_on == on && _ink == ink) return; (_on, _ink) = (on, ink); InvalidateVisual(); }
    protected override void OnRender(DrawingContext dc)
    {
        for (int i = 0; i < 3; i++)
        {
            double h = 4.5 + i * 3;
            dc.DrawRoundedRectangle(i < _on ? _ink : K.Track, null, new Rect(i * 4.6, 11 - h, 3, h), 1.2, 1.2);
        }
    }
}

/// <summary>
/// A chamada do Discord: as pessoas em volta da voz e, embaixo, a sala, os controles e o botão de sair, longe dos outros para ninguém
/// desligar sem querer. Fora de uma chamada, diz em que pé está a ligação e o que fazer.
/// </summary>
public sealed class DiscordPage : PollingPage
{
    static DiscordService D => Svc.Discord;
    const double Bleed = 44, SideRoom = 34, Notch = 150;

    readonly Aurora _aurora = new() { Margin = new Thickness(-Bleed) };
    readonly Grid _call = new() { Visibility = Visibility.Collapsed };
    readonly StackPanel _row = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    readonly ScrollViewer _belt;
    readonly Grid _stage = new();
    readonly Button _left, _right;
    readonly List<CallTile> _tiles = new();
    readonly TextBlock _room = K.T("", 13.5, K.Fg, true), _time = K.Num("", 12, K.Dim);
    readonly SignalBars _signal = new();
    readonly Button _mic, _deaf, _share, _more, _leave;
    readonly StackPanel _state = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 470 };
    readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    DiscordPhase? _shown; bool? _linked;
    ContextMenu? _menu;
    bool? _micOff, _deafOn;

    public override IEnumerable<FrameworkElement> RevealTargets => new FrameworkElement[] { _call, _state };
    public override bool KeepOpen => _menu is { IsOpen: true };
    internal IReadOnlyList<CallTile> Tiles => _tiles;
    internal Button Mic => _mic;
    internal Button Hang => _leave;
    internal ScrollViewer Belt => _belt;
    internal bool ShowsCall => _call.Visibility == Visibility.Visible;
    internal string StateText => string.Join(" ", _state.Children.OfType<TextBlock>().Select(t => t.Text));

    public DiscordPage()
    {
        Root.Children.Add(_aurora);
        Root.Children.Add(_state);
        Root.Children.Add(_call);
        _call.RowDefinitions.Add(new RowDefinition { Height = K.GL("*") });
        _call.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _call.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        _belt = new ScrollViewer
        {
            Content = _row, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            ClipToBounds = true, Focusable = false
        };
        SmoothScroll.Attach(_belt, Notch, sideways: true);
        _left = Side("chevron-left", "Ver quem está antes", -1); _right = Side("chevron-right", "Ver mais pessoas", 1);
        _stage.Children.Add(_belt); _stage.Children.Add(_left); _stage.Children.Add(_right);
        _belt.ScrollChanged += (_, _) => SyncSides();
        _stage.SizeChanged += (_, _) => Arrange(D.View);
        _call.Children.Add(_stage);
        _call.Children.Add(new Border { Height = 1, Background = K.Stroke, Margin = new Thickness(4, 2, 4, 9) }.At(row: 1));

        var bar = K.Cols("*", "auto", "*");
        bar.Margin = new Thickness(4, 0, 4, 2);
        var where = K.Cols("auto", "*");
        where.Children.Add(new DiscordMark(true) { Width = 30, Height = 30 });
        var words = new StackPanel { Margin = new Thickness(10, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        _room.TextTrimming = TextTrimming.CharacterEllipsis;
        words.Children.Add(_room);
        var under = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0), Background = Brushes.Transparent };
        _signal.VerticalAlignment = VerticalAlignment.Center;
        under.Children.Add(_signal); under.Children.Add(_time.M(6, 0, 0, 0).Vc());
        _signalTip = under;
        words.Children.Add(under);
        where.Children.Add(words.At(col: 1));
        bar.Children.Add(where);

        _mic = Round("mic", "", () => D.ToggleMute());
        _deaf = Round("headphones", "", () => D.ToggleDeaf());
        _share = Round("share-screen", "Compartilhar a tela pelo Discord.\nO Discord não deixa a ilha começar sozinha: ela só o traz para a frente.", () => _ = DiscordApp.ShowAsync());
        _more = Round("dots", "Mais opções", MoreMenu);
        var pill = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var b in new[] { _mic, _deaf, _share, _more }) { b.Margin = new Thickness(2, 0, 2, 0); pill.Children.Add(b); }
        // A cápsula de vidro que flutua sobre a aurora.
        bar.Children.Add(new Border
        {
            Child = pill, Padding = new Thickness(6, 4, 6, 4), CornerRadius = new CornerRadius(23), Background = Glass, BorderBrush = K.CardStrokeHi, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center
        }.At(col: 1));
        _leave = Round("hang-up", "Sair da chamada", () => D.Leave(), 40);
        _leave.Background = CallArt.Red; _leave.HorizontalAlignment = HorizontalAlignment.Right;
        bar.Children.Add(_leave.At(col: 2));
        _call.Children.Add(bar.At(row: 2));
        _clock.Tick += (_, _) => Clock();
    }

    readonly FrameworkElement _signalTip;
    static readonly Brush Glass = MakeGlass();
    static Brush MakeGlass()
    {
        var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        g.GradientStops.Add(new GradientStop(Color.FromArgb(0x30, 255, 255, 255), 0)); g.GradientStops.Add(new GradientStop(Color.FromArgb(0x14, 255, 255, 255), .55)); g.GradientStops.Add(new GradientStop(Color.FromArgb(0x1E, 255, 255, 255), 1));
        g.Freeze();
        return g;
    }

    static Button Round(string icon, string tip, Action click, double size = 36)
    {
        var b = new Button
        {
            Style = K.Ghost, Width = size, Height = size, Padding = new Thickness(0), Tag = new CornerRadius(size / 2), Cursor = Cursors.Hand,
            Content = Ico.Make(icon, size * .5, Brushes.White, icon == "dots" ? 3.4 : 1.9), VerticalAlignment = VerticalAlignment.Center
        };
        FK.Accessible(b, tip); b.ToolTip = tip.Length > 0 ? tip : null;
        FK.Focusable(b, null);
        Interaction.Press(b);
        b.Click += (_, _) => click();
        return b;
    }

    Button Side(string icon, string tip, int way)
    {
        var b = Round(icon, tip, () => Glide(way * _belt.ViewportWidth * .7), 28);
        b.Background = K.CardStrong; b.HorizontalAlignment = way < 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right; b.Visibility = Visibility.Collapsed;
        return b;
    }

    // As setas pedem à fila o mesmo giro macio da roda do mouse.
    void Glide(double by)
    {
        if (!Settings.Current.Animate) { _belt.ScrollToHorizontalOffset(_belt.HorizontalOffset + by); return; }
        _belt.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, (int)Math.Round(-120 * by / Notch)) { RoutedEvent = UIElement.PreviewMouseWheelEvent });
    }

    protected override void StartPolling()
    {
        D.Changed += Sync; DiscordFaces.Arrived += Repaint;
        Settings.Changed += Sync;
        _shown = null;
        Sync();
    }

    protected override void StopPolling()
    {
        D.Changed -= Sync; DiscordFaces.Arrived -= Repaint;
        Settings.Changed -= Sync;
        _clock.Stop();
        Svc.Voices.Watch(this, false);
        _aurora.Show(true, false);
        foreach (var t in _tiles) t.Rest();
    }

    void Repaint() { foreach (var t in _tiles) t.InvalidateVisual(); }

    void Sync()
    {
        var v = D.View;
        _call.Visibility = v.InCall ? Visibility.Visible : Visibility.Collapsed;
        _state.Visibility = v.InCall ? Visibility.Collapsed : Visibility.Visible;
        _aurora.Show(true, Polling); _aurora.Opacity = v.InCall ? 1 : .55;
        Svc.Voices.Watch(this, Polling && v is { InCall: true, AnyoneSpeaking: true } && !CallArt.Calm);
        _clock.IsEnabled = Polling && v.InCall && v.Since != null;
        // Quem saiu falando continuaria pedindo quadros por trás da tela.
        if (!v.InCall) { foreach (var t in _tiles) t.Rest(); _tiles.Clear(); _row.Children.Clear(); Explain(v.Phase); return; }
        _shown = null;
        Arrange(v);
        Clock();
        if (_room.Text != v.Room) { _room.Text = v.Room; _room.ToolTip = v.Room; }
        _signal.Show(v.Bars, v.Bars == 1 ? K.Orange : CallArt.VoiceInk);
        _signalTip.ToolTip = v.Route switch
        {
            VoiceRoute.Ok => (v.Bars switch { 3 => "Sinal bom", 2 => "Sinal razoável", _ => "Sinal ruim" }) + (v.Ping is { } p ? $"\nDemora de {p:0} ms" : ""),
            VoiceRoute.Connecting => "Ligando a voz…", VoiceRoute.Lost => "Sem conexão de voz", _ => "O Discord ainda não informou o sinal"
        };
        if (_micOff != v.MicOff)
        {
            Toggle(_mic, v.MicOff ? "mic-off" : "mic", v.MicOff, _micOff != null, v.MicOff ? "Abrir o microfone" : "Silenciar o microfone");
            _micOff = v.MicOff;
        }
        if (_deafOn != v.Deaf)
        {
            Toggle(_deaf, v.Deaf ? "headphones-off" : "headphones", v.Deaf, _deafOn != null, v.Deaf ? "Religar o som da chamada" : "Desligar o som da chamada\nTambém silencia o seu microfone.");
            _deafOn = v.Deaf;
        }
    }

    static void Toggle(Button b, string icon, bool off, bool animate, string tip)
    {
        b.Content = Ico.Make(icon, 18, off ? CallArt.Red : Brushes.White, 1.9);
        b.Background = off ? OffTint : Brushes.Transparent;
        b.ToolTip = tip; FK.Accessible(b, tip.Split('\n')[0]);
        if (animate && !CallArt.Calm) Motion.Pulse(b);
    }
    static readonly Brush OffTint = K.Hex("#3DF23F55");

    void Clock()
    {
        var v = D.View;
        string t = IslandWindow.CallIdle(v, DateTime.UtcNow);
        if (_time.Text != t) _time.Text = t;
        _time.Foreground = v.Route == VoiceRoute.Lost ? K.Orange : K.Dim;
        _time.ToolTip = v.Since == null ? "A chamada começou antes de a ilha conectar: o tempo não é conhecido." : null;
    }

    /// <summary>Quem já estava continua no mesmo lugar: só entra quem chegou e sai quem saiu.</summary>
    void Arrange(CallView v)
    {
        if (!v.InCall || _stage.ActualWidth < 1) return;
        var fit = CallLayout.For(v.People.Count, _stage.ActualWidth, _stage.ActualHeight);
        _belt.Margin = fit.Glide ? new Thickness(SideRoom, 0, SideRoom, 0) : default;       // as setas ficam fora da fila, não em cima de um rosto
        for (int i = _tiles.Count - 1; i >= 0; i--)
            if (v.People.All(p => p.Id != _tiles[i].Who.Id)) { _tiles[i].Rest(); _row.Children.Remove(_tiles[i]); _tiles.RemoveAt(i); }
        for (int i = 0; i < v.People.Count; i++)
        {
            var p = v.People[i];
            int at = _tiles.FindIndex(t => t.Who.Id == p.Id);
            CallTile tile;
            if (at < 0)
            {
                tile = new CallTile(p);
                tile.MouseLeftButtonUp += (_, e) => { e.Handled = true; PersonMenu(tile.Who.Id, tile); };
                tile.MouseRightButtonUp += (_, e) => { e.Handled = true; PersonMenu(tile.Who.Id, tile); };
                tile.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; PersonMenu(tile.Who.Id, tile); } };
                tile.GotKeyboardFocus += (_, _) => tile.BringIntoView();
                _tiles.Insert(i, tile); _row.Children.Insert(i, tile);
                if (Polling && !CallArt.Calm && _shown == null && _tiles.Count > 1) Motion.FadeIn(tile, 0, 6);
            }
            else
            {
                tile = _tiles[at];
                if (at != i) { _tiles.RemoveAt(at); _tiles.Insert(i, tile); _row.Children.Remove(tile); _row.Children.Insert(i, tile); }
            }
            tile.Width = fit.Slot; tile.Height = _stage.ActualHeight;
            tile.Show(p, fit.Face, Polling);
        }
        SyncSides();
    }

    void SyncSides()
    {
        double room = _belt.ScrollableWidth;
        _left.Visibility = room > 1 && _belt.HorizontalOffset > 4 ? Visibility.Visible : Visibility.Collapsed;
        _right.Visibility = room > 1 && _belt.HorizontalOffset < room - 4 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------- Menus ----------------

    void Open(ContextMenu menu, UIElement at)
    {
        _menu = menu; menu.PlacementTarget = at; menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top; menu.IsOpen = true;
    }

    static MenuItem Item(string text, Action click, bool on = false)
    {
        var m = new MenuItem { Header = text.Replace("_", "__"), IsChecked = on };       // "_" no nome viraria atalho de teclado
        m.Click += (_, _) => click();
        return m;
    }

    void MoreMenu()
    {
        var menu = new ContextMenu();
        foreach (var p in D.View.People.Where(p => !p.Me).Take(12)) menu.Items.Add(Item($"Volume de {p.Name}…", () => Dispatcher.CurrentDispatcher.InvokeAsync(() => PersonMenu(p.Id, _more), DispatcherPriority.Background)));
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        menu.Items.Add(Item("Abrir o Discord", () => _ = DiscordApp.ShowAsync()));
        menu.Items.Add(Item("Desconectar da ilha", () => D.Disconnect()));
        Open(menu, _more);
    }

    void PersonMenu(string id, UIElement at)
    {
        if (D.View.People.FirstOrDefault(p => p.Id == id) is not { Me: false } p) return;
        var menu = new ContextMenu();
        foreach (int volume in new[] { 200, 150, 100, 75, 50, 25 }) menu.Items.Add(Item($"Volume {volume}%", () => D.SetVolume(id, volume), !p.Hushed && p.Volume == volume));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item($"Silenciar {p.Name} só para mim", () => D.Hush(id, !p.Hushed), p.Hushed));
        Open(menu, at);
    }

    // ---------------- Fora de uma chamada ----------------

    void Explain(DiscordPhase phase)
    {
        if (_shown == phase && _linked == D.Linked) return;
        (_shown, _linked) = (phase, D.Linked);
        var (title, text, main, second) = Say(phase, D.Linked);
        _state.Children.Clear();
        _state.Children.Add(new DiscordMark { Width = 46, Height = 46, HorizontalAlignment = HorizontalAlignment.Center });
        TextBlock Line(string s, double size, Brush ink, bool bold)
        {
            var t = K.T(s, size, ink, bold);
            t.TextWrapping = TextWrapping.Wrap; t.TextTrimming = TextTrimming.None; t.TextAlignment = TextAlignment.Center; t.HorizontalAlignment = HorizontalAlignment.Center;
            return t;
        }
        _state.Children.Add(Line(title, 15, K.Fg, true).M(0, 9, 0, 0));
        _state.Children.Add(Line(text, 12, K.Dim, false).M(0, 4, 0, 11));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        if (second.Text != null) buttons.Children.Add(AyaKit.Pill(second.Text, second.Do!, K.Fg, K.CardStrong, 32, 12, 16).M(0, 0, main.Text != null ? 8 : 0, 0));
        if (main.Text != null) buttons.Children.Add(AyaKit.Pill(main.Text, main.Do!, Brushes.White, CallArt.BlurpleInk, 32, 12, 18));
        _state.Children.Add(buttons);
    }

    internal static (string Title, string Text, (string? Text, Action? Do) Main, (string? Text, Action? Do) Second) Say(DiscordPhase phase, bool linked)
    {
        (string?, Action?) none = (null, null), connect = ("Conectar Discord", () => D.Connect()), again = ("Tentar de novo", () => D.Connect()), open = ("Abrir o Discord", () => _ = DiscordApp.ShowAsync());
        return phase switch
        {
            DiscordPhase.Off when linked => ("A ligação está parada", "A sua autorização continua guardada neste computador.", ("Ligar de novo", () => D.Connect()), none),
            DiscordPhase.Off => ("Sua chamada do Discord na ilha", "Veja quem está falando, silencie o microfone e saia da chamada por aqui. O Discord vai pedir a sua autorização em nome do StreamKit, a ferramenta dele. A ilha não ouve nem grava a conversa. Não é uma integração oficial e pode parar de funcionar se o Discord mudar.", connect, none),
            DiscordPhase.Connecting => ("Ligando ao Discord…", "Leva só um instante.", none, ("Cancelar", () => D.Cancel())),
            DiscordPhase.Asking => ("Autorize no Discord", "O pedido está na janela do Discord. Só você pode aceitar.", open, ("Cancelar", () => D.Cancel())),
            DiscordPhase.Closed => ("O Discord está fechado", linked ? "Quando ele abrir, a ilha se liga sozinha." : "Abra o Discord e tente de novo.", linked ? open : again, linked ? none : open),
            DiscordPhase.Blocked => ("O Discord está aberto como administrador", "Assim o Windows não deixa a ilha falar com ele. Feche o Discord e abra de novo pelo menu Iniciar.", again, none),
            DiscordPhase.Expired => ("A autorização venceu", "O Discord dá uma permissão com prazo. Conecte de novo para continuar.", ("Conectar de novo", () => D.Connect()), none),
            DiscordPhase.Refused => ("O pedido não foi aceito", "Sem a sua autorização no Discord, a ilha não mostra a chamada.", again, none),
            DiscordPhase.Broken => ("Não consegui ligar ao Discord", "O Discord ou a internet não respondeu como esperado. Tente de novo daqui a pouco.", again, none),
            _ => ("Nenhuma chamada agora", "Entre em um canal de voz no Discord e as pessoas aparecem aqui.", open, none)
        };
    }
}

/// <summary>O símbolo do Discord num círculo da cor dele.</summary>
internal sealed class DiscordMark : FrameworkElement
{
    readonly bool _bare;
    public DiscordMark(bool bare = false) { _bare = bare; IsHitTestVisible = false; }
    protected override void OnRender(DrawingContext dc)
    {
        double s = Math.Min(ActualWidth, ActualHeight); var c = new Point(ActualWidth / 2, ActualHeight / 2);
        if (_bare) { CallArt.Discord(dc, c, s, CallArt.BlurpleInk); return; }
        dc.DrawEllipse(CallArt.BlurpleInk, null, c, s / 2, s / 2);
        CallArt.Discord(dc, c, s * .6, Brushes.White);
    }
}
