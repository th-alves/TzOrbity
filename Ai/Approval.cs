using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Encodings.Web;

namespace TzOrbity;

/// <summary>Um pedido de permissão de um agente. Fica só na memória: comando pode ter segredo, e nada aqui vai para Inbox nem log.</summary>
/// <param name="Text">Tudo o que o agente quer fazer, com os caracteres invisíveis à mostra.</param>
/// <param name="Whole">Falso = não coube inteiro: a ilha não oferece "Permitir" para o que a pessoa não pode ler.</param>
public sealed record ApprovalRequest(string Agent, string Tool, string Text, string Folder, bool Whole);

/// <summary>
/// Aprovar pela ilha. O agente chama <c>TzOrbity.exe --approve agente</c> e espera: esse processo leva o pedido à ilha aberta por
/// um canal de ida e volta e devolve a decisão. Sem ilha, sem resposta ou com qualquer problema, não escreve nada, e o agente
/// pergunta do jeito dele. Não existe comando que aprove: só o clique no cartão.
/// </summary>
public static class Approval
{
    internal const string Allow = "allow", Deny = "deny";
    const int MaxInput = 1 << 20, MaxShown = 12000, MaxTool = 16, MaxFolder = 45;
    /// <summary>Quanto o cartão espera um clique; o hook espera um pouco mais, e o agente, mais que o hook.</summary>
    internal static readonly TimeSpan Wait = TimeSpan.FromSeconds(60);
    internal const int HookTimeout = 90;
    internal static string PipeName = Rebrand.InstallId + ".ask.v1";      // os testes trocam

    static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // ---------------- O lado do hook ----------------

    /// <summary>Roda no processo que o agente abriu: lê o pedido da entrada e escreve a decisão na saída.</summary>
    public static void RunHook(string agent)
    {
        try
        {
            var bytes = new MemoryStream();
            using (var input = Console.OpenStandardInput())
            {
                var chunk = new byte[8192];
                for (int n; (n = input.Read(chunk)) > 0 && bytes.Length <= MaxInput;) bytes.Write(chunk, 0, n);
            }
            if (bytes.Length > MaxInput) return;
            string json = System.Text.Encoding.UTF8.GetString(bytes.ToArray()).TrimStart('\uFEFF');
            if (Read(agent, json) is not { } request) return;
            if (Output(agent, Ask(request, AnsweredElsewhere.For(agent, json))) is not { } answer) return;
            using var output = Console.OpenStandardOutput();
            output.Write(System.Text.Encoding.UTF8.GetBytes(answer));
        }
        catch { }   // qualquer falha = sem resposta, e o agente pergunta como sempre
    }

