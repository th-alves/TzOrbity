namespace TzOrbity;

public sealed partial class IslandWindow
{
    bool ShowTopEyes => S.EyesEnabled && !Game.HideEyes;

    bool _overEyes;
    long _nextGreeting;

    (bool playing, bool low, bool idle, DateTime finished)? _eyeSample;
    long _nextAmbientEye, _ambientUntil;
    bool _eyeLoading;
    EyeMood? _ambientEye;

    void OnEyeSignal() => Dispatcher.InvokeAsync(ObserveEyeEvents);

    void ObserveEyeEvents()
    {
        if (RenderOnly || !IsLoaded) return;
        var battery = Svc.Battery;
        bool low = battery.HasBattery && !battery.Charging && battery.Percent is >= 0 and <= 20;
        bool playing = Svc.Media.HasSession && Svc.Media.Playing;
        bool idle = Native.IdleSeconds() >= Tz.Blink.SleepyAfterSeconds;
        var finished = Svc.Downloads.FinishedAt;
        var previous = _eyeSample;
        _eyeSample = (playing, low, idle, finished);
        long now = Environment.TickCount64;

        // Recolhida, quem percebe é o Mini Orb: ele guarda a novidade até poder reagir.
        if (previous is { } old && _st != St.Expanded && !EyesQuiet)
        {
            OrbNews? news = low && !old.low ? OrbNews.BatteryLow
                : S.WatchDownloads && Svc.Downloads.JustFinished && finished != old.finished ? OrbNews.DownloadDone
                : old.idle && !idle ? OrbNews.UserBack
                : playing != old.playing && Svc.Media.HasSession ? (playing ? OrbNews.MusicOn : OrbNews.MusicOff)
                : _dlOn && !_eyeLoading ? OrbNews.DownloadOn : null;
            _eyeLoading = _dlOn;
            if (news is { } heard && TellMiniOrb(heard)) { _ambientEye = null; return; }
        }
        _eyeLoading = _dlOn;

        // Durante o foco, consuma as mudanças sem reproduzi-las depois.
        if (previous is not { } last || !IsVisible || _asleep || !ShowTopEyes ||
            !S.Animate || Game.QuietAnimations || EyesQuiet || _palette.Visibility == Visibility.Visible ||
            _pendingMood.HasValue || now < _nextAmbientEye || now < _nextGreeting)
        {
            _ambientEye = null;
            return;
        }

        // Retenha a reação enquanto a ilha está em transição ou o HUD está aberto.
        if (now >= _ambientUntil) _ambientEye = null;
        EyeMood? mood = low && !last.low ? EyeMood.Sleepy
            : S.WatchDownloads && Svc.Downloads.JustFinished && finished != last.finished ? EyeMood.Happy
            : last.idle && !idle ? EyeMood.Curious
            : playing != last.playing && Svc.Media.HasSession ? (playing ? EyeMood.Happy : EyeMood.Blink)
            : null;
        if (mood.HasValue && !_ambientEye.HasValue)
        {
            _ambientEye = mood;
            _ambientUntil = now + 12_000;
        }
        if (_ambientEye is not { } reaction || !CanBlink || _blinking) return;
        _ambientEye = null;
        StartEyeMood(reaction);
        _nextAmbientEye = now + 12_000;
    }

    // Coordenadas de _exp. A margem de saída evita rearmar com tremores do mouse.
    void GreetOnEyeHover(Point p)
    {
        double h = _pageId == "orb" ? 0 : _topEyes.ActualHeight;
        double dx = Math.Abs(p.X - _exp.ActualWidth / 2);
        double pad = _overEyes ? h / 2 : 0;
        if (h <= 0 || dx > 1.5 * h + pad || p.Y < -pad || p.Y > EyeBand + pad)
        {
            _overEyes = false;
            return;
        }
        if (_overEyes || _st != St.Expanded || !CanBlink) return;
        _overEyes = true;
        long now = Environment.TickCount64;
        if (now < _nextGreeting || _blinking || _pendingMood.HasValue || EyesQuiet ||
            _palette.Visibility == Visibility.Visible || !_exp.IsMouseOver) return;

        var mood = _lastMood == EyeMood.Happy ? EyeMood.Curious : EyeMood.Happy;
        StartEyeMood(mood);
        _moodSpeed *= .96 + .08 * _rng.NextDouble();
        _nextGreeting = now + (long)(Tz.Blink.Length(mood) * 3000 / _moodSpeed);
    }

    void UpdateTopEyes()
    {
        if (!ShowTopEyes || Game.QuietAnimations || !S.Animate) ResetGaze();
        _topEyes.Visibility = ShowTopEyes ? Visibility.Visible : Visibility.Collapsed;
        LendEyes();
        _pageHost.Margin = new Thickness(10, ShowTopEyes ? EyeBand : 6, 10, 10);
    }

