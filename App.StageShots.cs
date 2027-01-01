using System.Diagnostics;
using System.Globalization;
using System.Windows.Interop;

namespace TzOrbity;

public partial class App
{
    /// <summary>Versos inventados, para conferir a tela cheia sem consultar a rede.</summary>
    internal static readonly LyricLine[] StageVerses =
    {
        new(1.2, "Luzes na janela, cidade acordando"), new(4.6, "eu fico (fico) esperando"), new(7.4, "Slow down, the night is golden"),
        new(10.6, "cada passo vira dança"), new(13.2, "vem"), new(15, "Todo mundo canta junto quando a chuva começa a cair"), new(19.5, "and we glow, glow, glow"),
        new(23, "o relógio não alcança a gente"), new(26.5, "(oh) deixa o som falar"), new(30, "Luzes na janela outra vez")
    };

    /// <summary>
    /// A mini ilha dos agentes na tela, com um agente de mentira: pensa, trabalha, pede, termina e volta para dentro. Com um download no
    /// meio, para ver as duas juntas. Com --rest N, mede N segundos de trabalho.
    /// </summary>
    async void RunAgentMiniLive(string dir, string[] args)
    {
        int code = 1;
        try
        {
            Directory.CreateDirectory(dir);
            if (args.Contains("--music")) { Svc.Media.Fixture("Faixa de exemplo", DemoCover()); }
            var agent = new AgentStatus { Id = "claude", Name = "Claude Code", Letter = "C", ColorHex = "#D97757", State = AgentState.Idle };
            Svc.Agents.Fixture = new[] { agent };
            var win = new IslandWindow();
            win.Show();
            await Task.Delay(2200);
            bool ok = true;
            void Check(bool good, string what) { ok &= good; Console.WriteLine((good ? "ok  " : "FALHOU") + " " + what); }
            var body = win.BodyOnScreen().Body;
            var strip = new System.Drawing.Rectangle((int)body.Left - 330, (int)body.Top, (int)body.Width + 660, 64);
            Task Photo(string name) => Task.Run(() => Shot.CaptureRect(strip, dir, "agente-" + name));
            void Now(AgentState state, string text) { agent.State = state; agent.Message = text; agent.Updated = DateTime.Now; win.RefreshMini(); }
            int sinks = MotionHost.SinksCount;
            Check(win.LiveAgent == null, "sem agente trabalhando não há mini ilha");
            async Task<string> Cost(int seconds)
            {
                var cpu = Process.GetCurrentProcess().TotalProcessorTime;
                var wall = Stopwatch.StartNew();
                MotionStats.Reset();
                await Task.Delay(seconds * 1000);
                return string.Create(CultureInfo.InvariantCulture, $"{(Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalSeconds / wall.Elapsed.TotalSeconds * 100:0.0}% de um núcleo · {MotionStats.Frames / wall.Elapsed.TotalSeconds:0} quadros/s · {MotionHost.Active}");
            }
            int rest = args.SkipWhile(a => a != "--rest").Skip(1).Select(a => int.TryParse(a, out int s) ? s : 0).FirstOrDefault(3);
            Console.WriteLine("sem agente: " + await Cost(rest));
            var shots = new List<Task>();
            Now(AgentState.Working, "Pensando…");
            for (int i = 0; i < 8; i++) { shots.Add(Photo($"1-saindo-{i}")); await Task.Delay(70); }
            await Task.Delay(900);
            Check(win.LiveAgent is { Leaving: false }, "se desprende quando ele começa");
            for (int i = 0; i < 3; i++) { shots.Add(Photo($"2-pensando-{i}")); await Task.Delay(330); }
            Now(AgentState.Working, "Editando IslandWindow.cs");
            await Task.Delay(120); shots.Add(Photo("3-troca")); await Task.Delay(700); shots.Add(Photo("4-editando"));
            Now(AgentState.Working, "Executando comando");
            await Task.Delay(3000);
            Console.WriteLine("trabalhando: " + await Cost(rest));
            Now(AgentState.NeedsInput, "Posso rodar o comando?");
            await Task.Delay(200); shots.Add(Photo("5-ambar-0")); await Task.Delay(900); shots.Add(Photo("5-ambar-1"));
            Check(win.LiveAgent?.Face?.Phase == AgentPhase.Waiting, "pediu: âmbar");
            win.ShotOpen(true);
            var gone = Stopwatch.StartNew();
            while (win.LiveAgent != null && gone.ElapsedMilliseconds < 3000) await Task.Delay(15);
            Check(gone.ElapsedMilliseconds < 1500, $"some com a ilha aberta ({gone.ElapsedMilliseconds} ms, saindo {win.LiveAgent?.Leaving}, estado {win.LiveState})");
            win.ShotOpen(false); await Task.Delay(1500);
            Check(win.LiveAgent?.Face?.Phase == AgentPhase.Waiting, "volta ao recolher, ainda âmbar");
            Check(win.LiveAgentClick(), "um clique nela abre os Agentes de IA");
            await Task.Delay(1800);
            win.ShotOpen(false);
            bool back = false;
            for (int i = 0; i < 80; i++) { await Task.Delay(20); back |= win.LiveAgent != null; }
            Check(!back, "o pedido já visto não sai de novo");
            Now(AgentState.Working, "Trabalhando…");
            await Task.Delay(1800);
            var end = Stopwatch.StartNew();
            Now(AgentState.Done, "Tarefa concluída");
            for (int i = 0; i < 4; i++) { shots.Add(Photo($"6-pronto-{i}")); await Task.Delay(130); }
            Check(win.LiveAgent?.Face?.Phase == AgentPhase.Done, "terminou: check");
            while (end.ElapsedMilliseconds < 5000 && win.LiveAgent is { Leaving: false }) await Task.Delay(15);
            double kept = end.Elapsed.TotalSeconds;
            for (int i = 0; i < 5; i++) { shots.Add(Photo($"7-voltando-{i}")); await Task.Delay(70); }
            Check(kept is > 2.9 and < 3.4, string.Create(CultureInfo.InvariantCulture, $"o check fica três segundos ({kept:0.00})"));
            await Task.Delay(800);
            Check(win.LiveAgent == null, "e a ilha a absorve");
            await Task.WhenAll(shots);
            Check(MotionHost.SinksCount <= sinks, $"voltou ao repouso ({sinks} → {MotionHost.SinksCount}: {MotionHost.Active})");
            win.Close();
            code = ok ? 0 : 1;
        }
        catch (Exception ex) { Log.Write(ex); Console.WriteLine(ex); }
        ExitHarness(code);
    }

