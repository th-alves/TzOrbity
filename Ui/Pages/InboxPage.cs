using System.Windows.Documents;

namespace TzOrbity;

/// <summary>
/// Central de avisos, como a de um celular: à esquerda um trilho para filtrar por aplicativo; à direita os avisos, do mais
/// novo para o mais antigo, com os importantes no topo. Tocar abre o aplicativo; arrastar para o lado dispensa.
/// </summary>
public sealed class InboxPage : PageBase
{
    const double Face = 36, RailWide = 44, Gutter = 16, Tap = 6, Throw = 90;

    readonly AyaHeader _header;
    readonly Button _clear;
    readonly TextBlock _total = K.Lbl("", 11.5, K.Fg, true);
    readonly Border _totalPill, _split;
    readonly StackPanel _list = new(), _rail = new();
    readonly ScrollViewer _railScroll;
    readonly StackPanel _empty;
    readonly TextBlock _emptyStatus = K.T("", 11.5, K.Dim);
    readonly Dictionary<string, Row> _rows = new();
    readonly DispatcherTimer _minute = new();
    /// <summary>O aplicativo escolhido no trilho; null = todos.</summary>
    string? _filter;

    sealed record Row(InboxItem Item, Border View, TextBlock When, Border Dot, Border Line, Button Star, Run From);

    public InboxPage()
    {
        Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Root.RowDefinitions.Add(new RowDefinition { Height = K.GL("*") });
        _clear = AyaKit.Pill("Limpar tudo", Clear, K.Fg, Brushes.Transparent, 26, 12.5, 10);
        _split = new Border { Width = 1, Height = 16, Background = K.Stroke, Margin = new Thickness(4, 0, 0, 0), IsHitTestVisible = false };
        _totalPill = new Border
        {
            MinWidth = 26, Height = 19, CornerRadius = new CornerRadius(9.5), Background = K.CardStrong, Padding = new Thickness(7, 0, 7, 0),
            Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = _total
        };
        _total.HorizontalAlignment = HorizontalAlignment.Center;
        var name = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        name.Children.Add(AyaKit.TitleLeft("bell", "Notificações"));
        name.Children.Add(_totalPill);
        _header = new AyaHeader("", name, _clear, _split) { DateFormat = "ddd dd MMM" };
        Root.Children.Add(_header.M(4, 0, 4, 8));

        var body = K.Cols("auto", "*");
        _railScroll = K.Scroll(_rail, edgeFade: false);
        _railScroll.Width = RailWide;
        _railScroll.Margin = new Thickness(0, 0, 8, 0);
        body.Children.Add(_railScroll);

        _empty = AyaKit.EmptyState(AyaKit.Badge("check-circle", K.Green, 52, 28), "Tudo em dia", _emptyStatus);
        var host = new Grid();
        // Sem o esmaecido nas bordas: ele desenha a lista numa imagem à parte, e o texto perde nitidez.
        host.Children.Add(K.Scroll(_list, edgeFade: false));
        host.Children.Add(_empty);
        body.Children.Add(host.At(col: 1));
        Root.Children.Add(body.At(row: 1));

        Root.SizeChanged += (_, e) =>
        {
            _header.ShowDate(e.NewSize.Width >= 500);
            _narrow = e.NewSize.Width < 470;
            NameClear();
        };
        // Só os textos de hora relativa: nada é reconstruído nem reanimado.
        _minute.Tick += (_, _) => { _minute.Interval = AyaHeader.NextMinuteDelay(DateTime.Now); RefreshTimes(); };
    }

    public override IEnumerable<FrameworkElement> RevealTargets =>
        new FrameworkElement[] { _header }.Concat(_list.Children.Count == 0 ? new FrameworkElement[] { _empty } : _list.Children.OfType<FrameworkElement>().Take(4));

    public override void Shown()
    {
        _header.Start();
        Hub.Inbox.CollectionChanged -= OnChange;
        Hub.Inbox.CollectionChanged += OnChange;
        Svc.WinNotifs.StatusChanged -= UpdateStatus;
        Svc.WinNotifs.StatusChanged += UpdateStatus;
        Rebuild(false);
        _minute.Interval = AyaHeader.NextMinuteDelay(DateTime.Now);
        _minute.Start();
    }

