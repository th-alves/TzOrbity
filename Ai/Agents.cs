namespace TzOrbity;

public enum AgentState { Offline, Idle, Working, NeedsInput, Done, Unavailable }

public record AgentEvent(string AgentId, string? State, string? Message, double? Progress, double? UsageSession, double? UsageWeekly);

/// <summary>Como o agente aparece. É só visual: quem decide avisos e prioridades continua sendo o <see cref="AgentState"/>.</summary>
public enum AgentPhase { Offline, Available, Running, Waiting, Analyzing, Finishing, Done, Error }

public sealed record AgentStep(DateTime? At, string Text);

/// <summary>O pedido em andamento, como a sessão local conta. Fica só na memória. Started nulo = o começo não foi lido.</summary>
public sealed record AgentDetail(string Project, string Branch, DateTime? Started, DateTime? Last, long Tokens, IReadOnlyList<string> Files, IReadOnlyList<AgentStep> Steps)
{
    internal string Key => $"{Project}|{Branch}|{Started?.Ticks}|{Tokens}|{Files.Count}|{Steps.Count}|{(Steps.Count > 0 ? Steps[^1].Text : "")}";
}

public class AgentStatus
{
    public AgentDetail? Detail;
    public AgentPhase Phase => PhaseOf(State, Message);

    internal static AgentPhase PhaseOf(AgentState state, string message)
    {
        bool Starts(string s) => message.StartsWith(s, StringComparison.Ordinal);
        return state switch
        {
            AgentState.Working => Starts("Pensando") || Starts("Lendo ") || Starts("Procurando") || Starts("Pesquisando") ? AgentPhase.Analyzing : AgentPhase.Running,
            AgentState.NeedsInput => AgentPhase.Waiting,
            AgentState.Done => AgentPhase.Done,
            AgentState.Unavailable => AgentPhase.Error,
            AgentState.Idle => Starts("Parou por um erro") ? AgentPhase.Error : AgentPhase.Available,
            _ => AgentPhase.Offline
        };
    }

    public string Id = "", Name = "", Letter = "", ColorHex = "#888888";
    public AgentState State = AgentState.Offline;
    public string Message = "";
    public string Note = "";                 // origem/limitação da informação, mostrada na interface
    public double? Progress;                 // 0..100, só se o agente informar
    public double? UsageSession;             // 0..100, só se uma fonte real informar
    public double? UsageWeekly;
    public DateTime Updated = DateTime.Now;
}

/// <summary>Resultado de uma sondagem de um provedor.</summary>
/// <param name="At">Momento (UTC) do último passo conhecido, quando a fonte informa.</param>
public record Probe(AgentState State, string Message, string Note, DateTime? At = null, AgentDetail? Detail = null);

/// <summary>Cada provedor é um adaptador independente: basta implementar esta interface e registrá-lo no AgentMonitor.</summary>
public interface IAgentAdapter
{
    string Id { get; }
    string Name { get; }
    string Letter { get; }
    string ColorHex { get; }
    bool NeedsNetwork { get; }
    Task<Probe> PollAsync();
}

/// <summary>Detecta se o programa está aberto pelo nome do processo.</summary>
public class ProcessAdapter : IAgentAdapter
{
    readonly string[] _names;
    public string Id { get; }
    public string Name { get; }
    public string Letter { get; }
    public string ColorHex { get; }
    public virtual bool NeedsNetwork => false;

    public ProcessAdapter(string id, string name, string letter, string color, params string[] processNames)
    { Id = id; Name = name; Letter = letter; ColorHex = color; _names = processNames; }

    protected bool IsRunning() => _names.Any(n =>
    {
        var found = Process.GetProcessesByName(n);
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    });

    public virtual Task<Probe> PollAsync() => Task.FromResult(IsRunning()
        ? new Probe(AgentState.Idle, "Aberto", "")
        : new Probe(AgentState.Offline, "Não está em execução", ""));
}

/// <summary>O fim de um arquivo de sessão, acompanhado aos pedaços.</summary>
internal interface ISessionTail
{
    /// <summary>Lê o que foi escrito desde a última vez. Falso = não deu para ler agora.</summary>
    bool Read();
    ClaudeSession.Snapshot Now { get; }
}