    readonly ScaleTransform _topLids = new(1, 1);
    /// <summary>Na página do Orb os olhos moram na esfera dele: os do alto se fecham para não haver dois pares.</summary>
    void LendEyes()
    {
        if (_topEyes.RenderTransform != _topLids) { _topEyes.RenderTransformOrigin = new Point(.5, .5); _topEyes.RenderTransform = _topLids; }
        double to = _pageId == "orb" ? 0 : 1;
        if (S.Animate && !RenderOnly && _st == St.Expanded) MotionEngine.To(_topLids, ScaleTransform.ScaleYProperty, to, Tz.Springs.Fade);
        else MotionEngine.Jump(_topLids, ScaleTransform.ScaleYProperty, to);
    }

    // A brasa em volta dos olhos usa o acento: sem pose nova, só este aviso os repinta quando a cor muda.
    void OnEyeAccent(object? sender, EventArgs e)
    {
        _topEyes.InvalidateVisual();
        _miniOrb.InvalidateVisual();
    }

    // A esfera já encurta e inclina os olhos conforme o olhar; aqui só entram a expressão e a piscada natural.
    // Olhar mais espiada param em Far, o mesmo alcance máximo de quem segue o cursor.
    void PaintTopEyes(double open = 1, double happy = 0, double squint = 0, double glance = 0)
    {
        double x = Math.Clamp(_lookX.Value + glance * .45, -Tz.Eyes.Far, Tz.Eyes.Far);
        double lid = _lidOn ? EyeBall.Lid(_lidTime) : 1;
        _topEyes.SetPose(open * lid, x, happy, squint, _lookY.Value);
    }

    // ---- Piscada natural com a ilha aberta ----
    // Agendada pelo vigia do cursor (200 ms) e desenhada no IFrameSink da janela; sem timer próprio.
    long _lookMovedAt, _nextLid;   // 0 = olhar parado desde a abertura / piscada ainda não sorteada
    double _lidTime;
    bool _lidOn;

    void TryLid()
    {
        long now = Environment.TickCount64;
        if (now < _nextLid) return;
        bool first = _nextLid == 0;
        _nextLid = now + (long)((Tz.Eyes.BlinkMin + _rng.NextDouble() * Tz.Eyes.BlinkSpread) * 1000);
        // Sem mouse por um tempo, param de piscar: cursor parado = zero quadros.
        if (first || now - _lookMovedAt > Tz.Eyes.AwakeFor * 1000 || _st != St.Expanded || _blinking
            || _pendingMood.HasValue || EyesQuiet || !CanBlink) return;
        _lidTime = 0;
        _lidOn = true;
        MotionHost.Attach(this);
    }

    bool StepLid(double dt)
    {
        if (!_lidOn) return false;
        _lidTime += dt;
        _lidOn = CanBlink && _lidTime < Tz.Eyes.BlinkTime;
        PaintTopEyes();
        return _lidOn;
    }

    void CancelLid()
    {
        if (!_lidOn) return;
        _lidOn = false;
        if (!_blinking) MotionHost.Detach(this);
    }

    bool CanBlink => !RenderOnly && !_introOn && IsVisible && !_asleep && ShowTopEyes && !Game.QuietAnimations
        && _phase == Phase.Settled && S.Animate
        && !_hudT.IsEnabled && _hud.Opacity <= .001
        && _st == St.Expanded;

    /// <summary>Trabalho ou jogo em primeiro plano: só pisca, com o dobro do intervalo.</summary>
    bool EyesQuiet => _noExpand || Svc.Focus.Pomo.Running;

    void StartEyeMood(EyeMood mood, double target = double.NaN)
    {
        if (!CanBlink || _blinking) return;
        _mood = mood;
        // O despertar não entra no histórico: o sorteio e o cumprimento seguintes ficam como se não houvesse cometa.
        if (mood != EyeMood.Wake) _lastMood = mood;
        _moodGaze = target;
        _moodGazeY = 0;
        _peekX = _peekY = _peekVx = _peekVy = 0;
        _moodSpeed = Tz.Blink.SpeedNow(DateTime.Now);
        CancelLid();
        _blinking = true;
        _blinkTime = 0;
        MotionHost.Attach(this);
    }

    /// <summary>Pinta o primeiro quadro do despertar, com os olhos fechados, após o impacto do cometa.</summary>
    void WakeEyes()
    {
        StartEyeMood(EyeMood.Wake);
        if (_blinking && _mood == EyeMood.Wake) PaintBlink(_blinkTime = .04 / _moodSpeed);
    }

