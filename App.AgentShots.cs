using System.Windows.Media.Imaging;

namespace TzOrbity;

/// <summary>Folhas de contato da mini ilha dos agentes (<c>--agent-mini</c>): estados sobre a pílula, e quadros de animação.</summary>
public partial class App
{
    static string RunAgentSheet(string dir, double scale)
    {
        Directory.CreateDirectory(dir);
        SystemMotion.Reduced = false;
        var back = new LinearGradientBrush(Color.FromRgb(0x6A, 0x74, 0x86), Color.FromRgb(0x33, 0x38, 0x44), 60);
        back.Freeze();
        var win = new IslandWindow { RenderOnly = true, StressTransitions = true, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000 };
        win.Show();
        var cover = DemoCover();
        Settings.Current.Animations = false;          // a faixa ao vivo aparece pronta, sem esperar quadros

        const double wide = 560, high = 64;
        BitmapSource Take(Action<AgentDot> pose, bool left = false)
        {
            bool floating = Settings.Current.Style == IslandStyle.Floating;
            win.ShotPill();
            var (body, fill, rim) = win.ShotPill();
            var image = Shot.Rasterize((FrameworkElement)win.Content, win.Width, win.Height, scale);
            var (size, rest) = IslandWindow.MiniFit(Settings.Current.CollapsedHeight, floating);
            var room = AgentDot.Room(size, rest);
            var dot = new AgentDot();
            dot.Fit(size, rest, left); dot.Dress(fill, rim); pose(dot);
            dot.Measure(room); dot.Arrange(new Rect(room)); dot.UpdateLayout();
            // Mesma conta de IslandWindow.SyncAgentMini: a cápsula encosta na pílula pelo ombro (ear) no Clássico.
            double top = floating ? 10 : 0, ear = floating ? 0 : HitRegion.Ear(body.Height);
            double pillX = 0, dotX = left ? pillX + ear - (room.Width - size / 2) : pillX + body.Width - ear - size / 2;
            double lo = Math.Min(pillX, dotX), hi = Math.Max(pillX + body.Width, dotX + room.Width);
            double shift = (wide - (hi - lo)) / 2 - lo;
            pillX += shift; dotX += shift;
            double dotY = top + (floating ? 0 : 2) - MiniDrop.Pad;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(back, null, new Rect(0, 0, wide, high));
                dc.PushClip(new RectangleGeometry(new Rect(0, 0, wide, high)));
                // A ilha fica por cima da mini ilha, como na janela real (a mini é posta logo abaixo na ordem Z).
                dc.DrawImage(Shot.Rasterize(dot, room.Width, room.Height, scale), new Rect(dotX, dotY, room.Width, room.Height));
                dc.DrawImage(image, new Rect(pillX - body.X, top - body.Y, win.Width, win.Height));
            }
            var crop = new RenderTargetBitmap((int)Math.Ceiling(wide * scale), (int)Math.Ceiling(high * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            crop.Render(dv);
            crop.Freeze();
            return crop;
        }

        static AgentFace Face(string name, string letter, string hex, AgentPhase phase, string text, int others = 0) =>
            new(name.ToLowerInvariant(), name, letter, hex, phase, text, others);
        var claude = ("Claude Code", "C", "#D97757");
        var codex = ("OpenAI Codex", "C", "#10A37F");
        var opencode = ("OpenCode", "O", "#F4F3F3");
        var cursor = ("Cursor", "C", "#E8E8EE");
        // A troca de agente: um sai para o lado e o outro entra.
        var turns = new List<(BitmapSource, string)>();
        Settings.Current.Style = IslandStyle.Classic; Settings.Apply();
        foreach (int way in new[] { 1, -1 })
            foreach (double u in new[] { 0, .06, .12, .18, .26, .4 })
                turns.Add((Take(d => d.ShotTurn(Face(claude.Item1, claude.Item2, claude.Item3, AgentPhase.Running, "Editando AiPage.cs", 1),
                    Face(codex.Item1, codex.Item2, codex.Item3, AgentPhase.Analyzing, "Pensando…", 1), way, u)), $"troca {(way > 0 ? "próximo" : "anterior")} {u:0.00} s"));
        Shot.ContactSheet(turns, Path.Combine(dir, "agente-troca.png"), (int)(wide * scale), 3, Colors.White);
        AgentFace Of((string Name, string Letter, string Hex) a, AgentPhase phase, string text, int others = 0) => Face(a.Name, a.Letter, a.Hex, phase, text, others);

        var kinds = new List<(BitmapSource, string)>();
        foreach (var style in new[] { IslandStyle.Floating, IslandStyle.Classic })
        {
            Settings.Current.Style = style; Settings.Apply();
            string name = style == IslandStyle.Floating ? "flutuante" : "clássico";
            foreach (string with in new[] { "sozinha", "música e timer" })
            {
                Svc.Media.Fixture(with.Contains("música") ? "Faixa de exemplo" : "", with.Contains("música") ? cover : null);
                if (with.Contains("timer")) Svc.Focus.TimerBegin(12); else Svc.Focus.Timer.Clear();
                kinds.Add((Take(d => d.Show(Of(claude, AgentPhase.Analyzing, "Pensando…"), false, false)), $"{name} {with}: pensando"));
                kinds.Add((Take(d => d.Show(Of(claude, AgentPhase.Running, "Editando IslandWindow.Download.cs"), false, false)), $"{name} {with}: editando"));
                kinds.Add((Take(d => d.Show(Of(claude, AgentPhase.Analyzing, "Lendo Core/Motion.cs"), false, false)), $"{name} {with}: lendo"));
                kinds.Add((Take(d => d.Show(Of(claude, AgentPhase.Waiting, "Plano pronto"), false, false)), $"{name} {with}: aguardando"));
                kinds.Add((Take(d => d.Show(Of(claude, AgentPhase.Done, "Tarefa concluída", 1), false, false)), $"{name} {with}: concluído"));
                kinds.Add((Take(d => d.Show(Of(claude, AgentPhase.Error, "Falhou"), false, false)), $"{name} {with}: erro"));
                kinds.Add((Take(d => d.Show(Of(claude, AgentPhase.Running, "Rodando todos os testes do projeto e revisando o resultado"), false, false)), $"{name} {with}: texto longo"));
                kinds.Add((Take(d => d.Show(Of(claude, AgentPhase.Running, "Editando AgentMini.cs", 2), false, false), left: true), $"{name} {with}: à esquerda"));
                kinds.Add((Take(d => d.Show(Of(codex, AgentPhase.Analyzing, "Pensando…"), false, false)), $"{name} {with}: Codex"));
                kinds.Add((Take(d => d.Show(Of(opencode, AgentPhase.Running, "Editando Tests.cs"), false, false)), $"{name} {with}: OpenCode"));
                kinds.Add((Take(d => d.Show(Of(cursor, AgentPhase.Waiting, "Aguardando você"), false, false)), $"{name} {with}: Cursor"));
            }
        }
        Settings.Current.Style = IslandStyle.Floating;
        Svc.Focus.Timer.Clear(); Svc.Media.Fixture("Faixa de exemplo", cover);
        foreach (double tall in new[] { 26d, 35, 44 })
        {
            Settings.Current.CollapsedHeight = tall; Settings.Apply();
            kinds.Add((Take(d => d.Show(Of(claude, AgentPhase.Analyzing, "Pensando…"), false, false)), $"altura {tall}: pensando"));
            kinds.Add((Take(d => d.Show(Of(claude, AgentPhase.Done, "Concluído"), false, false)), $"altura {tall}: concluído"));
        }
        Settings.Current.CollapsedHeight = new AppSettings().CollapsedHeight;
        Shot.ContactSheet(kinds, Path.Combine(dir, "agente-estados.png"), (int)Math.Round(wide * scale), 3, Colors.White);

        // Quadros: saída, cometa em vários ângulos, pontos, troca de frase no meio, aviso, check e a absorção.
        Settings.Current.Style = IslandStyle.Floating; Settings.Apply();
        var frames = new List<(BitmapSource, string)>();
        foreach (double t in new[] { .04, .1, .16, .22, .29, .36 }) frames.Add((Take(d => d.Shot(Of(claude, AgentPhase.Analyzing, "Pensando…"), t)), $"saindo {t:0.00} s"));
        foreach (double c in new[] { 0.0, .3, .6, .9 }) frames.Add((Take(d => d.Shot(Of(claude, AgentPhase.Analyzing, "Pensando…"), clock: c)), $"cometa {c:0.0}"));
        foreach (double c in new[] { .1, .3, .5 }) frames.Add((Take(d => d.Shot(Of(claude, AgentPhase.Analyzing, "Pensando…"), clock: c)), $"pontos {c:0.0}"));
        foreach (double s in new[] { .05, .12, .2 }) frames.Add((Take(d => d.Shot(Of(claude, AgentPhase.Analyzing, "Lendo b.cs"), fromText: "Lendo a.cs", swapFor: s)), $"troca {s:0.00}"));
        foreach (double p in new[] { .05, .15, .3 }) frames.Add((Take(d => d.Shot(Of(claude, AgentPhase.Waiting, "Aguardando você"), fromPhase: AgentPhase.Running, phaseFor: p)), $"âmbar {p:0.00}"));
        foreach (double p in new[] { .15, .3, .5, .9 }) frames.Add((Take(d => d.Shot(Of(claude, AgentPhase.Done, "Concluído"), phaseFor: p)), $"check {p:0.00}"));
        foreach (double t in new[] { .06, .14, .24, .34, .42 }) frames.Add((Take(d => d.Shot(Of(claude, AgentPhase.Done, "Concluído"), t, true, phaseFor: 99)), $"absorvida {t:0.00}"));
        Shot.ContactSheet(frames, Path.Combine(dir, "agente-quadros.png"), (int)Math.Round(wide * scale), 2, Colors.White);
        // Capsula em close, na escala pedida: para conferir o detalhe com a referência.
        var close = new List<(BitmapSource, string)>
        {
            (Take(d => d.Show(Of(claude, AgentPhase.Analyzing, "Pensando…"), false, false)), "pensando"),
            (Take(d => d.Show(Of(claude, AgentPhase.Running, "Editando IslandWindow.Download.cs", 2), false, false)), "editando"),
            (Take(d => d.Show(Of(claude, AgentPhase.Waiting, "Aguardando você"), false, false)), "aguardando"),
            (Take(d => d.Shot(Of(claude, AgentPhase.Done, "Concluído"), phaseFor: .9)), "concluído"),
        };
        Shot.ContactSheet(close, Path.Combine(dir, "agente-capsula.png"), (int)Math.Round(wide * scale), 1, Colors.White);
        win.Close();
        return dir;
    }

    /// <summary>--agents-page: a seção Agentes de IA nos seus estados e tamanhos, e os quadros do cometa. Offscreen, com agentes de mentira.</summary>
    static async Task RunAgentsPage(string dir, double scale)
    {
        Directory.CreateDirectory(dir);
        var s = Settings.Current;
        s.Style = IslandStyle.Classic; s.Animations = false; s.PinIsland = true; s.Modules["ai"] = true;
        Settings.Apply();
        var win = new IslandWindow { RenderOnly = true, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000 };
        win.Show();
        win.ShotPage("ai");
        win.ApplyShotState("expanded");
        await Task.Delay(300);

        AgentStatus Agent(string id, string name, string letter, string color, AgentState state, string message, string project = "", double seconds = 0) => new()
        {
            Id = id, Name = name, Letter = letter, ColorHex = color, State = state, Message = message,
            Detail = project.Length == 0 ? null : new AgentDetail(project, "main", DateTime.UtcNow.AddSeconds(-seconds), DateTime.UtcNow, 48_200,
                new[] { "IslandWindow.cs", "AiPage.cs" },
                new[] { new AgentStep(DateTime.UtcNow.AddSeconds(-60), "Lendo Agents.cs"), new AgentStep(DateTime.UtcNow.AddSeconds(-8), "Editando AiPage.cs") })
        };
        AgentStatus Claude(AgentState st, string m, bool with = true) => Agent("claude", "Claude Code", "C", "#D97757", st, m, with ? "TzOrbity" : "", 134);
        AgentStatus Codex(AgentState st, string m, bool with = false) => Agent("codex", "OpenAI Codex", "C", "#10A37F", st, m, with ? "Loja virtual" : "", 3725);
        AgentStatus Open(AgentState st, string m) => Agent("opencode", "OpenCode", "O", "#F4F3F3", st, m);
        var idle = new[] { Claude(AgentState.Idle, "Aberto", false), Codex(AgentState.Idle, "Aberto"), Open(AgentState.Offline, "") };
        var one = new[] { Claude(AgentState.Working, "Editando AiPage.cs · TzOrbity"), Codex(AgentState.Idle, "Aberto"), Open(AgentState.Idle, "Aberto") };
        var two = new[] { one[0], Codex(AgentState.Working, "Pensando…", true), one[2] };
        var asks = new[] { one[0], Codex(AgentState.NeedsInput, "Aguardando sua aprovação", true), one[2] };
        var ends = new[] { Claude(AgentState.Done, "Tarefa concluída"), Codex(AgentState.Idle, "Parou por um erro", true), one[2] };
        var many = one.Concat(new[] { Agent("cursor", "Cursor", "C", "#E8E8EE", AgentState.Working, "Editando loja.ts", "Loja virtual", 20),
            Agent("gemini", "Gemini CLI", "G", "#8AB4F8", AgentState.Idle, "Aberto"), Agent("ollama", "Ollama", "O", "#FFFFFF", AgentState.Idle, "Aberto") }).ToArray();
        var request = new ApprovalRequest("codex", "Bash", "dotnet test Tests/TzOrbity.Tests.csproj --nologo", @"C:\Exemplos\Loja virtual", true);
        var large = request with { Text = string.Join("\n", Enumerable.Range(1, 24).Select(n => $"npm run etapa-{n} -- --modo producao --pasta C:\\Exemplos\\Loja")) };

        foreach (var (w, h) in new[] { (660d, 240d), (Placement.ManualMinWidth, Placement.ManualMinHeight), (520, 200), (900, 420) })
        {
            s.ExpandedWidth = w; s.ExpandedHeight = h; s.ManualSize = (w, h) != (660d, 240d);
            Settings.Apply();
            win.ApplyShotState("expanded");
            await Task.Delay(150);
            var page = win.LivePage as AiPage ?? throw new InvalidOperationException("a seção não abriu");
            async Task Take(string name, IReadOnlyList<AgentStatus> cast, Action? then = null, string pick = "")
            {
                Svc.Agents.Fixture = cast;
                win.ApplyShotState("expanded");
                page.ShotPick(pick);
                win.UpdateLayout();
                then?.Invoke();
                win.UpdateLayout();
                await Task.Delay(120);
                win.UpdateLayout();
                Shot.Save((FrameworkElement)win.Content, win.Width, win.Height, dir, $"{w:0}x{h:0}-{name}", scale);
                Console.WriteLine($"{w:0}x{h:0} {name}: {page.BarText}");
            }
            await Take("um", one);
            await Take("dois", two);
            await Take("escolhido", two, pick: "codex");
            await Take("parados", idle);
            await Take("fim-e-erro", ends);
            await Take("espera", asks);
            await Take("muitos", many);
            await Take("detalhes", one, page.ShotDetails);
            page.ShotDetails();
            await Take("pedido", asks, () => page.ShotApproval(request));
            await Take("pedido-longo", asks, () => page.ShotApproval(large));
            page.ShotNoApproval();
        }
        win.Close();

        // O cometa: uma volta, a última volta e as partículas, o mouse em cima.
        var frames = new List<(BitmapSource, string)>();
        BitmapSource Orb(string name, string hex, Action<AgentOrb> pose)
        {
            var orb = new AgentOrb(name, "C", hex) { Width = 220, Height = 135 };
            pose(orb);
            var back = new Border { Background = Brushes.Black, Child = orb };
            back.Measure(new Size(220, 135)); back.Arrange(new Rect(0, 0, 220, 135)); back.UpdateLayout();
            return Shot.Rasterize(back, 220, 135, scale);
        }
        for (int i = 0; i < 6; i++) { double a = i * Math.PI / 3; frames.Add((Orb("Claude Code", "#D97757", o => o.Pose(AgentPhase.Running, a)), $"volta {i}")); }
        foreach (double t in new[] { .2, .5, .8, 1.0 }) frames.Add((Orb("Claude Code", "#D97757", o => o.Pose(AgentPhase.Finishing, 1 + 6 * t, lap: t * AgentOrb.Lap)), $"última volta {t:0.0}"));
        foreach (double t in new[] { .05, .15, .3, .45, .6, .8 }) frames.Add((Orb("Claude Code", "#D97757", o => o.Pose(AgentPhase.Done, 5.6, burst: t)), $"partículas {t:0.00}"));
        frames.Add((Orb("OpenAI Codex", "#10A37F", o => o.Pose(AgentPhase.Available, hover: 1)), "mouse em cima"));
        frames.Add((Orb("OpenCode", "#F4F3F3", o => o.Pose(AgentPhase.Running)), "OpenCode"));
        Shot.ContactSheet(frames, Path.Combine(dir, "cometa.png"), (int)(220 * scale), 6, Colors.White);
    }

    /// <summary>
    /// --agents-page --live: a seção na tela por alguns segundos, com agentes de mentira: a volta, o fim em partículas, o repouso sem
    /// quadros e o pedido que muda de lugar entre a barra e o cartão. Com --codex, mostra em texto o Codex da pasta CODEX_HOME.
    /// </summary>
    async void RunAgentsPageLive(string dir, string[] args)
    {
        int code = 1;
        var mouse = System.Windows.Forms.Cursor.Position;
        try
        {
            Directory.CreateDirectory(dir);
            if (args.Contains("--codex"))
            {
                Console.WriteLine("janela do Codex aberta agora: " + (AppWindows.All().Any(AppJump.CodexWindow) ? "encontrada" : "nenhuma"));
                // --registro pasta: no lugar do registro do aplicativo, uma cópia (tarefa da nuvem, sem gastar a cota da pessoa).
                int log = Array.IndexOf(args, "--registro");
                var codex = log >= 0 && log + 1 < args.Length ? new CodexAdapter(Path.Combine(dir, "sem-sessoes"), new CodexWork(() => [args[log + 1]])) : new CodexAdapter();
                string last = "";
                for (var clock = System.Diagnostics.Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < 40; await Task.Delay(250))
                {
                    var p = await codex.PollAsync();
                    string now = $"{p.State} | {p.Message} | projeto {p.Detail?.Project} | começou {p.Detail?.Started:HH:mm:ss} | tokens {p.Detail?.Tokens}";
                    if (now != last) Console.WriteLine($"{clock.Elapsed.TotalSeconds,5:0.0} s  {last = now}");
                }
                code = 0;
                return;
            }
            var s = Settings.Current;
            s.Style = IslandStyle.Classic; s.Animations = true; s.PinIsland = true; s.Modules["ai"] = true;
            AgentStatus Agent(string id, string name, string color, AgentState state, string message, string project = "") => new()
            {
                Id = id, Name = name, Letter = "C", ColorHex = color, State = state, Message = message,
                Detail = project.Length == 0 ? null : new AgentDetail(project, "main", DateTime.UtcNow.AddSeconds(-134), DateTime.UtcNow, 0, Array.Empty<string>(), Array.Empty<AgentStep>())
            };
            void Now(AgentState claude, string text, AgentState codex = AgentState.Idle, string other = "Aberto") => Svc.Agents.ShowFixture(new[]
            {
                Agent("claude", "Claude Code", "#D97757", claude, text, "Exemplo"), Agent("codex", "OpenAI Codex", "#10A37F", codex, other, codex == AgentState.Idle ? "" : "Loja"),
                Agent("opencode", "OpenCode", "#F4F3F3", AgentState.Idle, "Aberto")
            });
            Now(AgentState.Idle, "Aberto");
            var win = new IslandWindow();
            win.Show();
            await Task.Delay(1000);
            win.OpenPage("ai");
            await Task.Delay(4500);
            bool ok = true;
            void Say(bool good, string what) { ok &= good; Console.WriteLine((good ? "ok     " : "FALHOU ") + what); }
            var page = win.LivePage as AiPage ?? throw new InvalidOperationException("a seção não abriu");
            var body = win.BodyOnScreen().Body;
            var area = new System.Drawing.Rectangle((int)body.Left, (int)body.Top, (int)body.Width, (int)body.Height);
            Task Photo(string name) => Task.Run(() => Shot.CaptureRect(area, dir, name));
            async Task<double> Cost(double seconds)
            {
                var me = System.Diagnostics.Process.GetCurrentProcess();
                var cpu = me.TotalProcessorTime; var wall = System.Diagnostics.Stopwatch.StartNew();
                await Task.Delay((int)(seconds * 1000)); me.Refresh();
                return (me.TotalProcessorTime - cpu).TotalSeconds / wall.Elapsed.TotalSeconds * 100;
            }
            var claude = page.OrbOf("claude")!;
            Say(!MotionHost.Active.Contains("Agent"), $"parados, ninguém pede quadros: {MotionHost.Active}");
            double quiet = await Cost(3);
            Now(AgentState.Working, "Editando AiPage.cs · Exemplo", AgentState.Working, "Pensando… · Loja");
            await Task.Delay(1200);
            double one = claude.Live.Angle, two = page.OrbOf("codex")!.Live.Angle;
            double busy = await Cost(3);
            Say(claude.Live.Angle != one && page.OrbOf("codex")!.Live.Angle != two, "os dois cometas andam juntos");
            Console.WriteLine($"       custo: {quiet:0.0}% de um núcleo parada, {busy:0.0}% com dois agentes");
            for (int i = 0; i < 4; i++) { await Photo("live-dois-" + i); await Task.Delay(330); }
            Now(AgentState.Done, "Tarefa concluída · Exemplo");
            await Task.Delay(450);
            Say(claude.Closing, "terminou: última volta");
            await Photo("live-ultima-volta");
            for (int i = 0; i < 40 && claude.Closing; i++) await Task.Delay(25);
            await Task.Delay(130);
            Say(claude.Live.Burst > 0, "e partículas");
            await Photo("live-particulas");
            await Task.Delay(3000);
            Say(!MotionHost.Active.Contains("Agent"), $"depois, tudo para: {MotionHost.Active}");

            using var gone = new CancellationTokenSource();
            Now(AgentState.Idle, "Aberto", AgentState.NeedsInput, "Aguardando sua aprovação");
            var answer = Approvals.Ask(new ApprovalRequest("codex", "Bash", "dotnet test Exemplo.csproj", @"C:\Exemplos\Loja", true), gone.Token);
            ApprovalCard? Card() => Windows.OfType<ApprovalCard>().FirstOrDefault();
            await Task.Delay(500);
            Say(page.Asking is { Ready: false } && Card() == null, "o pedido ocupa a barra, sem cartão, e o Permitir ainda não vale");
            await Task.Delay(1100);
            Say(page.Asking is { Ready: true }, "logo depois o Permitir vale");
            await Photo("live-pedido");
            win.CycleToggle();
            await Task.Delay(900);
            Say(page.Asking == null && Card() != null, "ilha fechada: o pedido volta para o cartão");
            win.OpenPage("ai");
            await Task.Delay(900);
            Say((win.LivePage as AiPage)?.Asking != null && Card() == null, "aberta de novo: volta para a barra");
            gone.Cancel();
            await Task.Delay(700);
            Say(page.Asking == null && Card() == null && answer is { IsCompletedSuccessfully: true, Result: "" }, "o agente desistiu: a barra volta ao normal, sem decisão");
            await Photo("live-depois");

            // Com o mouse de verdade: os pedidos são de mentira, e nada roda.
            Now(AgentState.Working, "Editando AiPage.cs · Exemplo", AgentState.Working, "Pensando… · Loja");
            await Task.Delay(300);
            Point On(FrameworkElement e, double x = .5, double y = .5) => e.PointToScreen(new Point(e.ActualWidth * x, e.ActualHeight * y));
            void Move(Point p) => System.Windows.Forms.Cursor.Position = new System.Drawing.Point((int)p.X, (int)p.Y);
            async Task Click(Point down, Point? up = null)
            {
                Move(down); await Task.Delay(60); mouse_event(2, 0, 0, 0, 0); await Task.Delay(50);
                if (up is { } other) { Move(other); await Task.Delay(60); }
                mouse_event(4, 0, 0, 0, 0); await Task.Delay(120);
            }
            static IEnumerable<T> Under<T>(DependencyObject root) where T : DependencyObject
            {
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                {
                    var child = VisualTreeHelper.GetChild(root, i);
                    if (child is T hit) yield return hit;
                    foreach (var deep in Under<T>(child)) yield return deep;
                }
            }
            FrameworkElement Named(string text) => Under<TextBlock>(page.View).First(t => t.Text == text && t.IsVisible);
            var orb = page.OrbOf("codex")!;
            Move(On(orb)); await Task.Delay(500);
            Say(orb.Lift > .8, "mouse em cima: o ícone flutua");
            await Click(On(orb));
            Say(page.BarText.StartsWith("Loja |", StringComparison.Ordinal), "clique no Codex: a barra fala dele: " + page.BarText);
            Move(On(page.OrbOf("opencode")!)); await Task.Delay(900);
            Say(orb.Lift < .05, "e volta ao lugar quando o mouse sai");
            await Click(On(Named("Pensando…"))); await Task.Delay(400);
            Say(Under<TextBlock>(page.View).Any(t => t.Text == "Abrir agente" && t.IsVisible), "clique na barra abre os detalhes");
            await Click(On(Named("Pensando…"))); await Task.Delay(400);
            Say(!Under<TextBlock>(page.View).Any(t => t.Text == "Abrir agente" && t.IsVisible), "outro clique fecha");

            string wide = string.Join("\n", Enumerable.Range(1, 30).Select(n => "linha " + n));
            async Task<Task<string>> Pose(string text, int wait = 1500)
            {
                var asked = Approvals.Ask(new ApprovalRequest("codex", "Bash", text, @"C:\Exemplos\Loja", true), CancellationToken.None);
                await Task.Delay(wait);
                return asked;
            }
            var ask = await Pose("echo cedo", 420);
            await Click(On(Named("Permitir")));
            Say(!ask.IsCompleted, "Permitir cedo demais não vale");
            await Task.Delay(1000);
            await Click(On(Named("Permitir")), On(Named("Recusar")));
            Say(!ask.IsCompleted, "apertar num botão e soltar em outro não vale");
            await Click(On(Named("Permitir")));
            Say(ask is { IsCompletedSuccessfully: true, Result: Approval.Allow }, "Permitir responde permitir");
            ask = await Pose("echo recusa");
            await Click(On(Named("Recusar")));
            Say(ask is { IsCompletedSuccessfully: true, Result: Approval.Deny }, "Recusar responde recusar");
            ask = await Pose(wide);
            await Click(On(Named("Permitir")));
            Say(!ask.IsCompleted && page.Asking is { Ready: false }, "texto longo: Permitir travado antes do fim");
            Move(On(page.Asking!)); await Task.Delay(80);
            for (int i = 0; i < 30; i++) { mouse_event(0x800, 0, 0, -120, 0); await Task.Delay(30); }
            await Task.Delay(700);
            Say(page.Asking is { Ready: true }, "a roda do mouse leva ao fim e destrava");
            await Click(On(Named("Permitir")));
            Say(ask is { IsCompletedSuccessfully: true, Result: Approval.Allow }, "e aí Permitir vale");
            if (args.Contains("--open")) Say(await AppJump.OpenAgentAsync("codex"), "abrir agente acha a janela do Codex");
            code = ok ? 0 : 1;
        }
        catch (Exception e) { Log.Write(e); Console.WriteLine(e); }
        finally { System.Windows.Forms.Cursor.Position = mouse; ExitHarness(code); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern void mouse_event(uint what, int x, int y, int data, nuint extra);
}
