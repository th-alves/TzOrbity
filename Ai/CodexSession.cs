namespace TzOrbity;

/// <summary>
/// Interpreta uma sessão do Codex (~/.codex/sessions/ano/mês/dia/rollout-*.jsonl), do aplicativo ou do terminal. Como a do Claude
/// Code, o formato não é documentado: tudo é opcional, linha inválida é pulada e nada aqui grava log. Só saem daqui o projeto, a
/// hora, os nomes dos arquivos alterados e uma frase genérica do passo: nunca o comando, o pedido nem a resposta.
/// </summary>
internal static class CodexSession
{
    const int FirstTail = 256 * 1024, MaxTail = 4 * 1024 * 1024, MaxHead = 1024 * 1024;
    const string Thinking = "Pensando…";

    internal sealed class Tail(string path) : ISessionTail
    {
        Turn _turn = new();
        long _next = -1;              // onde começa a primeira linha ainda não lida
        bool _headed;

        /// <summary>Sessão de um ajudante que o próprio Codex abriu: quem conta é a conversa principal.</summary>
        public bool Helper { get; private set; }

        public ClaudeSession.Snapshot Now => Helper ? default : _turn.Snap();

        public bool Read()
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
                if (!_headed) _headed = Head(fs);
                if (Helper) return true;
                long length = fs.Length;
                if (_next < 0 || length < _next || length - _next > MaxTail) Restart(fs, length);
                else if (length > _next) _next += Feed(fs, _next, (int)(length - _next), _turn);
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        /// <summary>A primeira linha diz a pasta do projeto, o branch e se é um ajudante. Falso = ainda não foi escrita inteira.</summary>
        bool Head(FileStream fs)
        {
            var buffer = new byte[(int)Math.Min(MaxHead, fs.Length)];
            fs.Position = 0;
            int read = fs.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false), end = buffer.AsSpan(0, read).IndexOf((byte)'\n');
            if (end < 0) return read >= MaxHead;
            try
            {
                using var doc = JsonDocument.Parse(buffer.AsMemory(0, end));
                if (Payload(doc.RootElement, "session_meta") is not { } meta) return true;
                Helper = meta.TryGetProperty("source", out var source) && source.ValueKind == JsonValueKind.Object && source.TryGetProperty("subagent", out _)
                    || Text(meta, "thread_source") == "subagent";
                _project = Folder(Text(meta, "cwd"));
                if (meta.TryGetProperty("git", out var git) && git.ValueKind == JsonValueKind.Object) _branch = Text(git, "branch") ?? "";
                (_turn.Project, _turn.Branch) = (_project, _branch);
            }
            catch (JsonException) { }
            catch (InvalidOperationException) { }
            return true;
        }
        string _project = "", _branch = "";

        // Recua até achar o começo do pedido: é dele que saem o tempo, os arquivos e os tokens.
        void Restart(FileStream fs, long length)
        {
            for (int size = FirstTail; ; size *= 2)
            {
                int count = (int)Math.Min(size, length);
                var turn = new Turn { Project = _project, Branch = _branch };
                _next = length - count + Feed(fs, length - count, count, turn);
                if (!turn.Began && count < length && size < MaxTail) continue;
                if (turn.Found || !_turn.Found) _turn = turn;
                return;
            }
        }

