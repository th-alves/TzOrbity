using System.Windows.Automation;
using System.Windows.Media.Effects;

namespace TzOrbity;

/// <summary>
/// A página Seções: a lista numerada do que está na barra, a prévia da ilha e o painel das ocultas. Todas as linhas moram neste
/// Canvas, por cima dos cartões: assim uma seção desligada desliza de um painel ao outro em vez de sumir e nascer de novo.
/// Durante o arraste só a página muda; a ilha de verdade recebe a ordem ao soltar.
/// </summary>
internal sealed class SectionsBoard : Canvas
{
    const double RowH = 44, HeadH = 56, SideHeadH = 48, Pad = 8, ColGap = 16, EmptyH = 44, CaptionH = 38, UndoH = 40, Threshold = 4;
    const int MaxUndo = 20;

    sealed record State(List<string> Order, HashSet<string> On)
    {
        public State Copy() => new(Order.ToList(), On.ToHashSet());
        public bool Same(State o) => On.SetEquals(o.On) && Order.SequenceEqual(o.Order);
    }

    sealed class Line : Grid
    {
        public required string Id { get; init; }
        public required TextBlock Number, Title;
        public required FrameworkElement Plain, Lit;
        public required SwitchToggle Switch;
        public required Border Tint, Hover, Lift, Rule;
        public bool Over;
    }

    readonly Action _changed;
    readonly Action<string> _try;
    readonly Dictionary<string, Line> _lines = new();
    readonly Stack<State> _undo = new();
    readonly Border _bar, _stage, _hiddenCard;
    readonly SectionsPreview _preview = new();
    readonly TextBlock _barCount = Count(), _hiddenCount = Count();
    readonly TextBlock _barEmpty = Empty("Nenhuma seção na barra. Ligue uma das ocultas."), _hiddenEmpty = Empty("Nenhuma seção oculta.");
    readonly TextBox _filter = K.Box("Procurar seção");
    readonly StackPanel _barHead = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly Button _undoBtn;
    readonly DispatcherTimer _scrollT = new() { Interval = TimeSpan.FromMilliseconds(16) };

    State _now;
    string? _selected, _hover;
    // arraste
    (string Id, Point At, Vector Hold)? _press;
    string? _drag;
    State _base;
    Vector _hold;
    double _leftW, _rightW, _hiddenTop;

    internal Button Restore { get; }

    public SectionsBoard(Action changed, Action<string> tryPage)
    {
        _changed = changed;
        _try = tryPage;
        _now = Read();
        _base = _now;
        Background = Brushes.Transparent;       // o arraste também passa pelo vão entre os cartões
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Local);

        _barHead.Children.Add(Head("Na barra"));
        _barHead.Children.Add(Badge(_barCount));
        _bar = Card(BarHead());
        ((Grid)_bar.Child).Children.Add(_barEmpty);
        _barEmpty.Margin = new Thickness(18, HeadH + 12, 18, 0);

