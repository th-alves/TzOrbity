using System.Windows.Automation;

namespace TzOrbity;

/// <summary>A tela com o papel de parede dela: monitor com pé, ou notebook quando é a tela embutida.</summary>
sealed class ScreenPicture : FrameworkElement
{
    static readonly Brush Shell = Down("#FF3A3C42", "#FF17181B"), Foot = Down("#FFB9BCC4", "#FF6E717A"), Neck = Down("#FF6A6D75", "#FF9EA1A9"), Empty = Down("#FF2A2D36", "#FF14161B");
    static readonly Pen Edge = Line("#66FFFFFF");
    ScreenInfo? _screen;

    static Brush Down(string top, string bottom)
    {
        var b = new LinearGradientBrush(((SolidColorBrush)K.Hex(top)).Color, ((SolidColorBrush)K.Hex(bottom)).Color, 90);
        b.Freeze();
        return b;
    }
    static Pen Line(string hex) { var p = new Pen(K.Hex(hex), 1); p.Freeze(); return p; }

    public ScreenPicture() { RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality); IsHitTestVisible = false; }
    public void Set(ScreenInfo s) { _screen = s; InvalidateVisual(); }

    /// <summary>O retângulo do vidro e a altura do pé dentro do espaço dado, na proporção da tela.</summary>
    internal static (Rect Glass, double Foot) Fit(double w, double h, double ratio, bool laptop)
    {
        // O pé acompanha o tamanho do vidro, e não o espaço que sobra: numa ilha alta ele virava um poste.
        double part = laptop ? .13 : .3, room = w * (laptop ? .86 : 1);
        ratio = double.IsFinite(ratio) ? Math.Clamp(ratio, .5, 2.6) : 16 / 9.0;
        double gh = Math.Min(h / (1 + part), room / ratio), gw = gh * ratio, foot = gh * part;
        return (new Rect((w - gw) / 2, (h - foot - gh) / 2, gw, gh), foot);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (_screen is not { } s || w < 20 || h < 20) return;
        var (glass, foot) = Fit(w, h, s.Height > 0 ? s.Width / (double)s.Height : 16 / 9.0, s.Laptop);
        double mid = w / 2, low = glass.Bottom;
        if (s.Laptop)
        {
            double half = Math.Min(mid, glass.Width * .59);
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(mid - half + 4, low), true, true);
                c.PolyLineTo(new[] { new Point(mid + half - 4, low), new Point(mid + half, low + foot * .55) }, true, true);
                c.ArcTo(new Point(mid + half - 5, low + foot), new Size(6, 6), 0, false, SweepDirection.Clockwise, true, true);
                c.LineTo(new Point(mid - half + 5, low + foot), true, true);
                c.ArcTo(new Point(mid - half, low + foot * .55), new Size(6, 6), 0, false, SweepDirection.Clockwise, true, true);
            }
            g.Freeze();
            dc.DrawGeometry(Foot, null, g);
        }
        else
        {
            double nw = Math.Max(8, glass.Width * .1), fw = glass.Width * .42;
            dc.DrawRectangle(Neck, null, new Rect(mid - nw / 2, low - 1, nw, foot * .78 + 1));
            dc.DrawRoundedRectangle(Foot, null, new Rect(mid - fw / 2, low + foot * .74, fw, Math.Max(3, foot * .26)), 1.5, 1.5);
        }
        dc.DrawRoundedRectangle(Shell, Edge, new Rect(glass.X + .5, glass.Y + .5, glass.Width - 1, glass.Height - 1), 4, 4);
        var view = new Rect(glass.X + 3, glass.Y + 3, Math.Max(1, glass.Width - 6), Math.Max(1, glass.Height - (s.Laptop ? 6 : 8)));
        dc.PushClip(new RectangleGeometry(view, 2, 2));
        if (s.Picture is { Width: > 0, Height: > 0 } p)
        {
            double k = Math.Max(view.Width / p.Width, view.Height / p.Height), iw = p.Width * k, ih = p.Height * k;
            dc.DrawImage(p, new Rect(view.X + (view.Width - iw) / 2, view.Y + (view.Height - ih) / 2, iw, ih));
        }
        else dc.DrawRectangle(Empty, null, view);
        dc.Pop();
    }
}

