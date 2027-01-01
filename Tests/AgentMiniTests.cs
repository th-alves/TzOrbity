namespace TzOrbity.Tests;

/// <summary>Testes da mini ilha dos agentes: largura, frase, pose de nascer e sair, quadros e movimento.</summary>
static partial class Program
{
    static AgentFace Agent(string text, AgentPhase phase, int others = 0) =>
        new("claude", "Claude Code", "C", "#D97757", phase, text, others);

    static void AgentMiniTests()
    {
        Console.WriteLine("agentes: mini ilha com o cometa");
        string[] texts = { "Pensando", "Editando IslandWindow.Download.cs", "Trabalhando", "Aguardando você", new string('x', 200), "Rodando todos os testes do projeto e revisando" };
        AgentPhase[] phases = { AgentPhase.Analyzing, AgentPhase.Running, AgentPhase.Waiting, AgentPhase.Done, AgentPhase.Error };

        // A largura cabe na janela em todas as alturas e nos dois estilos, com e sem o "+N".
        bool fits = true;
        foreach (bool floating in new[] { true, false })
            for (double h = 20; h <= 60; h++)
            {
                var (size, gap) = IslandWindow.MiniFit(h, floating);
                var room = AgentDot.Room(size, gap);
                foreach (var text in texts)
                    foreach (var phase in phases)
                        foreach (int others in new[] { 0, 3 })
                        {
                            var dot = new AgentDot();
                            dot.Fit(size, gap, false);
                            dot.Show(Agent(text, phase, others), false, true);
                            bool ok = dot.Wide >= size * 2 && dot.Wide <= MiniDrop.Widest(size) + .01 && dot.Body.Right <= room.Width - MiniDrop.Pad + .01;
                            fits &= ok;
                        }
            }
        Check("a cápsula cabe na janela, em todas as alturas, nos dois estilos", fits);

        var longDot = new AgentDot();
        longDot.Fit(32, 8, false);
        longDot.Show(Agent("Lendo", AgentPhase.Running) with { Name = new string('x', 300) }, false, true);
        Check("nome comprido não passa do espaço", longDot.Wide <= MiniDrop.Widest(32) + .01);

        // Do outro lado da pílula, só o corpo espelha: a cápsula ocupa o lado oposto.
        var right = new AgentDot();
        right.Fit(35, 8, false);
        right.Show(Agent("Lendo a.cs", AgentPhase.Analyzing), false, true);
        var before = right.Body;
        right.Fit(35, 8, true);
        Check("do outro lado, espelha", Math.Abs(before.X + right.Body.Right - MiniDrop.Room(35, 8).Width) < .001 && before.Width == right.Body.Width);

        // Pose de nascer e de sair: começa dentro da ilha e volta para dentro.
        var pose = new AgentDot();
        pose.Fit(35, 8, false);
        pose.Show(Agent("Pensando", AgentPhase.Analyzing), false, true);
        pose.Shot(Agent("Pensando", AgentPhase.Analyzing), 0);
        var born = pose.Pose();
        pose.Shot(Agent("Pensando", AgentPhase.Analyzing), 99);
        Check("nasce dentro da ilha, assenta ao lado e se abre", born is (-35, _, 0, 0) && pose.Pose() is (8, _, 1, 1));
        pose.Shot(Agent("Concluído", AgentPhase.Done), MiniDrop.Leave, true);
        var gone = pose.Pose();
        Check("volta inteira para dentro da ilha", gone.Gap <= -34.9 && gone.Shown == 0 && gone.Open == 0);
        pose.Halt(); pose.Forget();

        // O que se lê: o nome curto de quem trabalha; o recado de quem parou. A tarefa, por mais comprida, não entra.
        Check("trabalhando, só o nome curto", AgentLine.Nick("OpenAI Codex") == "Codex" && AgentLine.Nick("Claude Code") == "Claude" && AgentLine.Nick("ChatGPT") == "ChatGPT" && AgentLine.Nick("OpenCode") == "OpenCode" && AgentLine.Nick(" ") == "Agente"
            && AgentLine.Of(Agent("Editando IslandWindow.Download.cs", AgentPhase.Running)) == "Claude" && AgentLine.Of(Agent("", AgentPhase.Analyzing)) == "Claude");
        Check("pedido, fim e erro dizem o que houve", AgentLine.Of(Agent("x", AgentPhase.Waiting)) == "Aguardando você" && AgentLine.Of(Agent("x", AgentPhase.Done)) == "Concluído" && AgentLine.Of(Agent("x", AgentPhase.Error)) == "Parou por um erro");
        var text1 = new AgentDot();
        text1.Fit(33, 10, false);
        text1.Show(Agent("Lendo a.cs", AgentPhase.Analyzing), false, false);
        double name = text1.Wide;
        foreach (string task in texts) { text1.Show(Agent(task, AgentPhase.Running), true, false); for (int i = 0; i < 30; i++) text1.Step(.05); }
        Check("a tarefa muda e a cápsula não se mexe", text1.Wide == name && text1.Said == "Claude", $"{name} x {text1.Wide}");
        text1.Show(Agent("Posso apagar?", AgentPhase.Waiting), true, false);
        Check("o pedido aparece na hora, e a cápsula abre para ele", text1.Said == "Aguardando você" && text1.Wide > name);
        text1.Show(Agent("Lendo b.cs", AgentPhase.Running), true, false);
        for (int i = 0; i < 80; i++) text1.Step(.05);
        Check("respondido, volta ao nome e à largura de antes", text1.Said == "Claude" && Math.Abs(text1.Wide - name) < 1, $"{name} x {text1.Wide}");
        double full = text1.Wide;
        Check("sem espaço ela encolhe até o ícone, e volta", !text1.Squeeze(20) && text1.Tight && text1.Wide < full * .5 && text1.Squeeze(full) && !text1.Tight && text1.Wide == full);

        // Pensando e trabalhando pedem quadros; aguardando respira mais devagar; concluído e erro assentam.
        var think = new AgentDot();
        think.Fit(32, 8, false);
        think.Show(Agent("Pensando", AgentPhase.Analyzing), false, false);
        bool thinkMoves = think.Moving && think.MinInterval > 0 && Math.Abs(think.MinInterval - 1 / 30.0) < 1e-9;
        var wait = new AgentDot();
        wait.Fit(32, 8, false);
        wait.Show(Agent("Aguardando", AgentPhase.Waiting), false, false);
        bool waitBreathes = wait.Moving && Math.Abs(wait.MinInterval - 1 / 20.0) < 1e-9;
        var done = new AgentDot();
        done.Fit(32, 8, false);
        done.Show(Agent("Concluído", AgentPhase.Done), true, false);
        bool checkDraws = done.Moving;
        for (int i = 0; i < 30; i++) done.Step(.05);      // 1,5 s
        var error = new AgentDot();
        error.Fit(32, 8, false);
        error.Show(Agent("Parou por um erro", AgentPhase.Error), true, false);
        for (int i = 0; i < 30; i++) error.Step(.05);
        Check("quadros por estado: pensando 30 fps, aguardando 20 fps, concluído e erro param", thinkMoves && waitBreathes && checkDraws && !done.Moving && !error.Moving, $"pensando {think.Moving}/{think.MinInterval:0.0000} aguardando {wait.Moving}/{wait.MinInterval:0.0000} concluído {checkDraws}/{done.Moving} erro {error.Moving}");

        // Calmo: nada se mexe, nem o cometa, nem os pontinhos, nem a troca de cor.
        var calm = new AgentDot();
        calm.Fit(32, 8, false);
        calm.Show(Agent("Pensando", AgentPhase.Analyzing), true, true);
        Check("calmo não pede quadros", !calm.Moving);
        calm.Show(Agent("Aguardando", AgentPhase.Waiting), true, true);
        Check("calmo também não respira o aviso", !calm.Moving);

        // Ninguém no PC: a órbita para onde está, a novidade ainda aparece, e na volta segue do mesmo ponto.
        {
            var far = new AgentDot(); far.Fit(32, 8, false);
            far.Show(Agent("Pensando", AgentPhase.Analyzing), false, false);
            for (int i = 0; i < 60; i++) far.Step(1 / 30d);
            double at = far.Angle;
            far.Rest(true); bool stopped = !far.Moving;
            far.Show(Agent("Lendo", AgentPhase.Running), true, false);
            for (int i = 0; i < 90 && far.Moving; i++) far.Step(1 / 30d);
            Check("sem ninguém, o agente trabalhando não pede quadros", stopped && !far.Moving);
            at = far.Angle;
            far.Rest(false); bool woke = far.Moving; far.Step(1 / 30d);
            Check("na volta ele se mexe na hora, sem salto", woke && Math.Abs(far.Angle - at) < .35, $"{far.Angle - at:0.00} rad");
            far.Rest(true);
            far.Show(Agent("Posso apagar?", AgentPhase.Waiting), true, false);
            bool said = far.Said == "Aguardando você" && far.Moving;
            for (int i = 0; i < 30 * 30; i++) far.Step(1 / 30d);
            bool still = far.Moving;
            for (int i = 0; i < 35 * 30; i++) far.Step(1 / 30d);
            Check("um pedido novo aparece na hora e chama por um minuto", said && still && !far.Moving);
            far.Show(Agent("x", AgentPhase.Error), true, false);
            Check("e um erro novo também se anuncia", far.Said == "Parou por um erro" && far.Moving);
            for (int i = 0; i < 60; i++) far.Step(1 / 30d);
            far.Show(Agent("x", AgentPhase.Done), true, false);
            Check("e a conclusão", far.Said == "Concluído" && far.Moving);
        }

        // Cores: aguardando âmbar, concluído verde, erro vermelho e a cor do agente em pensando.
        Check("cores das fases", AgentDot.InkOf(AgentPhase.Waiting, default).R == 0xFF && AgentDot.InkOf(AgentPhase.Done, default).G == 0xD9
            && AgentDot.InkOf(AgentPhase.Error, default).R == 0xFF && AgentDot.InkOf(AgentPhase.Analyzing, System.Windows.Media.Colors.Red) == System.Windows.Media.Colors.Red);

        // "+N": a cápsula cresce com ele, e a frase não passa do limite.
        var more = new AgentDot();
        more.Fit(32, 8, false);
        more.Show(Agent("Pensando", AgentPhase.Analyzing, 0), false, true);
        double plain = more.Wide;
        more.Show(Agent("Pensando", AgentPhase.Analyzing, 2), false, true);
        Check("o +N aumenta a cápsula", more.Wide > plain);
    }
}