        var live = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        live.Children.Add(new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Fill = K.Accent, VerticalAlignment = VerticalAlignment.Center });
        live.Children.Add(K.Lbl("Ao vivo", 12, K.Label).M(7, 0, 0, 0));
        var top = new Grid { Height = SideHeadH, Margin = new Thickness(16, 0, 16, 0), VerticalAlignment = VerticalAlignment.Top };
        top.Children.Add(Head("Prévia da ilha"));
        top.Children.Add(live);
        _stage = Card(top);
        _preview.VerticalAlignment = VerticalAlignment.Top;
        _preview.Margin = new Thickness(Pad, SideHeadH, Pad, 0);
        ((Grid)_stage.Child).Children.Add(_preview);
        var caption = K.T("A ordem segue de cima para baixo.", 12, K.Label);
        caption.VerticalAlignment = VerticalAlignment.Bottom;
        caption.Margin = new Thickness(16, 0, 16, 12);
        ((Grid)_stage.Child).Children.Add(caption);
        _preview.Hovered += id => { _hover = id; Paint(); };
        _preview.Clicked += id => { if (id != null) Select(id); if (Current is { } go) _try(go); };

        var below = new StackPanel { Orientation = Orientation.Horizontal, Height = SideHeadH, Margin = new Thickness(16, 0, 16, 0), VerticalAlignment = VerticalAlignment.Top };
        below.Children.Add(Head("Ocultas"));
        below.Children.Add(Badge(_hiddenCount));
        _hiddenCard = Card(below);
        ((Grid)_hiddenCard.Child).Children.Add(_hiddenEmpty);
        _hiddenEmpty.Margin = new Thickness(16, SideHeadH + 4, 16, 0);

        foreach (var card in new[] { _bar, _stage, _hiddenCard }) Children.Add(card);
        foreach (var m in Modules.All) Children.Add(_lines[m.Id] = MakeLine(m.Id, m.Title));

        var text = K.Lbl("Desfazer alteração", 12.8, K.Label);
        text.TextDecorations = TextDecorations.Underline;
        _undoBtn = LinkButton("undo", text, "Desfazer alteração", K.Ghost);
        _undoBtn.Click += (_, _) => Undo();
        Children.Add(_undoBtn);

        Restore = LinkButton("restore", K.Lbl("Restaurar padrão", 13, K.Fg, true), "Restaurar padrão", SettingsUi.ButtonStyle);
        Restore.Height = 34;
        Restore.Padding = new Thickness(13, 0, 14, 0);
        Restore.BorderBrush = K.StrokeHi;
        Restore.BorderThickness = new Thickness(1);
        Restore.Tag = new CornerRadius(10);
        Restore.ToolTip = "Mostra todas as seções, na ordem original";
        Restore.IsEnabledChanged += (_, _) => Restore.Opacity = Restore.IsEnabled ? 1 : 0.45;
        Restore.Click += (_, _) => RestoreDefault();

        _selected = _now.On.Contains("home") ? "home" : Shown.FirstOrDefault();
        _scrollT.Tick += (_, _) => AutoScroll();
        SizeChanged += (_, e) => { if (e.WidthChanged) Arrange(false); };
        MouseMove += OnMove;
        PreviewMouseLeftButtonUp += OnUp;
        LostMouseCapture += (_, _) => Cancel();
        Unloaded += (_, _) => Cancel();
        PreviewKeyDown += (_, e) => { if (_drag != null && e.Key == Key.Escape) { e.Handled = true; Cancel(); } };
        Refresh();
    }

    // ---------------- estado ----------------

    static State Read() => new(Modules.Order().ToList(), Modules.All.Select(m => m.Id).Where(Settings.Current.IsOn).ToHashSet());
    static State Factory() => new(Modules.All.Select(m => m.Id).ToList(), Modules.All.Select(m => m.Id).ToHashSet());

    internal IReadOnlyList<string> Shown => _now.Order.Where(_now.On.Contains).ToList();
    internal IReadOnlyList<string> Hidden => _now.Order.Where(id => !_now.On.Contains(id)).ToList();
    internal bool Dragging => _drag != null;
    internal bool CanUndo => _undo.Count > 0;
    internal bool UndoShown => _undoBtn.Visibility == Visibility.Visible;
    internal string? Current => _selected;
    internal string? Lit => _hover is { } h && _now.On.Contains(h) ? h : _selected;
    internal string CountsForTest => _barCount.Text + "/" + _hiddenCount.Text;
    internal string NumberOf(string id) => _lines[id].Number.Text;
    internal Rect PlaceOf(string id) => new(GetLeft(_lines[id]), GetTop(_lines[id]), _lines[id].Width, RowH);
    internal IReadOnlyList<string> RailForTest => _preview.Ids;

    /// <summary>Relê os ajustes: a mudança pode ter vindo da ilha, de um backup ou da página do Orb.</summary>
    public void Sync()
    {
        if (_drag != null) return;
        var saved = Read();
        if (saved.Same(_now)) { _preview.Sync(); return; }
        _now = saved;
        _undo.Clear();          // a volta guardada desfaria também o que a outra tela acabou de mudar
        Refresh();
        Arrange(true);
    }

    public void Live(bool on) => _preview.Live(on);

    void Write()
    {
        var s = Settings.Current;
        s.NavOrder = _now.Order.ToList();
        foreach (var m in Modules.All)
            if (s.IsOn(m.Id) != _now.On.Contains(m.Id)) s.Modules[m.Id] = _now.On.Contains(m.Id);
        Refresh();
        Arrange(true);
        _changed();
    }

    void Commit(State before)
    {
        if (before.Same(_now)) return;
        if (_undo.Count >= MaxUndo)
        {
            var keep = _undo.Take(MaxUndo - 1).Reverse().ToList();
            _undo.Clear();
            foreach (var s in keep) _undo.Push(s);
        }
        _undo.Push(before);
        Write();
    }

    internal void Undo()
    {
        if (_drag != null || !_undo.TryPop(out var before)) return;
        _now = before.Copy();
        Write();
    }

    internal void RestoreDefault()
    {
        if (_drag != null) return;
        var before = _now;
        _now = Factory();
        Commit(before);
    }

    internal void Set(string id, bool on)
    {
        if (_drag != null || _now.On.Contains(id) == on) return;
        var before = _now;
        _now = _now.Copy();
        if (on) _now.On.Add(id); else _now.On.Remove(id);
        // Quem viaja de um painel ao outro passa por cima das demais.
        SetZIndex(_lines[id], 2);
        Commit(before);
    }

    internal void MoveBy(string id, int step)
    {
        int at = Shown.ToList().IndexOf(id);
        if (at >= 0) MoveTo(id, at + step);
    }

    internal void MoveTo(string id, int at)
    {
        if (_drag != null || !_now.On.Contains(id)) return;
        var before = _now;
        _now = _now with { Order = Modules.Place(_now.Order, _now.On.Contains, id, at) };
        Commit(before);
    }

    internal void Select(string id)
    {
        if (!_now.On.Contains(id)) return;
        _selected = id;
        Paint();
    }

    internal void HoverLine(string? id)
    {
        _hover = id;
        Paint();
    }

    // ---------------- arraste ----------------

    void OnDown(Line line, MouseButtonEventArgs e)
    {
        for (var d = e.OriginalSource as DependencyObject; d is Visual && d != line; d = VisualTreeHelper.GetParent(d))
            if (d is SwitchToggle) return;
        line.Focus();
        var p = e.GetPosition(this);
        _press = (line.Id, p, p - new Point(GetLeft(line), GetTop(line)));
        e.Handled = true;
    }

    void OnMove(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (_drag == null)
        {
            if (_press is not { } press) return;
            if (e.LeftButton != MouseButtonState.Pressed) { _press = null; return; }
            if ((p - press.At).Length < Threshold) return;
            if (!CaptureMouse()) { _press = null; return; }
            Begin(press.Id, press.Hold);
            _scrollT.Start();
        }
        DragTo(p);
    }

    void OnUp(object sender, MouseButtonEventArgs e)
    {
        var press = _press;
        _press = null;
        if (_drag != null) { e.Handled = true; Release(); }
        else if (press is { } p) Select(p.Id);
    }

    internal void Begin(string id, Vector hold)
    {
        _drag = id;
        _hold = hold;
        _base = _now.Copy();
        _hover = null;
        var line = _lines[id];
        foreach (var other in _lines.Values) SetZIndex(other, 1);
        SetZIndex(line, 5);
        Raise(line, true);
        Paint();
    }

    /// <summary>A linha segue o mouse; as outras abrem espaço no lugar em que ela cairia, e a prévia acompanha.</summary>
    internal void DragTo(Point p)
    {
        if (_drag is not { } id) return;
        var line = _lines[id];
        bool hide = p.X > _leftW + ColGap / 2;
        double width = (hide ? _rightW : _leftW) - 2 * Pad;
        Go(line, WidthProperty, width, true);
        double left = Math.Clamp(p.X - Math.Min(_hold.X, width - 24), 0, Math.Max(0, ActualWidth - width));
        double top = Math.Clamp(p.Y - _hold.Y, 0, Math.Max(0, Height - RowH));
        MotionEngine.Jump(line, LeftProperty, left);
        MotionEngine.Jump(line, TopProperty, top);

        var next = _base.Copy();
        if (hide) next.On.Remove(id);
        else
        {
            next.On.Add(id);
            int at = (int)Math.Floor((top + RowH / 2 - HeadH) / RowH);
            next = next with { Order = Modules.Place(_base.Order, next.On.Contains, id, Math.Clamp(at, 0, next.On.Count - 1)) };
        }
        if (next.Same(_now)) return;
        _now = next;
        Refresh();
        Arrange(true);
    }

    internal void Release()
    {
        if (_drag is not { } id) return;
        var before = _base;
        End(id);
        if (_now.On.Contains(id)) _selected = id;
        if (before.Same(_now)) { Refresh(); Arrange(true); }
        else Commit(before);
    }

    internal void Cancel()
    {
        _press = null;
        if (_drag is not { } id) return;
        _now = _base;
        End(id);
        Refresh();
        Arrange(true);
    }

    void End(string id)
    {
        _drag = null;                 // antes de soltar o mouse: a perda da captura cancelaria o que acabou de valer
        _scrollT.Stop();
        if (IsMouseCaptured) ReleaseMouseCapture();
        Raise(_lines[id], false);
    }

    void Raise(Line line, bool up)
    {
        var (sc, _) = Motion.Channels(line);
        double scale = up ? 1.02 : 1;
        if (!SettingsUi.Animate)
        {
            MotionEngine.Jump(line.Lift, OpacityProperty, up ? 1 : 0);
            return;
        }
        MotionEngine.To(line.Lift, OpacityProperty, up ? 1 : 0, Tz.Springs.Fade);
        MotionEngine.To(sc, ScaleTransform.ScaleXProperty, scale, Tz.Springs.Lift);
        // Parado, o texto não fica sob transformação.
        MotionEngine.To(sc, ScaleTransform.ScaleYProperty, scale, Tz.Springs.Lift, 0, () => { if (_drag != line.Id) line.ClearValue(RenderTransformProperty); });
    }

    void AutoScroll()
    {
        if (_drag == null) { _scrollT.Stop(); return; }
        DependencyObject? up = this;
        while (up != null && up is not ScrollViewer) up = VisualTreeHelper.GetParent(up);
        if (up is not ScrollViewer view) return;
        const double edge = 48, most = 14;
        double y = Mouse.GetPosition(view).Y, h = view.ActualHeight;
        double push = y < edge ? y - edge : y > h - edge ? y - (h - edge) : 0;
        if (push == 0) return;
        double to = Math.Clamp(view.VerticalOffset + Math.Clamp(push / edge, -1, 1) * most, 0, view.ScrollableHeight);
        if (Math.Abs(to - view.VerticalOffset) < 0.5) return;
        view.ScrollToVerticalOffset(to);
        view.UpdateLayout();
        DragTo(Mouse.GetPosition(this));
    }

    // ---------------- lugar e cor ----------------

    void Go(DependencyObject el, DependencyProperty p, double to, bool animate)
    {
        if (animate && IsLoaded && SettingsUi.Animate && !double.IsNaN((double)el.GetValue(p))) MotionEngine.To(el, p, to, Tz.Springs.Edge);
        else MotionEngine.Jump(el, p, to);
    }

    void Arrange(bool animate)
    {
        if (ActualWidth <= 0) return;
        _leftW = Math.Floor((ActualWidth - ColGap) * 0.59);
        _rightW = ActualWidth - ColGap - _leftW;
        var shown = Shown;
        var hidden = Hidden;

        double stageW = _rightW - 2 * Pad, stageH = Math.Clamp(Math.Round(stageW * 0.66), 214, 250);
        _preview.Width = stageW;
        _preview.Height = stageH;
        double previewH = SideHeadH + stageH + CaptionH;
        _hiddenTop = previewH + ColGap;
        double barH = HeadH + Math.Max(EmptyH, shown.Count * RowH) + Pad, hiddenH = SideHeadH + Math.Max(EmptyH, hidden.Count * RowH) + Pad;

        _bar.Width = _leftW;
        SetLeft(_bar, 0); SetTop(_bar, 0);
        Go(_bar, HeightProperty, barH, animate);
        _stage.Width = _hiddenCard.Width = _rightW;
        _stage.Height = previewH;
        SetLeft(_stage, _leftW + ColGap); SetTop(_stage, 0);
        SetLeft(_hiddenCard, _leftW + ColGap); SetTop(_hiddenCard, _hiddenTop);
        Go(_hiddenCard, HeightProperty, hiddenH, animate);
        SetLeft(_undoBtn, _leftW + ColGap + 4);
        Go(_undoBtn, TopProperty, _hiddenTop + hiddenH + 8, animate);
        Height = Math.Max(barH, _hiddenTop + hiddenH + UndoH) + 4;

        void Put(string id, double left, double top, double width)
        {
            if (id == _drag) return;
            var line = _lines[id];
            Go(line, LeftProperty, left, animate);
            Go(line, TopProperty, top, animate);
            Go(line, WidthProperty, width, animate);
        }
        for (int i = 0; i < shown.Count; i++) Put(shown[i], Pad, HeadH + i * RowH, _leftW - 2 * Pad);
        for (int i = 0; i < hidden.Count; i++) Put(hidden[i], _leftW + ColGap + Pad, _hiddenTop + SideHeadH + i * RowH, _rightW - 2 * Pad);
    }

    /// <summary>Números, contagens, interruptores e prévia, a partir do estado atual.</summary>
    void Refresh()
    {
        var shown = Shown;
        var hidden = Hidden;
        _barCount.Text = shown.Count.ToString(CultureInfo.InvariantCulture);
        _hiddenCount.Text = hidden.Count.ToString(CultureInfo.InvariantCulture);
        _barEmpty.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _hiddenEmpty.Visibility = hidden.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _undoBtn.Visibility = _undo.Count > 0 && _drag == null ? Visibility.Visible : Visibility.Collapsed;
        Restore.IsEnabled = !_now.Same(Factory());
        if (_selected == null || !_now.On.Contains(_selected)) _selected = shown.FirstOrDefault();

        int tab = 1;
        foreach (var id in shown.Concat(hidden))
        {
            var line = _lines[id];
            int at = shown.ToList().IndexOf(id);
            bool on = at >= 0;
            line.Number.Text = on ? (at + 1).ToString("00", CultureInfo.InvariantCulture) : "";
            line.Number.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            line.Rule.Visibility = at == 0 || hidden.Count > 0 && hidden[0] == id ? Visibility.Hidden : Visibility.Visible;
            if (id != _drag) line.Switch.IsOn = on;
            KeyboardNavigation.SetTabIndex(line, tab++);
            KeyboardNavigation.SetTabIndex(line.Switch, tab++);
            AutomationProperties.SetName(line, Modules.Title(id) + (on ? $", posição {at + 1} de {shown.Count}" : ", oculta"));
        }
        Paint();
    }

    void Paint()
    {
        string query = _filter.Visibility == Visibility.Visible ? _filter.Text.Trim() : "";
        foreach (var line in _lines.Values)
        {
            bool on = _now.On.Contains(line.Id), lit = on && line.Id == Lit;
            line.Tint.Visibility = lit ? Visibility.Visible : Visibility.Collapsed;
            line.Hover.Visibility = line.Over && !lit && _drag == null ? Visibility.Visible : Visibility.Collapsed;
            line.Number.Foreground = lit ? K.Accent : K.Label;
            line.Title.Foreground = on ? K.Fg : K.Dim;
            line.Lit.Visibility = lit ? Visibility.Visible : Visibility.Collapsed;
            line.Plain.Visibility = lit ? Visibility.Collapsed : Visibility.Visible;
            line.Opacity = query.Length == 0 || Matches(line.Id, query) ? 1 : 0.25;
        }
        _preview.Show(Shown, Lit);
    }

    static bool Matches(string id, string query) => SettingsUi.Br.CompareInfo.IndexOf(Modules.Title(id), query,
        CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    // ---------------- peças ----------------

    static Border Card(FrameworkElement head)
    {
        var g = new Grid();
        g.Children.Add(head);
        return new Border
        {
            Background = K.Card, BorderBrush = K.CardStroke, BorderThickness = new Thickness(1), Child = g,
            CornerRadius = new CornerRadius(SettingsUi.CardRadius), SnapsToDevicePixels = true
        };
    }

    static TextBlock Head(string text)
    {
        var t = K.T(text, 15.2, K.Fg, true);
        t.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetHeadingLevel(t, AutomationHeadingLevel.Level2);
        return t;
    }

    static TextBlock Count() => K.Lbl("0", 12, K.Fg, true);

    static TextBlock Empty(string text)
    {
        var t = SettingsUi.Wrapped(text, 12.8, K.Label);
        t.VerticalAlignment = VerticalAlignment.Top;
        return t;
    }

    static Border Badge(TextBlock count)
    {
        count.HorizontalAlignment = HorizontalAlignment.Center;
        count.VerticalAlignment = VerticalAlignment.Center;
        return new Border
        {
            MinWidth = 28, Height = 22, CornerRadius = new CornerRadius(9), Background = K.Raised, Padding = new Thickness(8, 0, 8, 0),
            Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = count
        };
    }

    static Button LinkButton(string icon, TextBlock text, string name, Style style)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Ico.Make(icon, 14, text.Foreground, 1.8).Vc());
        row.Children.Add(text.M(8, 0, 0, 0).Vc());
        var b = new Button
        {
            Style = style, Height = 30, Padding = new Thickness(10, 0, 10, 0), Tag = new CornerRadius(9), Content = row, Cursor = Cursors.Hand,
            Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center
        };
        FK.Accessible(b, name);
        Interaction.Press(b);
        return b;
    }

    FrameworkElement BarHead()
    {
        var g = K.Cols("*", "auto");
        g.Height = HeadH;
        g.VerticalAlignment = VerticalAlignment.Top;
        g.Margin = new Thickness(18, 0, 12, 0);
        _filter.Height = 32;
        _filter.FontSize = K.Snap(13);
        _filter.Padding = new Thickness(12, 0, 12, 0);
        _filter.VerticalAlignment = VerticalAlignment.Center;
        _filter.Margin = new Thickness(-6, 0, 8, 0);
        _filter.Visibility = Visibility.Collapsed;
        AutomationProperties.SetName(_filter, "Procurar seção");
        g.Children.Add(_barHead);
        g.Children.Add(_filter);
        var find = new Button
        {
            Style = K.Ghost, Width = 32, Height = 32, Tag = new CornerRadius(16), ToolTip = "Procurar seção",
            Content = Ico.Make("search", 15, K.Label, 1.8), VerticalAlignment = VerticalAlignment.Center
        };
        FK.Accessible(find, "Procurar seção");
        find.Click += (_, _) => Filter(_filter.Visibility != Visibility.Visible);
        g.Children.Add(find.At(col: 1));
        _filter.TextChanged += (_, _) => Paint();
        _filter.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Filter(false); find.Focus(); }
            else if (e.Key == Key.Enter && _filter.Text.Trim() is { Length: > 0 } q
                     && Shown.Concat(Hidden).FirstOrDefault(id => Matches(id, q)) is { } hit)
            {
                e.Handled = true;
                Filter(false);
                Select(hit);
                _lines[hit].Focus();
                _lines[hit].BringIntoView();
            }
        };
        return g;
    }

    internal void Filter(bool open, string text = "")
    {
        _filter.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        _barHead.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        _filter.Text = text;
        if (open) _filter.Focus();
        Paint();
    }

    Line MakeLine(string id, string title)
    {
        var number = K.Lbl("00", 12.8, K.Label);
        number.Width = 32;
        number.VerticalAlignment = VerticalAlignment.Center;
        var plain = Glyph(id, K.Fg);
        var lit = Glyph(id, K.Accent);
        var icon = new Grid { Width = 20, Height = 20, VerticalAlignment = VerticalAlignment.Center };
        icon.Children.Add(plain);
        icon.Children.Add(lit);
        var name = K.T(title, 13.6, K.Fg);
        name.VerticalAlignment = VerticalAlignment.Center;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.Margin = new Thickness(14, 0, 8, 0);
        var sw = new SwitchToggle { VerticalAlignment = VerticalAlignment.Center }.Named(title);
        sw.SnapTo(_now.On.Contains(id));
        var grip = Ico.Make("grip", 15, K.Faint, 2.2).M(0, 0, 12, 0).Vc();

        Border Plate(Brush fill) => new() { Background = fill, CornerRadius = new CornerRadius(12), IsHitTestVisible = false, Margin = new Thickness(0, 1, 0, 1) };
        var tint = Plate(K.AccentTint(0x24));
        var hover = Plate(K.Stroke);
        // A sombra fica numa placa só dela, atrás do texto: com o efeito na linha o ClearType desligaria.
        var lift = Plate(K.Raised);
        lift.BorderBrush = K.StrokeHi;
        lift.BorderThickness = new Thickness(1);
        lift.Opacity = 0;
        lift.Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 7, Direction = 270, Color = Colors.Black, Opacity = 0.55 };
        var rule = new Border { Height = 1, Background = K.Stroke, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(10, 0, 10, 0), IsHitTestVisible = false };

        var cols = K.Cols("auto", "auto", "auto", "*", "auto");
        cols.Margin = new Thickness(10, 0, 10, 0);
        cols.Children.Add(grip);
        cols.Children.Add(number.At(col: 1));
        cols.Children.Add(icon.At(col: 2));
        cols.Children.Add(name.At(col: 3));
        cols.Children.Add(sw.At(col: 4));

        var line = new Line
        {
            Id = id, Number = number, Title = name, Plain = plain, Lit = lit, Switch = sw, Tint = tint, Hover = hover, Lift = lift, Rule = rule,
            Height = RowH, Background = Brushes.Transparent, Cursor = Cursors.Hand, Focusable = true, FocusVisualStyle = K.Ring,
            ToolTip = "Arraste para mudar a ordem"
        };
        ToolTipService.SetInitialShowDelay(line, 1200);
        foreach (var part in new FrameworkElement[] { rule, lift, hover, tint, cols }) line.Children.Add(part);
        SetZIndex(line, 1);

        line.MouseEnter += (_, _) => { line.Over = true; if (_drag == null) HoverLine(id); };
        line.MouseLeave += (_, _) => { line.Over = false; if (_drag == null && _hover == id) HoverLine(null); };
        line.MouseLeftButtonDown += (_, e) => OnDown(line, e);
        line.IsKeyboardFocusedChanged += (_, _) => { if (line.IsKeyboardFocused) Select(id); };
        sw.Toggled += on => Set(id, on);
        line.KeyDown += (_, e) =>
        {
            if (!line.IsKeyboardFocused) return;
            e.Handled = true;
            switch (e.Key)
            {
                case Key.Up: MoveBy(id, -1); break;
                case Key.Down: MoveBy(id, +1); break;
                case Key.Space: sw.Toggle(); break;
                case Key.Enter when _now.On.Contains(id): _try(id); break;
                default: e.Handled = false; break;
            }
        };
        line.ContextMenu = new ContextMenu();
        line.ContextMenuOpening += (_, _) => FillMenu(line);
        return line;
    }

    void FillMenu(Line line)
    {
        string id = line.Id;
        bool on = _now.On.Contains(id);
        var items = line.ContextMenu!.Items;
        items.Clear();
        void Add(string text, Action click)
        {
            var m = new MenuItem { Header = text };
            m.Click += (_, _) => click();
            items.Add(m);
        }
        if (on)
        {
            Add("Experimentar na ilha", () => _try(id));
            items.Add(new Separator());
            Add("Mover para cima", () => MoveBy(id, -1));
            Add("Mover para baixo", () => MoveBy(id, +1));
            Add("Mover para o topo", () => MoveTo(id, 0));
            items.Add(new Separator());
        }
        Add(on ? "Ocultar da barra" : "Mostrar na barra", () => Set(id, !on));
    }

    internal static FrameworkElement Glyph(string id, Brush tone, double size = 18)
    {
        FrameworkElement g = id == "ai" ? Brand.Sparkle(size, tone) : Ico.Module(id, size, tone, 1.7);
        g.HorizontalAlignment = HorizontalAlignment.Center;
        g.VerticalAlignment = VerticalAlignment.Center;
        g.IsHitTestVisible = false;
        return g;
    }
}
