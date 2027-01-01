using System.Text;

namespace TzOrbity;

/// <summary>
/// As tarefas que o aplicativo do Codex (o ChatGPT) roda na nuvem, no modo Trabalho: gerar imagem, pesquisar, montar documento.
/// Elas não gravam sessão em ~/.codex nem chamam os hooks; o único rastro neste PC é o registro do próprio aplicativo, que
/// marca quando cada uma começa e termina. O formato não é documentado: linha estranha é pulada, e daqui só saem as horas.
/// Uma tarefa interrompida pela pessoa deixa a mesma marca de uma concluída.
/// </summary>
internal sealed class CodexWork(Func<IEnumerable<string>> roots)
{
    const int MaxTail = 4 * 1024 * 1024;
    // O aplicativo escreve pelo menos uma vez por minuto enquanto trabalha: calado por mais que isso, foi fechado.
    static readonly TimeSpan Silence = TimeSpan.FromMinutes(3), Recent = TimeSpan.FromHours(1), DoneFor = TimeSpan.FromSeconds(45);
    static readonly TimeSpan ListEvery = TimeSpan.FromSeconds(10);

    readonly Dictionary<string, long> _next = new(StringComparer.OrdinalIgnoreCase);     // onde começa a primeira linha não lida
    readonly Dictionary<string, (DateTime At, string Run)> _open = new();                // por conversa
    string[] _files = [];
    DateTime _listed;
    DateTime _alive;          // hora da linha mais nova
    string _run = "";         // a abertura do aplicativo que a escreveu
    DateTime? _done, _doneStarted;

    internal CodexWork() : this(Default) { }

    /// <summary>A pasta dos registros: a do pacote da loja e a de uma instalação comum.</summary>
    static IEnumerable<string> Default()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), packages = Path.Combine(local, "Packages");
        if (Directory.Exists(packages))
            foreach (var p in Directory.EnumerateDirectories(packages, "OpenAI.Codex_*")) yield return Path.Combine(p, "LocalCache", "Local", "Codex", "Logs");
        yield return Path.Combine(local, "Codex", "Logs");
    }

    /// <summary>Lê o que foi escrito desde a última vez e diz o que está acontecendo. Found falso = nada na nuvem agora.</summary>
    public ClaudeSession.Snapshot Read(DateTime now)
    {
        if ((now - _listed).Duration() >= ListEvery) { _listed = now; _files = List(now); }
        // O registro vira de arquivo à meia-noite UTC: começo e fim podem estar em arquivos diferentes, então a ordem é a da hora.
        var marks = new List<(DateTime At, bool Began, string Id, string Run)>();
        foreach (var file in _files) Feed(file, marks);
        foreach (var m in marks.OrderBy(m => m.At))
        {
            if (m.Began) { _open[m.Id] = (m.At, m.Run); continue; }
            if (!_open.Remove(m.Id, out var began)) continue;
            (_done, _doneStarted) = (m.At, began.At);
        }

        var live = _open.Values.Where(o => o.Run == _run).Select(o => o.At).ToList();
        if (live.Count > 0 && now - _alive < Silence)
            return new(true, AgentState.Working, "Trabalhando no ChatGPT", "", live.Max(), new AgentDetail("", "", live.Min(), _alive, 0, [], []));
        if (_done is { } done && now - done < DoneFor)
            return new(true, AgentState.Done, "Tarefa concluída", "", done, new AgentDetail("", "", _doneStarted, done, 0, [], []));
        return default;
    }

    string[] List(DateTime now)
    {
        var found = new List<string>();
        foreach (var root in roots())
            try
            {
                if (!Directory.Exists(root)) continue;
                // Pela hora do próprio arquivo: a da listagem da pasta fica parada enquanto o aplicativo o mantém aberto.
                found.AddRange(Directory.EnumerateFiles(root, "codex-desktop-*.log", SearchOption.AllDirectories)
                    .Where(f => now - new FileInfo(f).LastWriteTimeUtc < Recent));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return found.ToArray();
    }

    void Feed(string path, List<(DateTime, bool, string, string)> marks)
    {
        byte[]? buffer = null;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
            long length = fs.Length, from = _next.GetValueOrDefault(path);
            if (from > length) from = 0;
            if (length == from) return;
            if (length - from > MaxTail) from = length - MaxTail;
            int count = (int)(length - from), done = 0;
            buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(count);
            fs.Position = from;
            int read = fs.ReadAtLeast(buffer.AsSpan(0, count), count, throwOnEndOfStream: false);
            string run = Run(path);
            while (buffer.AsSpan(done, read - done).IndexOf((byte)'\n') is >= 0 and var end)
            {
                Line(buffer.AsSpan(done, end), run, marks);
                done += end + 1;
            }
            _next[path] = from + done;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }     // tenta de novo na próxima
        finally { if (buffer != null) System.Buffers.ArrayPool<byte>.Shared.Return(buffer, clearArray: true); }
    }

    void Line(ReadOnlySpan<byte> line, string run, List<(DateTime, bool, string, string)> marks)
    {
        // Resto de uma mensagem de várias linhas não começa com a hora.
        if (line.Length < 25 || line[23] != (byte)'Z' || !DateTime.TryParse(Encoding.ASCII.GetString(line[..24]), CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at)) return;
        if (at >= _alive) (_alive, _run) = (at, run);
        bool began = line.IndexOf("] IAB_LIFECYCLE prepared local Work session route "u8) >= 0;
        // Se o aplicativo foi reaberto no meio, o fim não é marcado: aparece quando ele relê a conversa e a vê parada.
        bool ended = !began && (line.IndexOf("] IAB_LIFECYCLE canceled local Work session route "u8) >= 0
            || line.IndexOf("] chatgpt_conversation_refetch_started "u8) >= 0 && line.IndexOf(" statusBefore=idle"u8) >= 0);
        if (!began && !ended) return;
        int id = line.IndexOf(" conversationId="u8);
        if (id < 0) return;
        var rest = line[(id + 16)..];
        int stop = rest.IndexOf((byte)' ');
        if (stop < 0) stop = rest.TrimEnd((byte)'\r').Length;
        if (stop is > 0 and <= 64) marks.Add((at, began, Encoding.ASCII.GetString(rest[..stop]), run));
    }

    /// <summary>codex-desktop-{abertura}-{processo}-t0-i1-{hora}-{n}.log: a abertura é um guid, igual em todos os arquivos dela.</summary>
    static string Run(string path)
    {
        string name = Path.GetFileName(path);
        return name.Length >= 50 ? name.Substring(14, 36) : name;
    }
}
