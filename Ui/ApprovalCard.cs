using System.Windows.Automation;
using System.Windows.Interop;

namespace TzOrbity;

/// <summary>A fila de pedidos de permissão: um por vez, na barra da seção Agentes de IA se ela está aberta, ou num cartão junto da ilha.</summary>
internal static class Approvals
{
    sealed record Pending(ApprovalRequest Request, TaskCompletionSource<string> Answer, DateTime Since);
    static readonly List<Pending> Queue = new();
    static ApprovalCard? _card;

    /// <summary>Há um cartão deste agente: os outros avisos do mesmo pedido ficam quietos.</summary>
    public static bool Waiting(string agent) => Queue.Any(p => p.Request.Agent == agent);
    public static event Action? Changed;

    /// <summary>Com o Não Perturbe, em jogo ou com os agentes desligados, ninguém é interrompido: o agente pergunta sozinho.</summary>
    internal static bool Silent(bool ai, bool dnd, bool game, int waiting) => !ai || dnd || game || waiting >= 5;

    public static Task<string> Ask(ApprovalRequest request, CancellationToken gone) => Application.Current.Dispatcher.InvokeAsync(() =>
    {
        if (Silent(Settings.Current.IsOn("ai"), Dnd.Active, Game.QuietAnimations, Queue.Count) || IslandWindow.Instance is not { IsVisible: true })
            return Task.FromResult("");
        var pending = new Pending(request, new TaskCompletionSource<string>(), DateTime.UtcNow);
        Queue.Add(pending);
        gone.Register(() => Application.Current?.Dispatcher.InvokeAsync(() => Finish(pending, "", "o agente desistiu")));
        SoundFx.Alarm();
        Show();
        Changed?.Invoke();
        return pending.Answer.Task;
    }).Task.Unwrap();

    static Action<ApprovalPanel?>? _host;
    static bool _hosted;

    /// <summary>
    /// A seção Agentes de IA abriu: o pedido passa a ser respondido nela, e o cartão sai. Um lugar só por vez. Null = nada a responder.
    /// </summary>
    internal static void Dock(Action<ApprovalPanel?> host)
    {
        CloseCard();
        if (_host != null && _host != host) _host(null);
        (_host, _hosted) = (host, false);
        Show();
    }

    /// <summary>A seção fechou: um pedido ainda sem resposta volta para o cartão.</summary>
    internal static void Undock(Action<ApprovalPanel?> host)
    {
        if (_host != host) return;
        (_host, _hosted) = (null, false);
        host(null);
        Show();
    }

    static void CloseCard() { _card?.Close(); _card = null; }

    static void Show()
    {
        if (_card != null || _hosted || Queue.Count == 0 || Application.Current?.Dispatcher.HasShutdownStarted != false) return;
        var pending = Queue[0];
        void Answer(string reply, string how) => Finish(pending, reply, how);
        if (_host != null)
        {
            _hosted = true;
            _host(new ApprovalPanel(pending.Request, pending.Since, Queue.Count - 1, Answer, fill: true));
            return;
        }
        _card = new ApprovalCard(new ApprovalPanel(pending.Request, pending.Since, Queue.Count - 1, Answer));
        _card.Show();
    }

    static void Finish(Pending pending, string reply, string how)
    {
        bool shown = Queue.Count > 0 && Queue[0] == pending;
        if (!Queue.Remove(pending)) return;
        pending.Answer.TrySetResult(reply);
        // Só o desfecho e de onde veio: o comando nunca vai para o log.
        Log.Write($"aprovação ({pending.Request.Agent}): {(reply.Length > 0 ? reply : "sem decisão")} por {how}, após {(DateTime.UtcNow - pending.Since).TotalSeconds:0.0} s");
        if (reply.Length > 0) Svc.Agents.Answered(pending.Request.Agent);
        if (shown)
        {
            CloseCard();
            _hosted = false;
            if (Queue.Count == 0) _host?.Invoke(null);
        }
        Show();
        Changed?.Invoke();
    }
}