/// <summary>
/// Codex, do aplicativo ou do terminal: processo + leitura do fim das sessões (~/.codex/sessions/ano/mês/dia). As dos ajudantes que
/// ele abre ficam de fora. Os hooks dão o pedido de permissão, que a sessão não conta. O que o aplicativo roda na nuvem não vira
/// sessão: vem do registro dele (<see cref="CodexWork"/>).
/// </summary>
public sealed class CodexAdapter : SessionAdapter
{
    readonly CodexWork? _cloud;
    public CodexAdapter() : this(Path.Combine(Path.GetDirectoryName(AgentHooks.Codex.FilePath)!, "sessions"), new CodexWork()) { }
    internal CodexAdapter(string root, CodexWork? cloud = null) : base("codex", "OpenAI Codex", "X", "#10A37F", root, "codex") => _cloud = cloud;

    internal override ClaudeSession.Snapshot Elsewhere(DateTime now) => _cloud?.Read(now) ?? default;

    internal override ISessionTail Open(string path) => new CodexSession.Tail(path);
    protected override bool Mine(string[] parts) => parts.Length == 4 && parts[3].StartsWith("rollout-", StringComparison.OrdinalIgnoreCase);
    // Uma conversa retomada continua no arquivo do dia em que nasceu: a pasta não diz nada, só a hora da escrita.
    protected override IEnumerable<string> Folders(string root) => Directory.EnumerateDirectories(root).SelectMany(Directory.EnumerateDirectories).SelectMany(Directory.EnumerateDirectories);
}

/// <summary>Claude Code: processo + leitura do fim dos arquivos de sessão (~/.claude/projects). Hooks dão o estado exato.</summary>
public sealed class ClaudeCodeAdapter : SessionAdapter
{
    public ClaudeCodeAdapter() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects")) { }
    internal ClaudeCodeAdapter(string root) : base("claude", "Claude Code", "C", "#D97757", root, "claude") { }

    internal override ISessionTail Open(string path) => new ClaudeSession.Tail(path);
    // Só <pasta>/<guid>.jsonl: os arquivos de subagentes ficam mais fundo.
    protected override bool Mine(string[] parts) => parts.Length == 2;
    protected override IEnumerable<string> Folders(string root) => Directory.EnumerateDirectories(root);
}

/// <summary>Um agente que grava a conversa em arquivos .jsonl: acompanha todas as sessões recentes e mostra a mais importante.</summary>
public abstract class SessionAdapter : ProcessAdapter
{
    const int MinGapMs = 700;
    static readonly TimeSpan Forget = TimeSpan.FromHours(1);

    sealed class Session
    {
        public required ISessionTail Tail;
        public long Size = -1;
        public DateTime Write;
        public ClaudeSession.Snapshot Snapshot;
        public AgentState? Last;
    }

    readonly string _root;
    readonly object _gate = new();   // watcher: criado no pool, solto na UI
    /// <summary>Conclusões e perguntas de cada sessão, uma vez cada. O cartão mostra só a mais importante.</summary>
    internal readonly System.Collections.Concurrent.ConcurrentQueue<(AgentState State, string Message)> Notices = new();
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _changed = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Session> _sessions = new(StringComparer.OrdinalIgnoreCase);   // só o PollAsync mexe
    FileSystemWatcher? _w;
    volatile bool _rescan = true;
    long _lastRefresh = -MinGapMs, _lastPulse = -MinGapMs;
    volatile bool _stopped;
    public void StopWatching()
    {
        lock (_gate) { _stopped = true; _w?.Dispose(); _w = null; Pulse = null; }
    }
    public event Action? Pulse;

    protected SessionAdapter(string id, string name, string letter, string color, string root, string process) : base(id, name, letter, color, process) => _root = root;

    internal abstract ISessionTail Open(string path);
    /// <summary>O arquivo é de uma sessão? Recebe o caminho a partir da raiz, já separado.</summary>
    protected abstract bool Mine(string[] parts);
    /// <summary>As pastas onde as sessões ficam.</summary>
    protected abstract IEnumerable<string> Folders(string root);
    /// <summary>Um trabalho do mesmo agente que não grava sessão. Found falso = nenhum agora.</summary>
    internal virtual ClaudeSession.Snapshot Elsewhere(DateTime now) => default;
    AgentState _elsewhere = AgentState.Offline;     // Offline = ainda não olhou
    /// <summary>Procurar de novo as sessões recentes: um hook avisou de uma que o Windows pode não ter anunciado.</summary>
    internal void Rescan() => _rescan = true;