        static int Feed(FileStream fs, long from, int count, Turn turn)
        {
            var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(Math.Max(1, count));
            try
            {
                fs.Position = from;
                int read = fs.ReadAtLeast(buffer.AsSpan(0, count), count, throwOnEndOfStream: false), done = 0;
                while (buffer.AsSpan(done, read - done).IndexOf((byte)'\n') is >= 0 and var end)
                {
                    turn.Line(buffer.AsMemory(done, end));
                    done += end + 1;
                }
                return done;
            }
            finally { System.Buffers.ArrayPool<byte>.Shared.Return(buffer, clearArray: true); }
        }
    }

    /// <summary>Uma leitura avulsa, para os testes.</summary>
    internal static ClaudeSession.Snapshot? ReadFile(string path)
    {
        var tail = new Tail(path);
        return tail.Read() ? tail.Now : null;
    }

    sealed class Turn
    {
        readonly List<(string Id, string What, bool Asks)> _pending = new();   // ferramentas sem resposta
        readonly List<string> _files = new();
        readonly List<AgentStep> _steps = new();
        public string Project = "", Branch = "";
        public bool Found, Began;
        AgentState _state;
        string _message = "";
        DateTime? _at, _started;
        long _tokens;

        public ClaudeSession.Snapshot Snap()
        {
            // Sem o começo lido, a soma seria só de um pedaço: melhor não mostrar.
            var detail = new AgentDetail(Project, Branch, _started, _at, Began ? _tokens : 0, _files.ToArray(), _steps.ToArray());
            if (_pending.Count == 0) return new(Found, _state, _message, Project, _at, detail);
            int ask = _pending.FindLastIndex(p => p.Asks);
            var now = _pending[ask >= 0 ? ask : _pending.Count - 1];
            return new(true, ask >= 0 ? AgentState.NeedsInput : AgentState.Working, now.What, Project, _at, detail);
        }

        void Set(AgentState state, string message) { Found = true; _state = state; _message = message; }

        public void Line(ReadOnlyMemory<byte> line)
        {
            // As linhas de instruções e de estado do ambiente são enormes e não dizem nada do andamento.
            if (line.Span.IndexOf("\"type\":\"event_msg\""u8) < 0 && line.Span.IndexOf("\"type\":\"response_item\""u8) < 0
                && line.Span.IndexOf("\"type\":\"turn_context\""u8) < 0 && line.Span.IndexOf("\"type\":\"token_usage_record\""u8) < 0) return;
            try
            {
                using var doc = JsonDocument.Parse(line);
                Apply(doc.RootElement);
            }
            catch (JsonException) { }              // a primeira linha da cauda costuma vir cortada
            catch (InvalidOperationException) { }  // campo com tipo diferente do esperado
        }

        void Apply(JsonElement root)
        {
            DateTime? when = root.ValueKind == JsonValueKind.Object && DateTime.TryParse(Text(root, "timestamp"), CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var stamp) ? stamp : null;
            if (Payload(root, "turn_context") is { } context)
            {
                if (Folder(Text(context, "cwd")) is { Length: > 0 } folder) Project = folder;
                return;
            }
            if (Payload(root, "token_usage_record") is { } spent) { Count(spent); return; }
            if (Payload(root, "event_msg") is { } happened) { if (!Event(happened, when)) return; }
            else if (Payload(root, "response_item") is { } item) { if (!Item(item, when)) return; }
            else return;
            _at = when ?? _at;
        }

        bool Event(JsonElement e, DateTime? when)
        {
            switch (Text(e, "type"))
            {
                case "task_started" or "turn_started":
                    _pending.Clear(); _files.Clear(); _steps.Clear();
                    _tokens = 0; Began = true; _started = when;
                    Set(AgentState.Working, Thinking);
                    return true;
                case "task_complete" or "turn_complete":
                    _pending.Clear();
                    if (e.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object) Set(AgentState.Idle, "Parou por um erro"); else Set(AgentState.Done, "Tarefa concluída");
                    return true;
                case "turn_aborted":
                    _pending.Clear();
                    Set(AgentState.Idle, "Interrompido");
                    return true;
                case "item_completed" when e.TryGetProperty("item", out var item) && item.ValueKind == JsonValueKind.Object:
                    if (Text(item, "type") == "FileChange" && item.TryGetProperty("changes", out var changes) && changes.ValueKind == JsonValueKind.Object)
                        foreach (var change in changes.EnumerateObject())
                            if (Path.GetFileName(change.Name) is { Length: > 0 } file && !_files.Contains(file)) _files.Add(file);
                    // Um item que terminou depois do fim do pedido não o reabre.
                    return Found && _state == AgentState.Working;
                default: return false;
            }
        }

        bool Item(JsonElement item, DateTime? when)
        {
            // O fim do pedido é o task_complete: a última mensagem é gravada antes dele, e uma linha atrasada não recomeça nada.
            if (Found && _state != AgentState.Working) return false;
            switch (Text(item, "type"))
            {
                case "function_call" or "custom_tool_call" or "local_shell_call" or "web_search_call":
                    var (what, asks) = Describe(item);
                    // "wait" só espera o que já estava rodando: a frase anterior continua valendo.
                    if (what.Length == 0) { if (_steps.Count == 0) what = "Executando comando"; else what = _steps[^1].Text; }
                    else if (_steps.Count == 0 || _steps[^1].Text != what)
                    {
                        _steps.Add(new AgentStep(when, what));
                        if (_steps.Count > 6) _steps.RemoveAt(0);
                    }
                    Set(AgentState.Working, Thinking);
                    if (Text(item, "call_id") is { Length: > 0 } id) _pending.Add((id, what, asks));
                    return true;
                case "function_call_output" or "custom_tool_call_output":
                    if (Text(item, "call_id") is { } done) _pending.RemoveAll(p => p.Id == done);
                    Set(AgentState.Working, Thinking);
                    return true;
                case "reasoning":
                    Set(AgentState.Working, Thinking);
                    return true;
                case "message" when Text(item, "role") == "assistant":
                    Set(AgentState.Working, Thinking);
                    return true;
                default: return false;
            }
        }

        // Entrada nova e saída. O que veio do cache fica de fora: repete a conversa inteira a cada resposta.
        void Count(JsonElement record)
        {
            if (!record.TryGetProperty("usage", out var u) || u.ValueKind != JsonValueKind.Object) return;
            long Of(string name) => u.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;
            _tokens += Math.Max(0, Of("input_tokens") - Of("cached_input_tokens")) + Of("output_tokens");
        }
    }

    /// <summary>O passo em uma frase. O comando em si nunca aparece: pode ter segredo.</summary>
    static (string What, bool Asks) Describe(JsonElement call)
    {
        if (Text(call, "type") == "web_search_call") return ("Pesquisando na web", false);
        if (Text(call, "type") == "local_shell_call") return ("Executando comando", false);
        string name = Text(call, "name") ?? "", input = Text(call, "input") ?? Text(call, "arguments") ?? "";
        if (Text(call, "namespace") == "collaboration") return ("Coordenando agentes", false);
        // O "exec" roda um pequeno programa que chama as outras ferramentas: a primeira que ele chama diz o que é.
        if (name == "exec")
        {
            int at = input.IndexOf("tools.", StringComparison.Ordinal);
            name = at < 0 ? "" : new string(input[(at + 6)..].TakeWhile(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
        }
        return name switch
        {
            "wait" or "write_stdin" => ("", false),
            "exec_command" or "shell" or "shell_command" or "container_exec" => (input.Contains("*** Begin Patch", StringComparison.Ordinal) ? Editing(input) : "Executando comando", false),
            "apply_patch" => (Editing(input), false),
            "request_user_input" => ("Esperando sua resposta", true),
            "update_plan" => ("Pensando no plano", false),
            "view_image" => ("Lendo uma imagem", false),
            "spawn_agent" or "wait_agent" or "send_message" or "followup_task" or "list_agents" or "close_agent" => ("Coordenando agentes", false),
            _ when name.StartsWith("web", StringComparison.Ordinal) => ("Pesquisando na web", false),
            _ => ("Usando ferramentas", false)
        };
    }

    static string Editing(string patch)
    {
        foreach (string head in new[] { "*** Update File: ", "*** Add File: ", "*** Delete File: " })
        {
            int at = patch.IndexOf(head, StringComparison.Ordinal);
            if (at < 0) continue;
            // Dentro do "exec" o remendo é um texto de JavaScript: a linha acaba num "\n" escrito, e as barras vêm dobradas.
            string rest = patch[(at + head.Length)..];
            int end = rest.AsSpan().IndexOfAny('\r', '\n');
            int escaped = rest.IndexOf(@"\n", StringComparison.Ordinal);
            // "\n" também é o começo de "\novo.cs": só vale como fim de linha quando o que vem depois é do remendo.
            while (escaped >= 0 && !(rest.AsSpan(escaped + 2) is var next && (next.StartsWith("@@") || next.StartsWith("***") || next.StartsWith("+") || next.StartsWith("-") || next.StartsWith(" "))))
                escaped = rest.IndexOf(@"\n", escaped + 2, StringComparison.Ordinal);
            if (escaped >= 0 && (end < 0 || escaped < end)) end = escaped;
            string file = Path.GetFileName((end < 0 ? rest : rest[..end]).Trim());
            if (file.Length is > 0 and <= 80) return "Editando " + file;
        }
        return "Editando arquivos";
    }

    static JsonElement? Payload(JsonElement root, string type) =>
        root.ValueKind == JsonValueKind.Object && Text(root, "type") == type && root.TryGetProperty("payload", out var p) && p.ValueKind == JsonValueKind.Object ? p : null;

    static string Folder(string? cwd) => cwd is { Length: > 0 } ? Path.GetFileName(cwd.TrimEnd('\\', '/')) : "";

    static string? Text(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
