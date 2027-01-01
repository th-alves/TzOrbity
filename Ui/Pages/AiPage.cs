using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Media.Animation;

namespace TzOrbity;

/// <summary>
/// Agentes de IA: cada agente com o seu ícone grande, a luz dele e a órbita enquanto trabalha (<see cref="AgentOrb"/>). Embaixo, uma
/// barra com o projeto, a tarefa e o tempo do agente escolhido; ela cresce para mostrar os detalhes, ou para autorizar um pedido.
/// </summary>
public sealed class AiPage : PollingPage
{
    /// <summary>Têm lugar fixo, mesmo fechados. Os outros só aparecem enquanto estão abertos.</summary>
    static readonly string[] Main = { "claude", "codex", "opencode" };
    const double BarRest = 30, Narrow = 92, Above = 26;

    readonly AyaHeader _header;
    readonly StackPanel _empty, _off;
    readonly Grid _body = new();
    readonly Grid _stage = new();
    readonly ScrollViewer _wide;
    readonly ActivityBar _bar;
    readonly Dictionary<string, AgentCell> _cells = new();
    readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromMilliseconds(500) };   // tempo decorrido e a troca suave de estado
    string _pick = "", _laid = "";
    /// <summary>O agente que deve aparecer escolhido na próxima vez (o toque na mini ilha).</summary>
    internal static string Wanted = "";

    public AiPage()
    {
        Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Root.RowDefinitions.Add(new RowDefinition { Height = K.GL("*") });
        _header = new AyaHeader("", AyaKit.TitleLeft(Brand.Sparkle(14, K.Fg), "Agentes de IA"));
        Root.Children.Add(_header.M(4, 0, 4, 0));
        _empty = AyaKit.EmptyState(Brand.Sparkle(28, K.Dim), "Nenhum agente detectado",
            "Abra o Claude, o Codex ou o Cursor para acompanhar o status aqui.");
        _off = AyaKit.EmptyState(Brand.Sparkle(28, K.Faint), "Agentes desativados",
            "A seção Agentes de IA está desligada nas Configurações.");
        // Rola de lado só quando há mais agentes abertos do que cabem.
        _wide = new ScrollViewer
        {
            Content = _stage, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false, Margin = new Thickness(0, -Above, 0, BarRest + 6)
        };
        // A luz dos agentes sobe um pouco por trás do cabeçalho, em vez de ser cortada numa linha reta.
        _stage.Margin = new Thickness(0, Above, 0, 0);
        Panel.SetZIndex(_header, 1);
        _wide.PreviewMouseWheel += (_, e) =>
        {
            if (_wide.ScrollableWidth <= 0) return;
            e.Handled = true;
            _wide.ScrollToHorizontalOffset(_wide.HorizontalOffset - e.Delta * .6);
        };
        _bar = new ActivityBar(BarRest, _wide);
        _body.Children.Add(_wide);
        _body.Children.Add(_bar);
        var host = new Grid();
        host.Children.Add(_body);
        host.Children.Add(_empty);
        host.Children.Add(_off);
        Root.Children.Add(host.At(row: 1));
        Root.SizeChanged += (_, e) => { _header.ShowDate(e.NewSize.Width >= 440); Fit(); };
        _t.Tick += (_, _) => { foreach (var cell in _cells.Values) cell.Tick(); _bar.Tick(); };
    }

    public override IEnumerable<FrameworkElement> RevealTargets => _body.Visibility == Visibility.Visible
        ? new FrameworkElement[] { _header }.Concat(_stage.Children.OfType<AgentCell>().Take(4)).Append(_bar)
        : new FrameworkElement[] { _header, _empty.Visibility == Visibility.Visible ? _empty : _off };

    protected override void StartPolling()
    {
        _header.Start();
        Svc.Agents.Changed += Rebuild;
        Settings.ChangedKind += OnSettings;
        if (Wanted.Length > 0) { _pick = Wanted; Wanted = ""; }
        Rebuild();
        _t.Start();
        Approvals.Dock(OnApproval);
    }

    protected override void StopPolling()
    {
        Approvals.Undock(OnApproval);
        _header.Stop();
        _t.Stop();
        Svc.Agents.Changed -= Rebuild;
        Settings.ChangedKind -= OnSettings;
        foreach (var cell in _cells.Values) cell.Rest();
        _bar.Close();
        _pick = "";
    }

    void OnSettings(SettingsChange kind) => Rebuild();

    static bool Lively => MotionOn && !Eco.Active && !Game.QuietAnimations;

    void OnApproval(ApprovalPanel? panel)
    {
        _bar.Authorize(panel, Lively);
        if (panel != null && Polling) Rebuild();
    }

    /// <summary>Folha de conferência: o pedido na barra, sem a fila de verdade.</summary>
    internal void ShotApproval(ApprovalRequest request) => _bar.Authorize(new ApprovalPanel(request, DateTime.UtcNow, 0, (_, _) => { }, fill: true), false);
    internal void ShotNoApproval() => _bar.Authorize(null, false);
    internal void ShotDetails() { _bar.Toggle(false); }
    internal void ShotPick(string id) { _pick = id; Rebuild(); }
    internal AgentOrb? OrbOf(string id) => _cells.GetValueOrDefault(id)?.Orb;
    internal IEnumerable<string> Order => _stage.Children.OfType<AgentCell>().Select(c => c.Id);
    internal string BarText => _bar.Says;
    internal ApprovalPanel? Asking => _bar.Panel;

    internal static (string Text, Brush Ink) Label(AgentState s) => s switch
    {
        AgentState.Working => ("Em execução", K.Green),
        AgentState.NeedsInput => ("Aguardando você", K.Orange),
        AgentState.Done => ("Concluído", K.Sky),
        AgentState.Idle => ("Disponível", K.Dim),
        AgentState.Unavailable => ("Indisponível", K.Red),
        _ => ("Offline", K.Faint)
    };

    internal static string Label(AgentPhase p) => p switch
    {
        AgentPhase.Running => "Em execução",
        AgentPhase.Waiting => "Revisar",
        AgentPhase.Analyzing => "Analisando",
        AgentPhase.Finishing => "Finalizando",
        AgentPhase.Done => "Concluído",
        AgentPhase.Available => "Disponível",
        AgentPhase.Error => "Erro",
        _ => "Offline"
    };

    /// <summary>Quem aparece, e em que ordem: os três fixos e depois quem mais estiver aberto. Não muda com o estado, para ninguém pular de lugar.</summary>
    internal static List<AgentStatus> Cast(IReadOnlyList<AgentStatus> all) =>
        Main.Select(id => all.FirstOrDefault(a => a.Id == id)).OfType<AgentStatus>()
            .Concat(all.Where(a => !Main.Contains(a.Id) && a.State != AgentState.Offline)).ToList();

    /// <summary>De quem a barra fala: quem a pessoa escolheu; sem escolha, quem pede, quem trabalha, quem acabou e quem está aberto.</summary>
    internal static AgentStatus? Speaker(IReadOnlyList<AgentStatus> cast, string pick) => cast.FirstOrDefault(a => a.Id == pick)
        ?? cast.FirstOrDefault(a => a.State == AgentState.NeedsInput) ?? cast.FirstOrDefault(a => a.State == AgentState.Working)
        ?? cast.FirstOrDefault(a => a.State == AgentState.Done) ?? cast.FirstOrDefault(a => a.State != AgentState.Offline) ?? cast.FirstOrDefault();

    /// <summary>A mensagem sem o projeto no fim, que a barra já mostra ao lado.</summary>
    internal static string Task(AgentStatus a)
    {
        string text = a.State == AgentState.Idle && a.Message is "Aberto" or "" ? "Pronto para receber tarefas" : a.Message;
        if (a.State == AgentState.Offline && a.Message.Length == 0) text = "Não está em execução";
        if (a.Detail is { Project.Length: > 0 } d && text.EndsWith(" · " + d.Project, StringComparison.Ordinal)) text = text[..^(d.Project.Length + 3)];
        return text;
    }

    /// <summary>02:14, ou 1:02:14 depois de uma hora.</summary>
    internal static string Clock(TimeSpan t) => t < TimeSpan.Zero ? "00:00" : t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";

    void Rebuild()
    {
        bool on = Settings.Current.IsOn("ai");
        var cast = on ? Cast(Svc.Agents.Statuses) : new List<AgentStatus>();
        _off.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        _empty.Visibility = on && cast.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _body.Visibility = cast.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        string laid = string.Join('|', cast.Select(a => a.Id));
        if (laid != _laid)
        {
            _laid = laid;
            foreach (var id in _cells.Keys.Where(k => cast.All(a => a.Id != k)).ToList()) { _cells[id].Rest(); _cells.Remove(id); }
            _stage.Children.Clear(); _stage.ColumnDefinitions.Clear();
            for (int i = 0; i < cast.Count; i++)
            {
                _stage.ColumnDefinitions.Add(new ColumnDefinition());
                if (!_cells.TryGetValue(cast[i].Id, out var cell)) _cells[cast[i].Id] = cell = new AgentCell(cast[i], Pick);
                _stage.Children.Add(cell.At(col: i));
                if (i > 0) _stage.Children.Add(Divider().At(col: i));
            }
            Fit();
        }
        if (cast.Count == 0) return;
        var speaker = Speaker(cast, _bar.Panel?.Agent ?? _pick)!;
        foreach (var a in cast) _cells[a.Id].Update(a, a == speaker, Polling && Lively);
        _bar.Show(speaker, _cells[speaker.Id].Orb.Ink, Polling && Lively);
    }

    void Fit()
    {
        double wide = Root.ActualWidth;
        int n = _stage.ColumnDefinitions.Count;
        bool rolls = n > 0 && wide > 0 && wide / n < Narrow;
        _wide.HorizontalScrollBarVisibility = rolls ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled;
        _stage.Width = rolls ? n * Narrow : double.NaN;
    }

    static Border Divider()
    {
        var fade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        foreach (var (at, a) in new[] { (0.0, (byte)0), (.22, (byte)0x26), (.78, (byte)0x26), (1.0, (byte)0) }) fade.GradientStops.Add(new GradientStop(Color.FromArgb(a, 255, 255, 255), at));
        fade.Freeze();
        return new Border { Width = 1, Background = fade, HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false };
    }

    void Pick(string id)
    {
        _pick = id;
        Rebuild();
    }

    /// <summary>Um agente: o ícone com a órbita, o nome e o estado.</summary>
    sealed class AgentCell : Grid
    {
        readonly AgentSign _sign = new();
        readonly TextBlock _name = K.T("", 15, K.Fg, true), _state = K.T("", 12.5, K.Dim);
        AgentStatus _status;
        AgentPhase _shown = AgentPhase.Offline;
        DateTime _since;
        bool _live, _picked, _first = true;
        double _scale = 1;

        public string Id { get; }
        public AgentOrb Orb { get; }

        public AgentCell(AgentStatus a, Action<string> pick)
        {
            _status = a; Id = a.Id;
            Orb = new AgentOrb(a.Name, a.Letter, a.ColorHex);
            Background = Brushes.Transparent; Cursor = Cursors.Hand;
            foreach (var h in new[] { "*", "auto", "auto" }) RowDefinitions.Add(new RowDefinition { Height = K.GL(h) });
            Children.Add(Orb);
            _name.HorizontalAlignment = HorizontalAlignment.Center;
            _name.IsHitTestVisible = false;
            Children.Add(_name.At(row: 1));
            var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 3), IsHitTestVisible = false };
            line.Children.Add(_sign);
            line.Children.Add(_state.M(7, 0, 0, 0));
            Children.Add(line.At(row: 2));
            FK.Focusable(this, a.Name);
            MouseEnter += (_, _) => { if (_live) Orb.Hover(true); };
            MouseLeave += (_, _) => Orb.Hover(false);
            MouseLeftButtonUp += (_, e) => { e.Handled = true; pick(Id); };
            KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; pick(Id); } };
            Orb.Landed += Advance;
            SizeChanged += (_, e) =>
            {
                // A ilha tem tamanho livre: os textos acompanham o ícone, sem encolher a ponto de não se ler.
                _scale = Math.Clamp(Math.Min(e.NewSize.Height / 142, e.NewSize.Width / 150), .8, 1.35);
                _name.FontSize = 15 * _scale; _state.FontSize = 12.5 * _scale;
                Paint();
            };
        }

        public void Rest()
        {
            _live = false;
            Orb.Hover(false);
            Orb.Set(_shown, _picked, false);
            _sign.Set(_shown, SignInk, false, _scale);
        }

        public void Update(AgentStatus a, bool picked, bool live)
        {
            _status = a; _picked = picked; _live = live;
            _name.Text = a.Name;
            Advance();
        }

        // Entre "analisando" e "executando" a sessão alterna a cada ferramenta: o estado fica um mínimo antes de trocar.
        // Ao terminar, espera o cometa completar a última volta.
        void Advance()
        {
            var now = DateTime.UtcNow;
            var next = _status.Phase;
            bool busy = _shown is AgentPhase.Running or AgentPhase.Analyzing;
            bool ends = !_first && _live && busy && (next == AgentPhase.Done || next == AgentPhase.Available && !_status.Message.StartsWith("Interrompido", StringComparison.Ordinal));
            if (Orb.Closing && next is AgentPhase.Done or AgentPhase.Available) next = AgentPhase.Finishing;
            else if (ends) next = AgentPhase.Finishing;
            if (!_first && busy && next is AgentPhase.Running or AgentPhase.Analyzing && next != _shown && now - _since < TimeSpan.FromSeconds(1.5)) next = _shown;
            if (_first || next != _shown) { _shown = next; _since = now; }
            _first = false;
            Paint(ends);
        }

        public void Tick()
        {
            if (_shown != _status.Phase) Advance();
        }

        Color SignInk => _shown switch
        {
            AgentPhase.Running or AgentPhase.Analyzing or AgentPhase.Finishing => Orb.Ink,
            AgentPhase.Available => Color.FromRgb(0x3D, 0xF0, 0x7F),
            _ => AgentFx.Ink(_shown, Orb.Ink)
        };

        void Paint(bool ends = false)
        {
            // Já na última volta, redesenhar não a recomeça nem a interrompe.
            if (!(Orb.Closing && _shown == AgentPhase.Finishing)) Orb.Set(_shown, _picked, _live, ends);
            var ink = SignInk;
            _sign.Set(_shown, ink, _live, _scale);
            _state.Text = Label(_shown);
            _state.Foreground = _shown is AgentPhase.Available or AgentPhase.Offline ? K.Dim : new SolidColorBrush(ink);
            _name.Opacity = _state.Opacity = _shown == AgentPhase.Offline ? .6 : 1;
            AutomationProperties.SetName(this, $"{_status.Name}: {Label(_shown)}. {_status.Message}");
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
    }

    /// <summary>
    /// A barra de baixo. Em repouso é uma linha: projeto, tarefa e tempo. Tocada, cresce por cima dos ícones com os detalhes do pedido;
    /// quando um agente pede permissão, cresce sozinha e vira a central de autorização.
    /// </summary>
    sealed class ActivityBar : Border
    {
        static readonly Brush Back = new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x12)), Rim = new SolidColorBrush(Color.FromArgb(0x24, 255, 255, 255));
        static readonly Color Amber = Color.FromRgb(0xFF, 0xC8, 0x6B);

        readonly double _rest;
        readonly FrameworkElement _behind;
        readonly Grid _all = K.Rows("auto", "*"), _line = K.Cols("auto", "auto", "auto", "*", "auto", "auto", "auto", "auto");
        readonly System.Windows.Shapes.Path _prompt = new()
        {
            Data = Geometry.Parse("M 0,0 L 5.2,4.6 L 0,9.2 M 7.4,9.6 L 14,9.6"), StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, VerticalAlignment = VerticalAlignment.Center
        };
        readonly TextBlock _project = K.T("", 13, K.Fg, true), _task = K.T("", 12.5, new SolidColorBrush(Color.FromRgb(0xD6, 0xD6, 0xDC))), _time = K.Num("", 12.5, K.Dim);
        readonly FrameworkElement _watch = Ico.Make("timer", 15, K.Dim, 1.8);
        readonly Border _review;
        readonly TextBlock _reviewText = K.T("Revisar no agente", 11.5, Brushes.Black, true);
        readonly FrameworkElement _chevron = Ico.Make("chevron-right", 14, K.Dim, 2);
        readonly StackPanel _detail = new() { Margin = new Thickness(2, 4, 6, 8) };
        readonly ScrollViewer _sheet;
        AgentStatus? _status;
        TextBlock? _elapsed;
        bool _open;
        string _built = "";
        int _move;

        public ApprovalPanel? Panel { get; private set; }
        internal string Says => $"{_project.Text} | {_task.Text} | {(_time.Visibility == Visibility.Visible ? _time.Text : "")}";

        public ActivityBar(double rest, FrameworkElement behind)
        {
            _rest = rest; _behind = behind;
            Height = rest; VerticalAlignment = VerticalAlignment.Bottom; Margin = new Thickness(2, 0, 2, 0);
            CornerRadius = new CornerRadius(12); Background = Back; BorderBrush = Rim; BorderThickness = new Thickness(1); Padding = new Thickness(13, 0, 10, 0);
            ClipToBounds = true;
            _line.Height = rest - 2; _line.Background = Brushes.Transparent; _line.Cursor = Cursors.Hand;
            _project.MaxWidth = 190;
            _line.Children.Add(_prompt);
            _line.Children.Add(_project.M(11, 0, 0, 0).At(col: 1));
            _line.Children.Add(new Border { Width = 1, Height = 13, Background = new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255)), Margin = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center }.At(col: 2));
            _line.Children.Add(_task.At(col: 3));
            _review = new Border
            {
                Background = new SolidColorBrush(Amber), CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 2, 10, 3), Margin = new Thickness(8, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, Child = _reviewText, Visibility = Visibility.Collapsed
            };
            FK.Focusable(_review, "Revisar no agente");
            async void Review()
            {
                if (_status is { } a && !await AppJump.OpenAgentAsync(a.Id)) _reviewText.Text = "Janela não encontrada";
            }
            _review.MouseLeftButtonUp += (_, e) => { e.Handled = true; Review(); };
            _review.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; Review(); } };
            _line.Children.Add(_review.At(col: 4));
            _watch.VerticalAlignment = VerticalAlignment.Center;
            _line.Children.Add(_watch.M(10, 0, 0, 0).At(col: 5));
            _line.Children.Add(_time.M(7, 0, 0, 0).At(col: 6));
            _chevron.RenderTransformOrigin = new Point(.5, .5);
            _chevron.VerticalAlignment = VerticalAlignment.Center;
            _line.Children.Add(_chevron.M(12, 0, 2, 0).At(col: 7));
            FK.Focusable(_line, "Detalhes do agente");
            _line.MouseLeftButtonUp += (_, e) => { e.Handled = true; Toggle(MotionOn); };
            _line.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space && e.OriginalSource == _line) { e.Handled = true; if (!e.IsRepeat) Toggle(MotionOn); } };
            _sheet = (ScrollViewer)K.Scroll(_detail);
            _sheet.Visibility = Visibility.Collapsed;
            _all.Children.Add(_line);
            _all.Children.Add(_sheet.At(row: 1));
            Child = _all;
        }

        double Full => Math.Max(_rest, (Parent as FrameworkElement)?.ActualHeight ?? _rest);

        protected override void OnVisualParentChanged(DependencyObject oldParent)
        {
            base.OnVisualParentChanged(oldParent);
            if (oldParent is FrameworkElement before) before.SizeChanged -= OnRoom;
            if (Parent is FrameworkElement now) now.SizeChanged += OnRoom;
        }
        void OnRoom(object sender, SizeChangedEventArgs e) { if (_open || Panel != null) { BeginAnimation(HeightProperty, null); Height = Full; } }

        public void Show(AgentStatus a, Color ink, bool live)
        {
            if (_status?.Id != a.Id) { _built = ""; _reviewText.Text = "Revisar no agente"; }
            _status = a;
            var brush = new SolidColorBrush(a.State == AgentState.Offline ? Colors.Gray : ink);
            _prompt.Stroke = brush;
            _project.Text = a.Detail is { Project.Length: > 0 } d ? d.Project : a.Name;
            _task.Text = AiPage.Task(a);
            _task.ToolTip = _task.Text.Length > 0 ? _task.Text : null;
            bool asks = a.State == AgentState.NeedsInput;
            _review.Visibility = asks ? Visibility.Visible : Visibility.Collapsed;
            if (!asks) _reviewText.Text = "Revisar no agente";
            BorderBrush = asks || Panel != null ? new SolidColorBrush(Amber with { A = 0xA0 }) : Rim;
            AutomationProperties.SetName(_line, $"{a.Name}: {_project.Text}. {_task.Text}. Detalhes");
            Tick();
            if (_open) Detail();
        }

        /// <summary>O tempo do pedido: corre enquanto ele trabalha e para no último passo.</summary>
        public void Tick()
        {
            bool runs = _status?.State is AgentState.Working or AgentState.NeedsInput;
            string text = _status?.Detail is { Started: { } from } d ? AiPage.Clock((runs ? DateTime.UtcNow : d.Last ?? from) - from) : "";
            if (_time.Text != text) _time.Text = text;
            // Na ilha estreita, com um pedido esperando, o que importa é a frase e o botão.
            _time.Visibility = _watch.Visibility = text.Length > 0 && !(_review.Visibility == Visibility.Visible && ActualWidth < 500) ? Visibility.Visible : Visibility.Collapsed;
            if (_elapsed != null && runs && text.Length > 0) _elapsed.Text = text;
        }

        public void Toggle(bool animate)
        {
            if (Panel != null) return;
            _open = !_open;
            if (_open) Detail();
            Grow(animate);
        }

        public void Close()
        {
            if (!_open) return;
            _open = false;
            Grow(false);
        }

        /// <summary>Um pedido de permissão tomou a barra (null = foi respondido, venceu ou saiu daqui).</summary>
        public void Authorize(ApprovalPanel? panel, bool animate)
        {
            if (Panel == panel) return;
            if (Panel != null) _all.Children.Remove(Panel);
            bool grown = Panel != null || _open;
            Panel = panel;
            if (panel != null)
            {
                panel.Margin = new Thickness(-1, 8, 1, 8);
                _all.Children.Add(panel.At(row: 0, rowSpan: 2));
            }
            _line.Visibility = panel != null ? Visibility.Collapsed : Visibility.Visible;
            BorderBrush = panel != null || _status?.State == AgentState.NeedsInput ? new SolidColorBrush(Amber with { A = 0xA0 }) : Rim;
            Grow(animate && !(grown && panel != null));
        }

        void Grow(bool animate)
        {
            bool tall = _open || Panel != null;
            _sheet.Visibility = _open && Panel == null ? Visibility.Visible : Visibility.Collapsed;
            _chevron.RenderTransform = new RotateTransform(_open ? 90 : 0);
            double from = ActualHeight, to = tall ? Full : _rest;
            // Crescida, ela cobre os ícones: eles param de receber o mouse e de aparecer por trás.
            _behind.IsHitTestVisible = !tall;
            int move = ++_move;
            BeginAnimation(HeightProperty, null); _behind.BeginAnimation(OpacityProperty, null);
            double seen = _behind.Opacity;
            Height = to; _behind.Opacity = tall ? 0 : 1;
            _behind.Visibility = tall && !animate ? Visibility.Hidden : Visibility.Visible;
            if (!animate || from <= 0 || Math.Abs(from - to) < 1) { Panel?.Rearm(); if (tall) _behind.Visibility = Visibility.Hidden; return; }
            var time = TimeSpan.FromMilliseconds(280);
            var grow = new DoubleAnimation(from, to, time) { EasingFunction = new CubicEase(), FillBehavior = FillBehavior.Stop };
            // O botão só vale depois que tudo parou no lugar.
            grow.Completed += (_, _) => { if (move != _move) return; Panel?.Rearm(); if (tall) _behind.Visibility = Visibility.Hidden; };
            BeginAnimation(HeightProperty, grow);
            _behind.BeginAnimation(OpacityProperty, new DoubleAnimation(seen, tall ? 0 : 1, time) { FillBehavior = FillBehavior.Stop });
        }

        static string Count(long n) => n >= 1_000_000 ? $"{n / 1e6:0.0} mi" : n >= 1000 ? $"{n / 1e3:0.0} mil" : n.ToString();

        void Detail()
        {
            if (_status is not { } a) return;
            var d = a.Detail;
            string key = $"{a.Id}|{a.State}|{a.Note}|{a.Progress}|{a.UsageSession}|{a.UsageWeekly}|{d?.Key}";
            if (key == _built) return;
            _built = key; _elapsed = null;
            _detail.Children.Clear();

            var label = K.T(a.State == AgentState.NeedsInput ? "Revisar no agente" : "Abrir agente", 12, K.Fg, true);
            var open = new Border
            {
                Background = K.CardStrong, CornerRadius = new CornerRadius(13), Padding = new Thickness(14, 5, 14, 6), Margin = new Thickness(0, 0, 0, 8),
                HorizontalAlignment = HorizontalAlignment.Left, Cursor = Cursors.Hand, Focusable = true, Child = label
            };
            async void Open() { if (!await AppJump.OpenAgentAsync(a.Id)) label.Text = "Janela não encontrada"; }
            open.MouseLeftButtonUp += (_, e) => { e.Handled = true; Open(); };
            open.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; Open(); } };
            AutomationProperties.SetName(open, "Abrir " + a.Name);
            _detail.Children.Add(open);

            var facts = new WrapPanel();
            TextBlock Fact(string caption, string value)
            {
                var s = new StackPanel { Margin = new Thickness(0, 0, 18, 6) };
                s.Children.Add(K.T(caption, 10, K.Faint));
                var v = K.T(value, 12, K.Fg);
                s.Children.Add(v);
                facts.Children.Add(s);
                return v;
            }
            if (d != null)
            {
                if (d.Project.Length > 0) Fact("Projeto", d.Project);
                if (d.Branch.Length > 0) Fact("Branch", d.Branch);
                if (d.Started is { } from)
                {
                    bool running = a.State is AgentState.Working or AgentState.NeedsInput;
                    var until = running ? DateTime.UtcNow : d.Last ?? from;
                    var v = Fact(running ? "Executando há" : "Duração", AiPage.Clock(until - from));
                    if (running) _elapsed = v;
                }
                // Sem o começo do pedido, a soma é só do trecho lido.
                if (d.Tokens > 0) Fact("Tokens neste pedido", (d.Started == null ? "ao menos " : "") + Count(d.Tokens));
            }
            if (a.Progress is { } p) Fact("Progresso", $"{Math.Clamp(p, 0, 100):0}%");
            if (a.UsageSession is { } us) Fact("Uso da sessão", $"{us:0}%");
            if (a.UsageWeekly is { } uw) Fact("Uso da semana", $"{uw:0}%");
            if (facts.Children.Count > 0) _detail.Children.Add(facts);

            void Section(string caption) => _detail.Children.Add(K.T(caption, 10, K.Faint).M(0, 4, 0, 2));
            if (d is { Files.Count: > 0 })
            {
                Section($"Arquivos modificados ({d.Files.Count})");
                var files = K.T(string.Join("  ·  ", d.Files.TakeLast(5)) + (d.Files.Count > 5 ? "  …" : ""), 12, K.Dim);
                files.TextWrapping = TextWrapping.Wrap;
                _detail.Children.Add(files);
            }
            if (d is { Steps.Count: > 0 })
            {
                Section("Últimas ações");
                foreach (var step in d.Steps.TakeLast(4).Reverse())
                {
                    var row = K.Cols("42", "*");
                    row.Children.Add(K.Num(step.At is { } at ? at.ToLocalTime().ToString("HH:mm") : "", 11, K.Faint));
                    row.Children.Add(K.T(step.Text, 12, K.Dim).At(col: 1));
                    _detail.Children.Add(row);
                }
            }

            var note = a.State == AgentState.NeedsInput ? "Se o pedido já não estiver na ilha, responda na janela do próprio agente." : a.Note;
            if (note.Length > 0)
            {
                var t = K.T(note, 11, K.Faint);
                t.TextWrapping = TextWrapping.Wrap;
                _detail.Children.Add(t.M(0, 6, 0, 0));
            }
        }
    }
}