/// <summary>Uma tela: a miniatura, o nome, a porcentagem, a barra e o botão da frequência.</summary>
sealed class ScreenCard : Grid
{
    readonly ScreenPicture _picture = new();
    readonly TextBlock _name = K.T("", 12, K.Dim), _pct = K.Num("", 25, K.Fg), _hz = K.Num("", 12.5, K.Fg);
    readonly TextBlock _note = K.T("", 11, K.Label);
    readonly LevelBar _bar = new() { Bare = true };
    readonly Button _kind, _rate;
    readonly ContextMenu _menu = new() { MaxHeight = 330 };
    bool _contrast;
    long _pushed;

    public ScreenInfo Screen { get; private set; }
    /// <summary>O monitor que aceita ajuste; nulo quando ele não responde ao computador.</summary>
    public DisplayDevice? Light { get; private set; }
    public bool Held => _bar.Dragging || _bar.IsKeyboardFocusWithin && Environment.TickCount64 - _pushed < 1500 || _menu.IsOpen;
    public bool MenuOpen => _menu.IsOpen;
    /// <summary>A pessoa mexeu no brilho desta tela (0 a 1).</summary>
    public event Action<ScreenCard, double>? Moved;
    public event Action<ScreenCard, int>? Picked;

    public ScreenCard(ScreenInfo s)
    {
        Screen = s;
        ColumnDefinitions.Add(new ColumnDefinition { Width = K.GL("1.12*"), MaxWidth = 210 });
        ColumnDefinitions.Add(new ColumnDefinition { Width = K.GL("1.3*"), MaxWidth = 230 });
        Children.Add(_picture.M(0, 2, 0, 0));

        _name.TextTrimming = TextTrimming.CharacterEllipsis;
        _kind = new Button { Style = K.Ghost, Width = 26, Height = 26, Padding = new Thickness(0), Tag = new CornerRadius(13), Background = Brushes.Transparent, Margin = new Thickness(6, 0, 0, 0) };
        FK.Focusable(_kind, null);
        _kind.Click += (_, _) => { if (Light is not { HasContrast: true }) return; _contrast = !_contrast; Sync(); };
        var level = new StackPanel { Orientation = Orientation.Horizontal, Height = 30 };
        level.Children.Add(_pct.Vc());
        level.Children.Add(_kind.Vc());

        _bar.Changed += v =>
        {
            _pushed = Environment.TickCount64;
            if (Light is not { } d) return;
            if (_contrast) { Svc.Brightness.SetContrast(d, Raw(v, d.CMin, d.CMax)); Number(v); }
            else { Number(v); Moved?.Invoke(this, v); }
        };

        var face = K.Cols("auto", "*", "auto");
        face.Children.Add(Ico.Make("sync", 13, K.Fg, 1.9).Vc());
        face.Children.Add(_hz.At(col: 1).M(8, 0, 8, 0).Vc());
        face.Children.Add(Ico.Make("chevron-down", 13, K.Dim, 2).At(col: 2).Vc());
        _rate = new Button
        {
            Style = K.Fill, Height = 27, Padding = new Thickness(10, 0, 9, 0), Tag = new CornerRadius(9), Background = K.Hex("#0DFFFFFF"),
            BorderBrush = K.StrokeHi, BorderThickness = new Thickness(1), Content = face, Cursor = Cursors.Hand,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, ContextMenu = _menu
        };
        FK.Focusable(_rate, null);
        Interaction.Press(_rate, .97);
        _rate.Click += (_, _) => { _menu.PlacementTarget = _rate; _menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; _menu.IsOpen = true; };
        _menu.Opened += (_, _) => Fill();

        var side = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
        side.Children.Add(_name);
        side.Children.Add(level);
        _note.TextWrapping = TextWrapping.Wrap;
        side.Children.Add(_note);
        side.Children.Add(_bar);
        side.Children.Add(_rate.M(0, 3, 0, 0));
        Children.Add(side.At(col: 1));
        Fill();
        Set(s, null, true);
    }

    internal static uint Raw(double v, uint min, uint max) => (uint)Math.Round(min + Math.Clamp(v, 0, 1) * (max - min));
    internal static double Part(uint now, uint min, uint max) => max > min ? Math.Clamp((now - (double)min) / (max - min), 0, 1) : 0;

    /// <summary>Brilho de agora, 0 a 1.</summary>
    public double Level => Light is { } d ? Part(d.Cur, d.Min, d.Max) : 0;

