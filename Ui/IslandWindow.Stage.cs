using System.Windows.Interop;

namespace TzOrbity;

// A mídia em tela cheia: a ilha cresce até ocupar a tela e volta a ser ilha ao sair. Ela mesma continua viva por baixo.
public partial class IslandWindow
{
    MediaStageWindow? _stage;
    MediaStage? _stageScene;
    IntPtr _stageBack;                  // quem tinha o teclado antes
    readonly DispatcherTimer _stageLook = new() { Interval = TimeSpan.FromSeconds(1) };
    bool _stageHooked;

    internal MediaStage? Stage => _stageScene;
    internal bool StageMoving => _stage?.Moving == true;
    internal IntPtr StageHandle => _stage?.Handle ?? IntPtr.Zero;

    /// <summary>Abre a mídia em tela cheia no monitor da ilha. Já aberta, só vem para a frente.</summary>
    internal void OpenStage(bool activate = true)
    {
        if (_closed || RenderOnly || _hwnd == IntPtr.Zero) return;
        if (_stage != null) { _stage.Activate(); return; }
        var screen = System.Windows.Forms.Screen.FromHandle(_hwnd).Bounds;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var front = Native.GetForegroundWindow();
        _stageBack = front == _hwnd ? _focusBack : front;
        var disc = _st == St.Expanded && CurrentPage() is MediaPage page ? page.Disc : null;
        var scene = _stageScene = new MediaStage();
        var window = _stage = new MediaStageWindow(scene, screen, dpi, StageHome, S.Animate, activate) { Ink = Svc.Media.Accent };
        Rect? From(FrameworkElement? el) => el is not { IsVisible: true, ActualWidth: > 0 } ? null : OnStage(el, screen, dpi);
        scene.Exit += window.Leave;
        window.Loaded += (_, _) =>
        {
            scene.FlyFrom(From(disc));
            if (disc != null) scene.Disc.Angle = disc.Angle;
            if (activate) scene.Focus();
        };
        window.Grown += scene.Grow;
        window.Settled += () =>
        {
            if (_stage != window) return;
            if (_st == St.Expanded) SetState(St.Collapsed, true);         // fechada por baixo, sem ninguém ver
            HideUnderStage();
        };
        window.Leaving += () => HideUnderStage();
        window.Leaving += () => scene.FlyFrom(From(_st == St.Expanded && CurrentPage() is MediaPage open ? open.Disc : _mIcon));
        window.Closed += (_, _) =>
        {
            scene.Stop();
            if (_stage != window) return;
            _stage = null; _stageScene = null;
            HideUnderStage();
            _stageLook.Stop();
            if (window.WasActive && _stageBack != IntPtr.Zero) Native.SetForegroundWindow(_stageBack);
            _stageBack = IntPtr.Zero;
            if (_closed) return;
            CheckFullscreen();
            RefreshMini();          // as mini ilhas saem de novo, agora à vista
        };
        if (!_stageHooked) { _stageHooked = true; _stageLook.Tick += (_, _) => LookAtStage(); }
        scene.Start();
        window.Enter();
        _stageLook.Start();
    }

    internal void CloseStage() => _stage?.Leave();

    /// <summary>A ilha como está agora, em pixels da tela, e o raio dela.</summary>
    (Rect Body, double Radius) StageHome() => (BodyOnScreen().Body, Math.Min(_r.Value, IslandDip().h / 2));

    static Rect OnStage(FrameworkElement el, System.Drawing.Rectangle screen, double dpi)
    {
        Point a = el.PointToScreen(new Point(0, 0)), b = el.PointToScreen(new Point(el.ActualWidth, el.ActualHeight));
        // O disco gira: a caixa dele no meio da volta não é a dele. O centro e o tamanho são.
        var mid = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
        double size = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y)) / Math.Sqrt(2);
        return new Rect((mid.X - size / 2 - screen.Left) / dpi, (mid.Y - size / 2 - screen.Top) / dpi, size / dpi, size / dpi);
    }

    /// <summary>
    /// Um aviso chegou, ou a ilha voltou ao tamanho dela: ele aparece por cima do palco e ela torna a ficar atrás. Aberta por atalho
    /// ou pela voz, a ilha quer a tela de volta.
    /// </summary>
    void StageSees(St state)
    {
        if (_stage is not { } stage || stage.Closing_) return;
        if (state == St.Expanded) { if (!stage.Moving) stage.Leave(); return; }
        HideUnderStage(false);
        if (state == St.Banner) Native.SetWindowPos(_hwnd, new IntPtr(-1), 0, 0, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOSIZE | 0x2);
        else
            _ = Dispatcher.InvokeAsync(async () =>
            {
                await Task.Delay(700);          // o balão termina de encolher à vista
                if (_stage == stage && !stage.Closing_ && _st == St.Collapsed) { stage.Rise(); HideUnderStage(); }
            }, DispatcherPriority.Background);
    }

    void LookAtStage()
    {
        if (_stage is not { } stage || _stageScene is not { } scene) { _stageLook.Stop(); return; }
        if (stage.Moving || stage.Closing_) return;
        scene.Covered = !stage.IsActive && !stage.Topmost && stage.Buried();
        if (_st == St.Collapsed) HideUnderStage();          // a pessoa foi para outra janela, ou voltou
    }

    /// <summary>O palco está por cima de tudo: as mini ilhas saem de cena até ele acabar.</summary>
    bool StageOver => _stage is { Topmost: true };
    bool _underStage;
    /// <summary>Conferências ao vivo.</summary>
    internal bool UnderStage => _underStage;
    internal bool BannerShowing => _st == St.Banner;
    internal IPage? LivePage => CurrentPage();

    /// <summary>Com o palco parado por cima, as barrinhas e o Mini Orb da pílula não precisam se mexer.</summary>
    void HideUnderStage(bool may = true)
    {
        bool under = may && _stage is { Moving: false, Closing_: false, Topmost: true } && _st == St.Collapsed;
        if (under == _underStage) return;
        _underStage = under;
        if (_closed) return;
        SyncMiniSpectrum();
        RefreshMini();
        if (!under) { SyncMiniOrb(); WakeMiniOrb(); }
    }
}
