using System.Windows.Interop;

namespace TzOrbity;

/// <summary>--mini-orb: folhas do Mini Orb (rostos, skins, gestos quadro a quadro e tamanho real), offscreen.</summary>
public partial class App
{
    static readonly (string Name, MiniFace Face)[] MiniFaces =
    [
        ("Calmo", MiniFace.Calm), ("Curioso", MiniFace.Curious), ("Contente", MiniFace.Glad), ("Alegria", MiniFace.Joy), ("Convencido", MiniFace.Smug), ("Carinho", MiniFace.Tender), ("Apaixonado", MiniFace.InLove),
        ("Animado", MiniFace.Thrilled), ("Susto", MiniFace.Scared), ("Desconfiado", MiniFace.Wary), ("Bravo", MiniFace.Mad), ("Emburrado", MiniFace.Grumpy), ("Tímido", MiniFace.Shy), ("Aflito", MiniFace.Fret),
        ("Entediado", MiniFace.Bore), ("Com sono", MiniFace.Drowsy), ("Dormindo", MiniFace.Asleep), ("Concentrado", MiniFace.Intent), ("Confuso", MiniFace.Puzzled), ("Tonto", MiniFace.Woozy), ("Bocejo", MiniFace.Yawning)
    ];

    /// <summary>--mini-orb --live: o de verdade, na tela, por uns 40 segundos. Não mexe no mouse.</summary>
    async void RunMiniOrbLive(string dir)
    {
        int code = 1;
        try
        {
            Directory.CreateDirectory(dir);
            Settings.Current.MiniOrbEnabled = Settings.Current.EyesEnabled = true;
            Settings.Current.Modules["orb"] = true;
            if (Environment.GetCommandLineArgs().SkipWhile(a => a != "--height").Skip(1).FirstOrDefault() is { } tall) Settings.Current.CollapsedHeight = double.Parse(tall, CultureInfo.InvariantCulture);
            Settings.Apply();
            if (Environment.GetCommandLineArgs().Contains("tela"))
            {
                // Fundo próprio: a filmagem nunca pega o que a pessoa tem aberto.
                double wide = SystemParameters.PrimaryScreenWidth;
                new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowActivated = false, ShowInTaskbar = false, Topmost = true, Background = Brushes.SteelBlue, Left = wide / 2 - 420, Top = 0, Width = 840, Height = 420 }.Show();
                await Task.Delay(300);
            }
            var win = new IslandWindow();
            win.Show();
            await Task.Delay(400);
            IntPtr handle = new WindowInteropHelper(win).Handle;
            bool ok = true;
            void Check(bool good, string what) { ok &= good; Console.WriteLine((good ? "ok  " : "FALHOU") + " " + what); }
            async Task<bool> Until(Func<bool> done, int ms) { var w = Stopwatch.StartNew(); while (!done() && w.ElapsedMilliseconds < ms) await Task.Delay(15); return done(); }
            async Task Film(string name, int shots, int every) { for (int i = 0; i < shots; i++) { string to = $"mini-vivo-{name}-{i}"; await Task.Run(() => { try { Shot.CaptureArea(handle, dir, to, 70); } catch (System.ComponentModel.Win32Exception) { } /* área de trabalho invisível: não há o que fotografar */ }); await Task.Delay(every); } }
            string Work() => string.Create(CultureInfo.InvariantCulture, $"{MotionStats.Frames} quadros · p95 {MotionStats.Percentile(.95):0.0} ms · trabalho p95 {MotionStats.WorkPercentile(.95):0.00} ms");
            double Cpu(TimeSpan from, Stopwatch w) => (Process.GetCurrentProcess().TotalProcessorTime - from).TotalSeconds / w.Elapsed.TotalSeconds * 100;

            var actor = win.LiveOrb.Actor;
            Check(await Until(() => actor.State == MiniOrbActor.Phase.Free, 6000) && win.LiveOrb.Shown, $"nasceu encaixado na ilha ({actor.Home.Docked}, por cima {win.OrbOnTop})");
            if (Environment.GetCommandLineArgs().Contains("--cost"))
            {
                async Task Cost(string name)
                {
                    actor.Direct(MiniAct.None, 1); actor.Soul.Wake();
                    await Task.Delay(700);
                    var f = Process.GetCurrentProcess().TotalProcessorTime; var c = Stopwatch.StartNew(); long n = MotionStats.Frames; await Task.Delay(4000);
                    Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"      {name}: {Cpu(f, c):0.0}% de um núcleo · {(MotionStats.Frames - n) / c.Elapsed.TotalSeconds:0} quadros/s"));
                }
                await Task.Delay(11000);      // o .NET ainda compila e otimiza nos primeiros segundos
                await Cost("parado");
                foreach (var act in new[] { MiniAct.Dash, MiniAct.Samba, MiniAct.Hum })
                {
                    var a = Process.GetCurrentProcess().TotalProcessorTime; var w = Stopwatch.StartNew(); actor.Direct(act, -actor.Home.Away.X); await Task.Delay((int)(MiniActs.Length(act) * 1000));
                    Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"      {act}: {Cpu(a, w):0.0}% de um núcleo")); await Task.Delay(600);
                }
