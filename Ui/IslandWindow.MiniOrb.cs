using System.Windows.Automation;

namespace TzOrbity;

/// <summary>
/// O Mini Orb na ilha (<see cref="MiniOrbActor"/>): quando aparece, onde mora, o que ele percebe e o clique. A cena é medida
/// aqui, em volta da pílula; o personagem decide o resto.
/// </summary>
public sealed partial class IslandWindow
{
    readonly MiniOrbView _miniOrb = new();
    MiniOrbStage? _miniStage;
    MiniOrbClock? _miniOrbClock;
    Rect _miniRoom;                 // o palco, no espaço da pílula
    bool _miniPressed;
    long _miniLook;
    bool _miniIsNight, _miniAway;
    System.Drawing.Rectangle _miniScreen;
    /// <summary>Espera a volta do usuário enquanto o Mini Orb dorme sem ser desenhado.</summary>
    readonly DispatcherTimer _miniBackT = new() { Interval = TimeSpan.FromMilliseconds(500) };
    /// <summary>Segundos sem mouse nem teclado. As ferramentas trocam, para medir igual com ou sem alguém no PC.</summary>
    internal static Func<double> IdleFor { get; set; } = Native.IdleSeconds;

    MiniOrbActor MiniOrbActor => _miniOrb.Actor;