    /// <summary>--agent-mini --live --turn: dois agentes de mentira na mini ilha e a troca com um mouse e com a rolagem lateral.</summary>
    async void RunAgentTurnLive(string dir)
    {
        int code = 1;
        try
        {
            Directory.CreateDirectory(dir);
            AgentStatus One(string id, string name, string color, string text) => new() { Id = id, Name = name, Letter = "C", ColorHex = color, State = AgentState.Working, Message = text, Updated = DateTime.Now };
            var claude = One("claude", "Claude Code", "#D97757", "Editando AiPage.cs");
            var codex = One("codex", "OpenAI Codex", "#10A37F", "Lendo loja.ts");
            Svc.Agents.Fixture = new[] { claude, codex };
            var win = new IslandWindow();
            win.Show();
            await Task.Delay(3200);
            bool ok = true;
            void Say(bool good, string what) { ok &= good; Console.WriteLine((good ? "ok     " : "FALHOU ") + what); }
            var dot = win.LiveAgent ?? throw new InvalidOperationException("a mini ilha não saiu");
            string Who() => win.LiveAgent?.Face?.Id ?? "";
            var body = win.BodyOnScreen().Body;
            var strip = new System.Drawing.Rectangle((int)body.Left - 330, (int)body.Top, (int)body.Width + 660, 64);
            var hand = new FakeMouse(dot);
            void Move(Point p) => hand.Move(p);
            Point Mid() => dot.PointToScreen(new Point(dot.Body.X + dot.Body.Width / 2, dot.Body.Y + dot.Body.Height / 2));
            async Task Drag(double dx, bool photo = false)
            {
                var p = Mid(); Move(p); await Task.Delay(80); hand.Press(); await Task.Delay(40);
                for (int i = 1; i <= 6; i++) { Move(new Point(p.X + dx * i / 6, p.Y)); await Task.Delay(16); }
                if (photo) { await Task.Delay(60); await Task.Run(() => Shot.CaptureRect(strip, dir, "agente-deslize")); }
                hand.Release(); await Task.Delay(500);
            }
            Say(Who() == "claude" && dot.Face!.Others == 1, "dois trabalhando: um em destaque e +1");
            await Drag(-60, true);
            Say(Who() == "codex" && dot.Said == "Lendo loja.ts", "arrastar para a esquerda: o Codex vem para a frente com a frase dele");
            Say(win.LiveState.StartsWith("Collapsed", StringComparison.Ordinal), "e a ilha não abre: " + win.LiveState);
            await Task.Run(() => Shot.CaptureRect(strip, dir, "agente-codex"));
            claude.Message = "Rodando testes"; win.RefreshMini(); await Task.Delay(300);
            Say(Who() == "codex", "a escolha fica quando o outro muda de passo");
            await Drag(60);
            Say(Who() == "claude", "arrastar para a direita volta");
            await Drag(20);
            Say(Who() == "claude" && win.LiveState.StartsWith("Collapsed", StringComparison.Ordinal), "um puxão curto não troca");
            Move(Mid()); await Task.Delay(100);
            for (int i = 0; i < 8; i++) { hand.Sideways(40); await Task.Delay(20); }
            await Task.Delay(500);
            Say(Who() == "codex", "dois dedos para o lado trocam uma vez só");
            for (int i = 0; i < 4; i++) { hand.Sideways(-40); await Task.Delay(20); }
            await Task.Delay(500);
            Say(Who() == "claude", "e para o outro lado, voltam");
            codex.State = AgentState.Idle; win.RefreshMini(); await Task.Delay(300);
            await Drag(-60);
            Say(Who() == "claude" && win.LiveState.StartsWith("Collapsed", StringComparison.Ordinal), "com um agente só, deslizar não faz nada");
            codex.State = AgentState.Working; win.RefreshMini(); await Task.Delay(300);
            await Drag(-60);
            Move(Mid()); await Task.Delay(80); hand.Press(); await Task.Delay(40); hand.Release(); await Task.Delay(1500);
            Say(win.LivePage is AiPage && win.LiveState.StartsWith("Expanded", StringComparison.Ordinal), "um clique ainda abre os Agentes de IA");
            code = ok ? 0 : 1;
        }
        catch (Exception ex) { Log.Write(ex); Console.WriteLine(ex); }
        ExitHarness(code);
    }