    /// <summary>Reação curta (tarefa concluída, timer finalizado): fica pendente até a pílula estar parada.</summary>
    public void React(EyeMood mood)
    {
        if (RenderOnly || !S.EyesEnabled || Game.HideEyes || !S.Animate) return;
        _ambientEye = null;
        _nextAmbientEye = Environment.TickCount64 + 12_000;
        _pendingMood = mood;
        _pendingUntil = Environment.TickCount64 + 12_000;
        if (CanBlink && !_blinking) Dispatcher.InvokeAsync(TryStartPending, DispatcherPriority.Background);
    }

    // Os dois eventos nascem na thread da interface (DispatcherTimer e ações das páginas); React é que adia.
    void OnFocusFinished() { FlashEdge(); if (!TellMiniOrb(OrbNews.TimerDone)) React(EyeMood.Startled); }
    void OnTaskCompleted(TaskItem _) { if (!TellMiniOrb(OrbNews.TaskDone)) React(EyeMood.Happy); }

    void TryStartPending()
    {
        if (_pendingMood is not { } mood || Environment.TickCount64 > _pendingUntil) { _pendingMood = null; return; }
        if (!CanBlink || _blinking) return;
        _pendingMood = null;
        StartEyeMood(mood);
    }

    void NextBlinkAt() => _nextBlink = Environment.TickCount64 + (long)(S.EyesEnabled
        ? Tz.Blink.NextInterval(S.EyesFrequency, EyesQuiet, DateTime.Now) * 1000 : 86_400_000);

    void StartScheduledMood()
    {
        bool idle = Native.IdleSeconds() >= Tz.Blink.SleepyAfterSeconds;
        var mood = Tz.Blink.PickMood(_lastMood, idle, EyesQuiet, _rng);
        double target = mood is EyeMood.Glance or EyeMood.Suspicious ? (_rng.Next(2) == 0 ? -1 : 1) : double.NaN;
        StartEyeMood(mood, target);
    }

    void PaintBlink(double elapsed)
    {
        bool curious = _mood == EyeMood.Curious;
        double target = curious ? _peekX : _moodGaze;
        var (open, alpha, gaze, happy, squint) = Tz.Blink.Sample(_mood, elapsed * _moodSpeed, target);
        // Piscada e espiada vão de -1 a 1; o olhar delas para no mesmo alcance de quem segue o cursor.
        if (_mood is EyeMood.Blink or EyeMood.Glance) gaze *= Tz.Eyes.Far;
        var openness = 1 + (open - 1) * alpha;
        if (_st == St.Expanded) PaintTopEyes(openness, happy * alpha, squint * alpha, gaze * alpha);
    }

    double _moodGazeY;
    double _peekX, _peekY, _peekVx, _peekVy;   // olhar curioso suavizado pela mola do olhar

    /// <summary>Direção do cursor a partir do rosto. Fora da janela, mantém o último olhar.</summary>
    (double X, double Y) CursorEyeGaze()
    {
        var last = (double.IsFinite(_moodGaze) ? _moodGaze : 0, _moodGazeY);
        if (!Native.GetCursorPos(out var pt) || _hwnd == IntPtr.Zero) return last;
        var p = PointFromScreen(new Point(pt.X, pt.Y));
        if (p.Y < -60 || p.Y > Height + 60) return last;
        var aim = EyeBall.Aim(p.X - Width / 2, p.Y - (_island.Margin.Top + S.CollapsedHeight / 2), Math.Max(30, CollapsedWidthNow * .6));
        (_moodGaze, _moodGazeY) = aim;
        return aim;
    }

    // A mola é integrada dentro do passo da própria expressão: sem consumidor novo no relógio.
    void StepPeek(double dt)
    {
        var (tx, ty) = CursorEyeGaze();
        var s = Tz.Springs.Gaze;
        var (x, vx) = Spring.Solve(_peekX - tx, _peekVx, s.K, s.C, dt);
        var (y, vy) = Spring.Solve(_peekY - ty, _peekVy, s.K, s.C, dt);
        _peekX = tx + x; _peekVx = vx;
        _peekY = ty + y; _peekVy = vy;
    }

    void StopBlink()
    {
        if (_lidOn) { CancelLid(); PaintTopEyes(); }
        if (!_blinking) return;
        _blinking = false;
        MotionHost.Detach(this);
        PaintTopEyes();
    }

    bool IFrameSink.Step(double dt)
    {
        if (!_blinking) return StepLid(dt);
        _blinkTime += dt;
        if (!CanBlink || _blinkTime * _moodSpeed >= Tz.Blink.Length(_mood))
        {
            StopBlink();
            if (_pendingMood.HasValue) Dispatcher.InvokeAsync(TryStartPending, DispatcherPriority.Background);
            return false;
        }
        if (_st == St.Expanded)
        {
            if (_mood == EyeMood.Curious) StepPeek(dt);
            PaintBlink(_blinkTime);
        }
        return true;
    }
}
