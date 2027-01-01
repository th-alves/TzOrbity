namespace TzOrbity;

/// <summary>Capturas da chamada do Discord (<c>--shot &lt;pasta&gt; --discord</c>): a seção, a pílula e a mini ilha, com gente de mentira e fora da tela.</summary>
public partial class App
{
    static readonly string[] CallNames = ["Thiago", "Ana", "Lucas", "Marina", "João Pedro", "Bia", "Rafael", "Duda", "Um nome bem comprido mesmo", "Caio"];

    /// <summary>Um retrato abstrato, só para conferir o recorte da foto.</summary>
    static BitmapSource PretendFace(int seed)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            byte C(int k) => (byte)(70 + (seed * 53 + k * 71) % 150);
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(C(1), C(2), C(3)), Color.FromRgb((byte)(C(3) / 3), (byte)(C(1) / 3), (byte)(C(2) / 2)), 70), null, new Rect(0, 0, 128, 128));
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0x20, 0x1C, 0x28)), null, new Point(64, 132), 46, 44);
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xD8, 0xA8, 0x86)), null, new Point(64, 62), 25, 30);
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb((byte)(C(5) / 4), 0x24, 0x22)), null, new Point(64, 40), 28, 17);
        }
        var b = new RenderTargetBitmap(128, 128, 96, 96, PixelFormats.Pbgra32);
        b.Render(dv); b.Freeze();
        return b;
    }

    static CallView PretendCall(int people, string speaking = "", string muted = "", bool mute = false, bool deaf = false, double? seconds = 768, DiscordPhase phase = DiscordPhase.Ready) =>
        new(phase, phase == DiscordPhase.Ready && people > 0 ? "900" : "", "Lobby", seconds is { } s ? DateTime.UtcNow.AddSeconds(-s) : null, VoiceRoute.Ok, 42,
            Enumerable.Range(0, people).Select(i => new CallPerson("1000" + i, CallNames[i], i % 4 == 3 ? "" : new string((char)('a' + i % 6), 32), i == 1,
                muted.Contains((char)('0' + i)) || i == 1 && (mute || deaf), i == 1 && deaf, Speaking: speaking.Contains((char)('0' + i)))).ToArray(), mute, deaf);

    static async Task RunDiscordShots(string dir, double scale)
    {
        Directory.CreateDirectory(dir);
        SystemMotion.Reduced = false;
        var s = Settings.Current;
        s.Animations = false; s.PinIsland = true; s.Modules["discord"] = true; s.DiscordPill = true;
        Settings.Apply();
        Svc.Voices.Fake = _ => .7;
        var d = Svc.Discord;
        foreach (var (p, i) in PretendCall(10).People.Select((p, i) => (p, i))) if (p.Avatar.Length > 0) DiscordFaces.Put(p, PretendFace(i + 1));
        var win = new IslandWindow { RenderOnly = true, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000 };
        win.Show();
        win.ShotPage("discord");
        win.ApplyShotState("expanded");
        await Task.Delay(300);

        async Task Page(string name, CallView view, double level = .7, double scroll = 0)
        {
            d.Fixture(view);
            var page = win.LivePage as DiscordPage ?? throw new InvalidOperationException("a seção não abriu");
            page.Hidden(); page.Shown();
            win.ApplyShotState("expanded"); win.UpdateLayout();
            await Task.Delay(180);
            win.ApplyShotState("expanded");
            int k = 0;
            foreach (var t in page.Tiles) { t.Ring.Rest(t.Speaking, level * (1 - .3 * k), 1.3 + k); if (t.Speaking) k++; t.InvalidateVisual(); }
            page.Belt.ScrollToHorizontalOffset(scroll);
            win.UpdateLayout();
            Shot.Save((FrameworkElement)win.Content, win.Width, win.Height, dir, name, scale);
        }

        foreach (var style in new[] { IslandStyle.Floating, IslandStyle.Classic })
        {
            s.Style = style; Settings.Apply();
            string at = style == IslandStyle.Floating ? "flutuante" : "classico";
            foreach (var (n, talk, mute) in new[] { (1, "", ""), (2, "0", ""), (4, "0", "2"), (7, "05", "36"), (10, "2", "479") })
                await Page($"secao-{at}-{n:00}", PretendCall(n, talk, mute));
        }
        s.Style = IslandStyle.Floating; Settings.Apply();
        await Page("secao-10-rolada", PretendCall(10, "9", "479"), scroll: 9999);
        await Page("secao-silencio", PretendCall(4, "", "2"));
        await Page("secao-dois-falando", PretendCall(4, "03", "2"));
        await Page("secao-mudo", PretendCall(4, "0", "", mute: true, seconds: null));
        await Page("secao-sem-som", PretendCall(4, "0", "", deaf: true));
        foreach (var phase in new[] { DiscordPhase.Off, DiscordPhase.Asking, DiscordPhase.Closed, DiscordPhase.Blocked, DiscordPhase.Expired, DiscordPhase.Broken, DiscordPhase.Ready })
            await Page("estado-" + phase.ToString().ToLowerInvariant(), PretendCall(0, phase: phase));
        foreach (var (w, h) in new[] { (Placement.ManualMinWidth, Placement.ManualMinHeight), (900d, 420d) })
        {
            s.ExpandedWidth = w; s.ExpandedHeight = h; s.ManualSize = true; Settings.Apply();
            await Page($"tamanho-{w:0}x{h:0}-04", PretendCall(4, "0", "2"));
            await Page($"tamanho-{w:0}x{h:0}-10", PretendCall(10, "0", "2"));
        }
        s.ExpandedWidth = 660; s.ExpandedHeight = 240; s.ManualSize = false; Settings.Apply();

        foreach (var look in new[] { IslandLook.LiquidGlass, s.Look })
        {
            var kept = s.Look;
            s.Look = look; Settings.Apply();
            var leave = new LeaveCallDialog { WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, ShowActivated = false };
            leave.Show(); leave.UpdateLayout();
            await Task.Delay(250);
            var face = (FrameworkElement)leave.Content;
            Shot.Save(face, face.ActualWidth, face.ActualHeight, dir, "fechar-" + look.ToString().ToLowerInvariant(), scale);
            leave.Close();
            s.Look = kept; Settings.Apply();
        }

        // ---- A pílula e a mini ilha, sobre um fundo claro o bastante para ver as bordas.
        const double wide = 860, high = 100;
        var back = new LinearGradientBrush(Color.FromRgb(0x4A, 0x55, 0x78), Color.FromRgb(0x23, 0x27, 0x38), 60); back.Freeze();
        BitmapSource Pill(CallView view, bool media = false, bool timer = false, double level = .7, double time = 1.3, AgentFace? agent = null, bool download = false, double t = 99, bool leaving = false, bool orb = true, double span = 860)
        {
            bool floating = s.Style == IslandStyle.Floating;
            s.MiniOrbEnabled = orb;
            Svc.Media.Fixture(media ? "Faixa de exemplo" : "", media ? DemoCover() : null);
            if (timer) Svc.Focus.TimerBegin(12); else Svc.Focus.Timer.Clear();
            d.Fixture(view);
            win.LiveCall.Actor.ForgetWidth();
            win.ShotPill();
            win.LiveCall.Actor.Pose(level, time);
            win.LiveCall.Who.InvalidateVisual(); win.LiveCall.Mic.InvalidateVisual();
            win.UpdateLayout();
            var (body, fill, rim) = win.ShotPill();
            win.LiveCall.Actor.Pose(level, time); win.LiveCall.Who.InvalidateVisual(); win.LiveCall.Mic.InvalidateVisual(); win.UpdateLayout();
            var image = Shot.Rasterize((FrameworkElement)win.Content, win.Width, win.Height, scale);
            var (size, rest) = IslandWindow.MiniFit(s.CollapsedHeight, floating);
            var room = MiniDrop.Room(size, rest);
            double top = floating ? 10 : 0, pillX = (wide - body.Width) / 2, ear = floating ? 0 : HitRegion.Ear(body.Height), y = 0;
            var minis = new List<(FrameworkElement El, double X)>();
            // Os mesmos cálculos da ilha de verdade: espaço, encolher, lado e posição. span = a largura da tela.
            double free = (span - body.Width) / 2 + ear - rest - 4;
            void Put(MiniDrop dot, bool onLeft)
            {
                if (!dot.Squeeze(free)) return;
                var at = IslandWindow.MiniPlace(new Rect(pillX, top, body.Width, body.Height), 1, floating, s.CollapsedHeight, onLeft);
                y = at.Y; minis.Add((dot, at.X));
            }
            if (IslandWindow.AgentFirst(agent?.Phase, download))
            {
                var a = new AgentDot(); a.Fit(size, rest, false); a.Dress(fill, rim);
                a.Shot(agent!, clock: 1.02);
                Put(a, false);
            }
            else if (download)
            {
                var b = new DownloadDot(); b.Fit(size, rest, false); b.Dress(fill, rim);
                b.Set(.42, 420_000_000, 1_000_000_000, false, false, true);
                Put(b, false);
            }
            if (view.InCall && (media || timer))
            {
                var dot = new DiscordDot();
                dot.Fit(size, rest, true); dot.Dress(fill, rim);
                var (cast, more, _) = new CallCast().Look(view, DateTime.UtcNow);
                dot.Shot(view, cast, more, IslandWindow.CallIdle(view, DateTime.UtcNow), level, time, t, leaving);
                Put(dot, true);
            }
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(back, null, new Rect(0, 0, wide, high));
                dc.PushClip(new RectangleGeometry(new Rect(0, 0, wide, high)));
                foreach (var (el, x) in minis)
                {
                    el.Measure(room); el.Arrange(new Rect(room)); el.UpdateLayout();
                    dc.DrawImage(Shot.Rasterize(el, room.Width, room.Height, scale), new Rect(x, y, room.Width, room.Height));
                }
                dc.DrawImage(image, new Rect(pillX - body.X, top - body.Y, win.Width, win.Height));
            }
            var crop = new RenderTargetBitmap((int)Math.Ceiling(wide * scale), (int)Math.Ceiling(high * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            crop.Render(dv); crop.Freeze();
            return crop;
        }

        win.ApplyShotState("collapsed");
        foreach (var style in new[] { IslandStyle.Floating, IslandStyle.Classic })
        {
            s.Style = style; Settings.Apply();
            string at = style == IslandStyle.Floating ? "flutuante" : "classico";
            CallView one = PretendCall(4, "0"), two = PretendCall(4, "02"), idle = PretendCall(4), late = PretendCall(4, seconds: null), mute = PretendCall(4, mute: true), three = PretendCall(5, "024"), longName = PretendCall(9, "8");
            Shot.ContactSheet(new List<(BitmapSource, string)>
            {
                (Pill(one), "um falando"), (Pill(two), "dois falando"), (Pill(idle), "ninguém falando"), (Pill(late), "entrou no meio"),
                (Pill(mute), "microfone mudo"), (Pill(three), "três falando"), (Pill(longName), "nome comprido"), (Pill(one, level: .15), "voz baixa")
            }, Path.Combine(dir, $"pilula-{at}.png"), (int)(wide * scale), 2, Colors.White);
            AgentFace codex = new("codex", "OpenAI Codex", "C", "#10A37F", AgentPhase.Running, "Trabalhando no ChatGPT"), claude = new("claude", "Claude Code", "C", "#D97757", AgentPhase.Analyzing, "Editando IslandWindow.cs", 1);
            CallView hour = PretendCall(4, mute: true, seconds: 3765), day = PretendCall(4, mute: true, seconds: 36005);
            double usual = s.CollapsedHeight;
            var longs = new List<(BitmapSource, string)>();
            foreach (double tall in new[] { usual, 24, 56 })
            {
                s.CollapsedHeight = tall; Settings.Apply();
                foreach (var (v, n) in new[] { (hour, "1:02:45"), (day, "10:00:05"), (longName, "nome comprido") })
                {
                    longs.Add((Pill(v), $"{n} · só a chamada · {tall:0}"));
                    longs.Add((Pill(v, media: true, agent: new("codex", "OpenAI Codex", "C", "#10A37F", AgentPhase.Running, "")), $"{n} · tudo junto · {tall:0}"));
                }
            }
            s.CollapsedHeight = usual; Settings.Apply();
            Shot.ContactSheet(longs, Path.Combine(dir, $"horas-{at}.png"), (int)(wide * scale), 2, Colors.White);
            CallView off = CallView.Idle with { Phase = DiscordPhase.Ready }, still = PretendCall(4, mute: true, seconds: 57);
            Shot.ContactSheet(new List<(BitmapSource, string)>
            {
                (Pill(still, media: true, agent: codex), "tudo junto: o desenho"), (Pill(one, media: true, agent: codex), "tudo, com alguém falando"),
                (Pill(two, media: true, agent: claude), "dois falando, dois agentes"), (Pill(longName, media: true, agent: codex), "nome comprido"),
                (Pill(still, media: true), "chamada e música"), (Pill(off, media: true, agent: codex), "música e agente"),
                (Pill(off, agent: codex), "só o agente"), (Pill(off, media: true), "só a música"), (Pill(off), "só o Orb"), (Pill(still), "só a chamada"),
                (Pill(still, media: true, agent: codex, orb: false), "sem o Mini Orb"), (Pill(still, media: true, download: true), "chamada, música e download"),
                (Pill(still, media: true, agent: codex, download: true), "download e agente trabalhando"), (Pill(still, media: true, agent: codex with { Phase = AgentPhase.Waiting }, download: true), "download e agente pedindo"),
                (Pill(still, media: true, agent: codex with { Phase = AgentPhase.Done }), "agente terminou"), (Pill(still, media: true, agent: codex with { Phase = AgentPhase.Error }), "agente parou"),
                (Pill(still, media: true, timer: true, agent: codex), "música e timer"), (Pill(late, media: true, agent: codex), "sem o tempo da chamada"),
                (Pill(still, media: true, agent: codex, span: 480), "tela de 480"), (Pill(still, media: true, agent: codex, span: 420), "tela de 420"),
            }, Path.Combine(dir, $"mini-{at}.png"), (int)(wide * scale), 2, Colors.White);
        }
        s.Style = IslandStyle.Floating;
        var looks = new List<(BitmapSource, string)>();
        IslandLook own = s.Look;
        foreach (var look in Enum.GetValues<IslandLook>())
        {
            s.Look = look; Settings.Apply();
            looks.Add((Pill(PretendCall(4, mute: true, seconds: 57), media: true, agent: new("codex", "OpenAI Codex", "C", "#10A37F", AgentPhase.Running, "")), look.ToString()));
        }
        s.Look = own; Settings.Apply();
        foreach (double tall in new[] { 24d, 30, 44, 56 })
        {
            double was = s.CollapsedHeight;
            s.CollapsedHeight = tall; Settings.Apply();
            looks.Add((Pill(PretendCall(4, mute: true, seconds: 57), media: true, agent: new("codex", "OpenAI Codex", "C", "#10A37F", AgentPhase.Running, "")), $"altura {tall:0}"));
            s.CollapsedHeight = was; Settings.Apply();
        }
        Shot.ContactSheet(looks, Path.Combine(dir, "temas.png"), (int)(wide * scale), 2, Colors.White);
        s.Style = IslandStyle.Floating; Settings.Apply();
        var frames = new List<(BitmapSource, string)>();
        foreach (double t in new[] { .06, .16, .26, .36 }) frames.Add((Pill(PretendCall(4, "0"), media: true, t: t), $"saindo {t:0.00} s"));
        foreach (double t in new[] { .08, .2, .3, .4 }) frames.Add((Pill(PretendCall(4, "0"), media: true, t: t, leaving: true), $"voltando {t:0.00} s"));
        foreach (double t in new[] { .2, .9, 1.6, 2.3 }) frames.Add((Pill(PretendCall(4, "0"), time: t, level: .3 + t * .25), $"anel {t:0.0} s"));
        Shot.ContactSheet(frames, Path.Combine(dir, "quadros.png"), (int)(wide * scale), 2, Colors.White);
        win.Close();
    }
}