#if ORB_SKINS_LOCAL
                for (int skin = 1; skin < OrbSkinLab.Names.Length; skin++) { OrbSkinLab.Pick(skin); await Task.Delay(1200); await Cost(OrbSkinLab.Names[skin]); }
                OrbSkinLab.Pick(0); await Task.Delay(900);
#endif
                actor.Nap(); await Task.Delay(1500);
                var g = Process.GetCurrentProcess().TotalProcessorTime; var d = Stopwatch.StartNew(); await Task.Delay(4000);
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"      dormindo: {Cpu(g, d):0.0}% de um núcleo"));
                IslandWindow.IdleFor = () => 9999; await Task.Delay(8000);
                g = Process.GetCurrentProcess().TotalProcessorTime; d = Stopwatch.StartNew(); long still = MotionStats.Frames; await Task.Delay(4000);
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"      sem ninguém no PC: {Cpu(g, d):0.0}% de um núcleo · {MotionStats.Frames - still} quadros"));
                IslandWindow.IdleFor = () => 0;
                Settings.Current.MiniOrbEnabled = false; Settings.Apply(); await Cost("desligado");
                ExitHarness(0); return;
            }
            await Film("parado", 1, 0);
            Native.SetWindowPos(handle, new IntPtr(-1), 0, 0, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOSIZE | 2);
            Check(win.OrbOnTop, "a ilha sobe para a frente e ele continua por cima dela");
            var click = win.LiveClick();
            // Numa área de trabalho invisível o Windows não prende o mouse em janela nenhuma: aí só se confere quem recebe o clique.
            bool holds = win.CaptureMouse(); win.ReleaseMouseCapture();
            Check(click is { Body: true, Beside: false } && click.Held == holds, $"clique no corpo é dele, ao lado passa para o app de baixo {click} {holds}");
            actor.Soul.Did(MiniAct.Glance);
            var from = Process.GetCurrentProcess().TotalProcessorTime; var clock = Stopwatch.StartNew(); MotionStats.Reset();
            await Task.Delay(1500); actor.Direct(MiniAct.None, 1); await Task.Delay(700);
            from = Process.GetCurrentProcess().TotalProcessorTime; clock.Restart(); MotionStats.Reset(); await Task.Delay(5000);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"      calmo: {Cpu(from, clock):0.0}% de um núcleo · {Work()} · ritmo {actor.Pace:0.000}"));
            Console.WriteLine("      " + actor.Why);

            foreach (var act in new[] { MiniAct.Samba, MiniAct.Hop, MiniAct.Yawn, MiniAct.Startle, MiniAct.Cheer })
            {
                from = Process.GetCurrentProcess().TotalProcessorTime; clock.Restart(); MotionStats.Reset();
                actor.Direct(act, -actor.Home.Away.X);
                await Task.Delay((int)(MiniActs.Length(act) * 1000) + 150);
                await Until(() => actor.Doing != act, 1500);      // com o PC ocupado o gesto anda mais devagar que o relógio
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"      {act}: {Cpu(from, clock):0.0}% de um núcleo · {Work()}"));
                Check(actor.Doing != act && (actor.At - actor.HomeAt).Length < 6, $"{act} termina em casa");
            }