    /// <summary>Entrega o pedido à ilha e espera. Vazio = ninguém decidiu.</summary>
    internal static string Ask(ApprovalRequest request, AnsweredElsewhere? elsewhere = null)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            pipe.Connect(800);
            if (!Ipc.Ours(pipe)) return "";      // só a ilha deste usuário pode responder
            var line = System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request) + "\n");
            pipe.Write(line);
            pipe.Flush();
            using var reader = new StreamReader(pipe);
            var reply = reader.ReadLineAsync();
            // Respondido no próprio agente: fecha a conexão, e a ilha tira o cartão.
            for (var clock = System.Diagnostics.Stopwatch.StartNew(); clock.Elapsed < Wait + TimeSpan.FromSeconds(10);)
            {
                if (reply.Wait(500)) return reply.Result ?? "";
                if (elsewhere?.Check() == true) return "";
            }
            return "";
        }
        catch { return ""; }
    }

    /// <summary>A entrada do hook (Claude Code, Codex) ou do plugin (OpenCode). Null = não é pedido de sim ou não.</summary>
    internal static ApprovalRequest? Read(string agent, string json)
    {
        // Um campo repetido mostraria um valor e poderia executar o outro: aí não há pedido, e o agente pergunta sozinho.
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowDuplicateProperties = false });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;
        static string Get(JsonElement o, string name) => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

        string tool, folder = "";
        var text = new System.Text.StringBuilder();
        if (agent == "opencode")
        {
            tool = Get(root, "action");
            if (root.TryGetProperty("resources", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var item in list.EnumerateArray()) text.AppendLine(Shown(item));
            if (root.TryGetProperty("metadata", out var meta) && meta.ValueKind == JsonValueKind.Object)
                foreach (var p in meta.EnumerateObject()) text.AppendLine(p.Name == "files" && Files(p.Value) is { } files ? "\n" + files : $"{Label(p.Name)}: {Shown(p.Value)}");
            // O que ele mandar a mais também aparece; estes só dizem de que conversa o pedido é, ou valem para o "sempre", que a ilha não usa.
            foreach (var p in root.EnumerateObject())
                if (p.Name is not ("id" or "sessionID" or "action" or "resources" or "metadata" or "save" or "source" or "time")) text.AppendLine($"{Label(p.Name)}: {Shown(p.Value)}");
        }
        else
        {
            tool = Get(root, "tool_name");
            // Pergunta e plano pedem mais que sim ou não: ficam no próprio agente.
            if (tool is "AskUserQuestion" or "ExitPlanMode") return null;
            folder = Get(root, "cwd");
            if (!root.TryGetProperty("tool_input", out var args) || args.ValueKind != JsonValueKind.Object) return null;
            // Comando e arquivo primeiro; todo o resto aparece também, porque pode mudar o que a ferramenta faz.
            foreach (var name in new[] { "command", "file_path" })
                if (args.TryGetProperty(name, out var main)) text.AppendLine(Shown(main));
            foreach (var p in args.EnumerateObject())
                if (p.Name is not ("command" or "file_path")) text.AppendLine().AppendLine($"{Label(p.Name)}: {Shown(p.Value)}");
        }
        if (tool.Length == 0 || text.Length == 0) return null;
        // O que não cabe na linha de cima seria cortado: vai junto do texto, que a pessoa lê até o fim antes de permitir.
        string top = (tool.Length > MaxTool ? $"ferramenta: {tool}\n" : "") + (folder.Length > MaxFolder ? $"pasta: {folder}\n" : "");
        string all = Visible((top.Length > 0 ? top + "\n" : "") + text.ToString().Trim());
        bool whole = all.Length <= MaxShown;
        return new ApprovalRequest(agent, Visible(tool), whole ? all : all[..MaxShown] + "\n…", Visible(folder), whole);
    }

    // Os campos mais comuns, em português; um campo desconhecido aparece com o nome que veio.
    static string Label(string field) => field switch
    {
        "description" => "descrição", "content" => "conteúdo", "old_string" => "texto atual", "new_string" => "texto novo",
        "replace_all" => "trocar todas as ocorrências", "timeout" => "tempo limite",
        "filepath" => "arquivo", "diff" => "mudança", _ => field
    };

    /// <summary>
    /// Os arquivos que o OpenCode quer mudar, como se lê uma mudança, e não em JSON. Null = veio num formato que a ilha não
    /// conhece, e aí ele aparece cru. O que ela não conhece dentro de um arquivo também aparece: nada some do pedido.
    /// </summary>
    internal static string? Files(JsonElement list)
    {
        if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0) return null;
        var all = new System.Text.StringBuilder();
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) return null;
            var fields = new Dictionary<string, JsonElement>();
            foreach (var p in item.EnumerateObject()) if (!fields.TryAdd(p.Name, p.Value)) return null;
            string? Take(string name) => fields.Remove(name, out var v) ? v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText() : null;
            if (Take("file") is not { Length: > 0 } file || Take("patch") is not { } patch) return null;
            string? status = Take("status"), more = Take("additions"), less = Take("deletions");
            var lines = patch.Replace("\r\n", "\n").Split('\n').ToList();
            // O cabeçalho só repete o nome do arquivo. Com outro nome nele, fica.
            foreach (var head in new[] { "Index: " + file, null, "--- " + file, "+++ " + file })
                if (lines.Count > 0 && (head == null ? lines[0].Length > 0 && lines[0].All(c => c == '=') : lines[0].TrimEnd() == head)) lines.RemoveAt(0);
            string change = string.Join('\n', lines).Trim('\n');
            string kind = status switch { "modified" => "mudar", "added" => "criar", "deleted" => "apagar", null => "", _ => status };
            string count = more == null && less == null ? "" : $"+{more ?? "?"} −{less ?? "?"} linhas";
            string about = string.Join(", ", new[] { kind, count }.Where(s => s.Length > 0));
            if (all.Length > 0) all.AppendLine();
            all.AppendLine(about.Length > 0 ? $"{file} ({about})" : file);
            all.AppendLine(change.Length > 0 ? change : "O OpenCode não mostrou o que muda.");
            foreach (var (name, value) in fields) all.AppendLine($"{Label(name)}: {Shown(value)}");
        }
        return all.ToString().TrimEnd();
    }

    static string Shown(JsonElement v) => v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : JsonSerializer.Serialize(v, Plain);

    /// <summary>Retorno sozinho, controle e marcas invisíveis (inclusive as que invertem a leitura) aparecem pelo código.</summary>
    internal static string Visible(string text)
    {
        var s = new System.Text.StringBuilder(text.Length);
        // Por caractere inteiro, e não por metade: os "tags" (U+E0000 em diante) são invisíveis e ocupam duas metades.
        foreach (var c in text.Replace("\r\n", "\n").EnumerateRunes())
        {
            if (c.Value == '\t') s.Append("    ");
            else if (c.Value != '\n' && (System.Text.Rune.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator
                or UnicodeCategory.ParagraphSeparator or UnicodeCategory.OtherNotAssigned || Blank(c.Value)))
                s.Append($"⟨U+{c.Value:X4}⟩");
            else s.Append(c.ToString());
        }
        return s.ToString();
    }

    // Contam como letra ou acento, mas não desenham nada: preenchimentos do coreano, o braile vazio e os seletores de variação.
    static bool Blank(int c) => c is 0x034F or 0x115F or 0x1160 or 0x2800 or 0x3164 or 0xFFA0 or (>= 0xFE00 and <= 0xFE0E) or (>= 0xE0100 and <= 0xE01EF);

    /// <summary>O que cada agente entende como resposta. Null = não decidiu.</summary>
    internal static string? Output(string agent, string reply)
    {
        if (reply is not (Allow or Deny)) return null;
        if (agent == "opencode") return JsonSerializer.Serialize(new { decision = reply == Allow ? "once" : "reject" });
        object decision = reply == Allow ? new { behavior = Allow } : new { behavior = Deny, message = "Recusado na ilha TzOrbity." };
        return JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = "PermissionRequest", decision } }, Plain);
    }

    // ---------------- O lado da ilha ----------------

    /// <param name="ask">Mostra o pedido e devolve a decisão; o token cancela quando o agente desiste de esperar.</param>
    public static void Serve(Func<ApprovalRequest, CancellationToken, Task<string>> ask, CancellationToken stop) => _ = Task.Run(async () =>
    {
        while (!stop.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                // Cada pedido espera o seu clique numa conexão própria: um não trava os outros.
                pipe = new NamedPipeServerStream(PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop);
                _ = AnswerAsync(pipe, ask, stop);
            }
            catch (OperationCanceledException) { pipe?.Dispose(); }
            catch (Exception e) { pipe?.Dispose(); Log.Write(e); try { await Task.Delay(1000, stop); } catch (OperationCanceledException) { } }
        }
    });

    static async Task AnswerAsync(NamedPipeServerStream pipe, Func<ApprovalRequest, CancellationToken, Task<string>> ask, CancellationToken stop)
    {
        using (pipe)
        using (var gone = CancellationTokenSource.CreateLinkedTokenSource(stop))
        {
            try
            {
                var bytes = new MemoryStream();
                var chunk = new byte[8192];
                using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop))
                {
                    deadline.CancelAfter(TimeSpan.FromSeconds(5));
                    while (bytes.Length == 0 || bytes.GetBuffer()[bytes.Length - 1] != (byte)'\n')
                    {
                        int n = await pipe.ReadAsync(chunk, deadline.Token);
                        if (n == 0 || bytes.Length > MaxInput) return;
                        bytes.Write(chunk, 0, n);
                    }
                }
                if (JsonSerializer.Deserialize<ApprovalRequest>(bytes.ToArray().AsSpan(0, (int)bytes.Length - 1)) is not { Agent: not null, Tool: not null, Text: not null, Folder: not null } request) return;
                // O hook não manda mais nada: ler zero quer dizer que ele foi embora e o cartão sai.
                _ = pipe.ReadAsync(chunk, gone.Token).AsTask().ContinueWith(_ => { try { gone.Cancel(); } catch (ObjectDisposedException) { } }, TaskScheduler.Default);
                string reply = await ask(request, gone.Token);
                if (gone.IsCancellationRequested) return;
                await pipe.WriteAsync(System.Text.Encoding.UTF8.GetBytes(reply + "\n"), stop);
                await pipe.FlushAsync(stop);
                pipe.WaitForPipeDrain();
            }
            catch (Exception e) when (e is OperationCanceledException or IOException) { }
            catch (Exception e) { Log.Write(e); }
            finally { try { gone.Cancel(); } catch (ObjectDisposedException) { } }
        }
    }
}