    public void Set(ScreenInfo s, DisplayDevice? light, bool reading)
    {
        bool redraw = Screen != s;
        Screen = s;
        Light = light is { } d && d.Max > d.Min ? light : null;
        if (Light is not { HasContrast: true }) _contrast = false;
        if (redraw || !IsLoaded) _picture.Set(s);
        _name.Text = s.Name;
        _name.ToolTip = s.Width > 0 ? $"{s.Name}\n{s.Width} x {s.Height}{(s.Primary ? ", tela principal" : "")}" : s.Name;
        _hz.Text = s.Hz > 0 ? s.Hz + " Hz" : "";
        _rate.Visibility = s.Hz > 0 ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(_rate, $"Taxa de atualização de {s.Name}: {s.Hz} Hz");
        _rate.ToolTip = "Taxa de atualização";
        _note.Text = reading ? "Lendo o brilho…" : "Este monitor não deixa o PC mudar o brilho.";
        _note.ToolTip = reading ? null : "Em alguns monitores isso é ligado no menu deles, com o nome DDC/CI.";
        Sync();
    }

    /// <summary>Escreve o que a tela tem agora. Enquanto a pessoa arrasta, a mão dela manda.</summary>
    public void Sync()
    {
        bool can = Light != null;
        _note.Visibility = can ? Visibility.Collapsed : Visibility.Visible;
        _bar.Visibility = _pct.Visibility = _kind.Visibility = can ? Visibility.Visible : Visibility.Collapsed;
        ((FrameworkElement)_pct.Parent).Visibility = _bar.Visibility;
        if (Light is not { } d) return;
        double v = _contrast ? Part(d.CCur, d.CMin, d.CMax) : Level;
        string what = _contrast ? "Contraste" : "Brilho";
        _kind.Content = Ico.Make(_contrast ? "contrast" : "sun", 18, K.Fg, 1.8);
        _kind.Cursor = d.HasContrast ? Cursors.Hand : Cursors.Arrow;
        _kind.IsHitTestVisible = _kind.Focusable = d.HasContrast;
        _kind.ToolTip = d.HasContrast ? _contrast ? "Contraste. Clique para voltar ao brilho" : "Brilho. Clique para ajustar o contraste" : null;
        AutomationProperties.SetName(_kind, _contrast ? "Mostrar o brilho" : "Mostrar o contraste");
        AutomationProperties.SetName(_bar, $"{what} de {Screen.Name}");
        _bar.Tint = _contrast ? Color.FromRgb(0xE4, 0xE6, 0xEA) : K.Accent.Color;
        if (_bar.Dragging) return;
        _bar.Value = v;
        Number(v);
    }

    void Number(double v) => _pct.Text = Math.Round(v * 100).ToString(CultureInfo.InvariantCulture) + "%";

    void Fill()
    {
        _menu.Items.Clear();
        foreach (int hz in Screen.Rates)
        {
            var item = new MenuItem { Header = hz + " Hz", IsChecked = hz == Screen.Hz };
            item.Click += (_, _) => { if (hz != Screen.Hz) Picked?.Invoke(this, hz); };
            _menu.Items.Add(item);
        }
    }

    /// <summary>As frequências do menu e qual está marcada (para as conferências).</summary>
    internal (string Text, bool On)[] Menu { get { Fill(); return _menu.Items.OfType<MenuItem>().Select(i => ((string)i.Header, i.IsChecked)).ToArray(); } }
}

/// <summary>Uma linha da base: o disco liga e desliga, o resto abre os detalhes.</summary>
sealed class ConnRow : Grid
{
    readonly Button _disc, _more;
    readonly TextBlock _title = K.T("", 13.5, K.Fg, true), _sub = K.T("", 11.5, K.Label);
    readonly IconHost _arrow = Ico.Make("chevron-down", 15, K.Dim, 2);
    static readonly Brush Off = K.Hex("#24FFFFFF");
    string _state = "";

    public event Action? Disc, More;
    internal string Title => _title.Text;
    internal string Sub => _sub.Text;