    public override void Hidden()
    {
        _header.Stop();
        _minute.Stop();
        Hub.Inbox.CollectionChanged -= OnChange;
        Svc.WinNotifs.StatusChanged -= UpdateStatus;
        foreach (var item in Hub.Inbox) item.Seen = true;       // a bolinha é do que chegou desde a última olhada
    }

    void UpdateStatus() => _emptyStatus.Text = "Notificações do Windows: " + Svc.WinNotifs.Status;

    void OnChange(object? s, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => Rebuild(true);

    static string Name(string source) => source.Length > 0 ? source : "Aviso";

    static string Ago(DateTime time)
    {
        var now = DateTime.Now;
        var age = now - time;
        if (age.TotalMinutes < 1) return "agora";
        if (age.TotalMinutes < 60) return $"{(int)age.TotalMinutes} min";
        if (time.Date == now.Date) return $"{(int)age.TotalHours} h";
        if (time.Date == now.Date.AddDays(-1)) return "ontem";
        return time.ToString("dd/MM", AyaKit.Pt);
    }

    void RefreshTimes()
    {
        foreach (var row in _rows.Values) row.When.Text = Ago(row.Item.Time);
    }

    /// <summary>Limpa o que está à vista: tudo, ou só o aplicativo escolhido.</summary>
    void Clear()
    {
        if (_filter == null) { Hub.ClearInbox(); return; }
        var visible = Hub.Inbox.Where(x => x.Source == _filter).ToHashSet();      // só os que estavam à vista: um aviso novo fica
        Hub.RemoveInboxItems(visible.Contains);
    }

    bool _narrow;
    /// <summary>Na ilha estreita o nome curto deixa lugar para o contador; a dica continua dizendo o que some.</summary>
    void NameClear() => ((TextBlock)_clear.Content).Text = _filter == null && !_narrow ? "Limpar tudo" : "Limpar";

    void Rebuild(bool animateNew)
    {
        var focused = _list.IsKeyboardFocusWithin || _rail.IsKeyboardFocusWithin ? Keyboard.FocusedElement as UIElement : null;
        _list.Children.Clear();
        if (_filter != null && Hub.Inbox.All(x => x.Source != _filter)) _filter = null;
        var shown = Hub.Inbox.Where(x => _filter == null || x.Source == _filter)
            .OrderByDescending(x => x.Important).ThenByDescending(x => x.Time).ToList();

        int count = shown.Count;
        _clear.Visibility = _split.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        NameClear();
        _total.Text = Hub.Inbox.Count.ToString(CultureInfo.InvariantCulture);
        _totalPill.Visibility = Hub.Inbox.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        string what = _filter == null ? "Limpar tudo" : "Limpar " + Name(_filter);
        _clear.ToolTip = what;
        System.Windows.Automation.AutomationProperties.SetName(_clear, count == 1 ? $"{what}, 1 notificação" : $"{what}, {count} notificações");
        UpdateStatus();
        _empty.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var alive = new HashSet<string>(Hub.Inbox.Select(x => x.Id));
        foreach (var id in _rows.Keys.Where(k => !alive.Contains(k)).ToList()) _rows.Remove(id);

        BuildRail();
        foreach (var item in shown)
        {
            bool fresh = !_rows.TryGetValue(item.Id, out var row);
            if (fresh) _rows[item.Id] = row = BuildRow(item);
            Sync(row!);
            _list.Children.Add(row!.View);
            if (fresh && animateNew && MotionOn) K.FadeIn(row.View);
        }
        Paint();
        focused?.Focus();
    }

    // ---------------- Trilho de aplicativos ----------------

    void BuildRail()
    {
        _rail.Children.Clear();
        var apps = Hub.Inbox.GroupBy(x => x.Source).OrderByDescending(g => g.Max(x => x.Time)).ToList();
        _railScroll.Visibility = apps.Count > 1 ? Visibility.Visible : Visibility.Collapsed;      // com um só, não há o que filtrar
        if (apps.Count <= 1) return;
        _rail.Children.Add(Chip(null, new Border { Width = 26, Height = 26, Child = Ico.Make("bell", 18, K.Fg, 1.7), VerticalAlignment = VerticalAlignment.Center }, "Todas", Hub.Inbox.Count));
        foreach (var app in apps) _rail.Children.Add(Chip(app.Key, AppBadge(app.Key, app.ToList(), 26), Name(app.Key), app.Count()));
    }

    Button Chip(string? source, Border face, string name, int count)
    {
        bool on = _filter == source;
        var box = new Grid();
        box.Children.Add(face);
        face.HorizontalAlignment = HorizontalAlignment.Center;
        if (source != null && count > 1)
            box.Children.Add(new Border
            {
                MinWidth = 14, Height = 14, CornerRadius = new CornerRadius(7), Background = K.CardStrong, Padding = new Thickness(3, 0, 3, 0),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 2, 0),
                IsHitTestVisible = false, Child = K.Lbl(count > 99 ? "99+" : count.ToString(CultureInfo.InvariantCulture), 9, K.Fg, true)
            });
        var chip = new Button
        {
            Style = K.Ghost, Width = RailWide, Height = 38, Padding = new Thickness(0), Margin = new Thickness(0, 0, 0, 8),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Tag = new CornerRadius(12), Background = on ? AyaKit.Soft(K.Accent, 0x38) : Brushes.Transparent, Content = box,
            ToolTip = count == 1 ? $"{name} · 1 aviso" : $"{name} · {count} avisos", Cursor = Cursors.Hand
        };
        FK.Accessible(chip, "Mostrar " + name);
        Interaction.Press(chip);
        chip.Click += (_, _) => { _filter = source; Rebuild(false); };
        return chip;
    }