    public void StartWatching()
    {
        lock (_gate)
        try
        {
            if (_stopped || _w != null || !Directory.Exists(_root)) return;
            _w = new FileSystemWatcher(_root, "*.jsonl") { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size };
            _w.Changed += (_, e) => OnFile(e.FullPath);
            _w.Created += (_, e) => OnFile(e.FullPath);
            _w.Renamed += (_, e) => OnFile(e.FullPath);
            _w.Error += (_, _) => _rescan = true;    // eventos perdidos: a próxima sondagem varre de novo
            _w.EnableRaisingEvents = true;
        }
        catch (Exception e) { Log.Write(e); }
    }

    void OnFile(string path)
    {
        if (!path.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) ||
            !Mine(Path.GetRelativePath(_root, path).Split(Path.DirectorySeparatorChar))) return;
        _changed[path] = 0;
        long now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _lastPulse) < MinGapMs) return;   // o timer do monitor cobre a última mudança
        Interlocked.Exchange(ref _lastPulse, now);
        Pulse?.Invoke();
    }

    public override Task<Probe> PollAsync()
    {
        bool running = IsRunning();
        var now = DateTime.UtcNow;
        try { Refresh(now); }
        catch (Exception e) { Log.Write(e); }

        ClaudeSession.Reading? best = null;
        DateTime bestWrite = default, lastWrite = default;
        DateTime? bestAt = null;
        AgentDetail? bestDetail = null;
        int bestRank = 0, alive = 0;
        foreach (var s in _sessions.Values)
        {
            if (s.Write > lastWrite) lastWrite = s.Write;
            if (!s.Snapshot.Found || now - s.Write > Forget) continue;
            var r = ClaudeSession.Evaluate(s.Snapshot, s.Write, now);
            // Ocioso -> concluído também conta: um pedido curto cabe inteiro entre duas sondagens.
            if (s.Last != null && r.State != s.Last && (r.State is AgentState.Done or AgentState.NeedsInput))
                Notices.Enqueue((r.State, Tell(r)));
            s.Last = r.State;
            alive++;
            int rank = Rank(r.State, now - s.Write);
            if (best != null && (rank > bestRank || rank == bestRank && s.Write <= bestWrite)) continue;
            (best, bestRank, bestWrite, bestAt, bestDetail) = (r, rank, s.Write, s.Snapshot.At, s.Snapshot.Detail);
        }

        ClaudeSession.Snapshot other = default;
        try { other = Elsewhere(now); }
        catch (Exception e) { Log.Write(e); }
        var before = _elsewhere;
        _elsewhere = other.Found ? other.State : AgentState.Idle;
        if (other.Found)
        {
            if (other.State == AgentState.Done && before is not (AgentState.Done or AgentState.Offline)) Notices.Enqueue((other.State, other.Message));
            alive++;
            if (lastWrite < now) lastWrite = other.Detail?.Last ?? lastWrite;
            // Empatado, vale a sessão daqui: ela diz o passo e o projeto.
            if (best == null || Rank(other.State, TimeSpan.Zero) < bestRank)
                (best, bestAt, bestDetail) = (new ClaudeSession.Reading(other.State, other.Message, ""), other.At, other.Detail);
        }

        // Instalado pelo npm o processo se chama "node": uma sessão no meio de um passo vale por mais tempo.
        double grace = best?.State is AgentState.Working or AgentState.NeedsInput ? 120 : 8;
        if (!running && (now - lastWrite).TotalSeconds >= grace)
            return Task.FromResult(new Probe(AgentState.Offline, "Não está em execução", ""));
        if (best is { } reading)
            return Task.FromResult(new Probe(reading.State, Tell(reading), "", alive == 1 ? bestAt : null, bestDetail));
        return Task.FromResult(running
            ? new Probe(AgentState.Idle, "Aberto", "")
            : new Probe(AgentState.Offline, "Não está em execução", ""));
    }

    static string Tell(ClaudeSession.Reading r) => r.Project.Length > 0 ? $"{r.Message} · {r.Project}" : r.Message;

    // Calada há mais de 5 min, a sessão pode ter sido abandonada: não encobre outra que está viva.
    static int Rank(AgentState s, TimeSpan silence) => s switch
    {
        AgentState.NeedsInput => silence.TotalMinutes < 5 ? 0 : 3,
        AgentState.Working => silence.TotalMinutes < 5 ? 1 : 4,
        AgentState.Done => 2,
        _ => 5
    };

    void Refresh(DateTime now)
    {
        long tick = Environment.TickCount64;
        if (tick - _lastRefresh < MinGapMs) return;
        _lastRefresh = tick;

        // Agente instalado (ou aberto pela primeira vez) com a ilha já rodando.
        bool there = Directory.Exists(_root);
        if (!there) lock (_gate) { _w?.Dispose(); _w = null; }
        else if (_w == null && !_stopped) { StartWatching(); _rescan = true; }
        if (_rescan)
        {
            _rescan = false;
            if (there)
                foreach (var dir in Folders(_root))
                    try
                    {
                        foreach (var file in Directory.EnumerateFiles(dir, "*.jsonl"))
                            if (now - File.GetLastWriteTimeUtc(file) <= Forget && Mine(Path.GetRelativePath(_root, file).Split(Path.DirectorySeparatorChar))) _changed[file] = 0;
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // uma pasta não impede as outras
        }
        foreach (var path in _changed.Keys)
            if (_changed.TryRemove(path, out _)) _sessions.TryAdd(path, new Session { Tail = Open(path) });

        // Confere também as já conhecidas, caso o watcher não avise de uma escrita.
        foreach (var (path, s) in _sessions.ToList())
        {
            var file = new FileInfo(path);
            if (!file.Exists || now - file.LastWriteTimeUtc > Forget) { _sessions.Remove(path); continue; }
            long size = file.Length;
            var write = file.LastWriteTimeUtc;
            if (size == s.Size && write == s.Write) continue;
            if (!s.Tail.Read()) continue;   // tenta de novo na próxima
            s.Snapshot = s.Tail.Now;
            s.Size = size;
            s.Write = write;
        }
    }
}

