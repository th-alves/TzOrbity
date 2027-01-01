using System.Text;
using System.Windows.Media.Animation;
using System.Windows.Documents;

namespace TzOrbity;

/// <summary>
/// Notas: editor de texto formatado com barra de formatação em cápsula; a lista de notas divide a largura quando pedida.
/// A primeira linha é o título. O cabeçalho (busca, nova nota e o menu com o resto) é exibido pela página Produtividade, ao lado das abas.
/// </summary>
sealed class NotesView : PageBase
{
    static readonly CultureInfo Pt = new("pt-BR");
    static readonly Brush EditorBg = K.Card, EditorStroke = K.Stroke,
        CodeBg = K.CardStrong, Selection = K.AccentTint(0x66);
    const double TitleSize = 19.2, HeadingSize = 16.8, BodySize = 12.8;   // múltiplos de 0,8 DIP: 24, 21 e 16 px a 125%
    /// <summary>Uma primeira linha mais comprida que isto é texto corrido, não título.</summary>
    const int LongestTitle = 80;
    /// <summary>O espaço do "Salvo", no canto da primeira linha.</summary>
    const double SavedRoom = 84;

    readonly RichTextBox _edit = new();
    readonly Border _editorCard;
    readonly TextBlock _hint = K.T("Escreva sua anotação…", BodySize, K.Faint);
    readonly Grid _layout = K.Cols("auto", "*");
    // Respiro em vez de traço: a separação entre a lista e o editor é espaço, não linha.
    readonly Border _leftHost = new() { Width = 180, Margin = new Thickness(0, 0, 12, 0), Visibility = Visibility.Collapsed };
    readonly StackPanel _format = new() { Orientation = Orientation.Horizontal };
    readonly Border _formatBar = new() { Background = K.Raised, BorderBrush = EditorStroke, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Left };
    readonly StackPanel _list = new();
    readonly Dictionary<string, Button> _fmtBtns = new();
    readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(600) };
    readonly TextBox _search = K.SlimBox("Buscar nas notas");
    Button _searchBtn = null!, _moreBtn = null!;
    readonly ContextMenu _more = new();
    readonly MenuItem _listItem = new() { Icon = Ico.Make("lyrics", 14, K.Fg, 1.9) };
    bool _searching, _listBefore;
    readonly FrameworkElement _savedMark = Ico.Make("check", 13, K.Label, 2.2);
    readonly TextBlock _savedText = K.T("Salvo", 12, K.Label);
    readonly StackPanel _saved = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 6, 0), Background = Brushes.Transparent, Cursor = Cursors.Arrow };
    readonly Button _maxBtn;
    // Depois de apagar: o que aconteceu e a volta, no rodapé do editor, por alguns segundos.
    readonly TextBlock _undoText = K.T("", 12, K.Dim);
    readonly Border _undoBar = new() { Background = K.Raised, BorderBrush = EditorStroke, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(12, 2, 2, 2), Margin = new Thickness(0, 0, 8, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    readonly Button _undoBtn;
    internal readonly DispatcherTimer _undoTimer = new() { Interval = TimeSpan.FromSeconds(8) };
    readonly Grid _footer = K.Cols("*", "auto");
    Note? _cur;
    bool _loading, _showList, _maximized, _shown;

    /// <summary>Barra que fica no cabeçalho da página (ao lado das abas).</summary>
    public FrameworkElement Toolbar { get; }

    public NotesView()
    {
        // ---------------- Editor
        _edit.Background = Brushes.Transparent; _edit.BorderThickness = new Thickness(0); _edit.Foreground = K.Fg;
        _edit.CaretBrush = K.Accent; _edit.SelectionBrush = Selection; _edit.SelectionOpacity = 0.45;
        _edit.FontFamily = K.Font; _edit.FontSize = BodySize; _edit.Padding = new Thickness(0);
        _edit.FocusVisualStyle = null; _edit.AcceptsTab = true; _edit.IsDocumentEnabled = true;
        _edit.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        SpellCheck.SetIsEnabled(_edit, false);
        _edit.Document = NewDoc();
        // O editor põe o cursor em x=5 dentro do cartão (medido com GetCharacterRect); a dica fica no mesmo eixo.
        _hint.IsHitTestVisible = false; _hint.Margin = new Thickness(5, 0, 0, 0); _hint.VerticalAlignment = VerticalAlignment.Top;

        var edGrid = new Grid();
        edGrid.Children.Add(_edit);
        edGrid.Children.Add(_hint);
        _saved.Children.Add(_savedMark.M(0, 0, 5, 0));
        _saved.Children.Add(_savedText.Vc());
        edGrid.Children.Add(_saved);
        _maxBtn = RoundBtn("maximize", "Expandir editor", ToggleMax, 26, 14);
        _maxBtn.Background = Brushes.Transparent;
        // ---------------- Barra de formatação (no rodapé do editor)
        AddFmt("bold", TextIcon("B", 13.6, FontWeights.Bold), "Negrito (Ctrl+B)", () => EditingCommands.ToggleBold.Execute(null, _edit));
        AddFmt("italic", TextIcon("I", 13.6, FontWeights.Normal, italic: true), "Itálico (Ctrl+I)", () => EditingCommands.ToggleItalic.Execute(null, _edit));
        AddFmt("strike", TextIcon("S", 13.6, FontWeights.Normal, strike: true), "Riscado (Ctrl+Shift+X)", ToggleStrike);
        AddFmt("code", Ico.Make("code", 14, K.Fg, 1.9), "Código (Ctrl+E)", ToggleCode);
        _format.Children.Add(new Border { Width = 1, Height = 14, Background = K.Stroke, Margin = new Thickness(3, 0, 3, 0), IsHitTestVisible = false });
        AddFmt("list", Ico.Make("list", 14, K.Fg, 1.9), "Lista com marcadores (Ctrl+Shift+L)", () => EditingCommands.ToggleBullets.Execute(null, _edit));
        AddFmt("number", Ico.Make("list-ordered", 14, K.Fg, 1.8), "Lista numerada (Ctrl+Shift+N)", () => EditingCommands.ToggleNumbering.Execute(null, _edit));
        AddFmt("heading", TextIcon("Aa", 13, FontWeights.SemiBold), "Título (Ctrl+Shift+H)", ToggleHeading);
        _formatBar.Child = _format;
        _formatBar.Cursor = Cursors.Arrow;

        _undoBtn = K.TextBtn("Desfazer", Undo, false, 12);
        _undoBtn.Height = 26; _undoBtn.Padding = new Thickness(12, 0, 12, 0); _undoBtn.Tag = new CornerRadius(13);
        _undoBtn.Background = K.AccentTint(0x40); _undoBtn.Margin = new Thickness(10, 0, 0, 0);
        _undoBtn.ToolTip = "Trazer a nota de volta";
        var undo = new StackPanel { Orientation = Orientation.Horizontal };
        undo.Children.Add(_undoText.Vc());
        undo.Children.Add(_undoBtn);
        _undoBar.Child = undo;

        var bar = _footer;
        bar.Margin = new Thickness(0, 6, 0, 0);
        bar.Cursor = Cursors.Arrow;
        bar.Children.Add(_formatBar);
        bar.Children.Add(_undoBar);
        bar.Children.Add(_maxBtn.At(col: 1).Vc());
        bar.SizeChanged += (_, _) => FitFooter();

        var cardIn = K.Rows("*", "auto");
        cardIn.Children.Add(edGrid);
        cardIn.Children.Add(bar.At(row: 1));
        _editorCard = new Border
        {
            Background = EditorBg, BorderBrush = EditorStroke, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20),
            Padding = new Thickness(14, 10, 8, 7), Child = cardIn, Cursor = Cursors.IBeam
        };
        _editorCard.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource == _editorCard || e.OriginalSource == edGrid) { IslandWindow.Instance?.EnableKeyboard(); _edit.Focus(); _edit.CaretPosition = _edit.Document.ContentEnd; } };

        _leftHost.Child = K.Scroll(_list);
        _layout.Children.Add(_leftHost);
        _layout.Children.Add(_editorCard.At(col: 1));
        Root.Children.Add(_layout);

        Toolbar = BuildToolbar();
        Root.SizeChanged += (_, _) => UpdatePanelSize();

        // ---------------- Eventos
        _edit.TextChanged += (_, _) =>
        {
            SyncHint();
            if (_loading || _cur == null) return;
            _debounce.Stop(); _debounce.Start(); SetSaved(false);
        };
        _edit.SelectionChanged += (_, _) => SyncFmtState();
        // Rolou: o texto passaria por baixo do "Salvo".
        _edit.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) => _saved.Visibility = e.VerticalOffset > 2 ? Visibility.Hidden : Visibility.Visible));
        // A ilha não rouba o foco do Windows; ao clicar/focar o editor ela passa a aceitar o teclado.
        _edit.PreviewMouseLeftButtonDown += (_, _) => IslandWindow.Instance?.EnableKeyboard();
        _edit.GotKeyboardFocus += (_, _) => IslandWindow.Instance?.EnableKeyboard();
        _edit.PreviewKeyDown += OnKeys;
        _debounce.Tick += (_, _) => { _debounce.Stop(); Persist(); };
        _undoTimer.Tick += (_, _) =>
        {
            if (!_undoBar.IsMouseOver && !_undoBtn.IsKeyboardFocused) LetGo();       // com a mão a caminho, espera mais
        };

        if (Svc.Notes.Items.Count == 0) Svc.Notes.Add();
        Open(Svc.Notes.Items[0]);
    }

    public override bool KeepOpen => _edit.IsKeyboardFocusWithin || _search.IsKeyboardFocusWithin || _more.IsOpen;
    public override IEnumerable<FrameworkElement> RevealTargets =>
        _showList ? new FrameworkElement[] { _leftHost, _editorCard } : new FrameworkElement[] { _editorCard };
    public override void Shown()
    {
        _shown = true;
        if (_showList) RefreshList();        // o Orb e a captura rápida criam notas com a página fechada
        // Apagou e a ilha recolheu, ou trocou de aba: na volta ainda dá tempo.
        if (DateTime.Now - Svc.Notes.GoneAt > TimeSpan.FromMinutes(2)) Svc.Notes.Forget();
        SyncUndo();
    }
    public override void Hidden() { _shown = false; _more.IsOpen = false; _undoTimer.Stop(); if (_debounce.IsEnabled) { _debounce.Stop(); Persist(); } }

    // ======================================================================= Cabeçalho
    FrameworkElement BuildToolbar()
    {
        _search.Width = 140; _search.Height = 28; _search.Visibility = Visibility.Collapsed; _search.Margin = new Thickness(0, 0, 6, 0);
        System.Windows.Automation.AutomationProperties.SetName(_search, "Buscar nas notas");
        _search.PreviewMouseLeftButtonDown += (_, _) => IslandWindow.Instance?.EnableKeyboard();
        _search.GotKeyboardFocus += (_, _) => IslandWindow.Instance?.EnableKeyboard();
        _search.TextChanged += (_, _) => { if (_searching) RefreshList(); };
        _search.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Search(false); _edit.Focus(); }
            else if (e.Key == Key.Enter && Found().FirstOrDefault() is { } first) { e.Handled = true; Open(first); _edit.Focus(); }
        };
        _searchBtn = RoundBtn("search", "Buscar nas notas (Ctrl+F)", () => Search(!_searching), 28, 16);
        _searchBtn.Background = Brushes.Transparent;

        var add = new StackPanel { Orientation = Orientation.Horizontal };
        add.Children.Add(Ico.Make("plus", 14, K.Accent, 2.0));
        add.Children.Add(K.Lbl("Nova nota", 12, K.Fg).M(7, 0, 0, 0.8));
        var fresh = new Button
        {
            Style = K.Fill, Height = 28, Padding = new Thickness(11, 0, 13, 0), Tag = new CornerRadius(14), Background = K.AccentTint(0x2E),
            BorderBrush = K.AccentTint(0x66), BorderThickness = new Thickness(1), Content = add, ToolTip = "Nova nota (Ctrl+N)", Cursor = Cursors.Hand
        };
        FK.Accessible(fresh, "Nova nota");
        Interaction.Press(fresh);
        fresh.Click += (_, _) => NewNote();

        MenuItem Entry(string text, string icon, Action run)
        {
            var item = new MenuItem { Header = text, Icon = Ico.Make(icon, 14, K.Fg, 1.9) };
            item.Click += (_, _) => run();
            return item;
        }
        _listItem.Click += (_, _) => ToggleList();
        _more.Items.Add(_listItem);
        _more.Items.Add(Entry("Exportar em .txt", "download", Export));
        // Só informa: a dica é a ajuda.
        var help = new MenuItem
        {
            Header = "Atalhos de teclado", Icon = Ico.Make("keyboard", 14, K.Fg, 1.9), StaysOpenOnClick = true,
            ToolTip = "Ctrl+B negrito · Ctrl+I itálico · Ctrl+Shift+X riscado\nCtrl+E código · Ctrl+Shift+L lista · Ctrl+Shift+N numerada\nCtrl+Shift+H título · Ctrl+N nova nota · Ctrl+F buscar\n\nAs notas são salvas sozinhas, só neste PC."
        };
        ToolTipService.SetInitialShowDelay(help, 150); ToolTipService.SetShowDuration(help, 20000);
        _more.Items.Add(help);
        _more.Items.Add(new Separator());
        _more.Items.Add(Entry("Excluir nota", "trash", Delete));
        _more.Opened += (_, _) => SyncMenu();
        _moreBtn = RoundBtn("dots", "Mais opções", () => { _more.PlacementTarget = _moreBtn; _more.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; _more.VerticalOffset = 4; _more.IsOpen = true; }, 28, 18);
        _moreBtn.Content = Ico.Make("dots", 18, K.Fg, 3.2);
        _moreBtn.Background = Brushes.Transparent;

        var bar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        bar.Children.Add(_search);
        bar.Children.Add(_searchBtn.M(0, 0, 8, 0));
        bar.Children.Add(fresh.M(0, 0, 6, 0));
        bar.Children.Add(_moreBtn);
        return bar;
    }

    void SyncMenu()
    {
        int n = Svc.Notes.Items.Count;
        _listItem.Header = _showList ? "Ocultar lista de notas" : "Mostrar lista de notas";
        _listItem.InputGestureText = n == 1 ? "1 nota" : $"{n} notas";
    }

    internal void ToggleList()
    {
        bool show = !_showList;
        if (_searching) Search(false);
        ShowList(show);
    }

    /// <summary>A lupa abre o campo e a lista, que passa a mostrar só o que combina. Fechar deixa a lista como estava.</summary>
    internal void Search(bool on)
    {
        if (on == _searching) return;
        if (on)
        {
            if (_debounce.IsEnabled) { _debounce.Stop(); Persist(); }       // o que acabou de ser escrito também é achado
            _listBefore = _showList;
        }
        _searching = on;
        _search.Text = "";
        _search.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        _searchBtn.Background = on ? K.AccentTint(0x40) : Brushes.Transparent;
        ShowList(on || _listBefore);
        Widened?.Invoke();
        if (on && _shown) { IslandWindow.Instance?.EnableKeyboard(); Root.Dispatcher.BeginInvoke(() => { if (_searching) _search.Focus(); }, DispatcherPriority.Input); }
    }

    /// <summary>As notas em que aparecem todas as palavras procuradas, sem ligar para acento ou maiúscula.</summary>
    internal IEnumerable<Note> Found()
    {
        var words = _searching ? OrbGrammar.Plain(_search.Text).Split(' ', StringSplitOptions.RemoveEmptyEntries) : [];
        // Só emoji ou sinal: não sobra palavra nenhuma, e a busca é pelo que foi escrito mesmo.
        if (_searching && words.Length == 0 && _search.Text.Trim() is { Length: > 0 } sign) return Svc.Notes.Items.Where(n => n.Text.Contains(sign, StringComparison.Ordinal));
        return words.Length == 0 ? Svc.Notes.Items : Svc.Notes.Items.Where(n => OrbGrammar.Plain(n.Text) is var text && words.All(w => text.Contains(w, StringComparison.Ordinal)));
    }
    /// <summary>O campo de busca está aberto: o cabeçalho precisa de mais largura.</summary>
    internal bool Wide => _searching;
    internal event Action? Widened;
    internal string Query { set => _search.Text = value; }
    /// <summary>Para os testes: Enter no fim da primeira linha e uma palavra digitada embaixo. Devolve o tamanho e o peso dela.</summary>
    internal (double Size, FontWeight Weight, double Title) TypeBelowTitle(string word)
    {
        _edit.CaretPosition = ((Paragraph)_edit.Document.Blocks.FirstBlock).ContentEnd;
        LeaveTitle();
        _edit.CaretPosition.InsertTextInRun(word);
        var p = _edit.CaretPosition.Paragraph;
        return (p.FontSize, p.FontWeight, TitleInSight);
    }
    internal void SaveNow() => Persist();
    internal bool ListInSight => _leftHost.Visibility == Visibility.Visible;
    internal double TitleInSight => _edit.Document.Blocks.FirstBlock is Paragraph p ? p.FontSize : 0;

    static Button RoundBtn(string icon, string tip, Action click, double size, double ico, bool solid = false)
    {
        var bg = solid ? (Brush)K.AccentTint(0x40) : K.Raised;
        var b = new Button
        {
            Style = K.Ghost, Width = size, Height = size, Padding = new Thickness(0), Tag = new CornerRadius(size / 2), Background = bg,
            Content = Ico.Make(icon, ico, solid ? K.Accent : K.Fg, 2.0)
        };
        if (tip.Length > 0) b.ToolTip = tip;
        if (tip.Length > 0) FK.Accessible(b, tip);
        Interaction.Press(b);
        b.Click += (_, _) => click();
        return b;
    }

    void UpdatePanelSize()
    {
        double width = Math.Clamp(Math.Round(Root.ActualWidth * 0.3), 150, 200);
        if (Math.Abs(width - _leftHost.Width) < 0.5) return;
        _leftHost.Width = width;
        if (_showList) RefreshList();
    }

    void ShowList(bool show)
    {
        if (_maximized) ToggleMax();
        _showList = show;
        _leftHost.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show) RefreshList();
    }

    void SetSaved(bool saved)
    {
        _savedMark.Visibility = saved ? Visibility.Visible : Visibility.Collapsed;
        _savedText.Text = saved ? "Salvo" : "Salvando…";
        _saved.ToolTip = saved && _cur != null ? "Salvo às " + _cur.Updated.ToString("HH:mm", Pt) : null;
    }

    // ======================================================================= Barra de formatação
    void AddFmt(string id, UIElement icon, string tip, Action run)
    {
        var b = new Button
        {
            Style = K.Ghost, Content = icon, Width = 28, Height = 26, Padding = new Thickness(0), Tag = new CornerRadius(13),
            ToolTip = tip, Background = Brushes.Transparent
        };
        FK.Accessible(b, tip);
        Interaction.Press(b, 0.92);
        b.Click += (_, _) => { run(); _edit.Focus(); SyncFmtState(); };
        _fmtBtns[id] = b;
        _format.Children.Add(b);
    }

    static UIElement TextIcon(string s, double size, FontWeight w, bool italic = false, bool strike = false)
    {
        var t = new TextBlock
        {
            Text = s, FontSize = size, FontWeight = w, Foreground = K.Fg,
            FontFamily = italic ? new FontFamily("Georgia, Times New Roman") : K.Font,
            FontStyle = italic ? FontStyles.Italic : FontStyles.Normal
        };
        if (strike) t.TextDecorations = TextDecorations.Strikethrough;
        return t;
    }

    /// <summary>Acende os botões do que está aplicado no trecho selecionado / onde está o cursor.</summary>
    void SyncFmtState()
    {
        if (_fmtBtns.Count == 0) return;
        var sel = _edit.Selection;
        bool bold = Eq(sel.GetPropertyValue(TextElement.FontWeightProperty), FontWeights.Bold);
        bool italic = Eq(sel.GetPropertyValue(TextElement.FontStyleProperty), FontStyles.Italic);
        bool strike = sel.GetPropertyValue(Inline.TextDecorationsProperty) is TextDecorationCollection td && td.Count > 0;
        bool code = sel.GetPropertyValue(TextElement.FontFamilyProperty) is FontFamily ff && ff.Source == K.Mono.Source;
        var para = sel.Start.Paragraph;
        var list = para?.Parent as ListItem is ListItem li ? li.List : null;
        bool title = para != null && IsTitle(para), heading = !title && para != null && para.FontSize >= HeadingSize - 0.1;
        Set("bold", bold && !heading && !title); Set("italic", italic); Set("strike", strike); Set("code", code);
        Set("list", list != null && list.MarkerStyle != TextMarkerStyle.Decimal);
        Set("number", list != null && list.MarkerStyle == TextMarkerStyle.Decimal);
        Set("heading", heading);

        static bool Eq(object v, object want) => v != DependencyProperty.UnsetValue && Equals(v, want);
        void Set(string id, bool on)
        {
            _fmtBtns[id].Background = on ? K.AccentTint(0x40) : Brushes.Transparent;
            System.Windows.Automation.AutomationProperties.SetItemStatus(_fmtBtns[id], on ? "ativo" : "");
        }
    }

    void ToggleStrike()
    {
        var sel = _edit.Selection;
        bool on = sel.GetPropertyValue(Inline.TextDecorationsProperty) is TextDecorationCollection td && td.Count > 0;
        sel.ApplyPropertyValue(Inline.TextDecorationsProperty, on ? new TextDecorationCollection() : TextDecorations.Strikethrough);
    }

    void ToggleCode()
    {
        var sel = _edit.Selection;
        bool on = sel.GetPropertyValue(TextElement.FontFamilyProperty) is FontFamily ff && ff.Source == K.Mono.Source;
        if (sel.IsEmpty && !on)
        {
            // Sem seleção: o próximo texto digitado já sai como código.
            var run = new Run("", _edit.CaretPosition) { FontFamily = K.Mono, Background = CodeBg, Foreground = K.Hex("#FFE6E6EB") };
            _edit.CaretPosition = run.ContentStart;
            return;
        }
        sel.ApplyPropertyValue(TextElement.FontFamilyProperty, on ? K.Font : K.Mono);
        sel.ApplyPropertyValue(TextElement.BackgroundProperty, on ? null : CodeBg);
        sel.ApplyPropertyValue(TextElement.ForegroundProperty, on ? K.Fg : K.Hex("#FFE6E6EB"));
        sel.ApplyPropertyValue(TextElement.FontSizeProperty, on ? BodySize : BodySize - 0.8);
    }

    void ToggleHeading()
    {
        var sel = _edit.Selection;
        var start = sel.Start.Paragraph; if (start == null) return;
        bool on = !IsTitle(start) && start.FontSize >= HeadingSize - 0.1;
        foreach (var p in ParagraphsIn(sel))
        {
            if (IsTitle(p)) continue;       // a primeira linha já é o título da nota
            p.FontSize = on ? BodySize : HeadingSize;
            p.FontWeight = on ? FontWeights.Normal : FontWeights.Bold;
            p.Margin = on ? new Thickness(0) : new Thickness(0, 4, 0, 2);
            // remove tamanhos/pesos aplicados por trecho, senão o título fica "manchado"
            new TextRange(p.ContentStart, p.ContentEnd).ApplyPropertyValue(TextElement.FontSizeProperty, p.FontSize);
        }
    }

    // ======================================================================= Título
    /// <summary>
    /// A primeira linha aparece como título. Só ao abrir a nota: mexer no texto durante a digitação entraria no Ctrl+Z da pessoa.
    /// </summary>
    static void MakeTitle(FlowDocument doc)
    {
        if (doc.Blocks.FirstBlock is not { } first) return;
        if (first is Paragraph p && new TextRange(p.ContentStart, p.ContentEnd).Text.Length <= LongestTitle)
        {
            p.FontSize = TitleSize; p.FontWeight = FontWeights.Bold;
            if (p.Inlines.Count > 0) new TextRange(p.ContentStart, p.ContentEnd).ApplyPropertyValue(TextElement.FontSizeProperty, TitleSize);
            p.Margin = new Thickness(0, 0, SavedRoom, 6);
        }
        else first.Margin = new Thickness(first.Margin.Left, first.Margin.Top, SavedRoom, first.Margin.Bottom);
    }

    static bool IsTitle(Paragraph p) => p.PreviousBlock == null && p.Parent is FlowDocument && Math.Abs(p.FontSize - TitleSize) < 0.1;

    /// <summary>Enter no título: a linha de baixo nasce como texto comum.</summary>
    void LeaveTitle()
    {
        _edit.BeginChange();
        try
        {
            if (!_edit.Selection.IsEmpty) _edit.Selection.Text = "";
            _edit.CaretPosition = _edit.CaretPosition.InsertParagraphBreak();
            if (_edit.CaretPosition.Paragraph is not { } p || IsTitle(p)) return;
            Plainly(p);
            if (_edit.Document.Blocks.FirstBlock is Paragraph top) (top.FontSize, top.FontWeight, top.Margin) = (TitleSize, FontWeights.Bold, new Thickness(0, 0, SavedRoom, 6));
        }
        finally { _edit.EndChange(); }
        // O que se digita agora herdaria o jeito do título.
        _edit.Selection.ApplyPropertyValue(TextElement.FontSizeProperty, BodySize);
        _edit.Selection.ApplyPropertyValue(TextElement.FontWeightProperty, FontWeights.Normal);
    }

    static void Plainly(Paragraph p)
    {
        (p.FontSize, p.FontWeight, p.Margin) = (BodySize, FontWeights.Normal, new Thickness(0));
        if (p.Inlines.Count == 0) return;
        var all = new TextRange(p.ContentStart, p.ContentEnd);
        all.ApplyPropertyValue(TextElement.FontSizeProperty, BodySize);
        all.ApplyPropertyValue(TextElement.FontWeightProperty, FontWeights.Normal);
    }

    static IEnumerable<Paragraph> ParagraphsIn(TextSelection sel)
    {
        var first = sel.Start.Paragraph; var last = sel.End.Paragraph;
        if (first == null) yield break;
        var seen = new HashSet<Paragraph>();
        for (var pos = sel.Start; pos != null && pos.CompareTo(sel.End) <= 0; pos = pos.GetNextContextPosition(LogicalDirection.Forward))
            if (pos.Paragraph is Paragraph p && seen.Add(p)) yield return p;
        if (last != null && seen.Add(last)) yield return last;
    }

    void OnKeys(object sender, KeyEventArgs e)
    {
        var m = Keyboard.Modifiers;
        bool ctrl = (m & ModifierKeys.Control) != 0, shift = (m & ModifierKeys.Shift) != 0;
        if (e.Key == Key.Enter && m == ModifierKeys.None && _edit.Selection.Start.Paragraph is { } at && IsTitle(at)) { e.Handled = true; LeaveTitle(); SyncFmtState(); return; }
        if (!ctrl) return;
        Action? a = (e.Key, shift) switch
        {
            (Key.X, true) => ToggleStrike,
            (Key.E, false) => ToggleCode,
            (Key.L, true) => () => EditingCommands.ToggleBullets.Execute(null, _edit),
            (Key.N, true) => () => EditingCommands.ToggleNumbering.Execute(null, _edit),
            (Key.H, true) => ToggleHeading,
            (Key.N, false) => NewNote,
            (Key.F, false) => () => Search(true),
            (Key.U, false) => () => { },          // sem sublinhado: não faz parte do visual das notas
            _ => null
        };
        if (a == null) return;
        e.Handled = true; a(); SyncFmtState();
    }

    void ToggleMax()
    {
        _maximized = !_maximized;
        _leftHost.Visibility = _showList && !_maximized ? Visibility.Visible : Visibility.Collapsed;
        FitFooter();
        _maxBtn.Content = Ico.Make(_maximized ? "minimize" : "maximize", 13, K.Fg, 2.0);
        _maxBtn.ToolTip = _maximized ? "Recolher editor" : "Expandir editor";
        _edit.Focus();
    }

    // ======================================================================= Lista de notas
    void RefreshList()
    {
        _list.Children.Clear();
        var found = Found().ToList();
        if (found.Count == 0) _list.Children.Add(K.T("Nenhuma nota encontrada", 12, K.Label).M(11, 8, 0, 0));
        foreach (var n in found)
        {
            var note = n;
            bool sel = note == _cur;
            var s = new StackPanel();
            var title = K.T(note.Title, 12, sel ? K.Fg : K.Dim, true); title.TextTrimming = TextTrimming.CharacterEllipsis;
            s.Children.Add(title);
            s.Children.Add(K.T(note.Updated.ToString("d MMM 'às' HH:mm", Pt), 10, K.Label).M(0, 2, 0, 0));
            var b = new Button
            {
                Style = K.Ghost, Content = s, Background = sel ? K.Raised : Brushes.Transparent, Tag = new CornerRadius(12),
                Padding = new Thickness(11, 8, 11, 8), Margin = new Thickness(0, 0, 0, 3), HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            s.Width = _leftHost.Width - 22;
            FK.Accessible(b, note.Title);
            Interaction.Press(b, 0.98);
            // A lista fica aberta ao lado do editor: escolher outra nota não exige reabrir.
            b.Click += (_, _) => Open(note);
            _list.Children.Add(b);
        }
    }

    // ======================================================================= Dados
    void Open(Note n)
    {
        if (_debounce.IsEnabled) { _debounce.Stop(); Persist(); }
        _cur = n; _loading = true;
        var doc = NewDoc();
        bool ok = false;
        // XAML que o editor não grava (um backup de outra pessoa) não é carregado: fica só o texto.
        if (!string.IsNullOrEmpty(n.Rich) && NoteXaml.Safe(n.Rich))
        {
            try
            {
                var r = new TextRange(doc.ContentStart, doc.ContentEnd);
                using var ms = new MemoryStream(Encoding.UTF8.GetBytes(n.Rich));
                r.Load(ms, DataFormats.Xaml); ok = true;
            }
            catch (Exception e) { Log.Write(e); }
        }
        if (!ok)
        {
            doc.Blocks.Clear();
            foreach (var line in (n.Text ?? "").Replace("\r", "").Split('\n')) doc.Blocks.Add(new Paragraph(new Run(line)));
        }
        MakeTitle(doc);
        _edit.Document = doc;
        _loading = false;
        SyncHint(); SetSaved(true); SyncFmtState();
        if (_showList) RefreshList();
    }

    FlowDocument NewDoc()
    {
        var d = new FlowDocument { PagePadding = new Thickness(0), FontFamily = K.Font, FontSize = BodySize, Foreground = K.Fg, LineHeight = 19 };
        d.Resources.Add(typeof(Paragraph), new Style(typeof(Paragraph)) { Setters = { new Setter(Block.MarginProperty, new Thickness(0)) } });
        d.Resources.Add(typeof(List), new Style(typeof(List))
        {
            Setters = { new Setter(Block.MarginProperty, new Thickness(0)), new Setter(List.PaddingProperty, new Thickness(18, 0, 0, 0)), new Setter(List.MarkerOffsetProperty, 8.0) }
        });
        return d;
    }

    void Persist()
    {
        if (_cur == null) return;
        var r = new TextRange(_edit.Document.ContentStart, _edit.Document.ContentEnd);
        _cur.Text = r.Text.TrimEnd('\r', '\n');
        try
        {
            using var ms = new MemoryStream();
            r.Save(ms, DataFormats.Xaml);
            _cur.Rich = Encoding.UTF8.GetString(ms.ToArray());
        }
        catch (Exception e) { Log.Write(e); }
        _cur.Updated = DateTime.Now;
        // a nota editada sobe para o topo
        var items = Svc.Notes.Items;
        if (items.IndexOf(_cur) > 0) { items.Remove(_cur); items.Insert(0, _cur); }
        Svc.Notes.Save();
        SetSaved(true);
        if (_showList) RefreshList();
    }

    void SyncHint()
    {
        var d = _edit.Document;
        bool empty = d.Blocks.Count == 0 || d.Blocks.Count == 1 && d.Blocks.FirstBlock is Paragraph p && p.Inlines.Count == 0
                     || new TextRange(d.ContentStart, d.ContentEnd).Text.Trim().Length == 0 && !d.Blocks.OfType<List>().Any();
        _hint.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        if (empty) _hint.FontSize = d.Blocks.FirstBlock is Paragraph top && IsTitle(top) ? TitleSize : BodySize;
    }

    /// <summary>Nova nota com o cursor no editor (botão "Nova nota" e captura rápida por atalho global).</summary>
    public void NewNote()
    {
        if (_debounce.IsEnabled) { _debounce.Stop(); Persist(); }
        Search(false);
        // não empilha notas vazias: reaproveita a vazia que já está no topo
        var top = Svc.Notes.Items.FirstOrDefault();
        var n = top != null && string.IsNullOrWhiteSpace(top.Text) && top == _cur ? top : Svc.Notes.Add();
        Open(n);
        Root.Dispatcher.BeginInvoke(() =>
        {
            if (!_shown || !_edit.IsVisible) return;
            _edit.Focus(); Keyboard.Focus(_edit);
        }, DispatcherPriority.Input);
    }

    internal void Delete()
    {
        if (_cur == null) return;
        if (_debounce.IsEnabled) { _debounce.Stop(); Persist(); }       // o que acabou de ser escrito volta junto no Desfazer
        Svc.Notes.Remove(_cur); _cur = null;
        if (Svc.Notes.Items.Count == 0) Svc.Notes.Add();
        Open(Svc.Notes.Items[0]);
        bool offered = _undoBar.Visibility == Visibility.Visible;
        SyncUndo();
        if (!offered && _undoBar.Visibility == Visibility.Visible && Settings.Current.Animations) Motion.FadeIn(_undoBar, 0, 6);
    }

    internal void Undo()
    {
        if (_debounce.IsEnabled) { _debounce.Stop(); Persist(); }
        bool keys = _undoBtn.IsKeyboardFocused;
        if (Svc.Notes.Restore() is { } back) Open(back);
        SyncUndo();
        if (keys && !Offering) _edit.Focus();       // o botão some: o teclado não fica no vazio
    }

    internal bool Offering => _undoBar.Visibility == Visibility.Visible;
    internal string Reading => new TextRange(_edit.Document.ContentStart, _edit.Document.ContentEnd).Text.Trim();
    internal bool FormatInSight => _formatBar.Visibility == Visibility.Visible;

    /// <summary>Só para as fotos: três notas de exemplo e a busca aberta. Nada é gravado.</summary>
    internal void ShowSearch()
    {
        if (!Settings.Ephemeral) return;
        foreach (string text in new[] { "Lista de compras\nCafé e pão", "Atalhos úteis\nCtrl+F busca", "Ideias para a ilha\nRefinar a animação do Mini Orb\nTestar o mixer com fones Bluetooth" }) Svc.Notes.Add().Text = text;
        Open(Svc.Notes.Items[0]);
        Search(true);
        Query = "ilh";
    }

    /// <summary>Só para as fotos: uma nota de exemplo apagada. Nada é gravado.</summary>
    internal void ShowUndo()
    {
        if (!Settings.Ephemeral) return;
        var sample = Svc.Notes.Add();
        sample.Text = "Lista de compras";
        Open(sample);
        Delete();
    }

    /// <summary>O tempo do Desfazer acabou.</summary>
    void LetGo() { Svc.Notes.Forget(); SyncUndo(); }

    void SyncUndo()
    {
        int gone = Svc.Notes.Gone;
        _undoTimer.Stop();
        _undoText.Text = gone > 1 ? $"{gone} notas apagadas" : "Nota apagada";
        _undoBar.Visibility = gone > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (gone > 0 && _shown) _undoTimer.Start();
        FitFooter();
    }

    /// <summary>Sem largura para os dois, a barra de formatação cede o lugar enquanto o Desfazer está à vista.</summary>
    void FitFooter()
    {
        bool room = true;
        if (Offering && _footer.ActualWidth > 0)
        {
            var any = new Size(double.PositiveInfinity, double.PositiveInfinity);
            _undoBar.Measure(any); _format.Measure(any);
            room = _footer.ActualWidth - _maxBtn.Width >= _format.DesiredSize.Width + 6 + _undoBar.DesiredSize.Width + 8;
        }
        _formatBar.Visibility = _maximized || !room ? Visibility.Hidden : Visibility.Visible;
    }

    void Export()
    {
        if (_cur == null) return;
        if (_debounce.IsEnabled) { _debounce.Stop(); Persist(); }
        try
        {
            string safe = string.Concat(_cur.Title.Take(40).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
            if (safe.Length == 0) safe = "Nota";
            var dir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var file = Path.Combine(dir, $"{safe}.txt");
            for (int i = 2; File.Exists(file); i++) file = Path.Combine(dir, $"{safe} ({i}).txt");
            File.WriteAllText(file, PlainWithMarkers(), new UTF8Encoding(true));
            Process.Start(new ProcessStartInfo(Native.Explorer, $"/select,\"{file}\"") { UseShellExecute = true });
        }
        catch (Exception e) { Log.Write(e); }
    }

    /// <summary>Texto da nota com marcadores de lista ("• " e "1. ") para o arquivo exportado.</summary>
    string PlainWithMarkers()
    {
        var sb = new StringBuilder();
        void Blocks(IEnumerable<Block> blocks, int depth)
        {
            foreach (var b in blocks)
            {
                if (b is Paragraph p) sb.AppendLine(new TextRange(p.ContentStart, p.ContentEnd).Text);
                else if (b is List l)
                {
                    int i = 1;
                    foreach (var li in l.ListItems)
                    {
                        string mk = l.MarkerStyle == TextMarkerStyle.Decimal ? $"{i++}. " : "• ";
                        bool first = true;
                        foreach (var inner in li.Blocks)
                        {
                            if (inner is Paragraph ip) { sb.Append(new string(' ', depth * 2)).Append(first ? mk : "  ").AppendLine(new TextRange(ip.ContentStart, ip.ContentEnd).Text); first = false; }
                            else Blocks(new[] { inner }, depth + 1);
                        }
                    }
                }
                else if (b is Section s) Blocks(s.Blocks, depth);
            }
        }
        Blocks(_edit.Document.Blocks, 0);
        return sb.ToString().TrimEnd();
    }
}