    // ---------------- Ícones ----------------

    /// <summary>O ícone do aplicativo que avisou; o de uma marca conhecida continua o da ilha.</summary>
    static Border AppBadge(string source, List<InboxItem> items, double size)
    {
        var badge = SourceBadge(source, size);
        if (Brand.Match(source) != null) return badge;
        void Put(ImageSource image) { badge.Background = null; badge.Child = AppLogo.Picture(image, size - 2); }
        var icons = items.Select(i => i.Icon).OfType<Task<ImageSource?>>().ToList();
        // O primeiro que já deu certo; senão, espera o mais novo.
        if (AppLogo.Show(badge, icons.FirstOrDefault(i => i is { IsCompletedSuccessfully: true, Result: not null }) ?? icons.FirstOrDefault(), Put) is { } ready) Put(ready);
        return badge;
    }

    static Border SourceBadge(string source, double size)
    {
        var brand = Brand.Match(source);
        if (brand != null) return Brand.Badge(brand, size);
        var (icon, ink) = source switch
        {
            "Bateria" => ("battery", K.Orange),
            "Agenda" => ("calendar", K.Sky),
            "Downloads" or "Atualização" => ("download", K.Green),
            "Capturas" => ("image", K.Violet),
            "Timer" => ("timer", K.Orange),
            "Foco" => ("hourglass", K.Orange),
            "Água" => ("drop", K.Sky),
            "Mensagem" => ("mail", K.Sky),
            "Não Perturbe" => ("moon", K.Violet),
            "Área de transferência" => (Ico.Notification(source), K.Violet),
            "Tarefas" or "Atalhos" or "Captura rápida" or "Anotação rápida" or "TzOrbity" => (Ico.Notification(source), (Brush)K.Accent),
            _ => (Ico.Notification(source), K.Dim)
        };
        return AyaKit.Badge(icon, ink, size, size * .5);
    }

    /// <summary>Numa mensagem, a foto de quem escreveu com o aplicativo no canto; no resto, o ícone do aplicativo.</summary>
    static Grid Portrait(InboxItem it)
    {
        var box = new Grid { Width = Face, Height = Face, VerticalAlignment = VerticalAlignment.Center };
        var app = AppBadge(it.Source, new List<InboxItem> { it }, Face);
        box.Children.Add(app);
        if (it.Photo == null) return box;
        var photo = new Border { Width = Face, Height = Face, CornerRadius = new CornerRadius(Face / 2) };
        var mark = AppBadge(it.Source, new List<InboxItem> { it }, 16);
        mark.HorizontalAlignment = HorizontalAlignment.Right;
        mark.VerticalAlignment = VerticalAlignment.Bottom;
        mark.Margin = new Thickness(0, 0, -3, -3);
        void Put(ImageSource image)
        {
            photo.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            app.Visibility = Visibility.Collapsed;
            if (mark.Parent == null) box.Children.Add(mark);
        }
        RenderOptions.SetBitmapScalingMode(photo, BitmapScalingMode.HighQuality);
        box.Children.Add(photo);
        if (AppLogo.Show(photo, it.Photo, Put) is { } ready) Put(ready);
        return box;
    }