/// <summary>Servidores locais compatíveis com HTTP (Ollama, LM Studio, endpoints personalizados).</summary>
public class HttpAdapter : IAgentAdapter
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMilliseconds(900), MaxResponseContentBufferSize = 4 << 20 };
    readonly string _url;
    readonly Func<JsonElement, string?> _describe;
    public string Id { get; }
    public string Name { get; }
    public string Letter { get; }
    public string ColorHex { get; }
    public bool NeedsNetwork => true;

    public HttpAdapter(string id, string name, string letter, string color, string url, Func<JsonElement, string?> describe)
    { Id = id; Name = name; Letter = letter; ColorHex = color; _url = url; _describe = describe; }

    public async Task<Probe> PollAsync()
    {
        try
        {
            var sw = Stopwatch.StartNew();
            using var resp = await Http.GetAsync(_url);
            if (!resp.IsSuccessStatusCode)
                return new Probe(AgentState.Unavailable, $"Respondeu HTTP {(int)resp.StatusCode}", _url);
            string body = await resp.Content.ReadAsStringAsync();
            string? detail = null;
            try { using var doc = JsonDocument.Parse(body); detail = _describe(doc.RootElement.Clone()); } catch { }
            return new Probe(AgentState.Idle, detail ?? $"Online ({sw.ElapsedMilliseconds} ms)", "Servidor acessível. Estado de geração em andamento não é exposto pela API.");
        }
        catch { return new Probe(AgentState.Offline, "Servidor não encontrado", _url); }
    }

    public static string? Models(JsonElement root, string arrayName, string nameProp)
    {
        if (!root.TryGetProperty(arrayName, out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        var names = arr.EnumerateArray().Select(m => m.TryGetProperty(nameProp, out var n) ? n.GetString() : null).Where(n => n != null).ToList();
        return names.Count == 0 ? "Online, nenhum modelo carregado" : "Modelos: " + string.Join(", ", names.Take(2)) + (names.Count > 2 ? $" +{names.Count - 2}" : "");
    }
}

public sealed class AgentMonitor
{
    readonly List<IAgentAdapter> _adapters = new();
    readonly Dictionary<string, AgentStatus> _status = new();
    readonly Dictionary<string, (AgentState state, string msg, DateTime at)> _hook = new();
    readonly Dictionary<string, (bool w80, bool w95)> _alerts = new();
    readonly Dictionary<string, (AgentState state, DateTime at)> _passive = new();   // avisos já dados sem hook
    int _pulsePending;
    readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromSeconds(2) };
    int _tick;
    bool _busy, _suspended, _started, _stopped;

    /// <summary>Modo jogo: para as sondagens periódicas; eventos de hook continuam chegando.</summary>
    public void Suspend() { _suspended = true; _t.Stop(); }
    public void Resume()
    {
        if (_stopped || !_suspended) return;
        _suspended = false;
        if (_adapters.Count == 0) return;
        if (!_t.IsEnabled) _t.Start();
        _ = PollAsync();
    }
    IEnumerable<SessionAdapter> Sessions => _adapters.OfType<SessionAdapter>();
    public void Stop()
    {
        if (!_started || _stopped) return;
        _stopped = true;
        _t.Stop();
        foreach (var s in Sessions) s.StopWatching();
        Hub.AgentEventRaised -= OnEvent;
    }

    public event Action? Changed;
    internal IReadOnlyList<AgentStatus>? Fixture;   // harness (--demo)
    internal void ShowFixture(IReadOnlyList<AgentStatus> all) { Fixture = all; Changed?.Invoke(); }
    public IReadOnlyList<AgentStatus> Statuses => Fixture ?? _adapters.Select(a => _status[a.Id]).ToList();

    public AgentStatus? Working => Statuses.FirstOrDefault(s => s.State == AgentState.Working);

    public void Start()
    {
        if (_started || _stopped) return;
        _started = true;
        _adapters.Add(new ClaudeCodeAdapter());
        _adapters.Add(new CodexAdapter());
        foreach (var s in Sessions) { s.StartWatching(); s.Pulse += OnPulse; }
        _adapters.Add(new ProcessAdapter("cursor", "Cursor", "▲", "#C9C9C9", "Cursor"));
        if (OpenCodePlugin.Installed) _adapters.Add(new ProcessAdapter("opencode", "OpenCode", "O", "#B9B4AD", "opencode", "opencode-desktop", "opencode-cli"));
        _adapters.Add(new HttpAdapter("ollama", "Ollama", "O", "#E5E5E5", "http://localhost:11434/api/ps",
            r => HttpAdapter.Models(r, "models", "name")));
        _adapters.Add(new HttpAdapter("lmstudio", "LM Studio", "L", "#7B61FF", "http://localhost:1234/v1/models",
            r => HttpAdapter.Models(r, "data", "id")));
        foreach (var e in Settings.Current.Endpoints.Where(e => !string.IsNullOrWhiteSpace(e.Url)))
            _adapters.Add(new HttpAdapter("custom:" + e.Name + (_adapters.Any(a => a.Id == "custom:" + e.Name) ? "#" + _adapters.Count : ""), string.IsNullOrWhiteSpace(e.Name) ? e.Url : e.Name, "◆", "#5AC8FA", e.Url, _ => null));

        foreach (var a in _adapters)
            _status[a.Id] = new AgentStatus { Id = a.Id, Name = a.Name, Letter = a.Letter, ColorHex = a.ColorHex };

        Hub.AgentEventRaised += OnEvent;
        _t.Tick += async (_, _) => await PollAsync();
        if (!_suspended) _t.Start();
        _ = PollAsync();
    }

    // Chega da thread do watcher: no máximo uma sondagem pendente no Dispatcher.
    void OnPulse()
    {
        if (Interlocked.Exchange(ref _pulsePending, 1) == 1) return;
        Application.Current?.Dispatcher.InvokeAsync(async () =>
        {
            Interlocked.Exchange(ref _pulsePending, 0);
            try { await PollAsync(); }
            catch (Exception e) { Log.Write(e); }
        });
    }

    async Task PollAsync()
    {
        if (_busy || _suspended) return;
        _busy = true;
        _tick++;
        bool changed = false;
        try
        {
            foreach (var a in _adapters)
            {
                if (a.NeedsNetwork && _tick % 3 != 1) continue;   // HTTP a cada ~6 s, processos a cada 2 s
                var p = await Task.Run(a.PollAsync);
                var linked = await Task.Run(Linked);
                var st = _status[a.Id];
                var (state, msg) = Merge(a.Id, p);
                if (a is SessionAdapter session) DrainNotices(session, st);   // depois do Merge: um hook vencido não cala o aviso
                bool hooked = _hook.ContainsKey(a.Id);
                string note = p.Note.Length > 0 ? p.Note : NoteFor(a.Id, state, linked.Contains(a.Id));
                // Com hook e mais de uma sessão viva, não se sabe de qual veio o aviso: não atribui projeto nenhum.
                var detail = hooked && p.At == null ? null : p.Detail;
                if (st.State != state || st.Message != msg || st.Note != note || st.Detail?.Key != detail?.Key)
                {
                    st.Detail = detail;
                    st.State = state; st.Message = msg; st.Note = note; st.Updated = DateTime.Now;
                    changed = true;
                }
            }
        }
        catch (Exception e) { Log.Write(e); }
        finally { _busy = false; }
        if (changed) Changed?.Invoke();
        _t.Interval = Working != null ? TimeSpan.FromSeconds(1) : TimeSpan.FromSeconds(2);
    }

    /// <summary>A pessoa decidiu pela ilha: o "precisa de você" deste agente já passou.</summary>
    internal void Answered(string id)
    {
        if (_hook.TryGetValue(id, out var h) && h.state == AgentState.NeedsInput) _hook.Remove(id);
        if (!_status.TryGetValue(id, out var st) || st.State != AgentState.NeedsInput) return;
        st.State = AgentState.Working; st.Message = Busy;
        Changed?.Invoke();
    }

    void DrainNotices(SessionAdapter agent, AgentStatus st)
    {
        while (agent.Notices.TryDequeue(out var n))
        {
            if (_hook.ContainsKey(agent.Id)) continue;   // com hook, é ele quem avisa
            _passive[agent.Id] = (n.State, DateTime.Now);
            Notify(agent.Id, st.Name, n.State, n.Message);
        }
    }

    /// <summary>O que a ilha consegue saber deste agente, dito para quem usa. Vazio = nada a explicar (fechado, servidor de modelos).</summary>
    internal static string NoteFor(string id, AgentState state, bool linked) => id is not ("claude" or "codex" or "cursor" or "opencode") || state == AgentState.Offline ? ""
        : linked ? "Conectado: ele avisa a ilha quando trabalha, precisa de você ou termina."
        : id is "claude" or "codex" ? "A ilha acompanha a conversa aberta. Para receber também os pedidos de permissão, conecte em Configurações, Integrações."
        : "Para ver o andamento, conecte em Configurações, Integrações.";

    string[] _linked = [];
    DateTime _linkedAt;
    // São arquivos dos agentes no disco: reler a cada sondagem seria à toa.
    string[] Linked()
    {
        if (DateTime.UtcNow - _linkedAt < TimeSpan.FromSeconds(10)) return _linked;
        _linkedAt = DateTime.UtcNow;
        try
        {
            return _linked = new (string Id, Func<bool> On)[] { ("claude", AgentHooks.Claude.Connected), ("codex", AgentHooks.Codex.Connected), ("cursor", AgentHooks.Cursor.Connected), ("opencode", OpenCodePlugin.Connected) }
                .Where(a => a.On()).Select(a => a.Id).ToArray();
        }
        catch (Exception e) { Log.Write(e); return _linked; }
    }

    static void Notify(string id, string name, AgentState state, string msg)
    {
        if (state is not (AgentState.NeedsInput or AgentState.Done)) return;
        bool asks = state == AgentState.NeedsInput;
        Hub.Notify(name, asks ? "Precisa da sua ação" : "Tarefa concluída", msg, asks, banner: Hub.Room(Environment.TickCount64, agents: true), appId: "agent:" + id);
    }

    // Eventos de hook têm prioridade sobre a detecção passiva.
    (AgentState, string) Merge(string id, Probe polled)
    {
        if (_hook.TryGetValue(id, out var h))
        {
            if (!Told(h.state, h.at.ToUniversalTime(), polled)
                && Keep(id, h.state, h.at.ToUniversalTime(), polled.At, DateTime.UtcNow, polled.State == AgentState.Working)) return (h.state, h.msg);
            _hook.Remove(id);
        }
        return (polled.State, polled.Message);
    }

    const string Busy = "Trabalhando…";

    /// <summary>
    /// O "trabalhando" de um hook não diz em quê. Assim que a sessão do mesmo pedido aparece, é ela que conta: o passo, o projeto e o
    /// fim. Os dois segundos cobrem a ordem de chegada: o hook pode vir pouco depois da primeira linha da sessão.
    /// </summary>
    internal static bool Told(AgentState hook, DateTime at, Probe polled) => hook == AgentState.Working && polled.Detail != null
        && (polled.State == AgentState.Working || polled.At >= at.AddSeconds(-2));

    /// <summary>Por quanto tempo um aviso de hook vale. <paramref name="step"/>: último passo visto na sessão (UTC).</summary>
    internal static bool Keep(string id, AgentState state, DateTime at, DateTime? step, DateTime now, bool busy = false)
    {
        double age = (now - at).TotalSeconds;
        return state switch
        {
            AgentState.Working => age < 600 || step is { } s && (now - s).TotalSeconds < 120,
            // Respondido: a sessão (se for a única; o hook não diz de qual veio) já deu outro passo depois do aviso.
            // Só o Claude tem a sessão lida por inteiro; nos outros, um pedido esquecido some antes.
            AgentState.NeedsInput => age < (id == "claude" ? 3600 : 600) && !(step > at.AddSeconds(2)),
            // Outra tarefa começou logo depois: o "terminei" não pode segurar a ilha parada.
            AgentState.Done => age < 45 && !(busy && step > at.AddSeconds(2)),
            _ => false
        };
    }

    void OnEvent(AgentEvent e)
    {
        if (!_status.TryGetValue(e.AgentId, out var st)) return;
        var state = ParseState(e.State);
        if (state != null)
        {
            string msg = e.Message is { } said ? Outside.Line(said) : state switch
            {
                AgentState.Working => Busy,
                AgentState.NeedsInput => "Precisa da sua ação",
                AgentState.Done => "Tarefa concluída",
                _ => "Ocioso"
            };
            // O Cursor pode avisar duas vezes do mesmo fim: pelo hook dele e pelo do Claude Code, que ele também roda.
            bool again = state == AgentState.Done && _hook.TryGetValue(e.AgentId, out var before) && before.state == state
                && (DateTime.Now - before.at).TotalSeconds < 3;
            _hook[e.AgentId] = (state.Value, msg, DateTime.Now);
            if (state == AgentState.Working) Sessions.FirstOrDefault(s => s.Id == e.AgentId)?.Rescan();
            st.State = state.Value; st.Message = msg; st.Note = NoteFor(e.AgentId, state.Value, true); st.Updated = DateTime.Now;
            // O hook pode chegar logo depois de a sessão já ter gerado o mesmo aviso.
            bool notified = _passive.Remove(e.AgentId, out var seen) && seen.state == state && (DateTime.Now - seen.at).TotalSeconds < 15;
            if (!notified && !again) Notify(st.Id, st.Name, state.Value, msg);
            if (state != AgentState.Working) st.Progress = null;
        }
        if (e.Progress != null) st.Progress = Math.Clamp(e.Progress.Value, 0, 100);
        if (e.UsageSession != null || e.UsageWeekly != null) ApplyUsage(st, e);
        Changed?.Invoke();
    }

    static AgentState? ParseState(string? s) => s?.ToLowerInvariant() switch
    {
        "working" or "busy" => AgentState.Working,
        "needs_input" or "input" or "attention" => AgentState.NeedsInput,
        "done" or "finished" or "complete" => AgentState.Done,
        "idle" => AgentState.Idle,
        _ => null
    };

    void ApplyUsage(AgentStatus st, AgentEvent e)
    {
        double? old = st.UsageSession;
        if (e.UsageSession != null) st.UsageSession = Math.Clamp(e.UsageSession.Value, 0, 100);
        if (e.UsageWeekly != null) st.UsageWeekly = Math.Clamp(e.UsageWeekly.Value, 0, 100);
        _alerts.TryGetValue(st.Id, out var al);
        void Tell(string title, string text, bool important) => Hub.Notify(st.Name, title, text, important, banner: Hub.Room(Environment.TickCount64, agents: true));
        foreach (var (label, v) in new[] { ("sessão", st.UsageSession), ("semanal", st.UsageWeekly) })
        {
            if (v == null) continue;
            if (v >= 95 && !al.w95) { al.w95 = true; Tell($"Limite {label} quase esgotado", $"{v:0}% utilizado.", true); }
            else if (v >= 80 && !al.w80) { al.w80 = true; Tell($"Limite {label} próximo", $"{v:0}% utilizado.", false); }
        }
        if (old != null && st.UsageSession != null && old - st.UsageSession > 30)
        {
            al = (false, false);
            Tell("Limite de sessão renovado", $"Uso voltou para {st.UsageSession:0}%.", false);
        }
        _alerts[st.Id] = al;
    }
}
