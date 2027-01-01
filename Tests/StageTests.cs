using System.Windows;
namespace TzOrbity.Tests;

static partial class Program
{
    static void AgentCastTests()
    {
        Console.WriteLine("agentes: quem está em cena");
        var t0 = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        DateTime At(double s) => t0.AddSeconds(s);
        AgentStatus claude = new() { Id = "claude", Name = "Claude Code" }, codex = new() { Id = "codex", Name = "Codex" };
        var all = new[] { claude, codex };
        void Is(AgentStatus a, AgentState state, string text = "") { a.State = state; a.Message = text; }
        AgentPart? See(AgentCast c, double s, bool quiet = false, double age = 0) => c.Look(all, At(s), quiet, _ => age);

        var cast = new AgentCast();
        Check("ninguém trabalhando, ninguém em cena", See(cast, 0) == null && !cast.On);
        Is(claude, AgentState.Working, "Pensando…");
        Check("começou: pensando", See(cast, 1) is { Id: "claude", Phase: AgentPhase.Analyzing, Message: "Pensando…", Others: 0 });
        Is(claude, AgentState.Working, "Editando Foo.cs");
        Check("o texto acompanha a atividade", See(cast, 2) is { Phase: AgentPhase.Running, Message: "Editando Foo.cs" });
        Is(claude, AgentState.NeedsInput, "Posso rodar?");
        Check("pediu aprovação: âmbar, mesmo no Não Perturbe", See(cast, 3, true) is { Phase: AgentPhase.Waiting });
        Is(claude, AgentState.Working, "Trabalhando…");
        See(cast, 4);
        Is(claude, AgentState.Done, "Pronto");
        Check("terminou: check na hora", See(cast, 5) is { Phase: AgentPhase.Done, Message: "Pronto" } && cast.Next == At(8));
        Check("e fica três segundos", See(cast, 7.9) is { Phase: AgentPhase.Done } && See(cast, 8) == null && !cast.On);
        Check("a mesma conclusão não volta", See(cast, 9) == null && See(cast, 30) == null);

        Is(claude, AgentState.Working, "Lendo a");
        See(cast, 40);
        Is(claude, AgentState.Idle, "");
        Check("pausa curta entre dois passos não faz sair", See(cast, 41) is { Message: "Lendo a" } && See(cast, 42.4) != null && cast.Next == At(42.6));
        Is(claude, AgentState.Working, "Lendo b");
        Check("voltou a trabalhar na mesma cápsula", See(cast, 42.5) is { Message: "Lendo b" });
        Is(claude, AgentState.Idle, "");
        See(cast, 43);
        Check("parou de vez, sem check: vai embora", See(cast, 44.7) == null && !cast.On);

        Is(claude, AgentState.Working, "Lendo c");
        See(cast, 50);
        Is(claude, AgentState.Idle, "Parou por um erro na API");
        Check("erro aparece antes de sair", See(cast, 51) is { Phase: AgentPhase.Error } && See(cast, 54.1) == null);

        cast = new AgentCast();
        Is(claude, AgentState.Done, "Rápida");
        cast.Notice("claude", "Rápida", true, At(60));
        Check("tarefa que só se viu no fim sai com o logo e depois vira o check", See(cast, 60) is { Phase: AgentPhase.Finishing } && See(cast, 61) is { Phase: AgentPhase.Done }
            && See(cast, 63.8) is { Phase: AgentPhase.Done } && See(cast, 64) == null);

        cast = new AgentCast();
        Is(claude, AgentState.Working, "A"); Is(codex, AgentState.Idle);
        See(cast, 70);
        Is(codex, AgentState.Working, "B");
        Check("quem já está em cena continua, e conta o outro", See(cast, 71) is { Id: "claude", Others: 1 });
        Is(claude, AgentState.Done, "ok");
        cast.Notice("claude", "ok", true, At(72));
        Check("terminou com outro ainda trabalhando", See(cast, 72) is { Id: "claude", Phase: AgentPhase.Done, Others: 1 });
        Check("e a vez passa para ele", See(cast, 75.1) is { Id: "codex", Phase: AgentPhase.Running, Others: 0 });
        Is(claude, AgentState.NeedsInput, "?");
        Check("um pedido passa na frente", See(cast, 76) is { Id: "claude", Phase: AgentPhase.Waiting, Others: 1 });
        cast.Seen();
        Check("clicado, o pedido dá lugar a quem trabalha", See(cast, 77) is { Id: "codex" });
        Is(claude, AgentState.Working, "x"); See(cast, 78);
        Is(claude, AgentState.NeedsInput, "?");
        Check("outro pedido do mesmo agente aparece de novo", See(cast, 79) is { Id: "claude", Phase: AgentPhase.Waiting });
        Is(codex, AgentState.Idle, ""); See(cast, 80);
        cast.Seen();
        Check("sozinho e já visto, o pedido sai de cena na hora", See(cast, 80.05) == null && See(cast, 90) == null);
        Is(claude, AgentState.Working, "x");
        Check("e ele volta quando o agente volta a trabalhar", See(cast, 91) is { Id: "claude", Phase: AgentPhase.Running });

        cast = new AgentCast();
        Is(claude, AgentState.NeedsInput, "?"); Is(codex, AgentState.Idle);
        Check("no Não Perturbe, um pedido não faz a cápsula nascer", See(cast, 90, true) == null && See(cast, 91) is { Phase: AgentPhase.Waiting });

        cast = new AgentCast();
        Is(claude, AgentState.Working, "A"); See(cast, 100);
        Is(claude, AgentState.Done, "faz tempo");
        Check("conclusão antiga, vista ao fechar a ilha, não vira novidade", See(cast, 160, age: 60) == null);

        // Deslizar entre os agentes.
        cast = new AgentCast();
        Is(claude, AgentState.Working, "A"); Is(codex, AgentState.Idle);
        See(cast, 200);
        Check("com um agente só, deslizar não faz nada", !cast.Turn(all, 1) && !cast.Turn(all, -1) && See(cast, 201) is { Id: "claude" });
        Is(codex, AgentState.Working, "B"); See(cast, 202);
        Check("deslizar traz o outro", cast.Turn(all, 1) && See(cast, 203) is { Id: "codex", Message: "B", Others: 1 });
        Check("e dá a volta, para os dois lados", cast.Turn(all, 1) && See(cast, 204) is { Id: "claude" } && cast.Turn(all, -1) && See(cast, 205) is { Id: "codex" });
        Is(codex, AgentState.Idle, "");
        Check("a escolha atravessa uma pausa curta", See(cast, 206) is { Id: "codex", Message: "B", Phase: AgentPhase.Running } && cast.Next is { } later && Math.Abs((later - At(207.6)).TotalMilliseconds) < 1);
        Is(codex, AgentState.Working, "C");
        Check("e continua quando ele volta a trabalhar", See(cast, 207) is { Id: "codex", Message: "C" });
        Is(claude, AgentState.NeedsInput, "?");
        Check("um pedido do outro ainda passa na frente", See(cast, 208) is { Id: "claude", Phase: AgentPhase.Waiting, Others: 1 });
        Is(claude, AgentState.Working, "D");
        Check("respondido, volta a quem a pessoa escolheu", See(cast, 209) is { Id: "codex" });
        cast.Notice("claude", "ok", true, At(210)); Is(claude, AgentState.Done, "ok");
        Check("o fim do outro aparece e a escolha volta depois", See(cast, 211.5) is { Id: "claude", Phase: AgentPhase.Done } && See(cast, 214.5) is { Id: "codex", Others: 0 });
        Is(claude, AgentState.NeedsInput, "?"); See(cast, 215);
        Check("dá para deixar o pedido para depois, e ele conta no +1", cast.Turn(all, 1) && See(cast, 216) is { Id: "codex", Others: 1 } && See(cast, 230) is { Id: "codex" });
        Check("deslizar de novo volta ao pedido", cast.Turn(all, 1) && See(cast, 231) is { Id: "claude", Phase: AgentPhase.Waiting });
        cast.Turn(all, 1); See(cast, 232);
        Is(codex, AgentState.Idle, ""); See(cast, 233);
        Check("quando só resta o pedido adiado, ele volta sozinho", See(cast, 236) is { Id: "claude", Phase: AgentPhase.Waiting });
        Is(claude, AgentState.Working, "E"); Is(codex, AgentState.Working, "F"); See(cast, 237); cast.Turn(all, 1); See(cast, 238);
        Is(codex, AgentState.Done, "fim"); See(cast, 239); See(cast, 242.5);
        Is(codex, AgentState.Working, "G");
        Check("a escolha acaba com a tarefa", See(cast, 243) is { Id: "claude" });
        Check("arrastar: só conta para o lado, e de verdade", AgentDot.IsSwipe(new Vector(-30, 5)) && !AgentDot.IsSwipe(new Vector(20, 0)) && !AgentDot.IsSwipe(new Vector(30, 28)));
        var pad = new AgentDot();
        int turns = 0;
        pad.Swiped += way => { turns += way; return true; };
        for (int i = 0; i < 12; i++) pad.Wheel(Math.Max(5, 40 - i * 4), 1000 + i * 16);
        Check("touchpad: a inércia não troca de novo", turns == 1, turns.ToString());
        for (int i = 0; i < 4; i++) pad.Wheel(-30, 3000 + i * 16);
        Check("touchpad: para o outro lado, volta", turns == 0, turns.ToString());

        Check("outra tarefa logo depois solta a conclusão", AgentMonitor.Keep("claude", AgentState.Done, t0, At(1), At(5), true) && !AgentMonitor.Keep("claude", AgentState.Done, t0, At(4), At(5), true)
            && AgentMonitor.Keep("claude", AgentState.Done, t0, At(4), At(5)));

        Check("lugar da direita: o agente, se não há download", IslandWindow.AgentFirst(AgentPhase.Running, false) && !IslandWindow.AgentFirst(null, false) && !IslandWindow.AgentFirst(null, true));
        Check("com download, só quem pede algo, erra ou termina passa na frente", !IslandWindow.AgentFirst(AgentPhase.Running, true) && !IslandWindow.AgentFirst(AgentPhase.Analyzing, true)
            && IslandWindow.AgentFirst(AgentPhase.Waiting, true) && IslandWindow.AgentFirst(AgentPhase.Error, true) && IslandWindow.AgentFirst(AgentPhase.Done, true));
    }