    void BuildMiniOrb()
    {
        _miniOrb.Cursor = Cursors.Hand;
        _miniOrb.ToolTip = "Abrir o Orb e falar";
        AutomationProperties.SetName(_miniOrb, "Mini Orb");
        AutomationProperties.SetHelpText(_miniOrb, "Abre o Orb e inicia a escuta");
        _miniOrb.MouseEnter += (_, _) => _hoverT.Stop();
        _miniOrb.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (MiniOrbActor.State == MiniOrbActor.Phase.Free && _miniOrb.CaptureMouse()) _miniPressed = true;
            WakeMiniOrb();
        };
        _miniOrb.MouseLeftButtonUp += (_, e) =>
        {
            if (!_miniOrb.IsMouseCaptured) return;
            e.Handled = true;
            bool inside = (e.GetPosition(_miniOrb) - _miniOrb.Origin - (Vector)MiniOrbActor.At).Length <= MiniOrbActor.Radius * 1.25;
            _miniOrb.ReleaseMouseCapture();
            if (!inside) return;
            MiniOrbActor.Tell(OrbNews.Click);
            ActivateMiniOrb();
        };
        _miniOrb.LostMouseCapture += (_, _) => _miniPressed = false;
        MiniOrbActor.Bumped += NudgeIsland;
        _miniOrbClock = new MiniOrbClock(this);
        _miniBackT.Tick += (_, _) =>
        {
            if (UserAway()) return;
            _miniBackT.Stop();
            // Ele mesmo percebe a volta; os olhos não precisam avisar de novo.
            if (_eyeSample is { } seen) _eyeSample = seen with { idle = false };
            TellMiniOrb(OrbNews.UserBack);
            WakeMiniOrb();
        };
        _root.SizeChanged += (_, _) =>
        {
            if (!_closed && _st == St.Collapsed && _phase == Phase.Settled) SyncMiniOrb();
        };
    }

    bool MiniOrbWanted => S.MiniOrbEnabled && S.IsOn("orb") && ShowTopEyes;
    bool MiniOrbAvailable => CanPollPages && IsLoaded && !_moving && !_hopping && !_bonding && !_gluing && !_introOn;
    bool MiniOrbAnimated => !RenderOnly && S.Animate && !Game.QuietAnimations && !Eco.Active && !MotionHost.Paused;

    // SetState muda o estado antes de apontar as molas para a cápsula. Uma mola parada
    // ainda pode estar no tamanho da janela aberta nesse primeiro quadro.
    bool MiniOrbPillReady => _st == St.Collapsed && _phase == Phase.Settled &&
        Math.Abs(_h.Value - S.CollapsedHeight) < 1 && Math.Abs(_r.Value - HitRegion.CollapsedRadius(Floating, S.CollapsedHeight)) < 1 &&
        Math.Abs(_w.Target - CollapsedWidthNow) < 1 && Math.Abs(_w.Value - _w.Target) < 3;

    void SyncMiniOrb()
    {
        if (_miniOrbClock == null) return;
        if (!MiniOrbAvailable) { DropMiniOrb(); return; }
        var actor = MiniOrbActor;
        if (!MiniOrbWanted || _st != St.Collapsed || _phase != Phase.Settled)
        {
            if (!MiniOrbAnimated) DropMiniOrb();
            else if ((!MiniOrbWanted || _st != St.Collapsed) && actor.State is MiniOrbActor.Phase.Free or MiniOrbActor.Phase.Splitting)
            {
                _miniOrb.ReleaseMouseCapture();
                actor.Join(MiniOrbScene(false), UnderFill());
                WakeMiniOrb();
            }
            return;
        }
        bool away = actor.State is MiniOrbActor.Phase.Hidden or MiniOrbActor.Phase.Joining;
        if (away && !MiniOrbPillReady) return;
        DressMiniOrb();
        var scene = MiniOrbScene(false);
        if (FindMiniDock(scene, out double radius) is not { } dock) { DropMiniOrb(); return; }
        if (!MiniOrbAnimated)
        {
            MotionHost.Detach(_miniOrbClock);
            actor.Place(scene, dock, radius);
        }
        else if (away || _miniStill || dock.Away != actor.Home.Away || dock.Docked != actor.Home.Docked) actor.Split(scene, dock, radius, UnderFill());
        else actor.Move(dock, radius);
        actor.Dress(UnderFill());
        _miniStill = !MiniOrbAnimated;
        PlaceMiniStage(scene);
        _miniOrb.InvalidateVisual();
        if (!_miniStill) WakeMiniOrb();
    }
    bool _miniStill;

    void WakeMiniOrb()
    {
        if (_miniOrbClock == null || _underStage || !MiniOrbAnimated || MiniOrbActor.State == MiniOrbActor.Phase.Hidden) return;
        _miniBackT.Stop();
        _miniLook = 0;
        MotionHost.Attach(_miniOrbClock);
    }

    bool UserAway() => IdleFor() >= (S.IsOn("media") && Svc.Media.HasSession && Svc.Media.Playing ? Tz.Blink.AwayWithMusicSeconds : Tz.Blink.AwayAfterSeconds);

    void DropMiniOrb()
    {
        if (MiniOrbActor.State == MiniOrbActor.Phase.Hidden) return;
        if (_miniOrbClock != null) MotionHost.Detach(_miniOrbClock);
        _miniOrb.ReleaseMouseCapture();
        MiniOrbActor.Hide();
        EndMiniOrb();
    }

    void EndMiniOrb()
    {
        _miniBackT.Stop();
        _miniStage?.Through(true);
        if (_miniStage is { IsVisible: true } stage) stage.Hide();
        _miniOrb.InvalidateVisual();
    }

    void CloseMiniOrb()
    {
        DropMiniOrb();
        try { _miniStage?.Close(); } catch (Exception e) { Log.Write(e); }
        _miniStage = null;
    }

    bool AdvanceMiniOrb(double dt)
    {
        if (!MiniOrbAvailable || !MiniOrbAnimated) { SyncMiniOrb(); return false; }
        if (_underStage) return false;
        var actor = MiniOrbActor;
        var scene = MiniOrbScene(true);
        if (!actor.Step(dt, scene)) { EndMiniOrb(); return false; }
        _miniOrb.InvalidateVisual();
        if (_miniStage != null)
            _miniStage.Through(!(actor.State == MiniOrbActor.Phase.Free && (_miniPressed || scene.Cursor is { } c && (c - actor.At).Length <= actor.Radius * 1.12)));
        if (!actor.Resting) return true;
        _miniBackT.Start();
        return false;
    }

    void DressMiniOrb()
    {
#if ORB_SKINS_LOCAL
        MiniOrbActor.Wear(OrbSkinLab.Selected);
#endif
    }

    /// <summary>A skin mudou: o corpo troca na hora e o lar se ajusta à altura dele.</summary>
    internal void OnOrbSkin()
    {
        DressMiniOrb();
        SyncMiniOrb();
        _miniOrb.InvalidateVisual();
    }

    // ---------------- A cena ----------------

    /// <summary>O que o Mini Orb vê: a pílula, a tela, o cursor e o que está acontecendo.</summary>
    MiniScene MiniOrbScene(bool live)
    {
        double w = Math.Max(1, _w.Value), h = Math.Max(1, _h.Value), ear = Floating ? 0 : HitRegion.Ear(h), dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var pill = new MiniTrack(Math.Max(1, w - 2 * ear), h, Math.Clamp(_r.Value, 0, Math.Min(w, h) / 2));
        if (RenderOnly || _hwnd == IntPtr.Zero)
            return new MiniScene(pill, new Rect(-Width / 2, -BodyTop, Width, Height));
        var origin = MiniOrbOrigin();
        // O que muda devagar é olhado uma vez por segundo; perguntar da tela a cada quadro custava mais que o personagem inteiro.
        long now = Environment.TickCount64;
        if (!live || now >= _miniLook)
        {
            _miniLook = now + 1000;
            _miniScreen = System.Windows.Forms.Screen.FromHandle(_hwnd).Bounds;
            _miniIsNight = Tz.Blink.RestHour(DateTime.Now.Hour);
            _miniAway = UserAway();
        }
        var screen = _miniScreen;
        var area = new Rect((screen.Left - origin.X) / dpi + 1, (screen.Top - origin.Y) / dpi, Math.Max(1, screen.Width / dpi - 2), Math.Max(1, screen.Height / dpi - 1));
        var download = Rect.Empty;
        if (_dlMini is { IsVisible: true } mini && mini.Dot.IsLoaded && !mini.Dot.Leaving)
        {
            var body = mini.Dot.Body;
            Point a = mini.Dot.PointToScreen(body.TopLeft), b = mini.Dot.PointToScreen(body.BottomRight);
            download = new Rect(new Point((a.X - origin.X) / dpi - 3, (a.Y - origin.Y) / dpi - 3), new Point((b.X - origin.X) / dpi + 3, (b.Y - origin.Y) / dpi + 3));
        }
        var agentRoom = Rect.Empty;
        if (_agMini is { IsVisible: true } am && am.Dot.IsLoaded && !am.Dot.Leaving)
        {
            var body = am.Dot.Body;
            Point a = am.Dot.PointToScreen(body.TopLeft), b = am.Dot.PointToScreen(body.BottomRight);
            agentRoom = new Rect(new Point((a.X - origin.X) / dpi - 3, (a.Y - origin.Y) / dpi - 3), new Point((b.X - origin.X) / dpi + 3, (b.Y - origin.Y) / dpi + 3));
        }
        var callRoom = Rect.Empty;
#if !LOJA
        if (_dcMini is { IsVisible: true } cm && cm.Dot.IsLoaded && !cm.Dot.Leaving)
        {
            var body = cm.Dot.Body;
            Point a = cm.Dot.PointToScreen(body.TopLeft), b = cm.Dot.PointToScreen(body.BottomRight);
            callRoom = new Rect(new Point((a.X - origin.X) / dpi - 3, (a.Y - origin.Y) / dpi - 3), new Point((b.X - origin.X) / dpi + 3, (b.Y - origin.Y) / dpi + 3));
        }
#endif
        var scene = new MiniScene(pill, area) { Download = download, Agent = agentRoom, Call = callRoom };
        if (!live) return scene;

        bool music = S.IsOn("media") && Svc.Media.HasSession && Svc.Media.Playing;
        var levels = Svc.Spectrum;
        return scene with
        {
            Cursor = Native.GetCursorPos(out var at) ? new Point((at.X - origin.X) / dpi, (at.Y - origin.Y) / dpi) : null,
            CursorFixed = new Point(at.X / dpi, at.Y / dpi),
            Pressed = _miniPressed,
            Quiet = EyesQuiet || _palette.Visibility == Visibility.Visible,
            Night = _miniIsNight,
            Away = _miniAway,
            Music = music,
            Bass = music && levels is { Live: true, Consumers: > 0 } ? Math.Max(levels.Levels[0], levels.Levels[1]) : -1,
            Loading = _dlOn ? Svc.Downloads.Progress ?? -1 : null,
            Force = S.MotionIntensity switch { MotionIntensity.Discreet => .6, MotionIntensity.Expressive => 1.1, _ => 1 },
            Lull = S.EyesFrequency switch { EyesFrequency.Low => 1.8, EyesFrequency.High => .7, _ => 1 }
        };
    }

    /// <summary>O meio do topo da pílula em pixels do sistema.</summary>
    Point MiniOrbOrigin()
    {
        var body = BodyOnScreen().Body;
        return new Point(body.Left + body.Width / 2, body.Top);
    }

    /// <summary>
    /// O lugar dele é o meio da borda de baixo da pílula, encaixado numa bolsa. Só com a ilha no pé da tela, onde ela não cabe, ele fica solto:
    /// à esquerda, à direita ou em cima, o primeiro lado livre.
    /// </summary>
    MiniDock? FindMiniDock(in MiniScene scene, out double radius)
    {
        double crown = MiniOrbActor.Body.Costume?.Crown ?? 0;
        var pill = scene.Pill;
        var (small, seat) = MiniOrbActor.Seat(S.CollapsedHeight, crown);
        if (S.CollapsedHeight + MiniOrbActor.PouchDeep(S.CollapsedHeight, small, seat) <= scene.Area.Bottom)
        {
            radius = small;
            return new(new Point(0, S.CollapsedHeight), new Vector(0, 1), 0) { Seat = seat };
        }
        var (r, y) = MiniOrbActor.Fit(S.CollapsedHeight, scene.Area.Top, crown);
        radius = r;
        double gap = Floating ? 8 : crown > 0 ? 12 : 9, side = pill.Side(y), fold = Math.Min(0, -pill.W / 2 + Math.Max(pill.H / 2, 2 * r));
        MiniDock[] docks =
        [
            new(new Point(-side, y), new Vector(-1, 0), gap), new(new Point(side, y), new Vector(1, 0), gap),
            new(new Point(fold, pill.H), new Vector(0, 1), gap + crown * r * .4), new(new Point(fold, 0), new Vector(0, -1), gap)
        ];
        foreach (var dock in docks)
        {
            var at = dock.Edge + dock.Away * (dock.Gap + r);
            var box = new Rect(at.X - r, at.Y - r, 2 * r, 2 * r);
            if (scene.Area.Contains(box) && !scene.Download.IntersectsWith(box) && !scene.Agent.IntersectsWith(box) && !scene.Call.IntersectsWith(box)) return dock;
        }
        return null;
    }

    /// <summary>
    /// Encaixado ele não passeia: o palco é só a bolsa e o alcance das faíscas. Era a pílula inteira com folga dos lados, e cada quadro
    /// custa a área da janela.
    /// </summary>
    internal static Rect MiniDockRoom(double r, double pill)
    {
        double w = Math.Ceiling((4 * r + 124) / 16) * 16;
        return new(-w / 2, 0, w, Math.Ceiling((pill + 2 * r + 34) / 8) * 8);
    }

    /// <summary>O palco cobre a volta inteira na pílula, com folga para pulos, chapéu e faíscas.</summary>
    void PlaceMiniStage(in MiniScene scene)
    {
        double r = MiniOrbActor.Radius, side = 2 * r + 46, up = Math.Min(-scene.Area.Top, 30), down = 2 * r + 34;
        // Larguras de 16 em 16: a pílula mexendo alguns pontos não refaz a janela.
        double w = Math.Ceiling((Math.Max(scene.Pill.W, _w.Target) + 2 * side) / 16) * 16, h = Math.Ceiling((up + scene.Pill.H + down) / 8) * 8;
        _miniRoom = MiniOrbActor.Home.Docked ? MiniDockRoom(r, scene.Pill.H) : new Rect(-w / 2, -up, w, h);
        if (RenderOnly)
        {
            if (_miniOrb.Parent == null) { _miniOrb.IsHitTestVisible = false; _root.Children.Add(_miniOrb); }
            var (iw, _) = IslandDip();
            _miniOrb.Origin = new Point(BodyLeft(iw) + iw / 2, BodyTop);
            return;
        }
        if (_hwnd == IntPtr.Zero) return;
        _miniStage ??= new MiniOrbStage(_miniOrb);
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var origin = MiniOrbOrigin();
        int x = (int)Math.Round(origin.X + _miniRoom.X * dpi), y = (int)Math.Round(origin.Y + _miniRoom.Y * dpi);
        // A sobra do arredondamento fica no desenho: a janela só anda em pixels inteiros.
        _miniOrb.Origin = new Point((origin.X - x) / dpi, (origin.Y - y) / dpi);
        _miniStage.Put(this, _hwnd, x, y, _miniRoom.Size, dpi, MiniOrbActor.Home.Docked);
        if (_miniStill) _miniStage.Through(false);
    }

    /// <summary>A cabeçada: a ilha cede um nada e volta balançando.</summary>
    void NudgeIsland(double side)
    {
        if (_hopping || _st != St.Collapsed || !MiniOrbAnimated) return;
        MotionEngine.Jump(_hopShift, TranslateTransform.XProperty, 1.7 * side);
        MotionEngine.To(_hopShift, TranslateTransform.XProperty, 0, new SpringSpec(520, 13));
    }

    /// <summary>Conta uma novidade a ele, se ele existir na ilha recolhida. Aberta, quem reage são os olhos do alto.</summary>
    bool TellMiniOrb(OrbNews news)
    {
        if (_st == St.Expanded || !MiniOrbAnimated || !S.MiniOrbEnabled || !S.IsOn("orb") || !ShowTopEyes) return false;
        MiniOrbActor.Tell(news);
        WakeMiniOrb();
        return true;
    }

    /// <summary>O cursor (em coordenadas desta janela) está no corpo dele?</summary>
    bool OnMiniOrb(Point p)
    {
        if (_st != St.Collapsed || MiniOrbActor.State != MiniOrbActor.Phase.Free) return false;
        var (w, _) = IslandDip();
        var d = p - new Point(BodyLeft(w) + w / 2, BodyTop) - (Vector)MiniOrbActor.At;
        return d.Length <= MiniOrbActor.Radius * 1.06;
    }

    /// <summary>Conferências ao vivo: o personagem e se o palco dele está na tela.</summary>
    internal (MiniOrbActor Actor, bool Shown) LiveOrb => (MiniOrbActor, _miniStage is { IsVisible: true });

    /// <summary>Quem recebe um clique no meio do corpo e logo ao lado dele, segundo o Windows e o WPF. Não mexe no mouse.</summary>
    internal (bool Body, bool Beside, bool Held) LiveClick()
    {
        if (_miniStage is not { IsVisible: true } stage) return default;
        bool Mine(Vector off)
        {
            var p = _miniOrb.PointToScreen(_miniOrb.Origin + (Vector)MiniOrbActor.At + off);
            stage.Through(off != default);
            return Native.WindowFromPoint(new Native.POINT { X = (int)p.X, Y = (int)p.Y }) == stage.Handle && _miniOrb.InputHitTest(_miniOrb.Origin + (Vector)MiniOrbActor.At + off) != null;
        }
        bool body = Mine(default), beside = Mine(new Vector(0, MiniOrbActor.Radius * 1.6));
        stage.Through(false);
        _miniOrb.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = MouseLeftButtonDownEvent });
        bool held = _miniPressed;
        _miniOrb.ReleaseMouseCapture();     // sem soltar em cima: o clique abriria a escuta
        return (body, beside, held && !_miniPressed);
    }

    /// <summary>O palco dele está colado por cima da ilha, na ordem das janelas do Windows.</summary>
    internal bool OrbOnTop => _miniStage is { IsVisible: true } stage && Native.GetWindow(_hwnd, Native.GW_HWNDPREV) == stage.Handle;

    internal string LiveState => $"{_st} {_phase} pronta {MiniOrbPillReady} livre {MiniOrbAvailable}";

    sealed class MiniOrbClock(IslandWindow owner) : IFrameSink
    {
        public double MinInterval => owner.MiniOrbActor.Pace;
        public bool Step(double dt) => owner.AdvanceMiniOrb(dt);
    }
}
