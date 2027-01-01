using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;

namespace TzOrbity.Tests;

/// <summary>Sessão do Codex (linhas inventadas no formato que ele grava) e a seção Agentes de IA: elenco, barra e cometa.</summary>
static partial class Program
{
    static void CodexWorkTests()
    {
        Console.WriteLine("Codex: tarefa na nuvem");
        string root = TempDir();
        const string A = "11111111-1111-1111-1111-111111111111", B = "22222222-2222-2222-2222-222222222222", Talk = "aaaaaaaa-0000-0000-0000-000000000001", Other = "aaaaaaaa-0000-0000-0000-000000000002";
        var now = DateTime.UtcNow;
        string Name(string run, string day, int n = 0) { Directory.CreateDirectory(Path.Combine(root, day)); return Path.Combine(root, day, $"codex-desktop-{run}-17616-t0-i1-014832-{n}.log"); }
        string Row(DateTime at, string text) => at.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture) + " info " + text + "\n";
        string Began(DateTime at, string id = Talk) => Row(at, $"[browser-session-registry] IAB_LIFECYCLE prepared local Work session route conversationId={id} ownerWebContentsId=1 windowId=1");
        string Ended(DateTime at, string id = Talk) => Row(at, $"[browser-session-registry] IAB_LIFECYCLE canceled local Work session route conversationId={id} ownerWebContentsId=1 windowId=1");
        string Again(DateTime at, string status, string id = Talk) => Row(at, $"[electron-message-handler] chatgpt_conversation_refetch_started conversationId={id} reason=missed_messages rendererWebContentsId=1 statusBefore={status}");
        string Beat(DateTime at) => Row(at, "[tpp-local-executor] Local Work executor connection observation event=sample");
        CodexWork Fresh() { if (Directory.Exists(root)) Directory.Delete(root, true); Directory.CreateDirectory(root); return new CodexWork(() => [root]); }
        try
        {
            var work = Fresh();
            Check("sem registro, nada na nuvem", !work.Read(now).Found && !new CodexWork(() => [Path.Combine(root, "nada")]).Read(now).Found);

            string file = Name(A, "31");
            File.WriteAllText(file, Beat(now.AddMinutes(-9)) + "at u (app://x)\n" + Again(now.AddMinutes(-8), "idle"));
            work = new CodexWork(() => [root]);
            Check("aberto e parado não conta", !work.Read(now).Found);
            string row = Began(now.AddSeconds(-70));
            File.AppendAllText(file, row[..60]);
            bool half = !work.Read(now).Found;
            File.AppendAllText(file, row[60..] + Beat(now.AddSeconds(-20)));
            var s = work.Read(now);
            Check("tarefa da nuvem: trabalhando, com a hora em que começou", half && s is { Found: true, State: AgentState.Working } && Math.Abs((s.Detail!.Started!.Value - now.AddSeconds(-70)).TotalSeconds) < .01, s.ToString());
            Check("aparece como executando", AgentStatus.PhaseOf(s.State, s.Message) == AgentPhase.Running);
            Check("reler a conversa no meio não encerra", Append(Again(now.AddSeconds(-15), "active-tpp-turn")).State == AgentState.Working);
            Check("o fim de outra conversa não encerra esta", Append(Ended(now.AddSeconds(-14), Other)).State == AgentState.Working);
            s = Append(Ended(now.AddSeconds(-5)));
            Check("fim: concluída, com o tempo que levou", s.State == AgentState.Done && Math.Abs((s.Detail!.Last!.Value - s.Detail.Started!.Value).TotalSeconds - 65) < .01, s.ToString());
            Check("concluída some depois de 45 s", !work.Read(now.AddSeconds(50)).Found);
            ClaudeSession.Snapshot Append(string text) { File.AppendAllText(file, text); return work.Read(now); }

            work = Fresh(); file = Name(A, "31");
            File.WriteAllText(file, Began(now.AddMinutes(-20)) + Beat(now.AddMinutes(-4)));
            Check("aplicativo fechado no meio: não fica trabalhando para sempre", !work.Read(now).Found);
            work = Fresh(); file = Name(A, "31");
            File.WriteAllText(file, Began(now.AddMinutes(-20)) + Beat(now.AddSeconds(-30)));
            Check("tarefa longa continua valendo", work.Read(now).State == AgentState.Working);

            work = Fresh();
            File.WriteAllText(Name(A, "30"), Began(now.AddSeconds(-90)));
            File.WriteAllText(Name(A, "31"), Beat(now.AddSeconds(-30)));
            bool across = work.Read(now).State == AgentState.Working;
            File.AppendAllText(Name(A, "31"), Ended(now.AddSeconds(-3)));
            Check("começo e fim em arquivos de dias diferentes", across && work.Read(now).State == AgentState.Done);

            work = Fresh();
            File.WriteAllText(Name(A, "31"), Began(now.AddSeconds(-90)));
            File.WriteAllText(Name(B, "31"), Beat(now.AddSeconds(-30)));
            bool dropped = !work.Read(now).Found;
            File.AppendAllText(Name(B, "31"), Again(now.AddSeconds(-3), "idle"));
            Check("reaberto no meio: espera, e conclui quando a conversa aparece parada", dropped && work.Read(now).State == AgentState.Done);

            // Pelo adaptador: ganha da sessão local calada e avisa o fim uma vez só.
            work = Fresh(); file = Name(A, "31");
            var codex = new CodexAdapter(Path.Combine(root, "sessions"), work);
            File.WriteAllText(file, Beat(DateTime.UtcNow));
            codex.PollAsync().GetAwaiter().GetResult();
            File.AppendAllText(file, Began(DateTime.UtcNow));
            var probe = codex.PollAsync().GetAwaiter().GetResult();
            Check("o Codex aparece trabalhando na nuvem", probe is { State: AgentState.Working, Detail.Started: not null } && codex.Notices.IsEmpty, probe.ToString());
            File.AppendAllText(file, Ended(DateTime.UtcNow));
            probe = codex.PollAsync().GetAwaiter().GetResult();
            codex.PollAsync().GetAwaiter().GetResult();
            Check("e avisa uma vez quando termina", probe.State == AgentState.Done && codex.Notices.Count == 1 && codex.Notices.TryPeek(out var told) && told.State == AgentState.Done);
        }
        finally { Directory.Delete(root, true); }
    }

    static void CodexSessionTests()
    {
        Console.WriteLine("sessão do Codex");
        string root = TempDir(), day = Path.Combine(root, "2026", "12", "24"), file = Path.Combine(day, "rollout-2026-12-24T10-00-00-a.jsonl");
        Directory.CreateDirectory(day);
        try
        {
            var from = DateTime.UtcNow.AddMinutes(-2);
            string Row(int second, string type, string payload) => $$"""{"timestamp":"{{from.AddSeconds(second):O}}","ordinal":{{second}},"type":"{{type}}","payload":{{payload}}}""" + "\n";
            string Event(int s, string body) => Row(s, "event_msg", "{" + body + "}");
            string Item(int s, string body) => Row(s, "response_item", "{" + body + "}");
            string Meta(string more = "\"source\":\"vscode\"") => Row(0, "session_meta", """{"cwd":"C:\\Projetos\\Loja","git":{"branch":"main"},""" + more + "}");
            string Call(int s, string id, string code) => Item(s, $"\"type\":\"custom_tool_call\",\"name\":\"exec\",\"call_id\":\"{id}\",\"input\":{JsonSerializer.Serialize(code)}");
            string Back(int s, string id) => Item(s, $"\"type\":\"custom_tool_call_output\",\"call_id\":\"{id}\",\"output\":[]");
            string Used(int s) => Row(s, "token_usage_record", """{"usage":{"input_tokens":1000,"cached_input_tokens":900,"output_tokens":20}}""");
            const string Start = "\"type\":\"task_started\"", End = "\"type\":\"task_complete\",\"last_agent_message\":\"segredo\"";
            ClaudeSession.Snapshot Read(params string[] rows) { File.WriteAllText(file, string.Concat(rows)); return CodexSession.ReadFile(file)!.Value; }

            var s = Read(Meta(), Event(1, Start));
            Check("pedido novo: pensando, com projeto, branch e começo", s is { Found: true, State: AgentState.Working, Message: "Pensando…", Project: "Loja" }
                && s.Detail is { Branch: "main", Started: { } began } && Math.Abs((began - from.AddSeconds(1)).TotalSeconds) < .01, s.ToString());
            s = Read(Meta(), Event(1, Start), Call(2, "c1", "text(await tools.exec_command({cmd:\"deploy --senha 123\"}))"), Used(3));
            Check("comando: diz que executa, nunca o quê", s is { State: AgentState.Working, Message: "Executando comando" } && s.Detail!.Tokens == 120 && !s.ToString().Contains("senha"), s.ToString());
            s = Read(Meta(), Event(1, Start), Call(2, "c1", "await tools.apply_patch(\"*** Begin Patch\\n*** Update File: src\\\\novo.cs\\n@@\\n-a\\n+b\\n*** End Patch\")"));
            Check("edição: o nome do arquivo", s.Message == "Editando novo.cs", s.Message);
            s = Read(Meta(), Event(1, Start), Call(2, "c1", "tools.exec_command({})"), Back(4, "c1"),
                Event(5, """ "type":"item_completed","item":{"type":"FileChange","changes":{"C:\\Projetos\\Loja\\a.cs":{},"C:\\Projetos\\Loja\\b.cs":{}}} """), Event(9, End));
            Check("fim: concluído, com arquivos e última hora, sem a resposta", s is { State: AgentState.Done, Message: "Tarefa concluída" } && s.Detail!.Files.SequenceEqual(new[] { "a.cs", "b.cs" })
                && s.At is { } last && Math.Abs((last - from.AddSeconds(9)).TotalSeconds) < .01 && !s.ToString().Contains("segredo"), s.ToString());
            s = Read(Meta(), Event(1, Start), Event(2, "\"type\":\"task_complete\",\"last_agent_message\":null,\"error\":{\"message\":\"x\"}"));
            Check("fim com erro não vira concluído", AgentStatus.PhaseOf(s.State, s.Message) == AgentPhase.Error, s.Message);
            s = Read(Meta(), Event(1, Start), Call(2, "c1", "tools.exec_command({})"), Event(3, "\"type\":\"turn_aborted\",\"reason\":\"interrupted\""));
            Check("interrompido fica livre", s is { State: AgentState.Idle, Message: "Interrompido" }, s.ToString());
            s = Read(Meta(), Event(1, Start), Item(2, "\"type\":\"function_call\",\"name\":\"request_user_input\",\"call_id\":\"q\",\"arguments\":\"{}\""));
            Check("pergunta: espera a pessoa", s.State == AgentState.NeedsInput);
            s = Read(Meta(), Event(1, Start), Event(5, End), Event(60, Start));
            Check("conversa retomada: conta do pedido novo", s.State == AgentState.Working && s.Detail!.Started > from.AddSeconds(59));
            Check("sessão de ajudante não conta", !Read(Meta("\"source\":{\"subagent\":{}}"), Event(1, Start)).Found);
            s = Read(Meta(), "{isto não é json}\n", "[]\n", Row(1, "event_msg", "3"), Event(1, Start), "{\"type\":\"event_msg\"");
            Check("linha inválida ou pela metade é pulada", s.State == AgentState.Working);

            // O começo do pedido está longe do fim do arquivo: recua até achar.
            s = Read(Meta(), Event(1, Start), string.Concat(Enumerable.Range(0, 60).Select(n => Row(2, "world_state", "{\"x\":\"" + new string('a', 10_000) + "\"}"))), Call(9, "c", "tools.exec_command({})"));
            Check("começo longe do fim: o tempo continua certo", s.Detail!.Started is { } far && Math.Abs((far - from.AddSeconds(1)).TotalSeconds) < .01 && s.Message == "Executando comando");

            // Aos pedaços, como o programa escreve.
            File.WriteAllText(file, Meta() + Event(1, Start));
            var tail = new CodexSession.Tail(file);
            tail.Read();
            string late = Call(3, "c1", "tools.exec_command({})");
            File.AppendAllText(file, late[..40]); tail.Read();
            bool half = tail.Now.Message == "Pensando…";
            File.AppendAllText(file, late[40..]); tail.Read();
            bool whole = tail.Now.Message == "Executando comando";
            File.AppendAllText(file, Event(5, End)); tail.Read();
            Check("acompanha o arquivo crescendo", half && whole && tail.Now.State == AgentState.Done);

            // O adaptador inteiro: arquivo de um dia antigo, escrito agora.
            File.WriteAllText(file, Meta() + Event(1, Start) + Call(2, "c1", "tools.exec_command({})"));
            var probe = new CodexAdapter(root).PollAsync().GetAwaiter().GetResult();
            Check("o Codex aparece trabalhando, com projeto e tempo", probe is { State: AgentState.Working, Message: "Executando comando · Loja" } && probe.Detail is { Project: "Loja", Started: not null }, probe.ToString());

            var at = DateTime.UtcNow;
            Check("o aviso de trabalhando cede para a sessão", AgentMonitor.Told(AgentState.Working, at, probe)
                && AgentMonitor.Told(AgentState.Working, at, probe with { State = AgentState.Done, At = at.AddSeconds(3) })
                && !AgentMonitor.Told(AgentState.Working, at, probe with { State = AgentState.Done, At = at.AddMinutes(-3) })
                && !AgentMonitor.Told(AgentState.NeedsInput, at, probe) && !AgentMonitor.Told(AgentState.Working, at, new Probe(AgentState.Idle, "Aberto", "")));
        }
        finally { Directory.Delete(root, true); }

        AppWindows.Shown Win(string id, string path) => new((IntPtr)1, "ChatGPT", id, path, "ChatGPT", false);
        Check("a janela do Codex é a do pacote dele, não a de outro ChatGPT", AppJump.CodexWindow(Win("OpenAI.Codex_abc!App", ""))
            && AppJump.CodexWindow(Win("", @"C:\Program Files\WindowsApps\OpenAI.Codex_1.2_x64__abc\app\ChatGPT.exe"))
            && !AppJump.CodexWindow(Win("OpenAI.ChatGPT-Desktop_abc!App", @"C:\Program Files\WindowsApps\OpenAI.ChatGPT-Desktop_1\ChatGPT.exe")));
    }

    static void AgentPageTests()
    {
        Console.WriteLine("seção Agentes de IA");
        AgentStatus One(string id, AgentState state, string message = "", string project = "") => new()
        {
            Id = id, Name = id, State = state, Message = message, Detail = project.Length == 0 ? null : new AgentDetail(project, "", null, null, 0, Array.Empty<string>(), Array.Empty<AgentStep>())
        };
        var all = new[] { One("ollama", AgentState.Idle), One("cursor", AgentState.Offline), One("opencode", AgentState.Offline), One("codex", AgentState.Working), One("claude", AgentState.Working) };
        var cast = AiPage.Cast(all);
        Check("os três têm lugar fixo; os outros, só abertos", cast.Select(a => a.Id).SequenceEqual(new[] { "claude", "codex", "opencode", "ollama" }));
        Check("a barra fala de quem trabalha, e de quem a pessoa tocou", AiPage.Speaker(cast, "")!.Id == "claude" && AiPage.Speaker(cast, "ollama")!.Id == "ollama" && AiPage.Speaker(cast, "sumiu")!.Id == "claude");
        cast[1].State = AgentState.NeedsInput;
        Check("quem pede vem antes", AiPage.Speaker(cast, "")!.Id == "codex");
        Check("a frase não repete o projeto", AiPage.Task(One("codex", AgentState.Working, "Editando a.cs · Loja", "Loja")) == "Editando a.cs"
            && AiPage.Task(One("codex", AgentState.Idle, "Aberto")) == "Pronto para receber tarefas" && AiPage.Task(One("codex", AgentState.Offline)) == "Não está em execução");
        Check("tempo em minutos e em horas", AiPage.Clock(TimeSpan.FromSeconds(134)) == "02:14" && AiPage.Clock(TimeSpan.FromSeconds(3725)) == "1:02:05" && AiPage.Clock(TimeSpan.FromSeconds(-5)) == "00:00");

        // O cometa por dentro, quadro a quadro.
        AgentOrb New() { var o = new AgentOrb("Claude Code", "C", "#D97757") { Width = 220, Height = 120 }; o.Measure(new Size(220, 120)); o.Arrange(new Rect(0, 0, 220, 120)); return o; }
        void Run(AgentOrb o, double seconds) { for (double t = 0; t < seconds; t += 1 / 60.0) o.Step(1 / 60.0); }
        var orb = New(); int landed = 0; orb.Landed += () => { landed++; orb.Set(AgentPhase.Done, true, true); };
        orb.Set(AgentPhase.Running, true, true);
        double before = orb.Live.Angle;
        Run(orb, 1);
        Check("trabalhando, o cometa anda", orb.Live.Angle > before + 1 && !orb.Closing);
        before = orb.Live.Angle;
        orb.Set(AgentPhase.Finishing, true, true, finished: true);
        Run(orb, .3);
        orb.Set(AgentPhase.Finishing, true, true);
        bool closing = orb.Closing && landed == 0;
        Run(orb, AgentOrb.Lap);
        Check("ao terminar dá uma volta exata, uma vez, e vira partículas", closing && landed == 1 && !orb.Closing && orb.Live.Burst > 0 && Math.Abs(orb.Live.Angle - before - Math.PI * 2) < .02, $"{orb.Live.Angle - before:0.000} · {landed}");
        Run(orb, AgentOrb.Burst + .1);
        Check("as partículas acabam", orb.Live.Burst < 0 && landed == 1);
        orb = New(); orb.Set(AgentPhase.Running, false, true); orb.Set(AgentPhase.Finishing, false, true, finished: true); Run(orb, .2);
        orb.Set(AgentPhase.Analyzing, false, true);
        Check("um pedido novo no meio da despedida segue a volta normal", !orb.Closing);
        orb = New(); orb.Set(AgentPhase.Running, false, false); orb.Set(AgentPhase.Finishing, false, false, finished: true);
        Check("sem animações não há despedida", !orb.Closing);
    }
}