    static void MediaStageTests()
    {
        Console.WriteLine("mídia: tela cheia");
        var clock = new SongClock();
        double song = 10, wall = 0;
        int asked = 0;
        double Read() { asked++; return song; }
        Check("começa no tempo do player", clock.Step(0, true, Read) == 10);
        bool smooth = true;
        double last = 10, worst = 0;
        var noise = new Random(7);
        for (int i = 0; i < 1200; i++)
        {
            wall += 1 / 120.0;
            song = 10 + wall + (noise.NextDouble() - .5) * .3;            // o player erra uns décimos para os dois lados
            double now = clock.Step(1 / 120.0, true, Read);
            smooth &= now > last && now - last < 1.13 / 120;
            worst = Math.Max(worst, Math.Abs(now - 10 - wall));
            last = now;
        }
        Check("anda liso, sem voltar, com o player impreciso", smooth && worst < .16, $"pior {worst:0.000}");
        Check("não pergunta a cada quadro", asked < 45, asked.ToString());
        song = 95;
        for (int i = 0; i < 40; i++) clock.Step(1 / 120.0, true, Read);
        Check("a pessoa pulou: vai junto", Math.Abs(clock.Now - 95) < .4);
        song = 40;
        clock.Step(SongClock.Every, false, Read);
        Check("pausada, fica onde o player está", clock.Now == 40);
        clock.Reset(); song = 0;
        Check("faixa nova começa do zero", clock.Step(.01, true, Read) == 0);
        foreach (double rate in new[] { .5, 1.5, 2 })
        {
            // Vídeo em outra velocidade: a letra anda no passo dele, sem ficar para trás e saltar.
            var fast = new SongClock();
            double real = 10, prev = 10, late = 0, hop = 0;
            fast.Step(0, true, () => real);
            for (int i = 0; i < 1200; i++)
            {
                real += rate / 120;
                double now = fast.Step(1 / 120.0, true, () => real, rate);
                late = Math.Max(late, Math.Abs(now - real)); hop = Math.Max(hop, Math.Abs(now - prev)); prev = now;
            }
            Check($"em {rate}x acompanha sem saltos", late < .1 && hop < 1.2 * rate / 120, $"atraso {late:0.00} s, salto {hop:0.00} s");
        }

        var full = new Size(1920, 1080);
        bool good = true, covers = true;
        foreach (var island in new[] { new Rect(855, 0, 210, 34), new Rect(680, 0, 560, 230), new Rect(10, 12, 300, 40) })
        {
            var first = StageMorph.Open(0, island, 18, full);
            good &= first.Body == island && first.Radius == 18 && first.Belly == 0;
            var before = first.Body;
            for (double t = 0; t <= StageMorph.In; t += .004)
            {
                var s = StageMorph.Open(t, island, 18, full);
                good &= s.Body.Width > 20 && s.Body.Height > 20 && double.IsFinite(s.Belly) && s.Radius >= 18;
                // A cada quadro ela anda pouco: nada de saltos.
                good &= Math.Abs(s.Body.Bottom - before.Bottom) < 30 && Math.Abs(s.Body.Right - before.Right) < 60;
                before = s.Body;
            }
            covers &= before.Left <= -70 && before.Top <= -70 && before.Right >= 1990 && before.Bottom >= 1150;
            before = StageMorph.Close(0, island, 18, full).Body;
            covers &= before.Left <= -70 && before.Bottom >= 1150;
            for (double t = 0; t <= StageMorph.Out; t += .004)
            {
                var s = StageMorph.Close(t, island, 18, full);
                good &= s.Body.Width > 20 && s.Body.Height > 10 && Math.Abs(s.Body.Bottom - before.Bottom) < 40;
                before = s.Body;
            }
            var end = StageMorph.Close(StageMorph.Out, island, 18, full);
            good &= Math.Abs(end.Body.Left - island.Left) < .01 && Math.Abs(end.Body.Width - island.Width) < .01 && Math.Abs(end.Body.Bottom - island.Bottom) < .01 && Math.Abs(end.Radius - 18) < .01;
        }
        Check("a ilha cresce e volta sem saltos, e termina exatamente nela", good);
        Check("aberta, cobre a tela com os cantos para fora", covers);

        double hour = DateTime.Now.Hour;
        var media = Svc.Media;
        var lyrics = Svc.Lyrics;
        var on = (Settings.Current.LyricsEnabled, Settings.Current.OnlineAsked);
        var stage = new MediaStage { Width = 1280, Height = 720 };
        try
        {
            stage.Measure(new Size(1280, 720)); stage.Arrange(new Rect(0, 0, 1280, 720)); stage.UpdateLayout();
            (Settings.Current.LyricsEnabled, Settings.Current.OnlineAsked) = (true, true);
            int before = Svc.Spectrum.Consumers;
            stage.Start();
            Check("sem música, diz o que fazer", stage.Said.StartsWith("Toque uma música"));
            media.Fixture("Faixa de exemplo", null); media.FakeTime = () => (5, 100);
            lyrics.Fixture(LyricsState.NotFound);
            Check("sem letra, diz que não achou", stage.Said.StartsWith("Não achei"));
            lyrics.Fixture(LyricsState.Synced, App.StageVerses);
            Check("com letra, ela entra", stage.Said == "letra");
            lyrics.Fixture(LyricsState.Plain);
            Check("letra sem tempos não finge que acompanha", stage.Said.Contains("sem os tempos"));
            Settings.Current.LyricsEnabled = false; lyrics.Fixture(LyricsState.Idle);
            Check("letras desligadas não são ligadas sozinhas", stage.Said.StartsWith("Ative as letras") && !Settings.Current.LyricsOn);
            Check("o volume fica à vista, no nível do computador", stage.Level.Visibility == Visibility.Visible && stage.Level.ActualWidth > 40 && !stage.Level.ReadOnly
                && Math.Abs(stage.Level.Value - (Svc.Audio.Muted ? 0 : Svc.Audio.Volume)) < .02, $"{stage.Level.Value} · {Svc.Audio.Volume}");
            foreach (double u in new[] { 0, .3, .7, 1 }) stage.Grow(u);
            stage.Stop();
            Check("ao fechar, solta o som e o relógio", Svc.Spectrum.Consumers == before && !MotionHost.Active.Contains(nameof(MediaStage)));
        }
        finally
        {
            stage.Stop();
            (Settings.Current.LyricsEnabled, Settings.Current.OnlineAsked) = on;
            media.FakeTime = null; media.Fixture("", null);
            lyrics.Fixture(LyricsState.Idle);
        }
    }
}