    public ConnRow()
    {
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = K.GL("*") });
        _disc = new Button { Style = K.Ghost, Width = 38, Height = 38, Padding = new Thickness(0), Tag = new CornerRadius(19), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
        FK.Focusable(_disc, null);
        Interaction.Press(_disc);
        _disc.Click += (_, _) => Disc?.Invoke();
        Children.Add(_disc);

        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _title.TextTrimming = _sub.TextTrimming = TextTrimming.CharacterEllipsis;
        words.Children.Add(_title);
        words.Children.Add(_sub);
        var face = K.Cols("*", "auto");
        face.Children.Add(words);
        face.Children.Add(_arrow.At(col: 1).M(6, 0, 0, 0).Vc());
        _more = new Button
        {
            Style = K.Ghost, Height = 44, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(3, 0, 0, 0), Tag = new CornerRadius(12), Background = Brushes.Transparent,
            Content = face, HorizontalContentAlignment = HorizontalAlignment.Stretch, Cursor = Cursors.Hand
        };
        FK.Focusable(_more, null);
        _more.Click += (_, _) => More?.Invoke();
        Children.Add(_more.At(col: 1).Vc());
    }

    /// <param name="act">O que o disco faz ("Desligar o Wi-Fi"); vazio = ele só abre os detalhes, como o resto.</param>
    /// <param name="open">Aberto, fechado, ou nulo quando a seta leva para outra tela.</param>
    public void Set(string icon, string title, string sub, Brush? lit, string act, bool? open)
    {
        // A releitura de 20 em 20 s não refaz o desenho (nem o foco) de quem não mudou.
        string state = $"{icon}|{title}|{sub}|{lit}|{act}|{open}";
        if (state == _state) return;
        _state = state;
        _title.Text = title;
        _sub.Text = sub;
        _disc.Background = lit ?? Off;
        _disc.Content = Ico.Make(icon, 19, lit != null ? K.Ink : K.Fg, 1.8);
        _disc.ToolTip = act.Length > 0 ? act : null;
        AutomationProperties.SetName(_disc, act.Length > 0 ? act : $"Detalhes de {title}");
        _more.ToolTip = $"{title}: {sub}";
        AutomationProperties.SetName(_more, $"{title}: {sub}. {(open == true ? "Fechar detalhes" : open == false ? "Abrir detalhes" : "Abrir ajustes")}");
        _arrow.RenderTransformOrigin = new Point(.5, .5);
        _arrow.RenderTransform = new RotateTransform(open switch { true => 180, false => 0, _ => -90 });
    }

    public void Pulse() => Motion.Pulse(_disc, 1.18);
}

/// <summary>O último minuto da rede: descida preenchida e subida em linha, na mesma escala.</summary>
sealed class NetGraph : FrameworkElement
{
    static readonly Pen Base = Thin("#1FFFFFFF", 1), Rise = Thin("#FF8FE4FF", 1.5);
    NetMeter? _meter;
    static Pen Thin(string hex, double t) { var p = new Pen(K.Hex(hex), t) { LineJoin = PenLineJoin.Round }; p.Freeze(); return p; }

    public void Set(NetMeter m) { _meter = m; InvalidateVisual(); }

    /// <summary>O topo do gráfico: um valor redondo acima do maior, e nunca menos que 1 Mb/s, para a rede parada ficar rente ao chão.</summary>
    internal static double Top(double most)
    {
        double top = 1e6;
        while (top < most) top *= most / top > 5 ? 10 : most / top > 2 ? 5 : 2;
        return top;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 10 || h < 10) return;
        dc.DrawLine(Base, new Point(0, h - .5), new Point(w, h - .5));
        dc.DrawLine(Base, new Point(0, .5), new Point(w, .5));
        if (_meter is not { Past.Count: > 1 } m) return;
        double top = Top(m.Past.Max(p => Math.Max(p.Down, p.Up))), step = w / (NetMeter.Room - 1), from = w - (m.Past.Count - 1) * step;
        Point At(int i, double v) => new(from + i * step, h - 1 - Math.Clamp(v / top, 0, 1) * (h - 3));
        Geometry Draw(Func<(double Down, double Up), double> of, bool closed)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(closed ? new Point(from, h - 1) : At(0, of(m.Past[0])), closed, closed);
                for (int i = closed ? 0 : 1; i < m.Past.Count; i++) c.LineTo(At(i, of(m.Past[i])), !closed, true);
                if (closed) c.LineTo(new Point(w, h - 1), false, true);
            }
            g.Freeze();
            return g;
        }
        dc.DrawGeometry(K.AccentTint(0x40), null, Draw(p => p.Down, true));
        dc.DrawGeometry(null, new Pen(K.Accent, 1.5) { LineJoin = PenLineJoin.Round }, Draw(p => p.Down, false));
        dc.DrawGeometry(null, Rise, Draw(p => p.Up, false));
    }
}