#if ORB_SKINS_LOCAL
            for (int skin = 1; skin < OrbSkinLab.Names.Length; skin++)
            {
                OrbSkinLab.Pick(skin); await Task.Delay(900);
                actor.Direct(actor.Body.Costume!.Own, 1); await Task.Delay(1250);
                await Film("skin" + skin, 1, 0);
            }
            OrbSkinLab.Pick(0);
            await Task.Delay(500);
#endif
            for (int i = 0; i < 3; i++)
            {
                win.ShotOpen(true); if (i == 0) await Film("entra", 2, 60);
                Check(await Until(() => actor.State == MiniOrbActor.Phase.Hidden, 1200) && !win.LiveOrb.Shown, "entra na ilha ao abrir");
                await Task.Delay(150);
                win.ShotOpen(false);
                Check(await Until(() => actor.State == MiniOrbActor.Phase.Free, 4000) && win.LiveOrb.Shown, "volta ao recolher");
            }
            IslandWindow.IdleFor = () => 9999;
            Check(await Until(() => !MotionHost.Active.Contains("MiniOrbClock") && actor.Soul.Asleep, 15000) && win.LiveOrb.Shown, "sem ninguém no PC, dorme e para de desenhar, sem sumir");
            await Task.Delay(300); await Film("sozinho", 1, 0);
            IslandWindow.IdleFor = () => 0;
            Check(await Until(() => !actor.Soul.Asleep && actor.Doing == MiniAct.Hop, 1500), "acorda e dá um pulo quando a pessoa volta");
            // Abrir e fechar sem esperar: nada pode sobrar na tela nem ficar no meio do caminho.
            for (int i = 0; i < 8; i++) { win.ShotOpen(i % 2 == 0); await Task.Delay(130); }
            Check(await Until(() => actor.State == MiniOrbActor.Phase.Free, 4000), "aguenta abrir e fechar depressa " + actor.Why + " " + win.LiveState);
            Settings.Current.MiniOrbEnabled = false; Settings.Apply(); await Task.Delay(500);
            Check(!win.LiveOrb.Shown && actor.State == MiniOrbActor.Phase.Hidden, "some ao desligar a opção");
            Console.WriteLine("      relógio: " + MotionHost.Active);
            win.Close();
            code = ok ? 0 : 1;
        }
        catch (Exception ex) { Log.Write(ex); Console.WriteLine(ex); }
        ExitHarness(code);
    }

    static BitmapSource Canvas(double w, double h, double scale, Action<DrawingContext> draw, bool light = false)
    {
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            var back = new LinearGradientBrush(light ? Color.FromRgb(0xE4, 0xE9, 0xF2) : Color.FromRgb(0x39, 0x42, 0x54), light ? Color.FromRgb(0xC2, 0xCD, 0xDE) : Color.FromRgb(0x20, 0x26, 0x34), 60);
            dc.PushTransform(new ScaleTransform(scale, scale));
            dc.DrawRectangle(back, null, new Rect(0, 0, w, h));
            draw(dc);
        }
        var bmp = new RenderTargetBitmap((int)(w * scale), (int)(h * scale), 96, 96, PixelFormats.Pbgra32);
        bmp.Render(v);
        bmp.Freeze();
        return bmp;
    }

    static IEnumerable<string> RunMiniOrbSheets(string dir)
    {
        Directory.CreateDirectory(dir);
        yield return RunMiniOrbFaces(dir);
#if ORB_SKINS_LOCAL
        yield return RunMiniOrbSkins(dir);
#endif
        MiniAct[] acts = [.. Enum.GetValues<MiniAct>().Where(a => a != MiniAct.None)];
        MiniAct[] own = [MiniAct.Jingle, MiniAct.Samba, MiniAct.Bunny, MiniAct.Cupid, MiniAct.Forro, MiniAct.Spook];
        yield return RunMiniOrbFilm(dir, "mini-gestos-1", [.. acts.Where(a => a <= MiniAct.Focus).Select(a => (a, 0))], 10, 120);
        yield return RunMiniOrbFilm(dir, "mini-gestos-2", [.. acts.Where(a => a >= MiniAct.Startle && a <= MiniAct.Poked).Select(a => (a, 0))], 10, 120);
        yield return RunMiniOrbFilm(dir, "mini-gestos-3", [.. acts.Where(a => a >= MiniAct.Cheer && a <= MiniAct.Wake).Select(a => (a, 0)), (MiniAct.None, 0)], 10, 120);
        yield return RunMiniOrbFilm(dir, "mini-ilha", [(MiniAct.Nuzzle, 0), (MiniAct.Dash, 0), (MiniAct.Hang, 0), (MiniAct.Peek, 0)], 12, 230);
#if ORB_SKINS_LOCAL
        yield return RunMiniOrbFilm(dir, "mini-gestos-skins", [.. own.Select((a, i) => (a, i + 1))], 10, 120);
        yield return RunMiniOrbFilm(dir, "mini-ilha-skins", [(MiniAct.Hang, 5), (MiniAct.Hang, 4), (MiniAct.Hang, 2), (MiniAct.Nuzzle, 2), (MiniAct.Peek, 6)], 12, 230);
#endif
    }

    static string RunMiniOrbFaces(string dir)
    {
        string path = Path.Combine(dir, "mini-rostos.png");
        var body = new MiniOrbBody();
        Shot.ContactSheet([.. MiniFaces.Select((f, i) => (Canvas(120, 120, 2, dc =>
        {
            body.Draw(dc, new Point(60, 54), 38, new MiniLook(1.3 + i, i * .7, .8, default, 0, 0, i % 3 == 1 ? .4 : 0, 0, f.Face, 1));
            body.Draw(dc, new Point(103, 102), 14, new MiniLook(1.3 + i, i * .7, .8, default, 0, 0, 0, 0, f.Face, 1));
        }), f.Name))], path, 240, 7, Colors.White);
        return path;
    }

    /// <summary>
    /// Um gesto por linha, com a física de verdade: o ator anda a 60 quadros por segundo e cada célula é um instante.
    /// <see cref="MiniAct.None"/> mostra o nascimento, a música, o cochilo e a volta para a ilha.
    /// </summary>
    static string RunMiniOrbFilm(string dir, string name, (MiniAct Act, int Skin)[] rows, int frames, double wide)
    {
        const double h = 36, high = 104, w = 150;
        double left = wide / 2;
        var cells = new List<(BitmapSource, string)>();
        void Take(MiniOrbActor orb, string label)
        {
            cells.Add((Canvas(wide, high, 2, dc =>
            {
                dc.PushTransform(new TranslateTransform(left, 10));
                dc.DrawRoundedRectangle(K.Bg, null, new Rect(-w / 2, 0, w, h), h / 2, h / 2);
                orb.Draw(dc);
                dc.Pop();
            }), label));
        }
        foreach (var (act, skin) in rows)
        {
            var orb = new MiniOrbActor(new Random(7));
            orb.Wear(skin);
            var (r, seat) = MiniOrbActor.Seat(h, orb.Body.Costume?.Crown ?? 0);
            var pill = new MiniTrack(w, h, h / 2);
            var scene = new MiniScene(pill, new Rect(-700, -10, 1400, 800)) { Cursor = act is >= MiniAct.Startle and <= MiniAct.Poked ? new Point(-w / 2 - 60, 50) : null };
            var dock = new MiniDock(new Point(0, h), new Vector(0, 1), 0) { Seat = seat };
            orb.Split(scene, dock, r, K.Bg);
            const double dt = 1 / 60d;
            void Run(double seconds) { for (double t = 0; t < seconds; t += dt) orb.Step(dt, scene); }
            if (act == MiniAct.None)
            {
                foreach (double t in new[] { .12, .1, .08, .1, .15 }) { Run(t); Take(orb, "nasce"); }
                scene = scene with { Music = true };
                Run(1.2); Take(orb, "música"); Run(.3); Take(orb, "música");
                scene = scene with { Music = false };
                Run(1); orb.Nap(); Run(6.5); Take(orb, "dorme");
                orb.Join(scene, K.Bg); Run(.16); Take(orb, "volta"); Run(.07); Take(orb, "volta");
                continue;
            }
            Run(1);
            orb.Direct(act, act is >= MiniAct.Nuzzle and <= MiniAct.Peek or MiniAct.Notice ? 1 : act is >= MiniAct.Startle and <= MiniAct.Poked ? -1 : 1);
            double gap = MiniActs.Length(act) / (frames + .5);
            for (int i = 0; i < frames; i++) { Run(gap); Take(orb, i == 0 ? act.ToString() : ""); }
        }
        string path = Path.Combine(dir, name + ".png");
        Shot.ContactSheet(cells, path, (int)(wide * 1.5), wide >= 200 ? frames / 2 : frames, Colors.White);
        return path;
    }