    // ---------------- Um aviso ----------------

    Row BuildRow(InboxItem it)
    {
        var grid = K.Cols("auto", "auto", "*", "auto");
        var dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = K.Orange, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        grid.Children.Add(new Grid { Width = Gutter, Children = { dot } });
        grid.Children.Add(Portrait(it).At(col: 1));

        var text = new StackPanel { Margin = new Thickness(12, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        var title = K.T("", 13.5, K.Fg, true);
        title.TextWrapping = TextWrapping.NoWrap;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.Inlines.Add(new Run(it.Title));
        var from = new Run { FontSize = 12, FontWeight = FontWeights.Medium, Foreground = K.Faint };
        title.Inlines.Add(from);
        title.ToolTip = it.Title;
        text.Children.Add(title);
        if (it.Text.Length > 0)
        {
            var body = K.T(it.Text.ReplaceLineEndings(" "), 13, K.Fg);
            body.TextWrapping = TextWrapping.NoWrap;
            body.TextTrimming = TextTrimming.CharacterEllipsis;
            body.Margin = new Thickness(0, 3, 0, 0);
            body.ToolTip = it.Text;
            text.Children.Add(body);
        }
        grid.Children.Add(text.At(col: 2));

        var side = new StackPanel { MinWidth = 56, VerticalAlignment = VerticalAlignment.Center };
        var top = new Grid { Height = 20 };
        var when = K.T(Ago(it.Time), 12, K.Faint);
        when.HorizontalAlignment = HorizontalAlignment.Right;
        when.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(when);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Opacity = 0 };
        var star = K.IconBtn("\uE734", "Marcar como importante", () => { it.Important = !it.Important; Rebuild(false); }, 12, 26, 20, K.Dim);
        actions.Children.Add(star);
        actions.Children.Add(K.IconBtn("\uE711", "Dispensar", () => Dismiss(_rows[it.Id].View, () => Hub.RemoveInboxItem(it)), 10, 26, 20, K.Dim));
        top.Children.Add(actions);
        side.Children.Add(top);
        if (it.Reply.Length > 0)
        {
            var reply = AyaKit.Pill("Responder", () => IslandWindow.Instance?.Answer(it), ChatGreen, null, 26, 12, 14);
            var face = new StackPanel { Orientation = Orientation.Horizontal };
            face.Children.Add(Ico.Make("reply", 13, ChatGreen, 2).Vc());
            face.Children.Add(K.Lbl("Responder", 12, ChatGreen, true).M(6, 0, 0, 0));
            reply.Content = face;
            reply.HorizontalAlignment = HorizontalAlignment.Right;
            reply.Margin = new Thickness(0, 4, 0, 0);
            System.Windows.Automation.AutomationProperties.SetName(reply, "Responder a " + it.Reply);
            side.Children.Add(reply);
        }
        grid.Children.Add(side.At(col: 3));

        // O fio começa onde começa o retrato e separa este aviso do de baixo.
        var line = new Border { Height = 1, Background = K.Stroke, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(Gutter, 0, 0, -9), IsHitTestVisible = false };
        var layers = new Grid();
        layers.Children.Add(grid);
        layers.Children.Add(line);
        var view = new Border
        {
            Background = Brushes.Transparent, CornerRadius = new CornerRadius(14), Padding = new Thickness(8, 8, 12, 8),
            MinHeight = 56, Margin = new Thickness(0, 0, 0, 1), Child = layers
        };
        view.MouseEnter += (_, _) => Paint();
        view.MouseLeave += (_, _) => Paint();
        if (it.AppId.Length > 0) view.Cursor = Cursors.Hand;
        Swipe(view, it);
        RevealOnHover(view, actions, when);

        return new Row(it, view, when, dot, line, star, from);
    }

    /// <summary>O realce fica no aviso sob o mouse e no mais novo ainda não visto; os fios somem em volta dele.</summary>
    void Paint()
    {
        var rows = _list.Children.OfType<Border>().Select(v => _rows.Values.FirstOrDefault(r => r.View == v)).OfType<Row>().ToList();
        bool Lit(int i) => rows[i].View.IsMouseOver || i == 0 && rows[i].Dot.Visibility == Visibility.Visible;
        for (int i = 0; i < rows.Count; i++)
        {
            rows[i].View.Background = Lit(i) ? K.CardStrong : Brushes.Transparent;
            rows[i].Line.Visibility = i == rows.Count - 1 || Lit(i) || Lit(i + 1) ? Visibility.Hidden : Visibility.Visible;
        }
    }

    static readonly Brush ChatGreen = Frozen(ChatCard.Green);
    static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    /// <summary>
    /// Arrastar para qualquer lado dispensa; um toque sem arrasto abre o aplicativo. Os botões do cartão tratam o próprio
    /// clique, então aqui só chega o que foi no aviso. Marcar o apertar como tratado impede a ilha de se mover junto.
    /// </summary>
    void Swipe(Border view, InboxItem it)
    {
        var move = new TranslateTransform();
        view.RenderTransform = move;
        double from = 0;
        bool held = false, dragged = false;

        void Back()
        {
            held = false;
            if (MotionOn) { MotionEngine.To(move, TranslateTransform.XProperty, 0, Tz.Springs.Fade); MotionEngine.To(view, UIElement.OpacityProperty, 1, Tz.Springs.Fade); }
            else { move.X = 0; view.Opacity = 1; }
        }

        view.MouseLeftButtonDown += (_, e) =>
        {
            MotionEngine.Jump(move, TranslateTransform.XProperty, 0);
            from = e.GetPosition(_list).X;
            held = true; dragged = false;
            e.Handled = true;
            view.CaptureMouse();
        };
        view.MouseMove += (_, e) =>
        {
            if (!held) return;
            double by = e.GetPosition(_list).X - from;
            if (!dragged && Math.Abs(by) < Tap) return;
            dragged = true;
            move.X = by;
            view.Opacity = Math.Max(.25, 1 - Math.Abs(by) / (Throw * 2.5));
        };
        view.MouseLeftButtonUp += (_, e) =>
        {
            if (!held) return;
            e.Handled = true;
            held = false;
            view.ReleaseMouseCapture();
            if (!dragged) { if (it.AppId.Length > 0) _ = IslandWindow.Instance?.OpenSource(it); }
            else if (Math.Abs(move.X) >= Throw) Dismiss(view, () => Hub.RemoveInboxItem(it));
            else Back();
        };
        view.LostMouseCapture += (_, _) => { if (held) Back(); };
    }

    void Sync(Row row)
    {
        bool on = row.Item.Important;
        row.Dot.Visibility = on || !row.Item.Seen ? Visibility.Visible : Visibility.Hidden;
        // Filtrado por aplicativo, o nome dele em cada linha seria repetição.
        row.From.Text = _filter == null && Name(row.Item.Source) != row.Item.Title ? "   " + Name(row.Item.Source) : "";
        var glyph = (TextBlock)row.Star.Content;
        glyph.Text = on ? "\uE735" : "\uE734";
        glyph.Foreground = on ? K.Orange : K.Dim;
        string tip = on ? "Desmarcar importante" : "Marcar como importante";
        row.Star.ToolTip = tip;
        System.Windows.Automation.AutomationProperties.SetName(row.Star, tip);
        row.When.Text = Ago(row.Item.Time);
    }

    /// <summary>
    /// Os botões tomam o lugar da hora. Só a opacidade muda: o layout fica igual e o Tab continua chegando neles.
    /// </summary>
    static void RevealOnHover(FrameworkElement area, UIElement buttons, UIElement? hour)
    {
        void Apply()
        {
            bool on = area.IsMouseOver || area.IsKeyboardFocusWithin;
            buttons.Opacity = on ? 1 : 0;
            if (hour != null) hour.Opacity = on ? 0 : 1;
        }
        area.MouseEnter += (_, _) => Apply();
        area.MouseLeave += (_, _) => Apply();
        area.IsKeyboardFocusWithinChanged += (_, _) => Apply();
    }

    static void Dismiss(UIElement el, Action remove)
    {
        if (!MotionOn) { remove(); return; }
        el.IsHitTestVisible = false;
        MotionEngine.To(el, UIElement.OpacityProperty, 0, Tz.Springs.Fade, 0, remove);
    }
}
