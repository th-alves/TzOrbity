using System.Diagnostics;
using System.Windows.Interop;

namespace TzOrbity;

/// <summary>
/// Provas que só existem na tela de verdade: outra janela por trás do vidro e a troca de formato ao vivo.
/// --shot pasta --glass-live: prova, na tela de verdade, que o vidro não guarda uma janela que já foi minimizada.
/// Outro processo (este mesmo exe com --glass-prop) abre uma janela vermelha grande, a ilha abre e recolhe
/// sobre ela, a janela é minimizada e a ilha abre de novo: o vermelho não pode sobrar no vidro.
/// </summary>
public partial class App
{
    /// <summary>Janela de teste: vermelha, quase do tamanho da tela; obedece "min"/"max"/"quit" na entrada padrão.</summary>
    void RunGlassProp()
    {
        var prop = new Window
        {
            Title = "TzOrbity: janela de teste do vidro", Background = new SolidColorBrush(Color.FromRgb(230, 20, 20)),
            // Quase a tela toda, mas não ela inteira: cobrindo o monitor contaria como tela cheia e a ilha se esconderia.
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0,
            Width = SystemParameters.PrimaryScreenWidth, Height = SystemParameters.PrimaryScreenHeight - 120,
            WindowStyle = WindowStyle.None, ShowActivated = true, ShowInTaskbar = true
        };
        prop.Closed += (_, _) => Shutdown();
        prop.Show();
        Task.Run(() =>
        {
            while (Console.In.ReadLine() is { } line)
                Dispatcher.Invoke(() =>
                {
                    if (line == "min") prop.WindowState = WindowState.Minimized;
                    else if (line == "max") { prop.WindowState = WindowState.Normal; prop.Activate(); }
                    else if (line == "quit") prop.Close();
                });
            Dispatcher.Invoke(Shutdown);     // quem mandava morreu: não deixe a janela órfã na tela
        });
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetGuiResources(IntPtr process, uint kind);

    /// <summary>Quanto o recorte puxa para o vermelho da janela de teste (0..255).</summary>
    static double Redness(System.Drawing.Rectangle area)
    {
        using var bmp = new System.Drawing.Bitmap(area.Width, area.Height);
        using (var g = System.Drawing.Graphics.FromImage(bmp)) g.CopyFromScreen(area.Location, System.Drawing.Point.Empty, area.Size);
        double sum = 0; int n = 0;
        for (int y = 0; y < bmp.Height; y += 4)
            for (int x = 0; x < bmp.Width; x += 4) { var c = bmp.GetPixel(x, y); sum += c.R - Math.Max(c.G, c.B); n++; }
        return sum / Math.Max(1, n);
    }

    async void RunGlassLive(string dir)
    {
        int code = 1;
        Process? prop = null;
        try
        {
            Directory.CreateDirectory(dir);
            var s = Settings.Current;
            if (s.Look == IslandLook.SolidBlack) s.Look = IslandLook.LiquidGlass;
            s.Opacity = 0.2; s.BlurAmount = 30;                    // vidro fino: o fundo pesa na medida
            GlassCamera.Off = Environment.GetCommandLineArgs().Contains("--glass-old");
            s.HideFromCapture = false;
            var win = new IslandWindow();
            win.Show();
            await Task.Delay(1200);
            var hwnd = new WindowInteropHelper(win).Handle;
            double dpi = VisualTreeHelper.GetDpi(win).DpiScaleX;
            bool floating = s.Style == IslandStyle.Floating;
            // À direita do relógio e dos olhos: serve recolhida (pílula) e aberta (acima do cabeçalho).
            System.Drawing.Rectangle Area()
            {
                Native.GetWindowRect(hwnd, out var r);
                return new((r.Left + r.Right) / 2 + (int)(48 * dpi), r.Top + (int)((floating ? 14 : 4) * dpi), (int)(28 * dpi), (int)(8 * dpi));
            }
            double clean = Redness(Area());
            prop = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--shot \"" + dir + "\" --glass-prop")
                { UseShellExecute = false, RedirectStandardInput = true })!;
            await Task.Delay(2500);

            bool ok = true;
            bool quick = Environment.GetCommandLineArgs().Contains("--glass-quick");      // só as fotos, sem a parte de minimizar
            // Como uma gravação veria: com a janela vermelha atrás, um quadro sem a ilha sai bem mais vermelho.
            prop.StandardInput.WriteLine("max"); await Task.Delay(900);
            win.CycleToggle(); await Task.Delay(1500);
            int frames = 0, missing = 0, hidden = 0;
            var reds = new List<double>();
            var tape = Stopwatch.StartNew();
            await Task.Run(() => { while (tape.ElapsedMilliseconds < (quick ? 1500 : 8000)) {
                frames++;
                reds.Add(Redness(Area()));
                if (Native.GetWindowDisplayAffinity(hwnd, out uint how) && how != 0) hidden++;
                Thread.Sleep(5);
            } });
            reds.Sort();
            double most = reds[^1];
            missing = reds.Count(r => r > reds[reds.Count / 2] + 30);       // o do meio é a ilha no lugar
            bool steady = missing == 0 && hidden == 0 && frames > 100;
            ok &= steady || GlassCamera.Off;
            Console.WriteLine($"{(steady ? "ok    " : "FALHOU")} gravação de 8 s: {missing} de {frames} quadros sem a ilha, {hidden} com ela excluída, vermelho até {most:0} · vidro {(win.GlassRuns ? "ao vivo" : "parado")} · {(GlassCamera.Ready ? "lupa" : "exclusão")}");
            if (GlassCamera.Ready)
            {
                // Desgaste: centenas de fotos de dois tamanhos não podem deixar nada para trás.
                static (uint Gdi, uint User, double Mb) Held()
                {
                    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                    using var me = Process.GetCurrentProcess();
                    return (GetGuiResources(me.Handle, 0), GetGuiResources(me.Handle, 1), me.PrivateMemorySize64 / 1048576.0);
                }
                Native.GetWindowRect(hwnd, out var at);
                int bad = 0;
                async Task<BitmapSource?> Photo(int width) { var got = await GlassCamera.TakeAsync(at.Left, at.Top, width, 400, new[] { hwnd }, null); if (got?.image == null) bad++; return got?.image; }
                for (int i = 0; i < 40; i++) await Photo(i % 2 == 0 ? 900 : 700);
                var (before, spent, cpu) = (Held(), Stopwatch.StartNew(), Environment.CpuUsage.TotalTime);
                for (int i = 0; i < (quick ? 0 : 400); i++) await Photo(i % 2 == 0 ? 900 : 700);
                double each = spent.Elapsed.TotalMilliseconds / 400, work = (Environment.CpuUsage.TotalTime - cpu).TotalMilliseconds / 400;
                var now = Held();
                bool kept = bad == 0 && now.Gdi <= before.Gdi + 4 && now.User <= before.User + 4 && now.Mb < before.Mb + 25;
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{(kept ? "ok    " : "FALHOU")} 400 fotos: {bad} falhas, {each:0.0} ms cada, {work:0.0} ms de processador · GDI {before.Gdi}→{now.Gdi} · USER {before.User}→{now.User} · memória {before.Mb:0}→{now.Mb:0} MB"));
                // As fotos têm de mostrar o que está atrás da ilha, sempre: com ela nas gravações e, depois, escondida delas.
                foreach (bool hide in new[] { false, true })
                {
                s.HideFromCapture = hide; ScreenCapture.ApplyAll();
                await Task.Delay(900);
                var odd = new List<string>();
                Native.GetWindowDisplayAffinity(hwnd, out uint kind);
                for (int i = 0; i < 400; i++)
                {
                    // Metade com a lista mudando a cada foto, como quando o mini Orb aparece ou some.
                    var skip = win.GlassSkips();
                    if (i >= 200 && i % 2 == 0) skip = skip.Append(new WindowInteropHelper(win).Handle).ToArray();
                    var seen = (await GlassCamera.TakeAsync(at.Left, at.Top, 900, 400, skip, null))?.image;
                    var mid = new byte[4];
                    seen?.CopyPixels(new Int32Rect(seen.PixelWidth / 2, 40, 1, 1), mid, 4, 0);
                    if (seen == null || mid[2] < 200 || mid[1] > 60)
                    {
                        int dark = 0;
                        if (seen != null)
                        {
                            var all = new byte[seen.PixelWidth * 4 * seen.PixelHeight];
                            seen.CopyPixels(all, seen.PixelWidth * 4, 0);
                            for (int k = 0; k < all.Length; k += 4) if (all[k] + all[k + 1] + all[k + 2] == 0) dark++;
                            dark = dark * 100 / (all.Length / 4);
                        }
                        odd.Add($"{i}:{(seen == null ? "sem foto" : $"{mid[2]},{mid[1]},{mid[0]} preto {dark}%")}");
                    }
                }
                bool secret = kind == (hide ? 0x11u : 0u) && odd.Count == 0;
                Console.WriteLine($"{(secret ? "ok    " : "FALHOU")} atrás da ilha{(hide ? ", escondida das gravações" : "")}: {odd.Count} de 400 fotos erradas {string.Join(" ", odd.Take(12))}");
                ok &= kept && secret;
                }
                s.HideFromCapture = false; ScreenCapture.ApplyAll();
            }
            win.CycleToggle(); await Task.Delay(1300);
            foreach (int wait in quick ? Array.Empty<int>() : new[] { 1200, 350, 60 })          // com calma, logo em seguida e quase junto
            {
                prop.StandardInput.WriteLine("max"); await Task.Delay(900);
                win.CycleToggle(); await Task.Delay(1500);
                double over = Redness(Area());
                Shot.CaptureArea(hwnd, dir, $"sobre-{wait}", 0);
                win.CycleToggle(); await Task.Delay(1300);
                double pill = Redness(Area());
                prop.StandardInput.WriteLine("min"); await Task.Delay(wait);
                double after = Redness(Area());
                win.CycleToggle();
                var clock = Stopwatch.StartNew();
                double gone = -1, worst = 0, last = 0;
                double limit = clean + (over - clean) * 0.25;
                for (int k = 0; clock.ElapsedMilliseconds < 1600; k++)
                {
                    last = await Task.Run(() => Redness(Area()));
                    if (k % 4 == 0) await Task.Run(() => Shot.CaptureArea(hwnd, dir, $"fantasma-{wait}-{clock.ElapsedMilliseconds:0000}", 0));
                    worst = Math.Max(worst, last);
                    if (last > limit) gone = -1; else if (gone < 0) gone = clock.ElapsedMilliseconds;
                    await Task.Delay(20);
                }
                bool sees = over - clean > 25;                     // sem isto o teste passaria sem ter visto o vermelho
                bool pass = sees && gone is >= 0 and <= 250 && (wait < 1000 || after <= limit);
                ok &= pass;
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"{(pass ? "ok    " : "FALHOU")} espera {wait} ms: limpo {clean:0} · aberta sobre a janela {over:0} · pílula {pill:0} · pílula após minimizar {after:0} · pico ao reabrir {worst:0} · vermelho sumiu em {gone:0} ms · fim {last:0}"));
                win.CycleToggle(); await Task.Delay(1200);
            }
            code = ok ? 0 : 1;
        }
        catch (Exception e) { Log.Write(e); Console.WriteLine(e); }
        finally
        {
            try { prop?.StandardInput.WriteLine("quit"); prop?.WaitForExit(2000); } catch { }
            ExitHarness(code);
        }
    }

    /// <summary>
    /// Troca de formato ao vivo: capturas da tela nos dois sentidos, custo sem captura e interrupções. Um fundo liso
    /// cobre a tela para as imagens não levarem nada do que o usuário tem aberto.
    /// </summary>
    async void RunHop(string dir, bool open)
    {
        int code = 1;
        try
        {
            Directory.CreateDirectory(dir);
            var s = Settings.Current;
            s.Style = IslandStyle.Classic; s.Anchor = IslandAnchor.TopCenter; s.PinIsland = open;
            var back = new Window
            {
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowActivated = false, ShowInTaskbar = false,
                Topmost = true, Left = 0, Top = 0, Width = SystemParameters.PrimaryScreenWidth, Height = SystemParameters.PrimaryScreenHeight / 2,
                Background = new LinearGradientBrush(Color.FromRgb(0x8F, 0xB4, 0xD9), Color.FromRgb(0xE9, 0xD9, 0xC4), 0)
            };
            back.Show();
            var win = new IslandWindow();
            win.Show();
            await Task.Delay(1500);
            if (open) { win.CycleToggle(); await Task.Delay(1200); }
            var area = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(win).Handle).Bounds;
            double dpi = Native.ScaleFor(area) ?? 1;
            int cw = (int)((open ? 940 : 320) * dpi), ch = (int)((open ? 380 : 90) * dpi);
            var rect = new System.Drawing.Rectangle(area.Left + (area.Width - cw) / 2, area.Top, cw, ch);
            bool ok = true;
            void Say(bool good, string what) { ok &= good; Console.WriteLine($"{(good ? "ok    " : "FALHOU")} {what}"); }
            void Swap(IslandStyle to) { s.Style = to; Settings.Apply(SettingsChange.Look | SettingsChange.Layout); }

            foreach (var to in new[] { IslandStyle.Floating, IslandStyle.Classic })
            {
                await Task.Run(() => Shot.CaptureRect(rect, dir, $"{to}-000-antes"));
                Swap(to);
                var clock = Stopwatch.StartNew();
                double top = 0, end = -1;
                bool neck = false;
                while (clock.ElapsedMilliseconds < 1300)
                {
                    long at = clock.ElapsedMilliseconds;
                    double gap = win.HopGap;
                    top = Math.Max(top, gap); neck |= win.NeckVisible;
                    if (!win.Hopping && end < 0) end = at;
                    if (at < 900) await Task.Run(() => Shot.CaptureRect(rect, dir, $"{to}-{at + 1:000}-{gap:00.0}"));
                    await Task.Delay(8);
                }
                double rest = to == IslandStyle.Floating ? Tz.Bond.Rest : 0;
                Say(neck, $"{to}: o pescoço apareceu");
                Say(to == IslandStyle.Classic || top >= Tz.Bond.HopReach, $"{to}: distância máxima {top:0.0} DIP");
                Say(!win.Hopping && !win.NeckVisible && Math.Abs(win.HopGap - rest) < .01, $"{to}: assentou em {win.HopGap:0.0} DIP, {end} ms, sem pescoço");
                await Task.Run(() => Shot.CaptureRect(rect, dir, $"{to}-999-depois"));
            }
            // Custo: sem captura no meio.
            MotionStats.Reset();
            for (int k = 0; k < 6; k++) { Swap(k % 2 == 0 ? IslandStyle.Floating : IslandStyle.Classic); await Task.Delay(900); }
            Console.WriteLine(MotionStats.Line());
            // Trocas em cima umas das outras: termina no último formato pedido, parada.
            foreach (int wait in new[] { 60, 140, 90, 230, 30 }) { Swap(s.Style == IslandStyle.Classic ? IslandStyle.Floating : IslandStyle.Classic); await Task.Delay(wait); }
            await Task.Delay(1400);
            Say(!win.Hopping && !win.NeckVisible && Math.Abs(win.HopGap - (s.Style == IslandStyle.Floating ? Tz.Bond.Rest : 0)) < .01, $"cinco trocas seguidas param em {s.Style}");
            // Esconder no meio.
            Swap(s.Style == IslandStyle.Classic ? IslandStyle.Floating : IslandStyle.Classic);
            await Task.Delay(80);
            win.Visibility = Visibility.Hidden;
            await Task.Delay(120);
            Say(!win.Hopping && !win.NeckVisible, "esconder no meio da troca termina na hora");
            code = ok ? 0 : 1;
        }
        catch (Exception e) { Log.Write(e); Console.WriteLine(e); }
        finally { ExitHarness(code); }
    }

    /// <summary>Intervalos entre quadros enquanto está ligado ao relógio do app.</summary>
    sealed class FrameLog : IFrameSink
    {
        public readonly List<double> Gaps = new(512);
        public bool On = true;
        public bool Step(double dt) { Gaps.Add(dt * 1000); return On; }
    }

    static IEnumerable<FrameworkElement> Focusables(DependencyObject node)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is FrameworkElement { Focusable: true, IsVisible: true } f) yield return f;
            foreach (var inner in Focusables(child)) yield return inner;
        }
    }

    async void RunCamera()
    {
        int code = 1;
        try
        {
            var lines = await Task.Run(CameraService.ProbeAsync);
            foreach (string line in lines) Console.WriteLine(line);
            code = lines.Any(l => l.StartsWith("FALHOU", StringComparison.Ordinal)) ? 1 : 0;
        }
        catch (Exception e) { Log.Write(e); Console.WriteLine(e); }
        finally { ExitHarness(code); }
    }

    /// <summary>
    /// --sections: com um quadro sintético no lugar da câmera, o Espelho cresce, encolhe e volta ao lugar sem piscar; e
    /// a rolagem das seções mantém o ritmo com as beiradas suaves.
    /// </summary>
    async void RunSections(string dir)
    {
        int code = 1;
        var mouse = System.Windows.Forms.Cursor.Position;
        try
        {
            var screen = System.Windows.Forms.Screen.PrimaryScreen!;
            System.Windows.Forms.Cursor.Position = new System.Drawing.Point(screen.Bounds.Left + 40, screen.Bounds.Bottom - 120);
            Directory.CreateDirectory(dir);
            var s = Settings.Current;
            s.PinIsland = true;
            s.Modules["mirror"] = s.Modules["ai"] = s.Modules["inbox"] = true;
            Demo.Fill();
            var win = new IslandWindow();
            win.Show();
            await Task.Delay(1200);
            double dpi = Native.ScaleFor(screen.Bounds) ?? 1;
            bool ok = true;
            void Say(bool good, string what) { ok &= good; Console.WriteLine($"{(good ? "ok    " : "FALHOU")} {what}"); }
            double High() => win.BodyOnScreen().Body.Height / dpi;
            async Task Photo(string name)
            {
                int cw = (int)(1000 * dpi), ch = (int)(520 * dpi);
                for (int i = 0; i < 40 && win.GlassBusy; i++) await Task.Delay(15);
                await Task.Run(() => Shot.CaptureRect(new System.Drawing.Rectangle(screen.Bounds.Left + (screen.Bounds.Width - cw) / 2, screen.Bounds.Top, cw, ch), dir, name));
            }

            win.OpenPage("mirror");
            await Task.Delay(1500);
            double rest = High(), canvas = win.BodyOnScreen().Canvas;
            var (idle, room) = (win.ShotMirror(), win.ShotMirror(stage: true));
            Say(idle.Width > 300 && Math.Abs(idle.Width - room.Width) < .6 && Math.Abs(idle.Height - room.Height) < .6, $"desligado, o painel usa a coluna inteira: {idle.Width:0}×{idle.Height:0} de {room.Width:0}×{room.Height:0}");
            await Photo("0-desligado");
            var spot = win.NavSpot("mirror");
            var seen = new List<System.Drawing.Color>();
            bool watching = true;
            var watcher = Task.Run(() =>
            {
                using var dot = new System.Drawing.Bitmap(1, 1);
                using var g = System.Drawing.Graphics.FromImage(dot);
                while (watching)
                {
                    g.CopyFromScreen((int)spot.X, (int)spot.Y, 0, 0, new System.Drawing.Size(1, 1));
                    seen.Add(dot.GetPixel(0, 0));
                }
            });
            await Task.Delay(200);
            Svc.Camera.FixtureFrame(Shot.SyntheticFrame(640, 480));
            await Task.Delay(1000);
            double four = High();
            var size = win.ShotMirror();
            Say(four > rest + 100 && size.Height > 300, $"ligar a câmera faz a ilha crescer: {rest:0} -> {four:0}, imagem {size.Width:0}×{size.Height:0}");
            await Photo("1-espelho");
            Svc.Camera.FixtureFrame(Shot.SyntheticFrame(1280, 720));
            await Task.Delay(1000);
            double wide = High();
            size = win.ShotMirror();
            Say(wide > rest && wide < four && Math.Abs(size.Width / size.Height - 16 / 9d) < .02, $"quadro 16:9: {wide:0}, imagem {size.Width:0}×{size.Height:0}");
            Svc.Camera.FixtureFrame(null);
            await Task.Delay(1200);
            for (int i = 0; i < 20 && win.BodyOnScreen().Canvas > canvas + 1; i++) await Task.Delay(100);      // a janela só encolhe quando a mola para de vez
            Say(Math.Abs(High() - rest) < 1 && Math.Abs(win.BodyOnScreen().Canvas - canvas) < 1, $"desligar devolve o tamanho: {High():0}, janela {win.BodyOnScreen().Canvas:0} de {canvas:0}");
            watching = false;
            await watcher;
            int lost = seen.Count(c => Math.Abs(c.G - seen[0].G) > 24);
            Say(s.Look != IslandLook.SolidBlack || seen[0].G > 40 && lost == 0, $"crescer e encolher não pisca a ilha: {lost} de {seen.Count} leituras (vale no preto sólido)");

            Svc.Camera.FixtureFrame(Shot.SyntheticFrame(640, 480));
            await Task.Delay(900);
            win.OpenPage("ai");
            await Task.Delay(1200);
            Say(Math.Abs(High() - rest) < 1 && Math.Abs(win.BodyOnScreen().Canvas - canvas) < 1 && !Svc.Camera.Requested, $"sair com a câmera ligada desliga a câmera e devolve o tamanho: {High():0}");

            // Ilha solta perto do pé da tela.
            s.Anchor = IslandAnchor.Custom; s.CustomX = screen.Bounds.Left + screen.Bounds.Width / 2; s.CustomY = screen.WorkingArea.Bottom - (int)(rest + 30);
            Settings.Apply(SettingsChange.Layout);
            win.OpenPage("mirror");
            await Task.Delay(1000);
            double top = win.BodyOnScreen().Body.Top;
            Svc.Camera.FixtureFrame(Shot.SyntheticFrame(640, 480));
            await Task.Delay(1000);
            var low = win.BodyOnScreen().Body;
            Say(low.Bottom <= screen.WorkingArea.Bottom + 1 && low.Top < top, $"no pé da tela a ilha sobe para a imagem caber: {low.Bottom:0} de {screen.WorkingArea.Bottom}");
            Svc.Camera.FixtureFrame(null);
            await Task.Delay(1200);
            Say(Math.Abs(win.BodyOnScreen().Body.Top - top) < 2, "e volta ao lugar ao desligar");
            s.Animations = false;
            Svc.Camera.FixtureFrame(Shot.SyntheticFrame(640, 480));
            await Task.Delay(500);
            low = win.BodyOnScreen().Body;
            bool grew = low.Height / dpi > rest + 100 && low.Bottom <= screen.WorkingArea.Bottom + 1;
            Svc.Camera.FixtureFrame(null);
            await Task.Delay(500);
            Say(grew && Math.Abs(win.BodyOnScreen().Body.Top - top) < 2 && Math.Abs(win.BodyOnScreen().Canvas - canvas) < 1, "sem animações, o mesmo vai e volta");
            s.Animations = true;
            s.Anchor = IslandAnchor.TopCenter;
            Settings.Apply(SettingsChange.Layout);

            foreach (string page in new[] { "inbox" })
            {
                win.OpenPage(page);
                await Task.Delay(1300);
                if (win.PageScroll() is not { } sv) { Say(false, $"{page}: nada para rolar"); continue; }
                var p95 = new double[2];
                int frames = 0;
                for (int pass = 0; pass < 2; pass++)
                {
                    SoftScroll.Plain = pass == 0;
                    sv.ScrollToVerticalOffset(0);
                    await Task.Delay(300);
                    var log = new FrameLog();
                    MotionHost.Attach(log);
                    for (int i = 0; i < 8; i++)
                    {
                        sv.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, i % 2 == 0 ? -120 : 120) { RoutedEvent = UIElement.PreviewMouseWheelEvent });
                        await Task.Delay(350);
                    }
                    log.On = false;
                    var gaps = log.Gaps.Skip(2).OrderBy(g => g).ToList();
                    p95[pass] = gaps[(int)(gaps.Count * .95)];
                    frames = gaps.Count;
                }
                Say(frames > 60 && p95[1] < Math.Max(25, p95[0] * 1.25), $"{page}: rolagem com p95 de {p95[1]:0.0} ms em {frames} quadros (sem as faixas, {p95[0]:0.0} ms)");
                // O último item focável da lista, trazido como o Tab traz: fica acima da faixa, não embaixo dela.
                sv.ScrollToVerticalOffset(0);
                await Task.Delay(100);
                var hidden = Focusables((DependencyObject)sv.Content).FirstOrDefault(b => b.TranslatePoint(new Point(0, b.ActualHeight), sv).Y > sv.ViewportHeight - 4);
                if (hidden != null)
                {
                    hidden.BringIntoView();
                    await Task.Delay(200);
                    double foot = hidden.TranslatePoint(new Point(0, hidden.ActualHeight), sv).Y, band = sv is SoftScroll { Fades: true } ? SoftScroll.Band(sv.ScrollableHeight, sv.ActualHeight) : 0;
                    bool atEnd = sv.VerticalOffset > sv.ScrollableHeight - 1;
                    Say(atEnd || foot <= sv.ViewportHeight - Math.Min(band, (sv.ViewportHeight - hidden.ActualHeight) / 2) + 1, $"{page}: item trazido pelo teclado para antes da faixa: {foot:0} de {sv.ViewportHeight:0}");
                }
                sv.ScrollToVerticalOffset(sv.ScrollableHeight / 2);
                await Task.Delay(300);
                await Photo("2-" + page);
            }
            code = ok ? 0 : 1;
        }
        catch (Exception e) { Log.Write(e); Console.WriteLine(e); }
        finally { System.Windows.Forms.Cursor.Position = mouse; ExitHarness(code); }
    }

    /// <summary>
    /// --orb-page: na tela de verdade, a roda anda um ícone por clique na barra, e a página do Orb se mexe, responde a uma
    /// sugestão e adormece. Não mexe no mouse, no teclado nem no microfone, e nenhum pedido é executado.
    /// </summary>
    async void RunOrbPage(string dir)
    {
        int code = 1;
        try
        {
            Directory.CreateDirectory(dir);
            var s = Settings.Current;
            s.PinIsland = true; s.OrbAlways = false; s.Animations = true;
            foreach (string id in s.Modules.Keys.ToList()) s.Modules[id] = true;
            Svc.Orb.Execute = c => Task.FromResult(("Brilho em 70%", "Tela interna"));
            var win = new IslandWindow();
            win.Show();
            await Task.Delay(1000);
            bool ok = true;
            void Say(bool good, string what) { ok &= good; Console.WriteLine($"{(good ? "ok    " : "FALHOU")} {what}"); }
            var handle = new WindowInteropHelper(win).Handle;
            double dpi = VisualTreeHelper.GetDpi(win).DpiScaleX;
            async Task Photo(string name)
            {
                var area = System.Windows.Forms.Screen.FromHandle(handle).Bounds;
                int cw = Math.Min(area.Width, (int)(860 * dpi));
                await Task.Run(() => Shot.CaptureRect(new System.Drawing.Rectangle(area.Left + (area.Width - cw) / 2, area.Top, cw, Math.Min(area.Height, (int)(340 * dpi))), dir, name));
            }

            win.OpenPage("home");
            await Task.Delay(900);
            var rail = win.NavScroller;
            void Wheel(int delta) => rail.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, delta) { RoutedEvent = UIElement.PreviewMouseWheelEvent });
            double item = IslandWindow.NavItemH, room = rail.ScrollableHeight;
            Say(room > item, $"barra com todas as seções rola {room:0} de altura ({room / item:0.0} ícones)");
            rail.ScrollToVerticalOffset(0);
            await Task.Delay(100);
            Wheel(-120);
            await Task.Delay(700);
            Say(Math.Abs(rail.VerticalOffset - item) < .5, $"um clique da roda anda um ícone: {rail.VerticalOffset:0.0} de {item:0}");
            rail.ScrollToVerticalOffset(0);
            await Task.Delay(100);
            for (int i = 0; i < 12; i++) Wheel(-120);
            await Task.Delay(900);
            Say(rail.VerticalOffset <= Math.Min(room, 3 * item) + .5 && rail.VerticalOffset > item, $"12 cliques de uma vez não disparam: {rail.VerticalOffset / item:0.0} ícones");
            for (int i = 0; i < 3; i++) { Wheel(120); await Task.Delay(500); }
            Say(rail.VerticalOffset < .5, "e três cliques voltam ao topo");

            win.OpenPage("orb");
            await Task.Delay(1500);
            bool awake = MotionHost.Active.Contains(nameof(OrbSphere));
            Say(awake, $"página aberta, o Orb se mexe ({MotionHost.Active})");
            await Photo("1-parado");
            var view = (DependencyObject)rail.Dispatcher.Invoke(() => win.PageView("orb"));
            var tile = Focusables(view).OfType<System.Windows.Controls.Button>().FirstOrDefault(b => System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("Pedir: ", StringComparison.Ordinal) && b.IsVisible);
            Say(tile != null, "há sugestões que se fazem com um clique");
            tile?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Task.Delay(900);
            Say(Svc.Orb.Turns.LastOrDefault() is { You.Length: > 0, Title: "Brilho em 70%" }, "o clique pede e a resposta entra na conversa");
            await Photo("2-resposta");
            // A mesma aura no Início é a régua: o que a página do Orb custa a mais.
            double plain = 0;
            foreach (var (mood, voice, name) in new[] { (OrbMood.Hearing, .8, "0-inicio"), (OrbMood.Hearing, .8, "3-ouvindo"), (OrbMood.Thinking, 0d, "4-pensando") })
            {
                win.OpenPage(name == "0-inicio" ? "home" : "orb");
                await Task.Delay(1200);
                Svc.Orb.Fixture(mood, voice, "Ouvindo", "");
                var log = new FrameLog();
                await Task.Delay(400);
                MotionHost.Attach(log);
                await Task.Delay(1200);
                log.On = false;
                var gaps = log.Gaps.Skip(2).OrderBy(g => g).ToList();
                double p95 = gaps[(int)(gaps.Count * .95)];
                if (plain == 0) plain = p95;
                Say(p95 < Math.Max(25, plain * 1.25), $"{name}: p95 de {p95:0.0} ms em {gaps.Count} quadros (no Início, {plain:0.0} ms)");
                await Photo(name);
            }
            Svc.Orb.Fixture(OrbMood.None, 0, "", "");
            s.EyesEnabled = false;
            Settings.Apply(SettingsChange.Behavior);
            await Task.Delay(500);
            await Photo("5-sem-olhos");
            s.EyesEnabled = true;
            Settings.Apply(SettingsChange.Behavior);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (MotionHost.Active.Contains(nameof(OrbSphere)) && clock.Elapsed.TotalSeconds < Tz.Eyes.AwakeFor + 6) await Task.Delay(250);
            Say(!MotionHost.Active.Contains(nameof(OrbSphere)), $"sem ninguém por perto, adormece em {clock.Elapsed.TotalSeconds:0} s ({MotionHost.Active})");
            code = ok ? 0 : 1;
        }
        catch (Exception e) { Log.Write(e); Console.WriteLine(e); }
        finally { ExitHarness(code); }
    }

    /// <summary>
    /// --tray: na tela de verdade, o painel de widgets encolhe e cresce com o filtro sem mudar a janela de tamanho, e a
    /// ilha volta à altura de antes. Não mexe no mouse, no teclado nem no foco: pode rodar com o PC em uso.
    /// </summary>
    async void RunTray(string dir)
    {
        int code = 1;
        try
        {
            Directory.CreateDirectory(dir);
            var s = Settings.Current;
            s.PinIsland = true; s.HomeDaily = null; s.HomeWork = null;
            var win = new IslandWindow();
            win.Show();
            await Task.Delay(1200);
            bool ok = true;
            void Say(bool good, string what) { ok &= good; Console.WriteLine($"{(good ? "ok    " : "FALHOU")} {what}"); }
            var handle = new WindowInteropHelper(win).Handle;
            double dpi = VisualTreeHelper.GetDpi(win).DpiScaleX;
            async Task Photo(string name)
            {
                var area = System.Windows.Forms.Screen.FromHandle(handle).Bounds;
                int cw = Math.Min(area.Width, (int)(1000 * dpi));
                for (int i = 0; i < 40 && win.GlassBusy; i++) await Task.Delay(15);
                await Task.Run(() => Shot.CaptureRect(new System.Drawing.Rectangle(area.Left + (area.Width - cw) / 2, area.Top, cw, area.Height), dir, name));
            }
            bool Mine(Point p) { var at = win.PointToScreen(p); return Native.WindowFromPoint(new Native.POINT { X = (int)at.X, Y = (int)at.Y }) == handle; }

            win.OpenPage("home");
            await Task.Delay(1200);
            double rest = win.CycleBox().Height;
            win.ShotEdit(false);
            await Task.Delay(1500);
            var full = win.TrayBox();
            double canvas = win.Height, grown = win.CycleBox().Height;
            Say(grown > rest + 20 * dpi, $"em edição a ilha cresce: {rest:0} para {grown:0} px");
            Say(full.Top >= grown / dpi, "e o painel fica abaixo dela");
            await Photo("1-tudo");

            var pace = System.Diagnostics.Stopwatch.StartNew();
            var gaps = new List<double>();
            void Beat(object? o, EventArgs e) { gaps.Add(pace.Elapsed.TotalMilliseconds); pace.Restart(); }
            CompositionTarget.Rendering += Beat;
            foreach (var kind in HomeBoard.Categories)
            {
                win.ShotKind(kind.Id);
                await Task.Delay(kind.Id == "plan" ? 90 : 700);      // uma troca no meio da outra
            }
            CompositionTarget.Rendering -= Beat;
            gaps.Sort();
            var small = win.TrayBox();
            Say(small.Height < full.Height * .9 && small.Top == full.Top, $"o filtro encolhe o painel: {full.Height:0} para {small.Height:0}");
            Say(win.Height == canvas, "sem mudar a janela de tamanho");
            Say(gaps.Count > 60 && gaps[(int)(gaps.Count * .95)] < 40, $"p95 de {gaps[(int)(gaps.Count * .95)]:0.0} ms em {gaps.Count} quadros");
            var below = new Point(small.X + small.Width / 2, small.Bottom + 40);
            Say(Mine(new Point(small.X + small.Width / 2, small.Y + 12)) && !Mine(below), "o que ele deixou volta a ser do app de baixo");
            await Photo("2-filtro");
            win.ShotKind(null);
            await Task.Delay(900);
            Say(Math.Abs(win.TrayBox().Height - full.Height) < 1 && Mine(below), "Tudo devolve a altura e o clique");

            win.ShotEditEnd();
            await Task.Delay(1500);
            Say(win.TrayBox().IsEmpty && Math.Abs(win.CycleBox().Height - rest) < 2, $"ao concluir, a ilha volta a {win.CycleBox().Height:0} px");
            Say(win.Height < canvas, "e a janela encolhe");
            await Photo("3-concluido");
            code = ok ? 0 : 1;
        }
        catch (Exception e) { Log.Write(e); Console.WriteLine(e); }
        finally { ExitHarness(code); }
    }

    /// <summary>
    /// --voice: carregar o reconhecimento de voz não pode segurar a ilha, desistir no meio tem de ser imediato e, depois
    /// de carregado, tem de ficar pronto. Também lê os monitores (sem mudar nada). NÃO abre o microfone.
    /// </summary>
    async void RunVoice()
    {
        int code = 1;
        try
        {
            bool ok = true;
            void Say(bool good, string what) { ok &= good; Console.WriteLine($"{(good ? "ok    " : "FALHOU")} {what}"); }
            var beat = System.Diagnostics.Stopwatch.StartNew();
            double worst = 0;
            var pulse = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(15) };
            pulse.Tick += (_, _) => { worst = Math.Max(worst, beat.Elapsed.TotalMilliseconds); beat.Restart(); };
            pulse.Start();
            await Task.Delay(200);
            worst = 0;

            var load = System.Diagnostics.Stopwatch.StartNew();
            Svc.Orb.Execute = c => Task.FromResult(("teste", c.Verb.ToString()));     // nenhum pedido vira ação aqui
            var first = Svc.Orb.PrepareAsync();
            await Task.Delay(400);
            if (first.IsCompleted) Console.WriteLine("aviso  o Windows já estava com a voz carregada: a desistência não foi testada");
            else
            {
                Svc.Orb.Talk();
                await Task.Delay(300);
                Say(Svc.Orb is { Requested: true, Awake: true, Preparing: true, Listening: false }, "tocar no microfone durante a carga mostra que está preparando");
                var quit = System.Diagnostics.Stopwatch.StartNew();
                Svc.Orb.Talk();
                while (Svc.Orb is not { Requested: false, Preparing: false } && quit.ElapsedMilliseconds < 2000) await Task.Delay(10);
                Say(quit.ElapsedMilliseconds < 500 && Svc.Orb is { Requested: false, Awake: false, Preparing: false, Listening: false }, $"desistir no meio volta em {quit.ElapsedMilliseconds} ms");
            }
            await first;
            long cold = load.ElapsedMilliseconds;
            load.Restart();
            await Svc.Orb.PrepareAsync();
            Say(load.ElapsedMilliseconds < 200, $"carga: {cold} ms na primeira vez, {load.ElapsedMilliseconds} ms depois");
            Say(worst < 250, $"maior pausa da interface: {worst:0} ms");

            // Os programas instalados entram na lista: ela tem de continuar rápida de preparar e achar os nomes.
            worst = 0;
            load.Restart();
            var apps = await AppCatalog.LoadAsync();
            long read = load.ElapsedMilliseconds;
            Say(apps.Count > 0 && worst < 250, $"{apps.Count} programas lidos do menu Iniciar em {read} ms; maior pausa {worst:0} ms");
            var lines = OrbService.Build().Lines();
            load.Restart();
            var status = await Task.Run(async () =>
            {
                using var rec = new global::Windows.Media.SpeechRecognition.SpeechRecognizer(new global::Windows.Globalization.Language(SpeechHelp.Language));
                rec.Constraints.Add(new global::Windows.Media.SpeechRecognition.SpeechRecognitionListConstraint(lines, "orb"));
                return (await rec.CompileConstraintsAsync()).Status;
            });
            Say(status == global::Windows.Media.SpeechRecognition.SpeechRecognitionResultStatus.Success && load.ElapsedMilliseconds < 1500, $"{lines.Count} frases preparadas em {load.ElapsedMilliseconds} ms ({status})");
            worst = 0;
            await Svc.Brightness.EnsureAsync();
            foreach (var d in Svc.Brightness.Devices)
                Console.WriteLine($"tela   {d.Name} · {(d.Primary ? "principal" : "secundária")} · brilho {d.Cur}/{d.Max}{(d.HasContrast ? $" · contraste {d.CCur}/{d.CMax}" : "")}");
            Say(Svc.Brightness.Devices.All(d => d.Key.Length > 0) && worst < 250, $"telas lidas com identidade; maior pausa {worst:0} ms");
            Console.WriteLine($"widget começa em: {DisplayDevice.Pick(Svc.Brightness.Devices, null)?.Name ?? "nenhuma"}");
            code = ok ? 0 : 1;
        }
        catch (Exception e) { Log.Write(e); Console.WriteLine(e); }
        finally { ExitHarness(code); }
    }

    /// <summary>
    /// --voice ouvir: abre o microfone de verdade por cerca de um minuto. A escuta constante tem de atravessar o silêncio, não pode
    /// contar como chamada para o Não perturbar, e o pedido pelo atalho tem de fechar o microfone sozinho. Nenhuma frase é
    /// executada, mostrada ou guardada.
    /// </summary>
    /// <summary>
    /// Mede o chamado pela voz em silêncio (dev): as vozes do Windows dizem o chamado e outras frases direto na memória, em
    /// ritmos e tons diferentes, com e sem ruído. Não abre o microfone nem toca som. <c>--voice chamado</c>
    /// </summary>
    async void RunCall()
    {
        int code = 1;
        try
        {
            var rng = new Random(7);
            bool ok = true;
            void Say(bool good, string what) { ok &= good; Console.WriteLine($"{(good ? "ok    " : "FALHOU")} {what}"); }
            string[] calls = { "E aí, Orb", "E aí Orb!", "E aí, órbi", "e aí orbe" };
            string[] others =
            {
                "e aí, tudo bem?", "e aí, beleza?", "e aí, pessoal, tudo certo com vocês hoje?", "eu acho que a hora de sair é agora", "agora não dá, depois eu vejo isso", "e agora, o que a gente faz?",
                "a órbita do planeta é bem longa", "ele absorve muito rápido o conteúdo", "o jogo de ontem foi muito bom, você viu o gol no final?", "preciso comprar arroz, feijão, café e pão", "e aí ele foi embora sem falar nada",
                "e aí o Jorge chegou atrasado", "ei, olha só isso aqui", "que horas são? acho que já são quase nove horas", "o Orlando mora em Olinda", "e aí, amor, chegou bem?", "hoje eu vou dormir mais cedo porque amanhã acordo às seis", "ai, que dor de cabeça"
            };
            var voices = global::Windows.Media.SpeechSynthesis.SpeechSynthesizer.AllVoices.Where(v => v.Language == "pt-BR").ToList();
            if (voices.Count == 0) { Console.WriteLine("aviso  sem voz em português no Windows: nada para medir"); ExitHarness(0); return; }
            async Task<byte[]> Speak(global::Windows.Media.SpeechSynthesis.VoiceInformation voice, string text, double rate, double pitch, double noise)
            {
                using var synth = new global::Windows.Media.SpeechSynthesis.SpeechSynthesizer { Voice = voice };
                string ssml = string.Create(CultureInfo.InvariantCulture, $"<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xml:lang='pt-BR'><prosody rate='{rate}' pitch='{pitch:+0;-0}%'>{text}</prosody></speak>");
                using var made = await synth.SynthesizeSsmlToStreamAsync(ssml);
                using var ms = new MemoryStream();
                await made.AsStreamForRead().CopyToAsync(ms);
                var wav = ms.ToArray();
                if (BitConverter.ToInt32(wav, 24) != CallPrint.Rate) throw new InvalidOperationException("a voz do Windows não veio em 16 kHz");
                const int lead = 24000;
                var pcm = new byte[wav.Length - 44 + lead + 48000];
                double gain = .25 + rng.NextDouble() * .7;
                for (int i = 0; i + 1 < pcm.Length; i += 2)
                {
                    int k = i - lead + 44;
                    double v = (k >= 44 && k + 1 < wav.Length ? BitConverter.ToInt16(wav, k) / 32768.0 * gain : 0) + noise * (rng.NextDouble() * 2 - 1);
                    BitConverter.TryWriteBytes(pcm.AsSpan(i), (short)Math.Clamp(v * 32767, -32767, 32767));
                }
                return pcm;
            }
            foreach (var me in voices)
            {
                var lesson = new CallLesson();
                var into = new CallFrames((t, l) => lesson.Push(t, l));
                foreach (var (text, rate, pitch) in new[] { (0, 1.0, 0.0), (0, .88, 6.0), (1, 1.12, -5.0), (0, 1.05, 10.0), (2, 1.0, -8.0), (1, .95, 3.0) }) into.Push(await Speak(me, calls[text], rate, pitch, .003));
                foreach (string other in CallLesson.Others)
                    for (int told = lesson.Told, n = 0; lesson.Told == told && lesson.Profile == null && n < 3; n++) into.Push(await Speak(me, other, 1, 0, .003));
                if (lesson.Profile is not { } profile) { Say(false, $"{me.DisplayName}: a lição não terminou ({lesson.Kept} chamados, {lesson.Told} frases)"); continue; }
                async Task<(double Alone, double Backed)> Rate(IEnumerable<(global::Windows.Media.SpeechSynthesis.VoiceInformation Who, string Text, double Rate, double Pitch)> said, double noise)
                {
                    var heard = new List<byte[]>();
                    foreach (var s in said) heard.Add(await Speak(s.Who, s.Text, s.Rate, s.Pitch, noise));
                    var far = await Task.Run(() => heard.AsParallel().WithDegreeOfParallelism(4).Select(pcm =>
                    {
                        var spot = new CallSpotter { Profile = profile };
                        double best = double.PositiveInfinity;
                        new CallFrames((t, l) => best = Math.Min(best, spot.Push(t, l))).Push(pcm);
                        return best;
                    }).ToList());
                    return ((double)far.Count(f => f <= profile.Strict) / far.Count, (double)far.Count(f => f <= profile.Loose) / far.Count);
                }
                var ways = (from c in calls from r in new[] { .85, 1.0, 1.2 } from p in new[] { -10.0, 8 } select (me, c, r, p)).ToList();
                var (quiet, _) = await Rate(ways, .003);
                var (noisy, backed) = await Rate(ways, .008);
                var (glued, _) = await Rate(new[] { "E aí, Orb, manda mensagem para o Daniel", "E aí, Orb, aumenta o volume", "então tá bom. E aí, Orb!" }.Select(t => (me, t, 1.0, 0.0)), .004);
                var (wrong, close) = await Rate(from o in others from r in new[] { .95, 1.15 } select (me, o, r, 2.0), .004);
                var strangers = voices.Where(v => v.Id != me.Id).ToList();
                var (foreign, _) = strangers.Count == 0 ? (0, 0) : await Rate(from v in strangers from t in others.Concat(calls) select (v, t, 1.0, 0.0), .004);
                Say(quiet >= .9 && glued >= .9, $"{me.DisplayName}: atende {quiet:P0} dos chamados, {noisy:P0} com ruído ({backed:P0} se o Windows também ouvir) e {glued:P0} colados a um pedido");
                Say(wrong <= .03 && foreign <= .03, $"{me.DisplayName}: confunde {wrong:P0} das outras frases ({close:P0} só se o Windows também errar) e {foreign:P0} do que outra pessoa diz");
            }
            code = ok ? 0 : 1;
        }
        catch (Exception e) { Log.Write(e); Console.WriteLine(e); }
        finally { ExitHarness(code); }
    }

    /// <summary>--voice proprio: o ouvido próprio do começo ao fim, em tempo real, com as vozes do Windows no lugar do microfone. Não abre nada e não toca som.</summary>
    async void RunOwn()
    {
        int code = 1;
        try
        {
            bool ok = true;
            void Say(bool good, string what) { ok &= good; Console.WriteLine($"{(good ? "ok    " : "FALHOU")} {what}"); }
            var orb = Svc.Orb;
            var voices = global::Windows.Media.SpeechSynthesis.SpeechSynthesizer.AllVoices.Where(v => v.Language == "pt-BR").ToList();
            if (voices.Count == 0 || !await orb.Own.LoadAsync()) { Console.WriteLine("aviso  sem voz em português ou sem o modelo: nada para medir"); ExitHarness(0); return; }
            var done = new List<OrbCommand>();
            long doneAt = 0, spokeAt = 0;
            orb.Execute = c => { done.Add(c); doneAt = Environment.TickCount64; return Task.FromResult(("Feito", "")); };
            orb.Own.Fed = true;
            // As permissões da pessoa não valem aqui: a segunda escuta mandaria estas vozes para a internet.
            Settings.Current.OrbOnline = Settings.Current.OrbAiListens = false;
            Settings.Current.OrbAi = "";
            Settings.Current.Modules["orb"] = Settings.Current.OrbAlways = Settings.Current.OrbFollow = true;
            orb.Start();
            System.Collections.Concurrent.ConcurrentQueue<float> queue = new(), echo = new();
            using var stop = new CancellationTokenSource();
            var rng = new Random(5);
            _ = Task.Run(async () =>
            {
                // No ritmo do microfone: 40 ms de som a cada 40 ms, com o ruído fraco da sala.
                var clock = System.Diagnostics.Stopwatch.StartNew();
                for (long n = 1; !stop.IsCancellationRequested; n++)
                {
                    var block = new float[640];
                    for (int i = 0; i < block.Length; i++) block[i] = (queue.TryDequeue(out float v) ? v : 0) + (echo.TryDequeue(out float e) ? e : 0) + (float)(rng.NextDouble() - .5) * .002f;
                    orb.Own.Push(block);
                    if (n * 40 - clock.ElapsedMilliseconds is > 0 and var ahead) await Task.Delay((int)ahead);
                }
            });
            async Task<bool> Until(Func<bool> when, int limit)
            {
                for (long end = Environment.TickCount64 + limit; !when() && Environment.TickCount64 < end;) await Task.Delay(20);
                return when();
            }
            // As vozes do Windows leem "Orb" como "ólb" ou "ób": o chamado é dito pela voz do Orb, que o pronuncia como gente.
            var natural = OrbVoice.Source();
            async Task Speak(global::Windows.Media.SpeechSynthesis.VoiceInformation who, string text, float top)
            {
                List<float> pcm;
                if (natural != null && text.StartsWith("Órbi", StringComparison.Ordinal))
                {
                    int voice = who.DisplayName.Contains("Maria") ? 3 : 8;
                    var made = await Task.Run(() => natural.Say(text, voice, 1.05f, 5, default));
                    double step = natural.Rate / 16000.0;
                    pcm = Enumerable.Range(0, (int)(made.Length / step)).Select(i => made.AsSpan((int)(i * step), Math.Max(1, Math.Min(made.Length, (int)((i + 1) * step)) - (int)(i * step))).ToArray().Average()).ToList();
                }
                else
                {
                    using var synth = new global::Windows.Media.SpeechSynthesis.SpeechSynthesizer { Voice = who };
                    using var made = await synth.SynthesizeTextToStreamAsync(text);
                    using var ms = new MemoryStream();
                    await made.AsStreamForRead().CopyToAsync(ms);
                    var wav = ms.ToArray();
                    pcm = Enumerable.Range(0, (wav.Length - 44) / 2).Select(i => BitConverter.ToInt16(wav, 44 + i * 2) / 32768f).ToList();
                }
                while (pcm.Count > 0 && Math.Abs(pcm[^1]) < .01f) pcm.RemoveAt(pcm.Count - 1);
                float peak = pcm.Max(Math.Abs);
                foreach (float v in pcm) queue.Enqueue(v * top / peak);
                await Until(() => queue.IsEmpty, 20_000);
                spokeAt = Environment.TickCount64;
            }
            void Quiet(int ms) { for (int i = 0; i < ms * 16; i++) queue.Enqueue(0); }
            async Task Fresh() { await Until(() => queue.IsEmpty, 5000); orb.Rest(); done.Clear(); await Task.Delay(1500); }
            Say(await Until(() => orb.Listening && orb.Unaided, 5000), "a escuta é do ouvido próprio, sem o reconhecedor do Windows");
            // 0,02 é o volume medido no microfone do notebook com a pessoa a um metro.
            string only = Environment.GetEnvironmentVariable("ORB_VOZ") ?? "";
            // ORB_ECO: o Orb responde em voz alta, e a voz dele volta pelo microfone, mais baixa ou mais alta que a da pessoa. Não toca som.
            if (Environment.GetEnvironmentVariable("ORB_ECO") is { Length: > 0 })
            {
                float back = 0;
                Settings.Current.OrbAloud = true;
                orb.Silenced = () => false;
                int told = 0;
                orb.Voicing.Play = async (pcm, rate, _, token) =>
                {
                    told++;
                    if (Environment.GetEnvironmentVariable("ORB_ECO") == "destapado") orb.Own.Uncover();      // a prova de que o teste acusa
                    for (long i = 0, n = pcm.Length * 16000L / rate; i < n; i++) echo.Enqueue(pcm[(int)(i * rate / 16000)] * back);
                    try { await Task.Delay(pcm.Length * 1000 / rate, token); } finally { echo.Clear(); }
                };
                orb.Execute = c => { done.Add(c); doneAt = Environment.TickCount64; return Task.FromResult(c.Verb switch { OrbVerb.Timer => ("Timer de 15 minutos", "Termina às 15:04."), OrbVerb.Brightness => ("Brilho em 70%", ""), _ => ("Volume em 20%", "") }); };
                Say(await orb.Voicing.LoadAsync(), "a voz carregou");
                if (Environment.GetEnvironmentVariable("ORB_RASTRO") == "1")
                {
                    string shown = "";
                    orb.Changed += () => { string now = $"{orb.Mood} | {orb.Reply.Title} | {orb.Reply.Text} | ouviu {orb.Heard} | alto {orb.Voicing.Aloud}"; if (now != shown) Console.WriteLine($"    {Environment.TickCount64 % 1000000} {shown = now}"); };
                    orb.Own.Drafted += t => Console.WriteLine($"    {Environment.TickCount64 % 1000000} rascunho: {t}");
                }
                // ORB_ECO=carta: "Posso enviar para Maria?" dito em voz alta volta pelo microfone. O WhatsApp é de mentira.
                if (Environment.GetEnvironmentVariable("ORB_ECO") == "carta")
                {
                    var sent = new List<string>();
                    WhatsApp.Installed = () => true; WhatsApp.Launch = _ => { };
                    WhatsApp.Search = (to, _, text, open, _) => { sent.Add($"{to}: {text}"); open(); return Task.FromResult(new WhatsAppFound(WhatsAppPick.Sent, [], to)); };
                    Svc.Contacts.Replace([new Contact { Name = "Maria" }]);
                    // Como o SpeakerSound: a voz do Orb também mexe no medidor do PC, e ele a lembra por 4 s.
                    long loudAt = -60_000;
                    orb.Own.Playing = () => { long now = Environment.TickCount64; if (orb.Voicing.Aloud) loudAt = now; return now - loudAt < 4000; };
                    foreach (var (who, top) in voices.Where(v => v.DisplayName.Contains(only)).Select(v => (v, .05f)))
                        foreach (float loud in new[] { .02f, .15f, .6f })
                            foreach (string reply in new[] { "sim", "não", "" })
                            {
                                back = loud;
                                string name = $"{who.DisplayName.Replace("Microsoft ", "")}, eco {loud}, \"{reply}\":";
                                await Fresh(); orb.NewChat(); sent.Clear(); told = 0; loudAt = -60_000;
                                await Speak(who, "Órbi!", top);
                                if (!await Until(() => orb.Attentive, 2500)) { Say(false, name + " chamado"); continue; }
                                await Task.Delay(500);
                                await Speak(who, "manda mensagem para Maria dizendo cheguei em casa", top);
                                bool asks = await Until(() => orb.Letter is { Stage: ReplyStage.Confirm }, 15_000);
                                Say(asks && Environment.TickCount64 - spokeAt < 3500, $"{name} pergunta {Environment.TickCount64 - spokeAt} ms depois da fala");
                                if (!asks) { Say(false, $"{name} não perguntou ({orb.Reply}; ouviu {orb.Heard})"); continue; }
                                bool spoke = await Until(() => orb.Voicing.Aloud, 4000);
                                await Until(() => !orb.Voicing.Aloud, 8000);
                                await Task.Delay(reply.Length > 0 ? 900 : 2600);
                                bool still = spoke && sent.Count == 0 && orb is { Attentive: true, Pending: { Confirm: true, Again: false } } && orb.Letter is { } card && card.Note.StartsWith("Diga \"sim\"");
                                Say(still, $"{name} a própria pergunta não conta como resposta ({(spoke ? "falou" : "calado")}; {orb.Letter?.Note}; ouviu {orb.Heard})");
                                if (reply.Length > 0) await Speak(who, reply, top);
                                await Until(() => sent.Count > 0 || orb.Pending == null, reply.Length > 0 ? 6000 : 34_000);
                                await Until(() => orb.Voicing.Aloud, 1500); await Until(() => !orb.Voicing.Aloud, 6000); await Task.Delay(1200);
                                Say(orb.Pending == null && (reply == "sim" ? sent is ["Maria: Cheguei em casa."] : sent.Count == 0) && (reply != "" || orb.Reply.Title.StartsWith("Não enviei")), $"{name} {(reply == "sim" ? "manda uma vez" : "não manda")} ({string.Join(",", sent)}; {orb.Reply.Title}; ouviu {orb.Heard})");
                            }
                    stop.Cancel();
                    ExitHarness(ok ? 0 : 1);
                    return;
                }
                foreach (var (who, top) in voices.Where(v => v.DisplayName.Contains(only)).Select(v => (v, .05f)))
                    foreach (float loud in new[] { .02f, .15f, .6f })
                    {
                        back = loud;
                        Settings.Current.OrbVoiceKind = (Settings.Current.OrbVoiceKind + 3) % 10;
                        string name = $"{who.DisplayName.Replace("Microsoft ", "")}, eco {loud}, {OrbVoice.Names[Settings.Current.OrbVoiceKind]}:";
                        await Fresh(); told = 0;
                        await Speak(who, "Órbi!", top);
                        if (!await Until(() => orb.Attentive, 2500)) { Say(false, name + " chamado"); continue; }
                        await Task.Delay(500);
                        foreach (var (ask, verb) in new[] { ("abaixa o volume para vinte por cento", OrbVerb.Volume), ("timer de quinze minutos", OrbVerb.Timer), ("brilho em setenta por cento", OrbVerb.Brightness) })
                        {
                            done.Clear(); told = 0;
                            await Speak(who, ask, top);
                            await Until(() => done.Count > 0, 6000);
                            bool spoke = await Until(() => orb.Voicing.Aloud, 4000);
                            long first = Environment.TickCount64 - doneAt;
                            await Until(() => !orb.Voicing.Aloud, 8000);
                            // O tempo de obedecer a si mesmo, se fosse o caso.
                            await Task.Delay(2600);
                            Say(spoke && told == 1 && done.Count == 1 && done[0].Verb == verb, $"{name} \"{ask}\" feito uma vez e respondido em voz alta {first} ms depois ({done.Count} vezes; {string.Join(",", done.Select(d => d.Verb))}; {orb.Reply.Title})");
                            await Until(() => orb.Attentive && orb.Brief, 5000);
                        }
                        done.Clear();
                        await Speak(who, "abaixa a geladeira amarela", top);
                        await Until(() => orb.Voicing.Busy, 3000); await Until(() => !orb.Voicing.Busy, 6000); await Task.Delay(1500);
                        Say(done.Count == 0, $"{name} não faz nada com o que não entendeu ({orb.Reply.Title})");
                        // Chamar por cima da voz a interrompe.
                        await Fresh(); await Speak(who, "Órbi!", top); await Until(() => orb.Attentive, 2500); await Task.Delay(500);
                        await Speak(who, "timer de quinze minutos", top);
                        bool aloud = await Until(() => orb.Voicing.Aloud, 9000);
                        done.Clear();
                        var scored = orb.Own.Scored;
                        double near = -99;
                        orb.Own.Scored = (n, ms) => { near = Math.Max(near, n); scored?.Invoke(n, ms); };
                        await Task.Delay(300);
                        await Speak(who, "Órbi!", top);
                        bool hushed = await Until(() => !orb.Voicing.Aloud && orb.Attentive && !orb.Brief, 1500);
                        Console.WriteLine($"medida {name} chamar por cima da voz: {(aloud && hushed ? "interrompe" : "não interrompe")} (nota {near:0.0}, {(aloud ? "falava" : "calado")})");
                        orb.Own.Scored = scored;
                        await Task.Delay(1500);
                        Say(done.Count == 0, $"{name} interromper não faz pedido nenhum ({string.Join(",", done.Select(d => $"{d.Verb} {d.To} {d.By} {d.Arg}"))}; ouviu \"{orb.Heard}\"; {orb.Reply.Title})");
                    }
                stop.Cancel();
                using var me = System.Diagnostics.Process.GetCurrentProcess();
                Console.WriteLine($"memória do processo: {me.PrivateMemorySize64 >> 20} MB");
                ExitHarness(ok ? 0 : 1);
                return;
            }
            foreach (var (who, top) in voices.Where(v => v.DisplayName.Contains(only)).SelectMany(v => new[] { (v, .4f), (v, .02f) }))
            {
                string name = $"{who.DisplayName.Replace("Microsoft ", "")}, pico {top}:";
                await Fresh();
                await Speak(who, "Órbi!", top);
                bool awake = await Until(() => orb.Attentive, 2500);
                Say(awake, $"{name} chamado atende em {Environment.TickCount64 - spokeAt} ms");
                if (!awake) continue;
                await Task.Delay(700);
                await Speak(who, "abaixa o volume para vinte por cento", top);
                await Until(() => done.Count > 0, 6000);
                Say(done is [{ Verb: OrbVerb.Volume, To: 20 }], $"{name} pedido feito {doneAt - spokeAt} ms depois da fala ({string.Join(",", done)}; {orb.Heard})");
                done.Clear();
                bool more = await Until(() => orb.Attentive && orb.Brief, 8000);
                await Speak(who, "aumenta o brilho", top);
                await Until(() => done.Count > 0, 6000);
                Say(more && done is [{ Verb: OrbVerb.Brightness, By: > 0 }], $"{name} emenda outro pedido sem chamar ({string.Join(",", done)}; {orb.Heard})");
                await Fresh();
                await Speak(who, "Órbi, coloca o brilho em trinta por cento", top);
                await Until(() => done.Count > 0, 6000);
                Say(done is [{ Verb: OrbVerb.Brightness, To: 30 }], $"{name} chamado e pedido numa fala só ({string.Join(",", done)}; {orb.Heard})");
                await Fresh();
                await Speak(who, "Órbi!", top);
                await Until(() => orb.Attentive, 2500);
                await Task.Delay(500);
                await Speak(who, "abaixa o volume para", top);
                Quiet(900);
                await Speak(who, "vinte por cento", top);
                await Until(() => done.Count > 0, 6000);
                Say(done is [{ Verb: OrbVerb.Volume, To: 20 }], $"{name} pausa antes do número não corta o pedido ({string.Join(",", done)})");
                done.Clear();
                await Until(() => orb.Answering, 3000);
                await Speak(who, "abre o painel de controle", top);
                await Until(() => done.Count > 0, 6000);
                Say(done.Count == 1, $"{name} pedido emendado com a resposta ainda na tela ({string.Join(",", done)}; {orb.Reply.Title})");
                done.Clear();
                await Until(() => orb.Attentive && orb.Brief, 8000);
                await Speak(who, "fecha o painel de controle", top);
                await Until(() => done.Count > 0 || orb.Reply.Title.Contains("fechar"), 6000);
                Say(done is [{ Verb: OrbVerb.Quit, Arg: "Control Panel" }], $"{name} abrir e, sem chamar de novo, fechar ({string.Join(",", done)}; {orb.Reply})");
                done.Clear();
                await Until(() => orb.Attentive && orb.Brief, 8000);
                // O Claude está aberto neste PC, e o nome dele quase sempre sai mal lido: tem de fechar ou perguntar.
                await Speak(who, "fecha o claude", top);
                await Until(() => done.Count > 0 || orb.Reply.Title.Contains("fechar") || orb.Reply.Title == "Não entendi", 6000);
                string asked = orb.Reply.Title;
                if (done.Count == 0 && asked.Contains("fechar")) { await Task.Delay(700); await Speak(who, "sim", top); await Until(() => done.Count > 0, 6000); }
                Console.WriteLine($"medida {name} fechar o Claude: {(done is [{ Verb: OrbVerb.Quit, Arg: "Claude" }] ? "certo" : done.Count == 0 ? "não fez" : "ERRADO")} ({asked}; ouviu {orb.Heard})");
                Say(done.All(c => c is { Verb: OrbVerb.Quit, Arg: "Claude" }), $"{name} nome mal lido nunca fecha outro programa ({string.Join(",", done)})");
                var opened = OrbService.Opened;
                OrbService.Opened = () => ["NVIDIA App", "Google Chrome", "WhatsApp", "Claude"];
                foreach (var (ask, app) in new[] { ("fechar o enevídia", "NVIDIA App"), ("fechar o gúgol", "Google Chrome"), ("fecha o uatizápi", "WhatsApp") })
                {
                    await Fresh();
                    await Speak(who, "Órbi!", top);
                    await Until(() => orb.Attentive, 2500);
                    await Task.Delay(500);
                    await Speak(who, ask, top);
                    await Until(() => done.Count > 0 || orb.Reply.Title.Contains("fechar"), 6000);
                    Say(done is [{ Verb: OrbVerb.Quit } shut] && shut.Arg == app || done.Count == 0 && orb.Reply.Title.Contains("fechar"), $"{name} \"{ask}\" fecha ou pergunta ({(done.Count > 0 ? "fecha " + string.Join(",", done.Select(d => d.Arg)) : orb.Reply.Title)}; ouviu {orb.Heard})");
                }
                OrbService.Opened = opened;
                // A mensagem falada: aparece, pergunta e só sai com o sim. O WhatsApp é de mentira.
                var (search, installed, launch, people) = (WhatsApp.Search, WhatsApp.Installed, WhatsApp.Launch, Svc.Contacts.Items);
                var sent = new List<string>();
                WhatsApp.Installed = () => true; WhatsApp.Launch = _ => { };
                WhatsApp.Search = (to, _, text, open, _) => { sent.Add($"{to}: {text}"); open(); return Task.FromResult(new WhatsAppFound(WhatsAppPick.Sent, [], to)); };
                Svc.Contacts.Replace([new Contact { Name = "Maria" }]);
                foreach (var (reply, goes) in new[] { ("pode enviar", true), ("não", false), ("sim", true), ("cancelar", false) })
                {
                    await Fresh(); orb.NewChat(); sent.Clear();
                    await Speak(who, "Órbi!", top);
                    await Until(() => orb.Attentive, 2500);
                    await Task.Delay(500);
                    await Speak(who, "manda mensagem para Maria dizendo cheguei em casa", top);
                    bool asks = await Until(() => orb.Letter is { Stage: ReplyStage.Confirm } && orb.Attentive, 7000);
                    if (!asks) { Say(sent.Count == 0, $"{name} mensagem mal ouvida não sai ({orb.Reply}; ouviu {orb.Heard})"); continue; }
                    string shown = orb.Letter!.Who + ": " + orb.Letter.Text;
                    await Task.Delay(700);
                    await Speak(who, reply, top);
                    await Until(() => sent.Count > 0 || orb.Reply.Title == "Envio cancelado", 6000);
                    Say(goes ? sent.Count == 1 && sent[0] == shown : sent.Count == 0 && orb.Pending == null, $"{name} mostra \"{shown}\", ouve \"{reply}\" e {(goes ? "manda" : "não manda")} ({string.Join(",", sent)}; {orb.Reply.Title}; ouviu {orb.Heard})");
                }
                (WhatsApp.Search, WhatsApp.Installed, WhatsApp.Launch) = (search, installed, launch);
                Svc.Contacts.Replace(people);
                orb.NewChat();
                await Fresh();
                await Speak(who, "Órbi!", top);
                await Until(() => orb.Attentive, 2500);
                await Task.Delay(500);
                await Speak(who, "abre o painel de controle", top);
                await Until(() => done.Count > 0, 6000);
                done.Clear();
                await Until(() => orb.Attentive && orb.Brief, 8000);
                await Speak(who, "abaixa a geladeira amarela", top);
                await Until(() => orb.Reply.Title == "Não entendi", 6000);
                Say(orb.Attentive && done.Count == 0 && orb.Reply.Title == "Não entendi", $"{name} pedido mal ouvido: diz o que ouviu e espera a repetição ({orb.Reply})");
                await Fresh();
                foreach (string talk in new[] { "e aí, tudo bem?", "a hora do almoço já passou, vamos logo", "abaixa o volume dessa televisão", "ele comprou um carro novo" }) { await Speak(who, talk, top); await Task.Delay(900); }
                Say(!orb.Awake && done.Count == 0, $"{name} conversa não acorda nem executa");
            }
            stop.Cancel();
            using var self = System.Diagnostics.Process.GetCurrentProcess();
            Console.WriteLine($"memória do processo: {self.PrivateMemorySize64 >> 20} MB");
            code = ok ? 0 : 1;
        }
        catch (Exception e) { Console.WriteLine("FALHOU " + e); }
        ExitHarness(code);
    }

    async void RunListen()
    {
        int code = 1;
        try
        {
            bool ok = true;
            void Say(bool good, string what) { ok &= good; Console.WriteLine($"{(good ? "ok    " : "FALHOU")} {what}"); }
            async Task<long> Until(Func<bool> when, int limit)
            {
                var t = System.Diagnostics.Stopwatch.StartNew();
                while (!when() && t.ElapsedMilliseconds < limit) await Task.Delay(20);
                return t.ElapsedMilliseconds;
            }
            static List<string> Holders()
            {
                using var en = new NAudio.CoreAudioApi.MMDeviceEnumerator();
                var names = new List<string>();
                foreach (var dev in en.EnumerateAudioEndPoints(NAudio.CoreAudioApi.DataFlow.Capture, NAudio.CoreAudioApi.DeviceState.Active))
                    for (int i = 0; i < dev.AudioSessionManager.Sessions.Count; i++)
                        if (dev.AudioSessionManager.Sessions[i] is { State: NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive } s && s.GetProcessID != 0)
                            names.Add(System.Diagnostics.Process.GetProcessById((int)s.GetProcessID).ProcessName);
                return names;
            }
            int asked = 0;
            Svc.Orb.Execute = _ => { asked++; return Task.FromResult(("teste", "")); };
            MicStall.Old = 12_000;
            OrbService.FirstWait = TimeSpan.FromSeconds(8);
            Svc.Audio.Start();
            var quiet = await Task.Run(Holders);
            Console.WriteLine($"microfone antes: {(quiet.Count == 0 ? "livre" : string.Join(", ", quiet))}");

            Settings.Current.OrbAlways = true;
            Svc.Orb.Start();
            long first = await Until(() => Svc.Orb.Listening || Svc.Orb.Error != null, 20000);
            Say(Svc.Orb is { Listening: true, Awake: false }, $"\"Escutar sempre\" abre o microfone em {first} ms, sem atender ninguém {Svc.Orb.Error}");
            // Quanto do tempo a escuta fica fechada nas renovações, visto de fora a cada 5 ms.
            var span = System.Diagnostics.Stopwatch.StartNew();
            var self = System.Diagnostics.Process.GetCurrentProcess();
            double Cpu() { self.Refresh(); return self.TotalProcessorTime.TotalMilliseconds + System.Diagnostics.Process.GetProcessesByName("SpeechRuntime").Sum(p => p.TotalProcessorTime.TotalMilliseconds); }
            double cpu = Cpu(), shut = 0, last = 0;
            while (span.ElapsedMilliseconds < 24000)
            {
                await Task.Delay(5);
                double now = span.Elapsed.TotalMilliseconds;
                if (!Svc.Orb.Listening) shut += now - last;
                last = now;
            }
            Say(Svc.Orb.Listening && shut < 2000, $"continua ouvindo depois de 24 s; {Svc.Orb.Renewals} renovações, {shut:0} ms fechado, processador {(Cpu() - cpu) / span.ElapsedMilliseconds * 100:0.0}% de um núcleo");
            Console.WriteLine($"microfone agora: {string.Join(", ", await Task.Run(Holders))}");
            Say(Svc.Audio.MicApps.Except(quiet).Count() == 0, $"a escuta do Orb não conta como chamada (vistos: {string.Join(", ", Svc.Audio.MicApps)})");

            // A lição usa o ouvido do chamado, e não o reconhecedor do Windows. Aqui ninguém fala: basta entrar som e desistir.
            int heard = 0;
            bool shown = false;
            Svc.Orb.Teach();
            for (int i = 0; i < 40; i++) { await Task.Delay(100); if (Svc.Orb.Ear.Hears) heard++; shown |= Svc.Orb.Reply.Title.StartsWith("Diga ", StringComparison.Ordinal) && Svc.Orb.Mood is OrbMood.Waiting or OrbMood.Hearing; }
            Say(Svc.Orb.Teaching && shown && heard > 5 && (await Task.Run(Holders)).Contains(self.ProcessName), $"ensinar a voz abre o microfone e pede o chamado (som em {heard} de 40 medidas; {(Svc.Orb.Teaching ? "ensinando" : "parado")}, \"{Svc.Orb.Reply.Title}\", {Svc.Orb.Mood})");
            Svc.Orb.Teach();
            long after = await Until(() => Svc.Orb.Listening, 15000);
            Say(!Svc.Orb.Teaching && Svc.Orb is { Listening: true, Awake: false } && !(await Task.Run(Holders)).Contains(self.ProcessName), $"desistir fecha a lição, e a escuta volta em {after} ms");

            // A gravação para a IA divide o microfone com a escuta. O que ela ouvir aqui é descartado.
            var clip = new VoiceClip(() => { }, _ => { });
            await Task.Delay(1500);
            bool shared = !clip.Failed && Svc.Orb.Listening && (await Task.Run(Holders)).Contains(self.ProcessName);
            clip.Stop();
            await Task.Delay(400);
            Say(shared && !(await Task.Run(Holders)).Contains(self.ProcessName), "a gravação para a IA abre junto com a escuta e fecha ao parar");

            // O defeito que obrigava a religar a chave: a sessão renovada no meio de um pedido desligava o vigia. Agora o
            // fim de cada pedido troca a sessão, e o vigia segue ligado com ou sem alguém falando.
            await Until(() => !Svc.Orb.Awake, 60000);
            int fresh = Svc.Orb.Renewals;
            Svc.Orb.Talk();
            await Until(() => Svc.Orb.Listening, 5000);
            _ = Svc.Orb.StartAsync();
            await Until(() => !Svc.Orb.Listening, 1000);
            await Until(() => Svc.Orb.Listening, 5000);
            bool kept = Svc.Orb is { Awake: true, Watched: true };
            long ended = await Until(() => !Svc.Orb.Awake, 60000);
            await Task.Delay(300);
            await Until(() => Svc.Orb.Listening, 5000);
            Say(kept && Svc.Orb is { Listening: true, Watched: true } && Svc.Orb.Renewals > fresh, $"renovada no meio do pedido, segue vigiada; o pedido acabou em {ended} ms e a escuta recomeçou");
            int later = Svc.Orb.Renewals;
            await Until(() => Svc.Orb.Renewals > later, 20000);
            Say(Svc.Orb.Renewals > later, "sem ninguém falar, a sessão volta a ser trocada sozinha");

            // Alguém falou com o Orb durante o teste: atendendo, ele fica aberto de propósito. Espera terminar.
            if (Svc.Orb.Awake) Console.WriteLine($"atendendo um pedido de verdade; terminou em {await Until(() => !Svc.Orb.Awake, 12000)} ms");
            Settings.Current.OrbAlways = false;
            Settings.Apply(SettingsChange.Behavior);
            long off = await Until(() => Svc.Orb is { Listening: false, Requested: false }, 5000);
            Say(!Svc.Orb.Listening && off < 500, $"desligar fecha o microfone em {off} ms");
            Svc.Orb.Talk();
            long tap = await Until(() => Svc.Orb is { Listening: true, Reply.Title: "Pode falar" }, 5000);
            Say(Svc.Orb is { Listening: true, Awake: true, Reply.Title: "Pode falar" }, $"o atalho está pronto para ouvir em {tap} ms");
            long rest = await Until(() => Svc.Orb is { Listening: false, Awake: false }, 20000);      // só sem escuta seria a troca de sessão
            Say(!Svc.Orb.Listening && !Svc.Orb.Awake && (asked > 0 || Svc.Orb.Reply.Title == "Não entendi" || rest is > 7000 and < 10000), $"sem pedido, o microfone fecha sozinho em {rest} ms{(Svc.Orb.Awake ? "; seguia atendendo" : "")} \"{Svc.Orb.Reply.Title}\"");
            Console.WriteLine($"pedidos entendidos durante o teste (não executados): {asked}");
            code = ok ? 0 : 1;
        }
        catch (Exception e) { Log.Write(e); Console.WriteLine(e); }
        finally { ExitHarness(code); }
    }

    /// <summary>
    /// --voice whatsapp-ilha "Nome": ENVIA de verdade quatro mensagens de teste a essa pessoa pelo caminho da ilha (o
    /// pedido escrito): texto comum, uma lista com emoji, passos numerados e parágrafos.
    /// </summary>
    async void RunWhatsAppChat(string name)
    {
        int code = 1;
        try
        {
            WhatsApp.Search = (find, exact, text, open, token) => WhatsAppSearch.RunAsync(find, exact, text, open, token);
            WhatsApp.Launch = link => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(link) { UseShellExecute = true })?.Dispose();
            var orb = Svc.Orb;
            bool ok = true;
            WhatsAppSearch.Trace = (shown, want) => Console.WriteLine($"  campo: {JsonSerializer.Serialize(shown)}\n  texto: {JsonSerializer.Serialize(want)}");
            foreach (string text in new[] { $"teste pela ilha às {DateTime.Now:HH:mm:ss}", "lista de compras: arroz, feijão, café 😀 e pão 100%", "primeiro acordar, segundo tomar café e terceiro ir trabalhar", "Prezado,\n\nConfirmo a reunião.\n\nAtenciosamente." })
            {
                var time = System.Diagnostics.Stopwatch.StartNew();
                await orb.WriteAsync($"manda mensagem pro {name}");
                await orb.WriteAsync(text);
                ok &= orb.Turns[^1].Sent && !WhatsAppSearch.Joined;
                if (WhatsAppSearch.Joined) Console.WriteLine("FALHOU as linhas se juntaram no campo");
                Console.WriteLine($"{(orb.Turns[^1].Sent ? "ok    " : "FALHOU")} {time.ElapsedMilliseconds} ms: {orb.Turns[^1].Title}. {orb.Turns[^1].Text.Replace("\n", " / ")}");
            }
            code = ok ? 0 : 1;
        }
        catch (Exception e) { Log.Write(e); Console.WriteLine(e); }
        finally { ExitHarness(code); }
    }

    /// <summary>
    /// --voice whatsapp "Nome": no WhatsApp de verdade, faz tudo menos apertar Enviar, e fecha a tela. Com "enviar" no
    /// fim, ENVIA "Teste do Orb às …" para essa pessoa.
    /// </summary>
    async void RunWhatsApp(string name, bool send)
    {
        int code = 1;
        try
        {
            var time = System.Diagnostics.Stopwatch.StartNew();
            string text = $"Teste do Orb às {DateTime.Now:HH:mm:ss}";
            // Quem fica na frente, a cada 10 ms: o WhatsApp deve aparecer só por um instante.
            IntPtr first = Native.GetForegroundWindow();
            using var stop = new CancellationTokenSource();
            var fronts = Task.Run(() =>
            {
                var seen = new List<(IntPtr Window, long At)>();
                while (!stop.IsCancellationRequested)
                {
                    IntPtr now = Native.GetForegroundWindow();
                    if (seen.Count == 0 || seen[^1].Window != now) seen.Add((now, time.ElapsedMilliseconds));
                    Thread.Sleep(5);
                }
                return seen;
            });
            var found = await WhatsAppSearch.RunAsync(name, null, text, () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(WhatsApp.Link(null, text)!) { UseShellExecute = true })?.Dispose(), CancellationToken.None, press: send);
            Console.WriteLine($"{found.Pick}{(send ? "" : " (sem apertar)")}, {found.Rows.Count} resultado(s), em {time.ElapsedMilliseconds} ms; é a própria pessoa: {(found.Name.Contains("(você)") || found.Name.Contains("(you)") ? "sim" : "não")}");
            await Task.Delay(300);
            stop.Cancel();
            foreach (var (window, at) in await fronts)
            {
                Native.GetWindowThreadProcessId(window, out uint pid);
                string who = "ninguém";
                try { using var p = System.Diagnostics.Process.GetProcessById((int)pid); if (pid != 0) who = p.ProcessName; } catch (ArgumentException) { }
                Console.WriteLine($"  +{at} ms na frente: {who}{(window == first ? " (a de antes)" : "")}");
            }
            code = found.Pick is WhatsAppPick.Unseen or WhatsAppPick.Unsure ? 1 : 0;
        }
        catch (Exception e) { Log.Write(e); Console.WriteLine(e); }
        finally { ExitHarness(code); }
    }

    /// <summary>
    /// --voice troca: em silêncio, compara a sessão aberta do zero com a que substitui outra: o microfone chega nas duas?
    /// Abre o microfone por cerca de um minuto. Não executa nem mostra o que ouvir.
    /// </summary>
    async void RunSwap()
    {
        int code = 1;
        try
        {
            var orb = Svc.Orb;
            orb.Execute = _ => Task.FromResult(("teste", ""));
            Settings.Current.OrbAlways = true;
            MicStall.Old = 600_000;
            var events = new System.Collections.Concurrent.ConcurrentQueue<string>();
            orb.Trace = events.Enqueue;
            orb.Raw = (_, sure) => events.Enqueue("resultado " + sure);
            async Task Until(Func<bool> when, int limit) { for (int w = 0; w < limit && !when(); w += 20) await Task.Delay(20); }
            static List<(NAudio.CoreAudioApi.AudioSessionControl Session, string Name)> Speech()
            {
                using var en = new NAudio.CoreAudioApi.MMDeviceEnumerator();
                var list = new List<(NAudio.CoreAudioApi.AudioSessionControl, string)>();
                foreach (var dev in en.EnumerateAudioEndPoints(NAudio.CoreAudioApi.DataFlow.Capture, NAudio.CoreAudioApi.DeviceState.Active))
                    for (int i = 0; i < dev.AudioSessionManager.Sessions.Count; i++)
                    {
                        var s = dev.AudioSessionManager.Sessions[i];
                        try { if (System.Diagnostics.Process.GetProcessById((int)s.GetProcessID).ProcessName == "SpeechRuntime") list.Add((s, dev.FriendlyName)); } catch { }
                    }
                return list;
            }
            async Task Observe(string what)
            {
                var began = System.Diagnostics.Stopwatch.StartNew();
                await Until(() => orb.Listening, 5000);
                long opened = began.ElapsedMilliseconds;
                await Task.Delay(700);
                var found = await Task.Run(Speech);
                var peaks = new List<float>();
                for (int i = 0; i < 60; i++)
                {
                    peaks.Add(found.Select(f => { try { return f.Session.AudioMeterInformation.MasterPeakValue; } catch { return -1f; } }).DefaultIfEmpty(-2).Max());
                    await Task.Delay(50);
                }
                Console.WriteLine($"{what}: ouvindo em {opened} ms; fluxos {string.Join(", ", found.Select(f => f.Session.State.ToString().Replace("AudioSessionState", "")))}; "
                    + $"vigia: {MicLevel.Flowing()?.ToString() ?? "não sabe"}; {orb.Renewals} renovações; nível {peaks.Average():0.0000} (máx {peaks.Max():0.0000}, {peaks.Distinct().Count()} valores); {string.Join(", ", events)}");
                events.Clear();
            }
            orb.Start();
            await Until(() => orb.Listening, 30000);
            await Observe("primeira   ");
            for (int round = 0; round < 3; round++)
            {
                await orb.StartAsync();
                await Observe("substituta ");
                await orb.StopAsync();
                await Task.Delay(1000);
                events.Clear();
                await orb.StartAsync();
                await Observe("do zero    ");
            }
            // Trocas seguidas até aparecer sessão surda: em quanto tempo o vigia a troca por uma que ouve?
            int born = 0, healed = 0;
            for (int i = 0; i < 16; i++)
            {
                await orb.StartAsync();
                await Task.Delay(900);
                if (await Task.Run(MicLevel.Flowing) != false) continue;
                born++;
                var t = System.Diagnostics.Stopwatch.StartNew();
                bool heard = false;
                while (!heard && t.ElapsedMilliseconds < 12000) { await Task.Delay(100); heard = orb.Listening && await Task.Run(MicLevel.Flowing) == true; }
                if (heard) healed++;
                Console.WriteLine($"  troca {i + 1}: nasceu surda; {(heard ? $"voltou a ouvir em {t.ElapsedMilliseconds} ms" : "NÃO voltou em 12 s")}");
            }
            Console.WriteLine($"{(born == healed ? "ok     " : "FALHOU ")}16 trocas seguidas: {born} nasceram surdas, {healed} voltaram a ouvir sozinhas");
            // Surdez de mentira: duas sessões seguidas "não ouvem" e a terceira sim.
            await orb.StartAsync();
            int before = orb.Renewals;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            orb.Flows = () => orb.Renewals - before >= 2;
            await Until(() => orb.Renewals > before, 10000);
            long one = clock.ElapsedMilliseconds;
            await Until(() => orb.Renewals > before + 1, 15000);
            long two = clock.ElapsedMilliseconds;
            await Task.Delay(9000);
            bool cured = orb.Renewals == before + 2 && orb.Listening && one < 4000;
            Console.WriteLine($"{(cured ? "ok     " : "FALHOU ")}sessão surda é trocada em {one} ms, a segunda em {two} ms, e quando ouve ele para de trocar ({orb.Renewals - before})");
            code = born == healed && cured ? 0 : 1;
        }
        catch (Exception e) { Log.Write(e); Console.WriteLine(e); }
        finally { ExitHarness(code); }
    }

    /// <summary>
    /// --voice leitura: as frases aparecem na tela e quem lê é a pessoa, com a voz e o microfone dela; sai o placar de
    /// acertos. Nada é executado.
    /// </summary>
    async void RunReading()
    {
        int code = 1;
        try
        {
            OrbCommand? got = null;
            Settings.Current.OrbAlways = true;
            Settings.Current.OrbFollow = false;
            Svc.Orb.Execute = c => { got = c; return Task.FromResult(("teste", "")); };
            Svc.Orb.Start();
            async Task<bool> Until(Func<bool> when, int limit)
            {
                for (int waited = 0; waited < limit; waited += 50) { if (when()) return true; await Task.Delay(50); }
                return when();
            }
            if (!await Until(() => Svc.Orb.Listening, 30000)) { Console.WriteLine("FALHOU o microfone não abriu: " + Svc.Orb.Error); return; }
            var raw = new List<string>();
            Svc.Orb.Raw = (text, sure) => raw.Add($"\"{text}\" ({sure})");
            var grammar = OrbService.Build();
            int right = 0, wrong = 0, missed = 0;
            foreach (var said in new[] { "enviar mensagem", "enviar mensagem no whatsapp", "enviar mensagem para yuri", "manda mensagem pro daniel", "diminuir o brilho do segundo monitor", "brilho do notebook em trinta por cento", "aumentar o brilho do monitor externo", "volume em quarenta por cento",
                "timer de quarenta e cinco segundos", "próxima música", "abrir o espelho" })
            {
                await Until(() => Svc.Orb is { Awake: false, Listening: true }, 9000);
                got = null; raw.Clear();
                Console.WriteLine($"\nLEIA: \"Orb, {said}\"");
                // A mensagem não é executada: ela vira uma pergunta.
                await Until(() => (got ??= Svc.Orb.Pending is { } p ? new(OrbVerb.Message, Arg: p.Who.ToLowerInvariant()) : null) != null, 9000);
                var wanted = grammar.Resolve(said)!.Value.Command;
                bool hit = got == wanted;
                if (hit) right++; else if (got == null) missed++; else wrong++;
                Console.WriteLine($"{(hit ? "ok    " : got == null ? "nada  " : "ERRADO")} \"{said}\"{(hit || got == null ? "" : " → ouviu \"" + Svc.Orb.Heard + "\"")} [{string.Join(", ", raw)}]");
                if (Svc.Orb.Awake) Svc.Orb.Rest();
                Svc.Orb.NewChat();
            }
            Console.WriteLine($"certos {right}, sem resposta {missed}, errados {wrong}");
            code = wrong == 0 && right > 0 ? 0 : 1;
        }
        catch (Exception e) { Log.Write(e); Console.WriteLine(e); }
        finally { ExitHarness(code); }
    }

    /// <summary>Transcreve arquivos de som pelo serviço da Microsoft, sem abrir o microfone, e mede a memória e o processador.</summary>
    static async Task<int> MeasureEarAsync(List<string> files)
    {
        if (Environment.GetEnvironmentVariable("TZORBITY_FALA") is { Length: > 0 } language) OnlineEar.Language = language;
        var ear = Svc.OnlineEar;
        Console.WriteLine($"WebView2 disponível: {OnlineEar.Available}");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        int empty = 0;
        foreach (var file in files)
        {
            clock.Restart();
            string text = await ear.HearAsync(await File.ReadAllBytesAsync(file), CancellationToken.None);
            if (text.Length == 0) empty++;
            Console.WriteLine($"{Path.GetFileName(file)}: {clock.ElapsedMilliseconds} ms: {text}");
            Memory("ouvindo");
        }
        await Task.Delay(3000);
        double before = Cpu();
        await Task.Delay(5000);
        Console.WriteLine($"parado: {(Cpu() - before) / 50:0.0}% de um núcleo");
        Memory("parado");
        var ids = ear.Processes;
        clock.Restart();
        ear.Close();
        while (ids.Any(Alive) && clock.ElapsedMilliseconds < 8000) await Task.Delay(50);
        Console.WriteLine($"fechado: {ids.Count(Alive)} processos restantes em {clock.ElapsedMilliseconds} ms");
        return empty == 0 ? 0 : 1;

        double Cpu() => ear.Processes.Sum(id => { try { using var p = System.Diagnostics.Process.GetProcessById(id); return p.TotalProcessorTime.TotalMilliseconds; } catch (ArgumentException) { return 0; } });
        void Memory(string when)
        {
            // A conta privada é o que o PC perde de verdade: o resto é dividido com o Edge e o Windows.
            long own = 0;
            foreach (int id in ear.Processes)
                try { using var c = new System.Diagnostics.PerformanceCounter("Process V2", "Working Set - Private", $"msedgewebview2:{id}"); own += c.RawValue; }
                catch (InvalidOperationException e) { Console.WriteLine(e.Message); }
            Console.WriteLine($"  {when}: {own >> 20} MB em {ear.Processes.Count} processos");
        }
        static bool Alive(int id) { try { using var p = System.Diagnostics.Process.GetProcessById(id); return !p.HasExited; } catch (ArgumentException) { return false; } }
    }

    /// <summary>
    /// --voice livre: a pessoa lê pedidos do dia a dia, com a voz e o microfone dela, e a Microsoft transcreve. Sai o
    /// que ela ouviu, o tempo e o placar. Nada é executado nem gravado; o áudio dos pedidos lidos vai para a Microsoft.
    /// </summary>
    async void RunFree()
    {
        int code = 1;
        try
        {
            string[] args = Environment.GetCommandLineArgs();
            // Com arquivos de som, só transcreve e mede: também confere o pacote publicado sem abrir o microfone.
            if (args.Where(a => a.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)).ToList() is { Count: > 0 } files) { code = await MeasureEarAsync(files); return; }
            if (!OnlineEar.Available) { Console.WriteLine("Falta o Microsoft Edge WebView2 neste PC."); return; }
            Settings.Current.OrbOnline = true;
            var orb = Svc.Orb;
            var got = new List<OrbCommand>();
            Settings.Current.OrbAlways = Settings.Current.OrbFollow = false;
            Settings.Current.OrbAi = "";
            orb.Execute = c => { got.Add(c); return Task.FromResult(("teste", "")); };
            async Task<bool> Until(Func<bool> when, int limit)
            {
                for (int waited = 0; waited < limit; waited += 50) { if (when()) return true; await Task.Delay(50); }
                return when();
            }
            var grammar = OrbService.Build();
            int right = 0, wrong = 0, missed = 0;
            var times = new List<long>();
            foreach (var said in new[] { "abaixa um pouco o som", "coloca o volume em trinta", "a tela tá muito clara", "pausa a música aí", "me avisa daqui a dez minutos", "que horas são", "timer de uma hora e meia", "pula essa música",
                "deixa a tela mais escura", "aumenta o volume e o brilho", "vai chover hoje", "não quero receber avisos" })
            {
                got.Clear();
                orb.Talk();
                if (!await Until(() => orb.Attentive, 15000)) { Console.WriteLine("FALHOU o microfone não abriu: " + orb.Error); return; }
                Console.WriteLine($"\nLEIA: \"{said}\"");
                await Until(() => orb.Thinking || got.Count > 0, 12000);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                await Until(() => !orb.Thinking, 60000);
                await Task.Delay(150);
                var wanted = grammar.Understand(said)!;
                bool hit = got.SequenceEqual(wanted);
                if (hit) { right++; times.Add(clock.ElapsedMilliseconds); } else if (got.Count == 0) missed++; else wrong++;
                Console.WriteLine($"{(hit ? "ok    " : got.Count == 0 ? "nada  " : "ERRADO")} ouviu \"{orb.Heard}\" em {clock.ElapsedMilliseconds} ms{(hit ? "" : " → " + orb.Reply.Title)}");
                orb.Rest();
                orb.NewChat();
                await Task.Delay(400);
            }
            Console.WriteLine($"\ncertos {right}, sem ação {missed}, errados {wrong}{(times.Count > 0 ? $"; em média {times.Average():0} ms" : "")}");
            code = wrong == 0 && right > 0 ? 0 : 1;
        }
        catch (Exception e) { Log.Write(e); Console.WriteLine(e); }
        finally { ExitHarness(code); }
    }

    /// <summary>
    /// --voice brilho: a frase entra como se tivesse sido ouvida (sem microfone) e muda as telas de verdade; o valor é lido
    /// de volta do aparelho e o original volta no fim.
    /// </summary>
    async void RunVoiceBrightness()
    {
        int code = 1;
        var before = new Dictionary<string, uint>();
        try
        {
            bool ok = true;
            void Say(bool good, string what) { ok &= good; Console.WriteLine($"{(good ? "ok    " : "FALHOU")} {what}"); }
            async Task<Dictionary<string, uint>> Read() { await Svc.Brightness.RefreshAsync(); return Svc.Brightness.Devices.ToDictionary(d => d.Key, d => d.Cur); }
            string Show(Dictionary<string, uint> v) => string.Join(", ", Svc.Brightness.Devices.Select(d => $"{d.Name} {v[d.Key]}"));
            await Svc.Brightness.EnsureAsync();
            before = await Read();
            Console.WriteLine("antes  " + Show(before));
            foreach (var said in new[] { "e aí orb brilho do segundo monitor em oitenta por cento", "e aí orb brilho de todos os monitores em noventa por cento" })
            {
                await Svc.Orb.HearAsync(said, global::Windows.Media.SpeechRecognition.SpeechRecognitionConfidence.High);
                await Task.Delay(900);
                var now = await Read();
                bool all = said.Contains("todos");
                Say(Svc.Brightness.Devices.All(d => now[d.Key] == (all ? 90 : ReferenceEquals(d, DisplayDevice.Seconds(Svc.Brightness.Devices).FirstOrDefault()) ? 80u : before[d.Key])), $"\"{said}\" → {Svc.Orb.Reply.Title}: {Show(now)}");
            }
            // Contínuo na tela secundária: anda sozinho e para na hora.
            var sure = global::Windows.Media.SpeechRecognition.SpeechRecognitionConfidence.High;
            await Svc.Orb.HearAsync("vai diminuindo o brilho do segundo monitor", sure);
            await Task.Delay(2500);
            await Svc.Orb.HearAsync("para", sure);
            string reply = Svc.Orb.Reply.Title;
            await Task.Delay(900);
            var held = await Read();
            var side = DisplayDevice.Seconds(Svc.Brightness.Devices).First();
            Say(held[side.Key] is > 50 and < 85 && reply == $"Brilho em {held[side.Key]}%" && Svc.Brightness.Devices.All(d => d == side || held[d.Key] == 90), $"\"vai diminuindo\" por 2,5 s e \"para\" → {reply}: {Show(held)}");
            await Svc.Orb.HearAsync("mais", sure);
            await Task.Delay(900);
            var more = await Read();
            Say(more[side.Key] == held[side.Key] - 20, $"\"mais\" → {Svc.Orb.Reply.Title}: {Show(more)}");
            code = ok ? 0 : 1;
        }
        catch (Exception e) { Log.Write(e); Console.WriteLine(e); }
        finally
        {
            foreach (var d in Svc.Brightness.Devices) if (before.TryGetValue(d.Key, out uint was)) Svc.Brightness.SetBrightness(d, was);
            await Task.Delay(900);
            await Svc.Brightness.RefreshAsync();
            Console.WriteLine("depois " + string.Join(", ", Svc.Brightness.Devices.Select(d => $"{d.Name} {d.Cur}")));
            ExitHarness(code);
        }
    }

    /// <summary>
    /// Modo de teste (<c>--shot pasta --gap</c>): o ponteiro parado no vão até a barra não fecha a ilha, e ao sair da barra a
    /// espera escolhida vale inteira. Nos dois formatos. O ponteiro é simulado.
    /// </summary>
    async void RunGap()
    {
        int code = 1;
        try
        {
            bool ok = true;
            void Say(bool good, string what) { ok &= good; Console.WriteLine($"{(good ? "ok    " : "FALHOU")} {what}"); }
            var s = Settings.Current;
            s.PinIsland = false; s.CollapseDelayMs = 350; s.IdleCollapseSeconds = 0;
            foreach (var style in new[] { IslandStyle.Classic, IslandStyle.Floating })
            {
                s.Style = style;
                var win = new IslandWindow { EscapeInTest = true, TestPointer = new Point(-100, -100) };
                win.Show();
                await Task.Delay(1200);
                win.TestPointer = new Point(win.ActualWidth / 2, 60);
                win.OpenPage("home");
                await Task.Delay(1500);
                var (body, rail) = win.Boxes;
                double mid = rail.Top + rail.Height / 2;
                Say(rail.Left > body.Right, $"{style}: o vão continua lá ({rail.Left - body.Right:0.#})");
                bool open = true;
                for (double x = body.Right - 14; x <= rail.Left + 4; x += 2)
                {
                    win.TestPointer = new Point(x, mid);
                    await Task.Delay(120);
                    open &= !win.CycleCollapsed;
                }
                win.TestPointer = new Point(body.Right + 3, mid);
                await Task.Delay(1500);
                Say(open && !win.CycleCollapsed, $"{style}: atravessar devagar e parar no vão não fecha");
                // A ronda de 1 s pega a saída em qualquer ponto dela: antes, às vezes fechava na hora.
                double soonest = double.MaxValue, latest = 0;
                for (int pass = 0; pass < 6; pass++)
                {
                    win.TestPointer = new Point(rail.Left + rail.Width / 2, mid);
                    if (win.CycleCollapsed) { win.OpenPage("home"); await Task.Delay(1100); }
                    await Task.Delay(900 + pass * 170);
                    win.TestPointer = new Point(-100, -100);
                    var clock = Stopwatch.StartNew();
                    while (!win.CycleCollapsed && clock.ElapsedMilliseconds < 3000) await Task.Delay(10);
                    soonest = Math.Min(soonest, clock.ElapsedMilliseconds); latest = Math.Max(latest, clock.ElapsedMilliseconds);
                }
                Say(soonest >= 330 && latest < 1600, $"{style}: ao sair de vez, fecha depois da espera de 350 ms (de {soonest:0} a {latest:0} ms)");
                win.Close();
            }
            code = ok ? 0 : 1;
        }
        catch (Exception e) { Console.WriteLine("FALHOU " + e); }
        finally { Shutdown(code); }
    }

    /// <summary>
    /// Modo de teste (<c>--shot pasta --escape</c>): o Esc na ilha de verdade, com o mouse e o teclado do Windows. Com o ponteiro
    /// nela, volta ao Início de qualquer seção sem tomar o teclado; com o ponteiro fora, a tecla é do programa da frente.
    /// </summary>
    async void RunEscape()
    {
        int code = 1;
        var mouse = System.Windows.Forms.Cursor.Position;
        try
        {
            var desk = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
            var away = new System.Drawing.Point(desk.Left + desk.Width / 2, desk.Bottom - 120);
            System.Windows.Forms.Cursor.Position = away;
            var s = Settings.Current;
            s.PinIsland = false; s.CollapseDelayMs = 300;
            int got = 0;
            var other = new Window { Width = 420, Height = 240, Left = 40, Top = SystemParameters.PrimaryScreenHeight - 320, Title = "TzOrbity: outra janela", ShowInTaskbar = false };
            other.KeyDown += (_, e) => { if (e.Key == Key.Escape) got++; };
            other.Show();
            var win = new IslandWindow { EscapeInTest = true };
            win.Show();
            await Task.Delay(1500);
            bool ok = true;
            void Say(bool good, string what) { ok &= good; Console.WriteLine($"{(good ? "ok    " : "FALHOU")} {what}"); }
            async Task Type(string keys, int wait = 350) { await Task.Run(() => System.Windows.Forms.SendKeys.SendWait(keys)); await Task.Delay(wait); }
            void Over() { var p = win.PointToScreen(new Point(win.ActualWidth / 2, 60)); System.Windows.Forms.Cursor.Position = new((int)p.X, (int)p.Y); }

            other.Activate();
            if (Environment.GetCommandLineArgs().Contains("--escape-return"))
            {
                // A ilha perde o teclado depois de usar a nota. O próximo clique não deve precisar de um editor.
                for (int pass = 0; pass < 3; pass++)
                {
                    win.QuickCapture(); win.TestPointer = new Point(win.ActualWidth / 2, 60); await Task.Delay(650);
                    Say(win.IsActive && !win.EscapeHeld, $"nota {pass}: Esc local (ativa={win.IsActive}, atalho={win.EscapeHeld})");
                    if (win.IsActive)
                        win.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(win)!, 0,
                            Key.Escape) { RoutedEvent = UIElement.KeyDownEvent });
                    await Task.Delay(350);
                    Say(win.CurrentPageId == "home", "Esc sai da nota");
                    win.TestPointer = new Point(-100, -100);
                    other.Activate();
                    await Task.Delay(700);
                    Say(!win.EscapeHeld, "fora da ilha, Esc solto");
                    win.OpenPage("home"); win.TestPointer = new Point(win.ActualWidth / 2, 60); await Task.Delay(500);
                    win.ShowPage("media");
                    await Task.Delay(80);
                    Say(other.IsActive && win.EscapeHeld, "Mídia recebe Esc sem ativar a ilha");
                    if (other.IsActive && win.EscapeHeld) win.EscapeHotkey();
                    await Task.Delay(350);
                    Say(other.IsActive && got == 0 && win.CurrentPageId == "home" && !win.CycleCollapsed,
                        "Esc voltou ao Início sem chegar ao outro aplicativo");
                }
                win.Close(); other.Close();
                code = ok ? 0 : 1;
                return;
            }
            // Sem o Espelho: abrir a página ligaria a câmera.
            foreach (string id in Modules.Order().Where(id => id is not ("home" or "mirror") && s.IsOn(id)).ToList())
            {
                win.OpenPage(id); Over();
                await Task.Delay(550);
                if (win.CurrentPageId != id) continue;       // Arquivos mora em Área de transferência
                var wait = System.Diagnostics.Stopwatch.StartNew();       // a primeira abertura monta a ilha e a página
                while (!win.EscapeHeld && wait.ElapsedMilliseconds < 300) await Task.Delay(20);
                bool held = win.EscapeHeld;
                await Type("{ESC}");
                bool home = held && win.CurrentPageId == "home" && !win.CycleCollapsed && other.IsActive;
                Say(home, $"{id}: Esc volta ao Início e o teclado continua no outro programa" + (home ? "" : $" (tecla da ilha={held}, página={win.CurrentPageId}, recolhida={win.CycleCollapsed}, outro ativo={other.IsActive}, foi a ele={got})"));
            }
            Say(got == 0, "nenhum desses Esc chegou ao programa de baixo");
            await Task.Delay(1200);
            Say(!win.CycleCollapsed && !win.EscapeHeld, "no Início a ilha segue aberta e solta a tecla");
            await Type("{ESC}");
            Say(got == 1 && !win.CycleCollapsed, "no Início, com o teclado em outro programa, o Esc é dele");

            s.PinIsland = true;
            win.OpenPage("system"); Over();
            await Task.Delay(500);
            System.Windows.Forms.Cursor.Position = away;
            await Task.Delay(500);
            await Type("{ESC}");
            Say(got == 2 && win.CurrentPageId == "system" && !win.EscapeHeld, "ilha fixada e ponteiro fora: a tecla é do outro programa");
            Over(); await Task.Delay(500);
            await Type("{ESC}");
            Say(got == 2 && win.CurrentPageId == "home", "ilha fixada e ponteiro nela: volta ao Início");
            s.PinIsland = false;

            win.QuickCapture(); Over();
            await Task.Delay(700);
            await Type("nota do ensaio");
            Say(win.IsActive && !win.EscapeHeld, "escrevendo, a tecla chega pela própria ilha");
            await Type("{ESC}", 900);
            Say(win.CurrentPageId == "home" && Svc.Notes.Items.Any(n => n.Text.Contains("nota do ensaio")), "da nota, Esc volta ao Início e o texto fica guardado");
            win.NewTask(); Over();
            await Task.Delay(700);
            await Type("{ESC}");
            Say(win.CurrentPageId == "productivity", "com o campo de tarefa aberto, o primeiro Esc só o fecha");
            await Type("{ESC}");
            Say(win.CurrentPageId == "home", "e o segundo volta ao Início");
            win.Close(); other.Close();
            code = ok ? 0 : 1;
        }
        catch (Exception e) { Console.WriteLine("FALHOU " + e); }
        finally { System.Windows.Forms.Cursor.Position = mouse; Shutdown(code); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern void mouse_event(uint flags, int x, int y, uint data, UIntPtr extra);

    /// <summary>
    /// <c>--shot pasta --seek</c>: arrastar a barra de tempo na página Mídia e no Início, com o mouse do Windows. O player é de mentira;
    /// com <c>--live</c>, é o que estiver aberto no PC, e a faixa volta ao ponto em que estava.
    /// </summary>
    async void RunSeek(string dir, bool real)
    {
        int code = 1;
        var mouse = System.Windows.Forms.Cursor.Position;
        bool down = false;
        void Button(bool press) { down = press; mouse_event(press ? 2u : 4u, 0, 0, 0, UIntPtr.Zero); }
        try
        {
            Directory.CreateDirectory(dir);
            var desk = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
            Settings.Current.PinIsland = false; Settings.Current.CollapseDelayMs = 300;
            bool ok = true;
            void Say(bool good, string what) { ok &= good; Console.WriteLine($"{(good ? "ok    " : "FALHOU")} {what}"); }
            void Photo(string name)
            {
                using var shot = new System.Drawing.Bitmap(900, 300);
                using (var g = System.Drawing.Graphics.FromImage(shot)) g.CopyFromScreen(desk.Left + (desk.Width - 900) / 2, desk.Top, 0, 0, shot.Size);
                shot.Save(Path.Combine(dir, name + ".png"));
            }
            async Task Until(Func<bool> done, int ms) { for (int t = 0; t < ms && !done(); t += 50) await Task.Delay(50); }

            var media = Svc.Media;
            double asked = -1;
            Window? player = null;
            global::Windows.Media.SystemMediaTransportControls? controls = null;
            void Track(string title) { controls!.DisplayUpdater.Type = global::Windows.Media.MediaPlaybackType.Music; controls.DisplayUpdater.MusicProperties.Title = title; controls.DisplayUpdater.MusicProperties.Artist = "TzOrbity"; controls.DisplayUpdater.Update(); }
            void Publish(double at) => controls!.UpdateTimelineProperties(new() { Position = TimeSpan.FromSeconds(at), MaxSeekTime = TimeSpan.FromSeconds(1000), EndTime = TimeSpan.FromSeconds(1000) });
            if (!real)
            {
                static HashSet<string> Ids() => global::Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().Result.GetSessions().Select(x => x.SourceAppUserModelId ?? "").ToHashSet();
                var known = await Task.Run(Ids);
                player = new Window { Width = 80, Height = 40, Left = -30000, Top = -30000, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false };
                player.Show();
                controls = global::Windows.Media.SystemMediaTransportControlsInterop.GetForWindow(new WindowInteropHelper(player).Handle);
                controls.IsEnabled = controls.IsPlayEnabled = controls.IsPauseEnabled = true;
                controls.PlaybackStatus = global::Windows.Media.MediaPlaybackStatus.Paused;
                controls.PlaybackPositionChangeRequested += (_, e) => { asked = e.RequestedPlaybackPosition.TotalSeconds; Task.Delay(400).ContinueWith(_ => Publish(asked)); };
                Track("Faixa do ensaio"); Publish(700);
                await Task.Delay(1000);
                var mine = (await Task.Run(Ids)).Except(known).ToHashSet();
                media.Only = mine.Contains;
            }
            _ = media.StartAsync();
            await Until(() => media.CanSeek && media.Timeline().dur > 0 && media.Title != "", 6000);
            var (start, dur) = media.Timeline();
            bool paused = !media.Playing;
            Say(media.CanSeek && dur > 0, $"o player aceita mudar o tempo ({K.Fmt(start)} de {K.Fmt(dur)}, {(paused ? "pausado" : "tocando")})");
            if (!ok) return;

            var win = new IslandWindow();
            win.Show();
            await Task.Delay(1500);
            foreach (string page in new[] { "media", "home" })
            {
                win.OpenPage(page);
                var over = win.PointToScreen(new Point(win.ActualWidth / 2, 60));
                System.Windows.Forms.Cursor.Position = new((int)over.X, (int)over.Y);       // com o ponteiro longe ela recolheria
                await Task.Delay(600);                     // a página anterior ainda está saindo, e tem a barra dela
                PillSlider? bar = null;
                IEnumerable<DependencyObject> All(DependencyObject at) { yield return at; for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++) foreach (var x in All(VisualTreeHelper.GetChild(at, i))) yield return x; }
                await Until(() => (bar = All(win).OfType<PillSlider>().FirstOrDefault(b => b.Scrub && b.IsVisible && b.ActualWidth > 0)) != null, 2000);
                if (bar == null) { Say(false, page + ": a barra de tempo aparece"); continue; }
                void To(double part, double dy = 0) { var p = bar.PointToScreen(new Point(part * bar.ActualWidth, bar.ActualHeight / 2 + 4)); System.Windows.Forms.Cursor.Position = new((int)p.X, (int)(p.Y + dy)); }
                // A página chega andando, e a primeira abertura demora mais: só mira depois que a barra parou.
                Point last = default;
                for (int still = 0, t = 0; still < 5 && t < 50; t++)
                {
                    var now = bar.PointToScreen(default);
                    still = now == last ? still + 1 : 0; last = now;
                    await Task.Delay(100);
                }
                To(bar.Value);
                await Task.Delay(700);
                Say(!bar.ReadOnly && bar.ShowThumb && bar.IsMouseOver, page + ": a bolinha aparece e o ponteiro pega a barra mesmo fora da linha fina");
                double from = media.Timeline().pos; asked = -1;
                Button(true); await Task.Delay(80);
                foreach (double part in new[] { .65, .55, .45, .4 }) { To(part); await Task.Delay(60); }
                To(.4, 260); await Task.Delay(1500);
                Photo(page + "-arrastando");
                Say(bar.Dragging && Math.Abs(bar.Value - .4) < .01 && !win.CycleCollapsed && asked == -1 && Math.Abs(media.Timeline().pos - from) < (paused ? 1 : 5),
                    $"{page}: arrastando para fora da ilha ela fica aberta, mostra o ponto e ainda não mexe na faixa ({bar.Value:0.00})");
                Button(false); await Task.Delay(100);
                Say(Math.Abs(media.Timeline().pos - .4 * dur) < .01 * dur, $"{page}: ao soltar, a barra já fica no ponto ({K.Fmt(media.Timeline().pos)})");
                To(.4); await Task.Delay(3600);
                Say((real || Math.Abs(asked - .4 * dur) < .01 * dur) && Math.Abs(media.Timeline().pos - .4 * dur) < .01 * dur + 5, $"{page}: o player foi para lá ({K.Fmt(media.Timeline().pos)})");
                Say(media.Playing == !paused, page + (paused ? ": e continua pausado" : ": e continua tocando"));
                Photo(page + "-depois");
                media.Seek(start); await Task.Delay(3600);
            }
            if (!real)
            {
                win.OpenPage("media"); await Task.Delay(700);
                PillSlider? bar = null;
                IEnumerable<DependencyObject> All(DependencyObject at) { yield return at; for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++) foreach (var x in All(VisualTreeHelper.GetChild(at, i))) yield return x; }
                bar = All(win).OfType<PillSlider>().First(b => b.Scrub && b.IsVisible && b.ActualWidth > 0);
                void To(double part) { var p = bar.PointToScreen(new Point(part * bar.ActualWidth, bar.ActualHeight / 2)); System.Windows.Forms.Cursor.Position = new((int)p.X, (int)p.Y); }
                To(.7); await Task.Delay(500); asked = -1;
                Button(true); await Task.Delay(80); To(.3); await Task.Delay(200);
                bool held = bar.Dragging;
                Track("Outra faixa"); await Until(() => media.Title == "Outra faixa", 4000); await Task.Delay(700);
                bool let = !bar.Dragging;
                Button(false); await Task.Delay(600);
                Say(held && let && asked == -1, "a faixa troca no meio do arrasto: ele é cancelado e a faixa nova não pula");
                controls!.IsEnabled = false; player!.Close();
            }
            win.Close();
            code = ok ? 0 : 1;
        }
        catch (Exception e) { Console.WriteLine("FALHOU " + e); }
        finally { if (down) Button(false); System.Windows.Forms.Cursor.Position = mouse; Shutdown(code); }
    }

    /// <summary>
    /// --home-edit: o que o Ctrl+Alt+E faz, na tela e com o teclado de verdade da janela: abre no Início em
    /// edição, Esc volta um passo por vez, clicar em outra janela encerra, e a engrenagem do topo abre as Configurações.
    /// </summary>
    async void RunHomeEdit(string dir)
    {
        int code = 1;
        var mouse = System.Windows.Forms.Cursor.Position;       // sai de cima da ilha durante o teste e volta no fim
        try
        {
            var desk = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
            var away = new System.Drawing.Point(desk.Right - 40, desk.Bottom - 120);      // no meio, o painel de widgets passa por ali
            System.Windows.Forms.Cursor.Position = away;
            Directory.CreateDirectory(dir);
            var s = Settings.Current;
            s.PinIsland = false; s.CollapseDelayMs = 300; s.HomeDaily = null; s.HomeWork = null;
            var other = new Window { Width = 420, Height = 240, Left = 40, Top = SystemParameters.PrimaryScreenHeight - 320, Title = "TzOrbity: outra janela", ShowInTaskbar = false };
            other.Show();
            var win = new IslandWindow();
            win.Show();
            await Task.Delay(1500);
            bool ok = true;
            void Say(bool good, string what) { ok &= good; Console.WriteLine($"{(good ? "ok    " : "FALHOU")} {what}"); }
            IEnumerable<Button> Buttons(DependencyObject node)
            {
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                {
                    var child = VisualTreeHelper.GetChild(node, i);
                    if (child is Button b && b.IsVisible) yield return b;
                    foreach (var inner in Buttons(child)) yield return inner;
                }
            }
            Button? Named(string start) => Buttons(win).FirstOrDefault(b => System.Windows.Automation.AutomationProperties.GetName(b).StartsWith(start, StringComparison.Ordinal));
            async Task Press(Key key)
            {
                var source = PresentationSource.FromVisual(win)!;
                InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                await Task.Delay(250);
            }
            async Task Photo(string name)
            {
                var area = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(win).Handle).Bounds;
                double dpi = Native.ScaleFor(area) ?? 1;
                int cw = (int)(1000 * dpi), ch = (int)(760 * dpi);
                // Durante a foto do vidro a ilha fica fora de qualquer captura, esta inclusive.
                for (int i = 0; i < 40 && win.GlassBusy; i++) await Task.Delay(15);
                await Task.Run(() => Shot.CaptureRect(new System.Drawing.Rectangle(area.Left + (area.Width - cw) / 2, area.Top, cw, ch), dir, name));
            }
            bool Editing() => Named("Concluir edição") != null;
            // De outra thread: nesta, o SendWait roda o laço do WinForms, que engole Tab e Enter antes do WPF.
            Task Type(string keys) => Task.Run(() => System.Windows.Forms.SendKeys.SendWait(keys));

            other.Activate();
            await Task.Delay(300);
            // Sessão de teste não registra atalhos: aqui o Windows recebe o registro e as teclas de verdade.
            var handle = new WindowInteropHelper(win).Handle;
            bool free = Native.TryParseHotkey(s.ToggleHotkey, out uint mod, out uint vk) && Native.RegisterHotKey(handle, 1, mod | 0x4000, vk);
            Say(free, $"{s.ToggleHotkey} está livre neste PC");
            if (free) await Type("^%e");
            else win.ToggleHomeEdit();
            await Task.Delay(1200);
            Say(win.CurrentPageId == "home" && Editing() && Named("Remover ") != null, "com a ilha recolhida, o atalho abre o Início já em edição");
            Say(win.IsActive && win.IsKeyboardFocusWithin, "a ilha recebe o teclado");
            string FocusName() => Keyboard.FocusedElement is DependencyObject f ? System.Windows.Automation.AutomationProperties.GetName(f) : "";
            string first = FocusName();
            Say(first == "Concluir edição", $"com o quadro cheio o foco começa no lápis, não em remover: {first}");
            await Photo("1-edicao");
            for (int i = 0; i < 3; i++) { await Type("{TAB}"); await Task.Delay(150); }
            Say(Editing() && win.CurrentPageId == "home" && FocusName() != first && win.IsKeyboardFocusWithin, $"Tab anda entre os botões sem sair da edição: {FocusName()}");
            await Type("{DOWN}"); await Task.Delay(250);
            Say(Editing() && win.CurrentPageId == "home", "as setas também não trocam de página");
            Named("Remover Tempo")!.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Task.Delay(400);
            var card = Named("Adicionar Tempo");
            Say(card != null, "o painel de baixo passa a oferecer o widget removido");
            // O Windows é quem diz de qual janela é cada ponto: o cartão é da ilha, o vão e a lateral são do app de baixo.
            IntPtr At(Point p) => Native.WindowFromPoint(new Native.POINT { X = (int)p.X, Y = (int)p.Y });
            if (card != null)
            {
                var box = win.TrayBox();
                Say(At(card.PointToScreen(new Point(card.ActualWidth / 2, card.ActualHeight / 2))) == handle, "o cartão recebe o clique");
                Say(At(win.PointToScreen(new Point(box.X + box.Width / 2, box.Y - 3))) != handle
                    && At(win.PointToScreen(new Point(box.X - 12, box.Y + box.Height / 2))) != handle, "o vão e a lateral do painel deixam o clique passar");
            }
            await Photo("2-vaga");
            card?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Task.Delay(400);
            Say(Named("Adicionar Tempo") == null && Named("Remover Tempo") != null && Named("Adicionar widget") == null, "um toque no cartão devolve o widget à vaga");
            await Press(Key.Escape);
            Say(!Editing(), "Esc encerra a edição");
            await Task.Delay(500);
            Say(win.TrayBox().IsEmpty, "e o painel sai da tela");
            Say(other.IsActive && !win.IsActive, "o teclado volta para a janela de antes");
            await Task.Delay(1800);
            Say(win.CycleCollapsed, "com o mouse longe, a ilha recolhe depois de concluir");

            win.ToggleHomeEdit();
            await Task.Delay(1000);
            if (free) await Type("^%e");
            else win.ToggleHomeEdit();
            await Task.Delay(400);
            Say(!Editing(), "o atalho de novo conclui a edição");
            Native.UnregisterHotKey(handle, 1);

            // Enter no lápis também conclui: o teclado volta e a ilha recolhe, como no Esc.
            win.ToggleHomeEdit();
            await Task.Delay(1000);
            Named("Concluir edição")!.Focus();
            await Type("{ENTER}");
            await Task.Delay(400);
            Say(!Editing() && other.IsActive, "Enter no lápis conclui e devolve o teclado");
            await Task.Delay(1800);
            Say(win.CycleCollapsed, "e a ilha recolhe");
            // Pela paleta quem toma o teclado é ela: a janela de antes é a mesma.
            win.TogglePalette();
            await Task.Delay(700);
            bool typing = win.IsActive;
            var top = win.PalettePick();
            await Type("{DOWN 9}");
            await Task.Delay(500);
            var tenth = win.PalettePick();
            Say(top.Seen && top.Left < 16 && tenth.Seen && tenth.Title != top.Title, $"a paleta acompanha as setas ({top.Title} -> {tenth.Title}, à vista={tenth.Seen}, esquerda={top.Left:0})");
            using (var shot = new System.Drawing.Bitmap(900, 420))
            {
                using (var g = System.Drawing.Graphics.FromImage(shot)) g.CopyFromScreen(desk.Left + (desk.Width - 900) / 2, desk.Top, 0, 0, shot.Size);
                shot.Save(Path.Combine(dir, "paleta.png"));
            }
            await Type("nao perturbe");
            await Task.Delay(400);
            Say(win.PalettePick().Title == "Não Perturbe", "a paleta acha sem acento");
            win.EditHome();
            await Task.Delay(1000);
            bool opened = Editing();
            win.ToggleHomeEdit();
            await Task.Delay(400);
            Say(typing && opened && other.IsActive, "aberta pela paleta, também devolve o teclado");

            win.ToggleHomeEdit();
            await Task.Delay(1000);
            Say(Editing(), "e reabre");
            await Task.Delay(1500);
            Say(Editing(), "a edição segura a ilha aberta com o mouse longe");
            bool moved = other.Activate();
            await Task.Delay(400);
            Say(moved && !Editing(), "ir para outra janela encerra a edição");

            // "Trazer a ilha de volta", pelo mesmo registro do app; Ctrl+Shift+Home (selecionar até o começo) fica com os outros programas.
            win.RegisterFixedHotkeys();
            s.Anchor = IslandAnchor.TopRight;
            Settings.Apply(SettingsChange.Layout);
            await Task.Delay(300);
            await Type("^+{HOME}");
            await Task.Delay(400);
            Say(s.Anchor == IslandAnchor.TopRight, "Ctrl+Shift+Home não mexe na ilha");
            await Type("^%{HOME}");
            await Task.Delay(400);
            Say(s.Anchor == IslandAnchor.TopCenter, $"{Hotkeys.Rescue} traz a ilha de volta ao topo");
            Native.UnregisterHotKey(handle, 3); Native.UnregisterHotKey(handle, 5);

            // Pelo mouse a ilha não recebe o foco: quem larga a edição e vai para outro app não a deixa presa na tela.
            win.OpenPage("home");
            await Task.Delay(1000);
            Named("Editar widgets")!.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Task.Delay(3000);
            Say(Editing() && !win.IsActive, "pelo lápis a edição abre sem tomar o teclado e tolera o mouse fora");
            await Task.Delay(IslandWindow.EditAwayMs - 3000 + 1800);
            Say(win.CycleCollapsed, "abandonada, ela conclui e a ilha recolhe");

            s.PinIsland = true;
            win.OpenPage("home");
            await Task.Delay(1200);
            // Abrir e fechar o painel muda a altura da janela: um ponto aceso da barra não pode apagar nem por um quadro.
            var spot = win.NavSpot("home");
            var seen = new List<System.Drawing.Color>();
            bool watching = true;
            var watcher = Task.Run(() =>
            {
                using var dot = new System.Drawing.Bitmap(1, 1);
                using var g = System.Drawing.Graphics.FromImage(dot);
                while (watching)
                {
                    g.CopyFromScreen((int)spot.X, (int)spot.Y, 0, 0, new System.Drawing.Size(1, 1));
                    seen.Add(dot.GetPixel(0, 0));
                }
            });
            await Task.Delay(200);
            for (int i = 0; i < 3; i++) { win.ToggleHomeEdit(); await Task.Delay(700); }
            win.ToggleHomeEdit();
            await Task.Delay(700);
            watching = false;
            await watcher;
            int lost = seen.Count(c => Math.Abs(c.G - seen[0].G) > 24);
            Say(s.Look != IslandLook.SolidBlack || seen[0].G > 40 && lost == 0, $"abrir e fechar o painel não pisca a ilha: {lost} de {seen.Count} leituras (vale no preto sólido)");
            // Ilha solta perto do pé da tela: ela sobe para o painel caber, continua assim depois de um ajuste e volta no fim.
            var work = System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea;
            s.Anchor = IslandAnchor.Custom; s.CustomX = desk.Left + desk.Width / 2; s.CustomY = work.Bottom - 330;
            Settings.Apply(SettingsChange.Layout);
            await Task.Delay(600);
            double Top() { Native.GetWindowRect(handle, out var r); return r.Top; }
            double Foot() { var b = win.TrayBox(); return b.IsEmpty ? double.MaxValue : win.PointToScreen(b.BottomLeft).Y; }
            double rest = Top();
            win.ToggleHomeEdit();
            await Task.Delay(700);
            double foot = Foot();
            Settings.Apply(SettingsChange.Layout);
            await Task.Delay(300);
            Say(foot <= work.Bottom + 1 && Foot() <= work.Bottom + 1 && Top() < rest, $"no pé da tela a ilha sobe para o painel caber: {foot:0} e {Foot():0} de {work.Bottom}");
            win.ToggleHomeEdit();
            await Task.Delay(700);
            Say(Math.Abs(Top() - rest) < 2, "e volta ao lugar ao concluir");
            s.Anchor = IslandAnchor.TopCenter;
            Settings.Apply(SettingsChange.Layout);
            await Task.Delay(500);
            var brand = Named("Abrir configurações");
            Say(brand != null && brand.ToolTip is string, $"a engrenagem do topo tem dica: {brand?.ToolTip}");
            // Ponteiro de verdade em cima do ícone (volta para onde estava): a ilha nunca é ativada, e a dica precisa sair assim mesmo.
            var at = brand!.PointToScreen(new Point(brand.ActualWidth / 2, brand.ActualHeight / 2));
            System.Windows.Forms.Cursor.Position = new System.Drawing.Point((int)at.X - 3, (int)at.Y);
            await Task.Delay(60);
            System.Windows.Forms.Cursor.Position = new System.Drawing.Point((int)at.X, (int)at.Y);
            await Task.Delay(1600);
            bool tip = ToolTipService.GetIsEnabled(brand) && brand.IsMouseOver && PresentationSource.CurrentSources.OfType<HwndSource>()
                .Any(h => h.RootVisual is FrameworkElement { Parent: System.Windows.Controls.Primitives.Popup { Child: ToolTip { IsOpen: true } } });
            await Photo("3-dica");
            System.Windows.Forms.Cursor.Position = away;
            Say(tip, "parar o ponteiro na engrenagem mostra a dica");
            brand.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Task.Delay(900);
            Say(Windows.OfType<SettingsWindow>().Any(w => w.IsVisible), "clicar na engrenagem abre as Configurações");
            Say(Buttons(win).All(b => System.Windows.Automation.AutomationProperties.GetName(b) != "Configurações"), "a barra lateral não tem mais a engrenagem");
            code = ok ? 0 : 1;
        }
        catch (Exception e) { Log.Write(e); Console.WriteLine(e); }
        finally { System.Windows.Forms.Cursor.Position = mouse; ExitHarness(code); }
    }
}