/// <summary>
/// O pedido: quem pede, o que quer fazer (inteiro) e os botões. Nenhuma tecla aprova nada; "Permitir" só acende um instante depois
/// de aparecer e, num texto longo, depois de rolar até o fim. É o mesmo no cartão e na barra da seção Agentes de IA.
/// </summary>
internal sealed class ApprovalPanel : Grid
{
    static readonly TimeSpan Arm = TimeSpan.FromMilliseconds(900);
    readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromMilliseconds(150) };
    DateTime _born = DateTime.UtcNow;               // o instante que ele apareceu ou mudou de lugar: conta o atraso do Permitir
    readonly DateTime _since;                          // quando o pedido chegou: conta o prazo, mesmo depois da fila
    readonly ScrollViewer _scroll;
    readonly Border _allow;
    readonly TextBlock _hint = K.T("", 11, K.Faint);
    readonly ApprovalRequest _request;
    bool _seen, _ready;

    public string Agent => _request.Agent;
    /// <summary>A cada olhada, antes de atualizar: o cartão aproveita para ir atrás da ilha.</summary>
    public event Action? Tick;

    /// <param name="fill">Dentro da ilha: ocupa a altura que houver, em vez de crescer com o texto.</param>
    public ApprovalPanel(ApprovalRequest request, DateTime since, int more, Action<string, string> answer, bool fill = false)
    {
        _request = request; _since = since;
        foreach (var high in new[] { "auto", fill ? "*" : "auto", "auto", "auto" }) RowDefinitions.Add(new RowDefinition { Height = K.GL(high) });

        var status = Svc.Agents.Statuses.FirstOrDefault(a => a.Id == request.Agent);
        string name = status?.Name ?? request.Agent;
        var head = K.Cols("auto", "*", "auto");
        head.Children.Add(Brand.BadgeFor(name, status?.Letter ?? "?", status?.ColorHex ?? "#888888", fill ? 28 : 34));
        var who = new StackPanel { Margin = new Thickness(10, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        who.Children.Add(K.T($"{name} quer usar {request.Tool}", 13.5, K.Fg, true));
        if (request.Folder.Length > 0)
        {
            var folder = K.T(request.Folder, 11, K.Dim);
            folder.ToolTip = request.Folder;
            who.Children.Add(folder);
        }
        head.Children.Add(who.At(col: 1));
        if (more > 0) head.Children.Add(K.T($"+{more} na fila", 11, K.Faint).At(col: 2));

        var text = new TextBlock { Text = request.Text, FontFamily = new FontFamily("Consolas"), FontSize = 12, Foreground = K.Fg, TextWrapping = TextWrapping.Wrap };
        _scroll = new ScrollViewer { Content = text, MaxHeight = fill ? double.PositiveInfinity : 230, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        var box = new Border { Background = K.Card, CornerRadius = new CornerRadius(12), Padding = fill ? new Thickness(11, 6, 7, 6) : new Thickness(12, 9, 8, 9), Margin = fill ? new Thickness(0, 6, 0, 6) : new Thickness(0, 10, 0, 8), Child = _scroll };

        var buttons = K.Cols("auto", "*", "auto", "auto");
        buttons.Children.Add(Button("Responder no agente", K.Dim, Brushes.Transparent, () => answer("", "responder no agente"), fill));
        buttons.Children.Add(Button("Recusar", K.Fg, K.CardStrong, () => answer(Approval.Deny, "clique"), fill).At(col: 2).M(0, 0, 8, 0));
        _allow = Button("Permitir", Brushes.Black, new SolidColorBrush(Color.FromRgb(0x4C, 0xD9, 0x7B)), () => { if (_ready) answer(Approval.Allow, "clique"); }, fill);
        _allow.Opacity = .35;
        buttons.Children.Add(_allow.At(col: 3));

        Children.Add(head);
        Children.Add(box.At(row: 1));
        Children.Add(_hint.M(2, 0, 0, fill ? 5 : 8).At(row: 2));
        Children.Add(buttons.At(row: 3));

        _t.Tick += (_, _) =>
        {
            Tick?.Invoke();
            Sync();
            if (DateTime.UtcNow - _since >= Approval.Wait) answer("", "prazo");
        };
        Loaded += (_, _) => { Sync(); _t.Start(); };
        Unloaded += (_, _) => _t.Stop();
    }

    /// <summary>O pedido mudou de lugar na tela: o botão que chegou embaixo do mouse não vale na hora.</summary>
    public void Rearm() { _born = DateTime.UtcNow; Sync(); }

    void Sync()
    {
        // Sem tamanho ainda, "não há o que rolar" não quer dizer que a pessoa viu tudo.
        _seen |= _scroll.ViewportHeight > 0 && (_scroll.ScrollableHeight <= 0 || _scroll.VerticalOffset >= _scroll.ScrollableHeight - 2);
        _ready = _request.Whole && _seen && DateTime.UtcNow - _born >= Arm;
        _allow.Opacity = _ready ? 1 : .35;
        _allow.Cursor = _ready ? Cursors.Hand : Cursors.Arrow;
        int left = Math.Max(0, (int)Math.Ceiling((Approval.Wait - (DateTime.UtcNow - _since)).TotalSeconds));
        _hint.Text = !_request.Whole ? "Grande demais para mostrar inteiro: aprove no próprio agente."
            : !_seen ? "Role até o fim para liberar o Permitir."
            : _request.Agent == "opencode" ? $"Recusar também recusa os outros pedidos desta sessão. Prazo: {left} s."
            : $"Sem resposta em {left} s, o pedido volta para o agente.";
        _hint.ToolTip = _hint.Text;
    }

    internal bool Ready => _ready;

    // Só vale o clique que começa e termina no botão: soltar o mouse em cima, vindo de outro lugar, não aprova.
    static Border Button(string label, Brush ink, Brush back, Action click, bool small = false)
    {
        var b = new Border
        {
            Background = back, CornerRadius = new CornerRadius(14), Padding = small ? new Thickness(14, 4, 14, 5) : new Thickness(16, 7, 16, 8), Cursor = Cursors.Hand,
            Child = K.T(label, 12.5, ink, true)
        };
        bool down = false;
        b.MouseLeftButtonDown += (_, e) => { down = true; e.Handled = true; };
        b.MouseLeave += (_, _) => down = false;
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (down) click(); down = false; };
        AutomationProperties.SetName(b, label);
        return b;
    }
}

/// <summary>O cartão do pedido, junto da ilha. Não rouba o foco.</summary>
internal sealed class ApprovalCard : Window
{
    readonly ApprovalPanel _panel;
    Rect _island, _wasIsland;                          // onde a ilha estava ao pôr o cartão, e na última olhada
    (int X, int Y)? _at;

    public ApprovalCard(ApprovalPanel panel)
    {
        _panel = panel;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; ShowActivated = false; Focusable = false; Topmost = true; WindowStartupLocation = WindowStartupLocation.Manual;
        Title = "TzOrbity: permissão"; Width = 470; SizeToContent = SizeToContent.Height;
        ScreenCapture.Watch(this);
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            Native.SetWindowLong(handle, Native.GWL_EXSTYLE, Native.GetWindowLong(handle, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
        };
        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x0E, 0x0E, 0x10)), CornerRadius = new CornerRadius(22), Padding = new Thickness(16),
            BorderThickness = new Thickness(1.5), BorderBrush = new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xC8, 0x6B)), Child = panel
        };
        SizeChanged += (_, _) => Place();
        Loaded += (_, _) => Place();
        panel.Tick += Follow;
        Closed += (_, _) => { panel.Tick -= Follow; ((Border)Content).Child = null; };
    }

    /// <summary>Junto da ilha, no monitor em que ela está.</summary>
    void Place()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero || IslandWindow.Instance is not { IsVisible: true } island) return;
        _island = _wasIsland = island.BodyOnScreen().Body;
        var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)(_island.Left + _island.Width / 2), (int)(_island.Top + _island.Height / 2)));
        double dpi = Native.ScaleFor(screen.Bounds) ?? VisualTreeHelper.GetDpi(this).DpiScaleX;
        var area = screen.WorkingArea;
        var to = Placement.Beside(new Int32Rect(area.X, area.Y, area.Width, area.Height), _island,
            (int)Math.Ceiling(ActualWidth * dpi), (int)Math.Ceiling(ActualHeight * dpi), (int)Math.Round(14 * dpi));
        if (_at == (to.X, to.Y)) return;
        if (_at != null) _panel.Rearm();
        _at = (to.X, to.Y);
        Native.SetWindowPos(handle, IntPtr.Zero, to.X, to.Y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }

    /// <summary>
    /// Vai atrás da ilha se ela foi para outro lugar ou abriu por cima do cartão, e só depois que ela para. Se a ilha só encolheu,
    /// ele fica: sairia de baixo do mouse de quem está indo clicar.
    /// </summary>
    void Follow()
    {
        if (IsMouseOver || _at == null || IslandWindow.Instance is not { IsVisible: true } island || !Native.GetWindowRect(new WindowInteropHelper(this).Handle, out var me)) return;
        var body = island.BodyOnScreen().Body;
        bool still = body == _wasIsland;
        _wasIsland = body;
        if (still && Moved(_island, body, new Rect(me.Left, me.Top, me.Right - me.Left, me.Bottom - me.Top))) Place();
    }

    internal static bool Moved(Rect before, Rect now, Rect card) =>
        Math.Abs(before.Left + before.Width / 2 - now.Left - now.Width / 2) > 12 || Math.Abs(before.Top - now.Top) > 12 || now.IntersectsWith(card);
}