#if ORB_SKINS_LOCAL
    static string RunMiniOrbSkins(string dir)
    {
        string path = Path.Combine(dir, "mini-skins.png");
        var cells = new List<(BitmapSource, string)>();
        for (int skin = 1; skin < OrbSkinLab.Names.Length; skin++)
        {
            var body = new MiniOrbBody();
            body.Wear(skin, false);
            var costume = body.Costume!;
            double t = 1;
            // Fechado, coração, tonto e os olhares extremos: é neles que apareceria um resto de olho pintado ou um olho fora do lugar.
            foreach (var (name, face, force, show, tilt, look, lid) in new[] { ("parado", MiniFace.Calm, new Vector(), 0d, 0d, 0d, 1d), ("fechado", MiniFace.Calm, new(), 0, 0, 0, 0), ("esquerda", MiniFace.Calm, new(), 0, 0, -1, 1), ("direita", MiniFace.Calm, new(), 0, 0, 1, 1), ("amor", new MiniFace { Heart = 1 }, new(), 1, 8, 0, 1), ("arranca", MiniFace.Scared, new Vector(40, 0), 0, -10, 0, 1) })
            {
                for (int i = 0; i < 90; i++) costume.Advance(new RigInput(t += 1 / 60d, i > 82 ? force : default, tilt, look, 0, .8, 0, show));
                double at = t;
                cells.Add((Canvas(200, 200, 1.6, dc =>
                {
                    body.Draw(dc, new Point(92, 92), 48, new MiniLook(at, 2, .8, default, 0, tilt, look, 0, face, lid));
                    body.Draw(dc, new Point(174, 166), 14, new MiniLook(at, 2, .8, default, 0, tilt, look, 0, face, lid));
                }, name is "fechado" or "direita"), OrbSkinLab.Names[skin] + " · " + name));
            }
        }
        // O Orb grande, da página dele, com a mesma skin.
        string big = Path.Combine(dir, "mini-skins-pagina.png");
        var pages = new List<(BitmapSource, string)>();
        int worn = OrbSkinLab.Selected;
        for (int skin = 0; skin < OrbSkinLab.Names.Length; skin++)
        {
            OrbSkinLab.Pick(skin);
            var body = new OrbBody();
            pages.Add((Canvas(230, 230, 1.6, dc =>
            {
                // Os quadros anteriores só assentam as peças: vão para um desenho que ninguém vê.
                OrbLook At(int i) => new(1 + i / 60d, 2, .8, .5, .8, 0, 0, 1, 0, 0, default);
                using (var lost = new DrawingVisual().RenderOpen()) for (int i = 0; i < 40; i++) body.Draw(lost, new Point(115, 128), 1, At(i));
                body.Draw(dc, new Point(115, 128), 1, At(40));
                // E no tamanho em que espia a resposta, ao lado do balão.
                body.Draw(dc, new Point(205, 200), OrbSpy.Ball / OrbBody.R, At(40));
            }), OrbSkinLab.Names[skin]));
        }
        OrbSkinLab.Pick(worn);
        Shot.ContactSheet(pages, big, 368, 3, Colors.White);
        Shot.ContactSheet(cells, path, 320, 6, Colors.White);
        return path;
    }
#endif
}