    /// <summary>
    /// A passagem ilha → tela inteira → ilha, com a página Mídia aberta e depois da pílula. Fotografa a tela e mede os quadros.
    /// Com --film, grava uma sequência da passagem; com --rest N, mede N segundos parada na letra.
    /// </summary>
    async void RunMediaStageLive(string dir, string[] args)
    {
        int code = 1;
        try
        {
            Directory.CreateDirectory(dir);
            var watch = Stopwatch.StartNew();
            double skip = 0;
            Svc.Media.Fixture("Faixa de exemplo", DemoCover());
            Svc.Media.Artist = "Banda Imaginária";
            Svc.Media.FakeTime = () => (watch.Elapsed.TotalSeconds + skip, 212);
            Svc.Lyrics.Fixture(LyricsState.Synced, StageVerses);
            var win = new IslandWindow();
            win.Show();
            await Task.Delay(2200);
            bool ok = true;
            void Check(bool good, string what) { ok &= good; Console.WriteLine((good ? "ok  " : "FALHOU") + " " + what); }
            var screen = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(win).Handle).Bounds;
            int sinks = MotionHost.SinksCount;
            string Speed() => string.Create(CultureInfo.InvariantCulture, $"{MotionStats.Frames} quadros · p95 {MotionStats.Percentile(.95):0.0} ms · acima de 20 ms: {MotionStats.LongFrames}");
            async Task Film(string name, int n, int every)
            {
                var jobs = new List<Task>();
                for (int i = 0; i < n; i++) { int k = i; jobs.Add(Task.Run(() => Shot.CaptureRect(screen, dir, $"{name}-{k:00}"))); await Task.Delay(every); }
                await Task.WhenAll(jobs);
            }
            bool film = args.Contains("--film");
            win.OpenPage("media");
            await Task.Delay(1500);
            Check(win.LivePage is MediaPage { Washed: true }, "o fundo desfocado chegou à página");
            MotionStats.Reset();
            win.OpenStage(false);
            if (film) await Film("abre", 12, 80); else await Task.Delay(1100);
            Console.WriteLine("abrindo: " + Speed());
            await Task.Delay(900);
            Check(win.Stage is { Said: "letra" } && !win.StageMoving, "cobriu a tela, com a letra");
            Check(win.IsVisible && !MotionHost.Paused, "a ilha continua viva por baixo");
            int rest = args.SkipWhile(a => a != "--rest").Skip(1).Select(a => int.TryParse(a, out int s) ? s : 0).FirstOrDefault(4);
            var cpu = Process.GetCurrentProcess().TotalProcessorTime;
            var wall = Stopwatch.StartNew();
            MotionStats.Reset();
            await Task.Delay(rest * 1000);
            Console.WriteLine("na letra: " + Speed());
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"processador: {(Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalSeconds / wall.Elapsed.TotalSeconds * 100:0}% de um núcleo · {MotionHost.Active}"));
            await Task.Run(() => Shot.CaptureRect(screen, dir, "letra"));
            if (args.Contains("--notice"))
            {
                // Um aviso chega com o palco aberto: aparece por cima dele e, ao sair, o palco volta a cobrir tudo.
                win.ShowBanner(new InboxItem { Source = "Exemplo", Title = "Aviso de exemplo", Text = "Chegou com a tela cheia aberta" });
                await Task.Delay(1600);
                await Task.Run(() => Shot.CaptureRect(screen, dir, "aviso-1"));
                bool above = win.BannerShowing;
                for (int i = 0; i < 40 && win.BannerShowing; i++) await Task.Delay(400);
                await Task.Delay(1800);
                await Task.Run(() => Shot.CaptureRect(screen, dir, "aviso-2"));
                // Um agente trabalhando não passa por cima da letra, e aparece quando ela acaba.
                var agent = new AgentStatus { Id = "claude", Name = "Claude Code", Letter = "C", ColorHex = "#D97757", State = AgentState.Working, Message = "Pensando…", Updated = DateTime.Now };
                Svc.Agents.Fixture = new[] { agent };
                win.RefreshMini();
                await Task.Delay(1500);
                Check(win.LiveAgent == null, "com a tela cheia aberta, a mini ilha do agente espera");
                Check(above && !win.BannerShowing && win.Stage != null && win.UnderStage, "o aviso passou por cima e o palco voltou à frente");
            }
            MotionStats.Reset();
            win.CloseStage();
            if (film) await Film("fecha", 10, 80); else await Task.Delay(900);
            Console.WriteLine("fechando: " + Speed());
            await Task.Delay(1500);
            Check(win.Stage == null, "voltou a ser ilha");
            if (args.Contains("--notice"))
            {
                Check(win.LiveAgent is { Leaving: false }, "e sai da ilha quando a tela cheia acaba");
                Svc.Agents.Fixture = Array.Empty<AgentStatus>(); win.RefreshMini(); await Task.Delay(900);
            }
            if (args.Contains("--real"))
            {
                // O botão e o Esc de verdade: a tela cheia toma o teclado por uns 3 s.
                win.OpenPage("media"); await Task.Delay(900);
                (win.LivePage as MediaPage)?.LiveFull.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                await Task.Delay(1900);
                bool typed = Keyboard.FocusedElement is DependencyObject at && Window.GetWindow(at) is MediaStageWindow;
                Check(win.Stage != null && typed, "o botão Tela cheia abre e o teclado vai para ela");
                if (Keyboard.FocusedElement is Visual on && PresentationSource.FromVisual(on) is { } source)
                    ((UIElement)Keyboard.FocusedElement).RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.KeyDownEvent });
                await Task.Delay(1300);
                Check(win.Stage == null, "Esc volta para a ilha");
            }
            win.OpenStage(false);                    // agora saindo da pílula
            await Task.Delay(500);
            win.CloseStage();                        // e mudando de ideia no meio do caminho
            await Task.Delay(1500);
            Check(win.Stage == null, "sair no meio da abertura também volta");
            await Task.Delay(1500);
            Check(MotionHost.SinksCount <= sinks + 1, $"voltou ao repouso ({sinks} → {MotionHost.SinksCount}: {MotionHost.Active})");
            // --again N: abre e fecha N vezes. O que cada volta deixa na memória aparece aqui.
            int again = args.SkipWhile(a => a != "--again").Skip(1).Select(a => int.TryParse(a, out int s) ? s : 0).FirstOrDefault(0);
            if (again > 0)
            {
                var kept = new List<WeakReference>();
                async Task<long> Weigh()
                {
                    for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); await Task.Delay(150); }
                    using var me = Process.GetCurrentProcess();
                    return me.PrivateMemorySize64 >> 20;
                }
                long before = await Weigh(); int threads = Process.GetCurrentProcess().Threads.Count;
                for (int i = 0; i < again; i++)
                {
                    win.OpenStage(false);
                    kept.Add(new WeakReference(win.Stage));
                    await Task.Delay(2600);
                    win.CloseStage();
                    await Task.Delay(1300);
                }
                long after = await Weigh();
                Console.WriteLine($"{again} voltas: {before} → {after} MB · fios {threads} → {Process.GetCurrentProcess().Threads.Count} · palcos ainda na memória: {kept.Count(k => k.IsAlive)}");
                Check(kept.Count(k => k.IsAlive) <= 1 && after - before < 60, "abrir e fechar não acumula memória");
            }
            win.Close();
            code = ok ? 0 : 1;
        }
        catch (Exception ex) { Log.Write(ex); Console.WriteLine(ex); }
        ExitHarness(code);
    }
}
