using System.Windows.Controls.Primitives;
using System.Windows.Interop;

namespace TzOrbity;

public partial class App
{
    /// <summary>
    /// --maos [--classic] [--look tema] [--esquerda] [--midia] [--hostil] [--min 10]: a ilha de verdade, com dados só na memória, para ser usada com mouse e teclado reais. Atrás dela fica uma janela
    /// lisa que conta os cliques que passaram. Um arquivo "pedir" na pasta faz a ilha escrever em "tela.txt" o que está na tela e onde; "fim" encerra.
    /// </summary>
    async void RunHands(string dir, string[] args)
    {
        int code = 1;
        try
        {
            Directory.CreateDirectory(dir);
            string ask = Path.Combine(dir, "pedir"), end = Path.Combine(dir, "fim"), screen = Path.Combine(dir, "tela.txt");
            File.Delete(ask); File.Delete(end);
            var s = Settings.Current;
            s.Style = args.Contains("--classic") ? IslandStyle.Classic : IslandStyle.Floating;
            if (args.Contains("--esquerda")) s.Anchor = IslandAnchor.TopLeft;      // longe da ilha que a pessoa tiver aberta
            // Nem microfone nem câmera, aconteça o clique que acontecer.
            Svc.Orb.Shut = true; s.OrbAlways = false; s.Modules["mirror"] = false;
            if (args.Contains("--midia")) await Svc.Media.StartAsync();        // o que estiver tocando neste PC
            int passed = 0;
            var back = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Background = Brushes.DimGray, Left = 0, Top = 0, Width = SystemParameters.PrimaryScreenWidth, Height = SystemParameters.PrimaryScreenHeight - 80, Title = "Fundo do teste", ShowInTaskbar = false };
            back.PreviewMouseDown += (_, _) => passed++;
            // Dois arquivos de teste para arrastar daqui até a ilha, como do Explorador.
            string[] files = new[] { "teste 1 ação 🎉.txt", "teste 2 com um nome bem comprido para ver onde ele corta na prateleira.txt" }.Select(n => Path.Combine(dir, n)).ToArray();
            foreach (string f in files) File.WriteAllText(f, "teste");
            var pile = new Border { Width = 120, Height = 60, Background = Brushes.SteelBlue, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(700, 700, 0, 0) };
            pile.MouseMove += (_, e) => { if (e.LeftButton == MouseButtonState.Pressed) Console.WriteLine("soltou: " + DragDrop.DoDragDrop(pile, new DataObject(DataFormats.FileDrop, files), DragDropEffects.Copy)); Console.Out.Flush(); };
            back.Content = new Grid { Children = { pile } };
            back.Show();
            var win = new IslandWindow();
            win.Show();
            HwndSource.FromHwnd(new WindowInteropHelper(win).Handle)!.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool used) =>
            {
                if (msg is 0x201 or 0x202 or 0x203 or 0x215 or 0x2A3 or 0x6 or 0x21 or 0x1F or 0x232) { Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff}   msg {msg:X} {w:X} {l:X}"); Console.Out.Flush(); }
                return IntPtr.Zero;
            });
            var deaf = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(40) };
            string? before = null;
            deaf.Tick += (_, _) => { var now = win.HandsOrbDeaf(); if (now != null && before != null) { Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} surdo: {now}"); Console.Out.Flush(); } before = now; };
            deaf.Start();
            // O caminho de cada botão do mouse, para achar clique que se perde.
            void Trace(string what, MouseButtonEventArgs e) { Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {what} {e.ChangedButton} em {e.OriginalSource.GetType().Name} {e.GetPosition(win):0} {win.HandsState}{(e.Handled ? " (usado)" : "")}"); Console.Out.Flush(); }
            win.AddHandler(UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler((_, e) => Trace("desce", e)), true);
            win.AddHandler(UIElement.MouseUpEvent, new MouseButtonEventHandler((_, e) => Trace("sobe", e)), true);
            s.SoundsEnabled = false;
            if (args.Contains("--hostil")) Hostile(dir);
            Console.WriteLine($"pid {Environment.ProcessId}"); Console.Out.Flush();
            int minutes = Array.IndexOf(args, "--min") is >= 0 and var m && m + 1 < args.Length ? int.Parse(args[m + 1]) : 10;
            for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalMinutes < minutes && !File.Exists(end); await Task.Delay(40))
            {
                if (!File.Exists(ask)) continue;
                var lines = new List<string> { $"passaram {passed} · microfone barrado {Svc.Orb.Kept} · página {win.CurrentPageId} · estado {win.HandsState} · foco {Keyboard.FocusedElement?.GetType().Name} {(Keyboard.FocusedElement is DependencyObject f ? System.Windows.Automation.AutomationProperties.GetName(f) : "")}" };
                foreach (PresentationSource source in PresentationSource.CurrentSources.Cast<PresentationSource>().ToList())
                    if (source.RootVisual is FrameworkElement { IsVisible: true } root && !ReferenceEquals(root, back)) Walk(root, lines);
                File.WriteAllLines(screen + ".novo", lines);
                File.Move(screen + ".novo", screen, true);
                File.Delete(ask);
            }
            win.Close(); back.Close();
            code = 0;
        }
        catch (Exception e) { Console.WriteLine("FALHOU " + e); }
        finally { Shutdown(code); }

        // O que alguém de fora mandaria para enganar ou pesar: avisos, arquivos da pasta "hostil" e um pedido de agente com nome comprido.
        static void Hostile(string dir)
        {
            foreach (string f in Directory.GetFiles(Directory.CreateDirectory(Path.Combine(dir, "hostil")).FullName)) Svc.Files.Add(f);
            for (int i = 0; i < 12; i++) Hub.Notify("Programa " + i, i % 2 == 0 ? "Recibo\u202Efdp.exe" : new string('W', 400), "linha 1\nlinha 2 " + new string('x', 3000), i == 3, banner: i == 3);
            _ = Approvals.Ask(new ApprovalRequest("codex", "mcp__servidor__ler_arquivo_" + new string('a', 60), "ferramenta: mcp__servidor__ler\n\necho teste", @"C:\" + new string('p', 90) + @"\producao", true), CancellationToken.None)
                .ContinueWith(t => Console.WriteLine("aprovação: '" + t.Result + "'"), TaskScheduler.Default);
        }

        static void Walk(DependencyObject at, List<string> lines)
        {
            if (at is UIElement { IsVisible: false } or UIElement { Opacity: < .05 }) return;
            if (at is FrameworkElement { ActualWidth: > 2, ActualHeight: > 2 } el && (el is ButtonBase or TextBoxBase or RangeBase or TextBlock { Text.Length: > 0 } or Thumb || el.Focusable))
            {
                var spot = el.PointToScreen(new Point(0, 0)); var far = el.PointToScreen(new Point(el.ActualWidth, el.ActualHeight));
                string name = System.Windows.Automation.AutomationProperties.GetName(el), said = el is TextBlock t ? t.Text : el is TextBox x ? x.Text : el is RichTextBox rich ? new System.Windows.Documents.TextRange(rich.Document.ContentStart, rich.Document.ContentEnd).Text : el is RangeBase r ? r.Value.ToString("0.##") : "";
                lines.Add($"{el.GetType().Name};{(int)spot.X};{(int)spot.Y};{(int)(far.X - spot.X)};{(int)(far.Y - spot.Y)};{(el.IsEnabled ? "" : "apagado")};{name.ReplaceLineEndings(" ")};{said.ReplaceLineEndings("\\n")}");
            }
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++) Walk(VisualTreeHelper.GetChild(at, i), lines);
        }
    }
}

public sealed partial class IslandWindow
{
    internal string HandsState => _st.ToString();

    /// <summary>O cursor está no corpo do Mini Orb, mas a janela dele ainda deixa o clique passar: por quê.</summary>
    internal string? HandsOrbDeaf()
    {
        if (_miniStage is not { IsVisible: true } stage || !Native.GetCursorPos(out var at)) return null;
        bool on = OnMiniOrb(PointFromScreen(new Point(at.X, at.Y))), through = (Native.GetWindowLong(stage.Handle, Native.GWL_EXSTYLE) & Native.WS_EX_TRANSPARENT) != 0;
        return on && through ? $"{LiveState} {MiniOrbActor.Why} repouso {MiniOrbActor.Resting} parado {_miniStill} volta {_miniBackT.IsEnabled} ocioso {IdleFor():0.0} anima {MiniOrbAnimated} pausa {MotionHost.Paused} ligado {MotionHost.Running} vsync {MotionHost.RenderSubscriptions} ritmo {MiniOrbActor.Pace:0.000} quadros {MotionStats.Frames} quem {MotionHost.Active} q {MotionHost.Quality} {MotionHost.Inside}" : null;
    }
}
