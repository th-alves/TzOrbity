using Windows.Media.SpeechRecognition;

namespace TzOrbity;

/// <summary>Um pedido e a resposta, na conversa da ilha. Só na memória.</summary>
public sealed class OrbTurn(string you)
{
    /// <summary>O que a pessoa escreveu ou disse; vazio quando o Orb falou primeiro.</summary>
    public string You { get; } = you;
    public string Title { get; internal set; } = "";
    public string Text { get; internal set; } = "";
    /// <summary>Uma mensagem saiu mesmo.</summary>
    public bool Sent { get; internal set; }
    internal long At = Environment.TickCount64;
    /// <summary>O que a IA respondeu a esta fala; null quando ela não passou pela IA.</summary>
    internal string? Answer;
    /// <summary>Qual IA respondeu (<see cref="OrbAi.Slot"/>): o histórico não passa de uma para outra.</summary>
    internal string? From;
    /// <summary>O texto na tela foi escrito por uma IA: a conversa oferece avisar sobre ele.</summary>
    public bool Generated { get; internal set; }
}

/// <summary>O que o Orb está fazendo, para o rosto e a aura da ilha.</summary>
public enum OrbMood { None, Waking, Waiting, Hearing, Thinking, Working, Answering }

/// <summary>Uma mensagem a que falta algo: o nome, o texto, escolher entre os <paramref name="Options"/> ou o sim da pessoa.</summary>
/// <param name="FromAi">O texto foi escrito por uma IA, e a pessoa ainda não o viu inteiro.</param>
/// <param name="Ask">Começou numa fala sem o chamado: no fim, só sai se a pessoa confirmar.</param>
/// <param name="Confirm">Está completa, mas só sai com um clique ou um "envia".</param>
/// <param name="Exact">O nome escolhido numa lista: sem ele, o envio perguntaria "qual deles?" de novo.</param>
/// <param name="Spoken">Pedida por voz: a mensagem aparece no balão, e some dali sem sair se ninguém responder.</param>
/// <param name="Again">Já perguntou de novo uma vez, por não entender a resposta.</param>
/// <param name="More">Um aviso a mais, embaixo da pergunta.</param>
/// <param name="Edited">A pessoa está corrigindo o texto à mão: vale o que ela escrever.</param>
public sealed record OrbPending(string Who, string Text, IReadOnlyList<string> Options, bool Formal = false, bool FromAi = false, bool Ask = false, bool Confirm = false,
    string? Exact = null, bool Spoken = false, bool Again = false, string More = "", bool Edited = false);

/// <summary>A mensagem no balão, no desenho do WhatsApp: esperando o sim, a caminho ou enviada.</summary>
internal sealed record OrbLetter(string Who, string Text, ReplyStage Stage, string Note);

/// <summary>
/// "E aí, Orb": ouve uma lista fechada de frases (<see cref="OrbGrammar"/>) com o reconhecimento de fala do Windows,
/// no próprio PC. Ouve de dois jeitos: por um instante, quando o usuário aperta o atalho ou o microfone, ou sempre,
/// se ele ligar (<see cref="AppSettings.OrbAlways"/>); nesse caso só reage ao chamado.
/// <para>Com uma IA ligada (<see cref="OrbAi"/>), o que a lista não entende depois do chamado (ou de uma resposta) vai para ela: uma fala
/// por chamado, nunca a conversa em volta.</para>
/// </summary>
public sealed class OrbService
{
    sealed class Recognition(SpeechRecognizer recognizer, CancellationToken token)
    {
        public SpeechRecognizer Recognizer { get; } = recognizer;
        public CancellationToken Token { get; } = token;
        public SpeechContinuousRecognitionSession? Session;
        /// <summary>Desliga os avisos da sessão. Sem isso o Windows segura o aviso, que segura a sessão: 8 MB presos a cada troca.</summary>
        public Action? Detach;
    }

    /// <summary>
    /// Quanto o Orb espera a pessoa começar a falar depois do chamado. Sem pressa: quem pensa no que vai pedir não é
    /// cortado. Depois que ela começa, quem encerra é o silêncio (<see cref="SpeechGate"/>). O harness encurta.
    /// </summary>
    internal static TimeSpan FirstWait = TimeSpan.FromSeconds(30);
    /// <summary>E quanto fica atendendo quando não há resposta para ler.</summary>
    static readonly TimeSpan NextWait = TimeSpan.FromSeconds(7);
    /// <summary>
    /// A escuta breve: depois de uma resposta, para emendar outro pedido, ou depois de um chamado incerto. Fecha calada se
    /// ninguém falar, e grava no máximo isto (ms): uma TV ligada não pode render um minuto de gravação.
    /// </summary>
    internal static TimeSpan BriefWait = TimeSpan.FromSeconds(8);
    const int BriefLongest = 20_000;
    /// <summary>Tetos do que tem fim próprio (IA, ajuste contínuo): atender nunca fica sem prazo.</summary>
    static readonly TimeSpan AskLimit = TimeSpan.FromSeconds(45), GlideLimit = TimeSpan.FromSeconds(20);
    /// <summary>
    /// Prazo do Windows para preparar as frases e abrir o microfone: sem ele, uma chamada que nunca volta travava a escuta.
    /// Folgado de propósito: são 0,4 s, mas já levou 9 s com outro programa usando a fala do Windows.
    /// </summary>
    static readonly TimeSpan OpenLimit = TimeSpan.FromSeconds(25), LoadLimit = TimeSpan.FromSeconds(60);
    /// <summary>A escuta caiu: tenta logo, e vai espaçando.</summary>
    static readonly int[] RetrySeconds = { 1, 3, 10, 30 };
    int _logged;        // o último erro que entrou no Diagnóstico; 0 = a escuta voltou

    readonly CaptureRequests _requests = new();
    readonly DispatcherTimer _awakeT = new(), _retryT = new(), _watchT = new() { Interval = TimeSpan.FromMilliseconds(200) };
    readonly DispatcherTimer _glideT = new() { Interval = TimeSpan.FromMilliseconds(400) };
    /// <summary>O último ajuste de nível (é dele que "mais" fala) e o que está andando sozinho agora.</summary>
    OrbCommand? _last, _glide;
    volatile Recognition? _recognition;
    OrbGrammar? _grammar;
    string _grammarOf = "";
    bool _attached, _asleep;
    /// <summary>Apertaram para falar e o microfone ainda não abriu: o prazo do pedido começa quando abrir.</summary>
    bool _opening;
    int _tries, _unsure;

    public bool Listening { get; private set; }
    /// <summary>Atendendo sem o reconhecimento do Windows, que não tem o português: quem ouve é a fala livre.</summary>
    public bool Unaided { get; private set; }
    public bool Requested => _requests.Wanted;
    /// <summary>Atendendo: aceita um pedido sem o chamado na frente.</summary>
    public bool Awake { get; private set; }
    /// <summary>O Windows ainda está carregando o reconhecimento de voz (na primeira vez são uns 10 s).</summary>
    public bool Preparing { get; private set; }
    /// <summary>O Windows está baixando o pacote de fala pedido em <see cref="InstallLanguageAsync"/>.</summary>
    public bool Installing { get; private set; }
    /// <summary>A última frase entendida e a resposta dada a ela.</summary>
    public string Heard
    {
        get => _heard;
        private set
        {
            _heard = value;
            if (value.Length == 0) return;
            // A mesma fala passa por aqui de novo quando a IA só ouviu melhor uma frase da lista.
            if (_turns.Count > 0 && _turns[^1] is { Title.Length: 0 } or { Title: "Pensando" }) _turns.RemoveAt(_turns.Count - 1);
            AddTurn(value);
        }
    }
    string _heard = "";
    /// <summary>Quando o último pedido foi um timer; nulo = foi outra coisa.</summary>
    long? _timed;
    public (string Title, string Text) Reply { get; private set; } = ("", "");
    public string? Error { get; private set; }
    public SpeechFix Fix { get; private set; }
    public event Action? Changed;
    /// <summary>Quem executa o pedido. O harness troca por um que só responde.</summary>
    internal Func<OrbCommand, Task<(string Title, string Text)>> Execute = OrbActions.RunAsync;
    /// <summary>A IA; o runner troca por uma que responde de mentira.</summary>
    internal Func<OrbAi> Ai = () => Svc.OrbAi;
    /// <summary>Quem transforma a fala em texto pela internet, se a pessoa aceitou.</summary>
    internal Func<OnlineEar> Online;
    /// <summary>O ouvido que roda no PC. Quando existe, é ele quem ouve o chamado e os pedidos, no lugar do Windows.</summary>
    internal readonly LocalEar Own = new();
    /// <summary>Quem ouve de novo, pela internet, o que o ouvido próprio não entendeu (ver <see cref="BetterAsync"/>).</summary>
    internal Func<OnlineEar> Beyond = () => Svc.OnlineEar;
    /// <summary>Entende o chamado e a fala livre sem internet: não precisa de lição.</summary>
    public bool Alone => Own.Ready || LocalEar.Here && !Own.Failed;
    /// <summary>Há quem transcreva fala livre: o serviço da Microsoft ou a IA.</summary>
    bool Transcribes => Online().Ready || Ai().Ready;
    /// <summary>E devolve o texto, o que um nome ou uma mensagem ditada precisam.</summary>
    bool Dictates => Online().Ready || Ai() is { Ready: true, Hears: true };
    /// <summary>Reconhece o chamado na voz do usuário, depois da lição.</summary>
    internal readonly CallEar Ear = new();
    /// <summary>Uma fala está com a IA.</summary>
    public bool Thinking => _ask != null;
    public OrbService()
    {
        Online = () => Own.Ready ? Own : Svc.OnlineEar;
        Own.Called = OnOwnCall;
        Own.Lost = lost => CaptureRequests.Notify(() => OnMic(lost));
        Own.Drafted = text => CaptureRequests.Notify(() => OnDraft(text));
        _idleT.Tick += (_, _) => Unload();
        Voicing.Starting = VoiceStarts;
        Voicing.Ended = VoiceEnds;
        Own.Scored = OnScore;
        if (!Settings.Ephemeral) Own.Playing = SpeakerSound.Playing;
        Own.Refused = (score, playing) => { if (!Settings.Ephemeral) Log.Write($"orb: chamado recusado (nota {score:0.0}, {(playing ? "com som no PC" : "no meio de uma fala")})"); };
        Own.Matched = (gap, same) => { if (!Settings.Ephemeral) Log.Write($"orb: segunda passada, distância {gap:0.0}: {(same ? "vale" : gap >= LocalEar.IsLike ? "pergunta" : "longe")}"); };
        _earT.Tick += (_, _) => EarTick();
        // A pergunta venceu: a tela larga o "O que escrever para…" e os nomes.
        _pendingT.Tick += (_, _) => { if (Awake && _pending is { Confirm: true, Spoken: true } late) Unsent(late); else { Pending = null; Changed?.Invoke(); } };
        _awakeT.Tick += (_, _) => Turn();
        Ear.Called = OnCalled;
        Ear.Stepped = OnLesson;
        _retryT.Tick += (_, _) => { _retryT.Stop(); Sync(); };
        _watchT.Tick += (_, _) => Watch();
        _glideT.Tick += async (_, _) => { _glideT.Stop(); await GlideAsync(); };
    }

    /// <summary>Harness (--orb-error): a página com o aviso, sem tocar no microfone.</summary>
    internal void Fixture((string Message, SpeechFix Fix) problem) { (Error, Fix) = problem; Changed?.Invoke(); }
    /// <summary>Harness (--demo): um pedido atendido de mentira, sem microfone.</summary>
    internal void Fixture(string heard, string title, string text, bool sent = false, bool generated = false)
    {
        Heard = heard; Reply = (title, text);
        if (heard.Length > 0) (_turns[^1].Title, _turns[^1].Text, _turns[^1].Sent, _turns[^1].Generated) = (title, text, sent, generated);
        Listening = Awake = true; _ = _requests.Request(true);
    }
    /// <summary>Harness (--orb-topic): a página sem conversa.</summary>
    internal void FixtureAttentive() { Awake = true; OpenEar(); _earT.Stop(); }
    internal void FixtureTopics() => _turns.Clear();
    /// <summary>Harness: a pergunta de quem é, com nomes de mentira.</summary>
    internal void Fixture(OrbPending? pending) => Pending = pending;
    /// <summary>Harness: a mensagem a caminho ou enviada, de mentira.</summary>
    internal void Fixture(OrbLetter? letter, string title) => (_letter, _letterOf) = (letter, title);
    /// <summary>Harness (--orb-error preparando).</summary>
    internal void FixturePreparing() { Heard = ""; Reply = ("", ""); Listening = false; Preparing = Awake = true; _ = _requests.Request(true); }

    // ---------------- A conversa (thread da ilha) ----------------

    const int MaxTurns = 20;
    readonly List<OrbTurn> _turns = new();
    public IReadOnlyList<OrbTurn> Turns => _turns;
    /// <summary>O que falta para mandar uma mensagem; a próxima frase responde.</summary>
    public OrbPending? Pending
    {
        // O prazo é conferido na leitura também: o relógio da interface pode atrasar (PC suspenso).
        get => _pending != null && Environment.TickCount64 - _askedAt < PendingLife.TotalMilliseconds ? _pending : null;
        private set
        {
            _pending = value;
            _askedAt = Environment.TickCount64;
            _pendingT.Stop();
            if (value == null) return;
            _pendingT.Interval = PendingLife;
            _pendingT.Start();
        }
    }
    OrbPending? _pending;
    long _askedAt;
    readonly DispatcherTimer _pendingT = new();
    /// <summary>
    /// Quanto uma pergunta espera a resposta: esquecida, uma frase dita horas depois seria mandada como mensagem. O runner encurta.
    /// </summary>
    internal static TimeSpan PendingLife = TimeSpan.FromMinutes(2);
    CancellationTokenSource? _send;
    /// <summary>Uma mensagem está a caminho do WhatsApp, e ainda dá para tentar cancelar.</summary>
    public bool Sending => _send is { IsCancellationRequested: false };
    public bool Busy => Thinking || _send != null;
    /// <summary>
    /// Quanto uma mensagem curta escrita pela IA, num pedido digitado, espera antes de sair. A pedida por voz espera o sim. O runner zera.
    /// </summary>
    internal static TimeSpan Grace = TimeSpan.FromSeconds(5);
    /// <summary>O WhatsApp encerrado pode levar quase um minuto para abrir.</summary>
    static readonly TimeSpan SendLimit = TimeSpan.FromSeconds(100);

    /// <summary>
    /// O que já foi dito à IA há pouco, para ela entender a continuação. Só o que passou por ela, e das ações apenas que
    /// foram feitas: nomes do WhatsApp e respostas da ilha não vão. E só à mesma IA que respondeu.
    /// </summary>
    List<(string, string)> Recent(string? to) => _turns.Where(t => t.Answer != null && t.From == to && t.You.Length > 0 && Environment.TickCount64 - t.At < 3 * 60_000)
        .TakeLast(3).Select(t => (t.You, t.Answer!)).ToList();

    static string? AiNow() => OrbAi.Provider is { } p ? OrbAi.Slot(p) : null;

    OrbTurn AddTurn(string you)
    {
        var turn = new OrbTurn(you);
        _turns.Add(turn);
        if (_turns.Count > MaxTurns) _turns.RemoveAt(0);
        return turn;
    }

    /// <summary>Apaga a conversa e o que estava pela metade.</summary>
    public void NewChat()
    {
        if (Busy) Cancel();
        _turns.Clear();
        Pending = null;
        if (!Awake) { Heard = ""; Reply = ("", ""); }
        Changed?.Invoke();
    }

    /// <summary>A conversa de antes não volta à tela depois de um tempo parada.</summary>
    public void Expire()
    {
        if (!Busy && _turns.Count > 0 && Environment.TickCount64 - _turns[^1].At > 10 * 60_000) { _turns.Clear(); Pending = null; }
    }

    /// <summary>Desiste do que está em andamento. Uma mensagem que já saiu não volta.</summary>
    public void Cancel()
    {
        bool asking = Thinking;
        Abort();
        Pending = null;
        if (asking && _send == null) Say("Cancelado", "");
        else Changed?.Invoke();
    }

    /// <summary>Um pedido escrito na ilha. Não abre o microfone.</summary>
    public async Task WriteAsync(string text)
    {
        text = text.Trim();
        if (text.Length == 0 || Busy) return;
        if (Awake || Teaching)
        {
            var kept = Pending;      // "pode enviar" também pode ser escrito
            Rest();
            Pending = kept;
        }
        StopGlide();
        Disarm();
        Unanswer();
        Heard = text;
        var offer = Pending == null ? _offer : null;
        _offer = null;
        try
        {
            if (offer != null && OrbGrammar.Plain(text) is "nao" or "nao era isso") { Say("Orb", "Tudo bem. Escreva de outro jeito."); return; }
            if (offer != null && Accepts(text)) { await DoAsync(offer); return; }
            if (await FollowAsync(text, true)) return;
            if (ReadMessage(text, Ai().Ready) is { } message) { await MessageAsync(message, true); return; }
            if (OrbGrammar.Farewell(text)) { Say(OrbGrammar.Goodbye(text), ""); return; }
            if ((_grammar ??= Build()).Understand(text) is { } all) { await (all.Count == 1 ? DoAsync(all[0]) : AllAsync(all, true)); return; }
            if (Ai().Ready) { await AskAsync(text, null); return; }
            // "Avisa a Maria que…" é um jeito mais solto de pedir: a mensagem aparece inteira e só sai com o sim.
            if (WhatsApp.Relay(text) is { } relay) { await MessageAsync(relay, true, ask: true); return; }
            if (_grammar.Nearly(text) is { } near && OrbSense.Say(near) is { Length: > 0 } said)
            {
                _offer = near;
                Say($"Você quis dizer \"{said}\"?", "Responda \"sim\" para eu fazer, ou escreva de outro jeito.");
                return;
            }
            Say("Ainda não entendo isso", "Com uma IA ligada na página \"Orb\" das Configurações, você pede do seu jeito. Há opções grátis.");
        }
        catch (OperationCanceledException) { }      // desistiu enquanto a IA escrevia: o aviso já foi dado
        catch (Exception e) { Log.Write(e); Say("Não consegui fazer isso", ""); }
    }

    /// <summary>O que ele perguntou se era o pedido ("Você quis dizer…?"). Só um "sim" na frase seguinte o faz.</summary>
    OrbCommand? _offer;

    /// <summary>Uma frase da lista, escrita.</summary>
    async Task DoAsync(OrbCommand asked)
    {
        if (asked.Verb is OrbVerb.Wake) { Say("Orb", "Oi! O que você quer fazer?"); return; }
        if (asked.Verb is OrbVerb.Cancel or OrbVerb.Dismiss or OrbVerb.Stop or OrbVerb.Yes) { Say("Orb", "Tudo bem."); return; }
        if (OrbGrammar.Continue(asked, _last) is not { } command) { Say("Ajustar o quê?", "Escreva, por exemplo, \"diminuir o brilho\"."); return; }
        // Quem escreve não vai dizer "para": o ajuste contínuo vira um passo só.
        if (asked.Verb == OrbVerb.Glide) command = command with { By = Math.Sign(command.By) * 20 };
        if (command.Verb is OrbVerb.Brightness or OrbVerb.Contrast or OrbVerb.Volume) _last = command;
        if (command.Verb == OrbVerb.Message) { await MessageAsync(command, true); return; }
        var (title, text) = await DoAsync(() => Execute(command));
        Say(title, text);
    }

    /// <summary>
    /// A mensagem pedida, sem IA. Se depois dela vem outro pedido ("… dizendo oi e abra o Spotify") e há uma IA, é ela quem
    /// separa: senão ele iria escrito na mensagem.
    /// </summary>
    OrbCommand? ReadMessage(string text, bool ai) =>
        WhatsApp.Read(text, ai) is { } message && !(ai && (_grammar ??= Build()).Trails(text)) ? message : null;

    /// <summary>Vários pedidos da lista numa frase só, na ordem.</summary>
    async Task AllAsync(IReadOnlyList<OrbCommand> asked, bool typed)
    {
        var replies = new List<(string, string)>();
        foreach (var command in asked)
        {
            if (!typed && !Awake) return;       // desistiu no meio
            if (command.Verb is OrbVerb.Brightness or OrbVerb.Contrast or OrbVerb.Volume) _last = command;
            replies.Add(await PartAsync(command));
        }
        var (title, text) = Joined(replies);
        Say(title, text);
    }

    /// <summary>Um pedido entre vários: se falhar, os outros seguem.</summary>
    async Task<(string Title, string Text)> PartAsync(OrbCommand command)
    {
        try { return await DoAsync(() => Execute(command)); }
        catch (Exception e) { Log.Write(e); return ("Não consegui fazer uma parte", ""); }
    }

    /// <summary>Uma resposta só para vários pedidos: os títulos, e a explicação apenas do que não deu certo.</summary>
    internal static (string Title, string Text) Joined(IReadOnlyList<(string Title, string Text)> replies, string more = "")
    {
        var texts = replies.Where(r => replies.Count == 1 || r.Title.StartsWith("Não ", StringComparison.Ordinal)).Select(r => r.Text).Append(more);
        return (string.Join(" · ", replies.Select(r => r.Title).Where(t => t.Length > 0).Distinct()), string.Join(" ", texts.Where(t => t.Length > 0)));
    }

    bool _doing;
    /// <summary>Executa sem que a ilha pense que o Orb já terminou.</summary>
    async Task<(string Title, string Text)> DoAsync(Func<Task<(string, string)>> what)
    {
        _doing = true;
        try { return await what(); }
        finally { _doing = false; }
    }

    /// <summary>A frase responde ao que faltava numa mensagem? Então a completa.</summary>
    async Task<bool> FollowAsync(string text, bool typed)
    {
        if (Pending is not { } p) return false;
        Pending = null;
        if (p.Confirm)
        {
            var answer = OrbGrammar.Answer(text);
            var asked = (_grammar ??= Build()).Resolve(text)?.Command;
            if (answer == OrbConsent.No || asked is { Verb: OrbVerb.Cancel or OrbVerb.Dismiss }) { Say("Envio cancelado", "Nada foi enviado."); return true; }
            if (answer == OrbConsent.Yes && (typed || !_noisy || OrbGrammar.Sends(text))) { await SendAsync(p, typed); return true; }
            // Corrigir: dita de novo, para a mesma pessoa.
            if (answer == OrbConsent.Fix) { await MessageAsync(new(OrbVerb.Message, Arg: p.Who, Formal: p.Formal), typed, p.Exact); return true; }
            if (typed || answer == OrbConsent.None && asked is { Verb: not (OrbVerb.Message or OrbVerb.Wake or OrbVerb.Yes) }) return false;       // pediu outra coisa: a mensagem não sai
            if (p.Again) { Unsent(p); return true; }
            Pending = p with { Again = asked?.Verb != OrbVerb.Wake };
            AskToSend();
            return true;
        }
        if (p.Edited)
        {
            if ((_grammar ??= Build()).Resolve(text) is { Command.Verb: OrbVerb.Cancel or OrbVerb.Dismiss }) return false;
            await MessageAsync(new(OrbVerb.Message, Arg: p.Who, Text: text, Formal: p.Formal), typed, p.Exact);
            return true;
        }
        bool known = (_grammar ??= Build()).Resolve(text) is { } hit && (hit.Command.Verb is OrbVerb.Cancel or OrbVerb.Dismiss || p.Text.Length > 0 || p.Who.Length == 0);
        if (known || WhatsApp.Read(text, false) != null) return false;       // desistiu ou pediu outra coisa
        if (p.Options.Count > 0 && Option(p.Options, text, typed) is >= 0 and var i) await MessageAsync(new(OrbVerb.Message, Arg: p.Who, Text: p.Text, Formal: p.Formal), typed, p.Options[i], p.FromAi, p.Ask && !typed);
        else if (p.Who.Length == 0 || p.Options.Count > 0) await MessageAsync(new(OrbVerb.Message, Arg: text, Text: p.Text, Formal: p.Formal), typed, null, p.FromAi, p.Ask && !typed);
        else
        {
            var written = await ComposeAsync(p, text);
            await MessageAsync(written, typed, p.Exact, written.Text != text, p.Ask && !typed);
        }
        return true;
    }

    /// <summary>Qual dos nomes na tela foi respondido. Escrito, vale a grafia; falado, só se um único soa assim.</summary>
    internal static int Option(IReadOnlyList<string> rows, string text, bool typed) =>
        typed ? WhatsAppSearch.Choose(rows, text) : WhatsAppSearch.Decide(new[] { rows }, WhatsApp.Clean(text)).One is { } one ? rows.ToList().IndexOf(one) : -1;

    static bool Agrees(string text) => OrbGrammar.Plain(text) is "sim" or "envia" or "envie" or "enviar" or "pode enviar" or "pode mandar" or "manda" or "mande" or "mandar"
        or "pode" or "confirma" or "confirmo" or "confirmar" or "ok" or "isso";

    /// <summary>O sim a "Você quis dizer…?".</summary>
    static bool Accepts(string text) => Agrees(text) || OrbGrammar.Plain(text) is "isso mesmo" or "isso ai" or "era isso" or "e isso" or "sim isso" or "pode ser" or "faz" or "faca" or "sim por favor" or "sim pode" or "claro";

    /// <summary>O clique em "Enviar" na mensagem que esperava o sim da pessoa.</summary>
    public async Task ConfirmAsync()
    {
        if (_send != null || Pending is not { Confirm: true } p) return;
        Settle();
        Heard = "Enviar";
        await SendAsync(p, !Awake);
    }

    Task SendAsync(OrbPending p, bool typed) => MessageAsync(new(OrbVerb.Message, Arg: p.Who, Text: p.Text, Formal: p.Formal), typed, p.Exact, sure: true, letter: p.Spoken);

    /// <summary>Responderam com um clique: quem ouvia a resposta para.</summary>
    void Settle()
    {
        Pending = null;
        Voicing.Hush();
        CloseEar();
        Disarm();
        Unanswer();
    }

    /// <summary>"Corrigir": devolve o texto para a pessoa mexer nele na ilha; o que ela mandar dali é o que vale.</summary>
    public string? Amend()
    {
        if (_send != null || Pending is not { Confirm: true } p) return null;
        Settle();
        if (Awake) Rest();
        Pending = p with { Text = "", Confirm = false, Ask = false, Spoken = false, Edited = true, More = "" };
        Say($"O que escrever para {p.Who}?", "Corrija o texto e aperte Enter.");
        return p.Text;
    }

    /// <summary>Tinha som saindo do PC quando perguntou: um "sim" solto pode ser do vídeo.</summary>
    bool _noisy;
    /// <summary>Quanto a mensagem espera o clique, quando não dá para aceitar a resposta falada.</summary>
    static readonly TimeSpan ClickWait = TimeSpan.FromSeconds(25);

    /// <summary>
    /// A mensagem na tela e a pergunta, com o ouvido aberto para a resposta. De quem falou sem o chamado só vale o clique, ou chamar: o "sim"
    /// também seria da TV.
    /// </summary>
    void AskToSend()
    {
        if (Pending is not { Confirm: true } p) return;
        string title = $"Posso enviar para {WhatsApp.Short(p.Who, 40)}?";
        _noisy = Own.Ready && Own.Playing();
        if (Awake && !p.Ask) { Attend(title, p.Text); return; }
        CloseEar();
        Disarm();
        _lastWord = true;
        Say(title, p.Text);
        if (Awake) Wait(ClickWait);
    }

    /// <summary>Ninguém respondeu: a mensagem não sai, e isso é dito.</summary>
    void Unsent(OrbPending p)
    {
        Settle();
        _lastWord = true;
        Say($"Não enviei para {WhatsApp.Short(p.Who, 40)}", p.Again ? "Não entendi a resposta. Peça de novo quando quiser." : "Fiquei sem resposta. Peça de novo quando quiser.");
    }

    OrbLetter? _letter;
    string _letterOf = "";
    /// <summary>A mensagem que o balão mostra agora. Depois do sim, vale enquanto o assunto for ela.</summary>
    internal OrbLetter? Letter => Pending is { Confirm: true, Spoken: true } p
        ? new(p.Who, p.Text, ReplyStage.Confirm, (p.Again ? "Não entendi. " : "") + (p.Ask ? "Ouvi isto sem você me chamar. Foi você?" : _noisy ? "Diga \"pode enviar\" ou \"cancelar\"." : "Diga \"sim\", \"corrigir\" ou \"cancelar\".")
            + (p.More.Length > 0 ? " " + p.More : ""))
        : _letter is { } sent && Reply.Title == _letterOf && !Attentive ? sent : null;

    public void Refuse()
    {
        if (Pending is not { Confirm: true }) return;
        Settle();
        Say("Envio cancelado", "Nada foi enviado.");
    }

    /// <summary>
    /// O texto ditado para uma mensagem que já tem dono. Repetido como foi dito; se é uma lista ou um texto formal, e há uma
    /// IA, ela escreve. O nome da pessoa não vai para ela, e sem resposta vale o que foi dito.
    /// </summary>
    async Task<OrbCommand> ComposeAsync(OrbPending p, string said)
    {
        var plain = new OrbCommand(OrbVerb.Message, Arg: p.Who, Text: said, Formal: p.Formal || OrbText.WantsFormal(said));
        if (!Ai().Ready || !p.Formal && !OrbText.Shaped(said)) return plain;
        using var ask = _ask = new CancellationTokenSource(AskLimit);
        Say("Pensando", "");
        try
        {
            string about = p.Formal && !OrbText.WantsFormal(said) ? "uma mensagem formal: " + said : said;
            var answer = await Ai().AskAsync(OrbBrain.Compose(about), null, new Dictionary<string, string>(), ask.Token, true, one: true);
            ask.Token.ThrowIfCancellationRequested();
            return answer.Commands.FirstOrDefault(c => c.Verb == OrbVerb.Message && c.Text.Length > 0) is { } done
                ? plain with { Text = OrbText.Own(done.Text), Formal = plain.Formal || done.Formal } : plain;
        }
        catch (OrbAiException) { return plain; }
        catch (OperationCanceledException) when (_ask == ask) { return plain; }      // demorou demais; desistir passa adiante
        finally { if (_ask == ask) _ask = null; }
    }

    /// <summary>Um clique num dos nomes que apareceram.</summary>
    public async Task ChooseAsync(string row)
    {
        if (Busy || Pending is not { Options.Count: > 0 } p || !p.Options.Contains(row)) return;
        Pending = null;
        Unanswer();
        Heard = WhatsApp.Short(row, 40);
        await MessageAsync(new(OrbVerb.Message, Arg: p.Who, Text: p.Text, Formal: p.Formal), true, row);
    }

    /// <summary>Manda a mensagem, ou pergunta o que falta. Avisa sozinha cada passo; devolve a última resposta.</summary>
    /// <param name="ai">Quem escolheu mandar, ou escreveu o texto, foi uma IA. Um texto colado no pedido pode tê-la convencido.</param>
    /// <param name="ask">Dita sem o chamado (a TV, um áudio tocando perto): só sai se a pessoa confirmar.</param>
    /// <param name="sure">A pessoa já viu a mensagem inteira e confirmou: sai exatamente o que ela viu.</param>
    /// <param name="letter">O balão acompanha o envio.</param>
    async Task<(string Title, string Text)> MessageAsync(OrbCommand c, bool typed, string? exact = null, bool ai = false, bool ask = false, bool sure = false, bool letter = false)
    {
        (string, string) Tell(string title, string said) { Say(title, said); return (title, said); }
        c = c with { Arg = Outside.Line(c.Arg), Text = Outside.Body(c.Text, 4000) };
        string who = WhatsApp.Clean(c.Arg), text = OrbText.Listed(c.Text, OrbText.WantsList(Heard + " " + c.Text));
        // As frases da lista são minúsculas; o nome aparece na tela e fica guardado.
        if (!typed && who == who.ToLowerInvariant()) who = System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(who);
        bool formal = c.Formal || OrbText.WantsFormal(Heard);
        if (!formal) text = OrbText.Style(text);
        if (sure) text = c.Text;
        if (_send != null) return Tell("Ainda estou enviando a anterior", "Tente de novo em instantes.");
        if (who.Length == 0 || text.Length == 0)
        {
            Pending = new(who, text, Array.Empty<string>(), formal, ai || ask, ask, Exact: exact);
            var asked = who.Length == 0 ? Tell("Para quem?", (ai || ask) && text.Length > 0 ? $"\"{Seen(text)}\"" : "O nome como está no seu WhatsApp.")
                : Tell($"O que escrever para {who}?", typed || Dictates ? "" : "Escreva na ilha e aperte Enter. Para ditar o texto, ligue a fala livre nas Configurações.");
            if (!typed && !ask) Listen();        // de quem falou sem o chamado, a próxima frase também seria da TV
            return asked;
        }
        // Cortar sem avisar mandaria meia mensagem.
        if (text.Length > WhatsApp.MaxText) return Tell("Mensagem longa demais", $"Ela tem {text.Length} letras, e cabem {WhatsApp.MaxText}. Nada foi enviado.");
        // Falada, sempre pergunta: o nome ou o texto podem ter sido mal ouvidos.
        if (!typed && !sure)
        {
            Pending = new(who, text, Array.Empty<string>(), formal, Ask: ask, Confirm: true, Exact: exact, Spoken: true);
            // Com a IA no meio de vários pedidos, o ouvido só abre depois deles: abri-lo agora os cancelaria.
            if (Thinking) Say($"Posso enviar para {WhatsApp.Short(who, 40)}?", text); else AskToSend();
            IslandWindow.Instance?.ReadLetter(text);
            return Reply;
        }
        // Um pedido comprido costuma ser um texto colado, e ordens dentro dele podem ter virado esta mensagem.
        if (!sure && (ask || ai && (Heard.Length > Glance || Heard.Contains('\n') || text.Length > Glance)))
        {
            Pending = new(who, text, Array.Empty<string>(), formal, Confirm: true, Exact: exact);
            return Tell($"Enviar para {who}?", text);
        }
        // O prazo é a última garantia: sem ele, um WhatsApp travado deixaria o Orb ocupado até fechar a ilha.
        using var late = new CancellationTokenSource(SendLimit + Grace + TimeSpan.FromSeconds(20));
        using var send = _send = CancellationTokenSource.CreateLinkedTokenSource(late.Token);
        var turn = _turns.Count > 0 ? _turns[^1] : AddTurn("");
        (string Title, string Text) reply;
        try
        {
            // O prazo de quem atende conta do envio: o de antes acabaria no meio dele, e o cancelaria.
            if (Awake) Wait(SendLimit + TimeSpan.FromSeconds(25));
            if (!sure && ai && Grace > TimeSpan.Zero)
            {
                string quote = $"\"{Seen(text)}\"{(text.Contains('\n') ? "\n" : " ")}Toque no X para desistir.";
                int left = (int)Math.Ceiling(Grace.TotalSeconds);
                Say($"Enviando para {who} em {left} s", quote);
                for (var rest = Grace; rest > TimeSpan.Zero; rest -= TimeSpan.FromSeconds(1))
                {
                    if (rest < Grace) { Reply = ($"Enviando para {who} em {--left} s", quote); Changed?.Invoke(); }
                    await Task.Delay(rest < TimeSpan.FromSeconds(1) ? rest : TimeSpan.FromSeconds(1), send.Token);
                }
            }
            if (letter) (_letter, _letterOf) = (new(who, text, ReplyStage.Sending, ""), "Enviando para " + who);
            Say("Enviando para " + who, WhatsApp.Running() ? $"\"{WhatsApp.Short(text, 120)}\"" : "O WhatsApp está fechado. Vou abrir primeiro, pode levar um minuto.");
            var (found, title, said) = await WhatsApp.SendAsync(who, text, exact, send.Token);
            if (found.Pick == WhatsAppPick.Several && !send.IsCancellationRequested) Pending = new(who, text, found.Rows.Distinct().Take(8).ToList(), formal);
            turn.Sent |= found.Pick == WhatsAppPick.Sent;
            // Quem desistiu foi o relógio, e não a pessoa.
            reply = found.Pick == WhatsAppPick.Cancelled && late.IsCancellationRequested ? ("O WhatsApp não respondeu", "Nada foi enviado. Tente de novo.") : (title, said);
        }
        catch (OperationCanceledException) { reply = ("Envio cancelado", "Nada foi enviado."); }
        finally { _send = null; }
        if (Awake) Wait(NextWait);
        (_letter, _letterOf) = (letter && turn.Sent ? new OrbLetter(who, text, ReplyStage.Sent, reply.Title.Replace("Mensagem enviada", "Enviada")) : null, reply.Title);
        Say(reply.Title, reply.Text);
        if (!typed && Pending != null)
        {
            IslandWindow.Instance?.OpenPage("orb");       // os nomes para escolher estão lá
            if (!Thinking) HearChoice();                  // com a IA no meio de vários pedidos, só depois deles
        }
        return reply;
    }

    const int Glance = 160;
    /// <summary>O começo da mensagem e, se não coube, quanto ela tem: o resto não pode passar despercebido.</summary>
    static string Seen(string text) => text.Length <= Glance ? text : $"{WhatsApp.Short(text, Glance)} ({text.Length} letras)";

    /// <summary>O runner: uma mensagem pedida por voz, sem microfone.</summary>
    internal Task SpokenMessageAsync(OrbCommand c) { Heard = "mensagem"; return MessageAsync(c, false); }

    /// <summary>O Orb perguntou algo por voz: a próxima fala é a resposta. Sem quem transcreva, a pessoa escreve na ilha.</summary>
    void Listen()
    {
        if (Awake && Dictates) { OpenEar(); Changed?.Invoke(); return; }
        IslandWindow.Instance?.OpenOrb();
        if (!Awake || Transcribes) return;
        // Um nome dá para ouvir. O texto não: o microfone sai de cena para um ruído não apagar o que está sendo escrito.
        if (Pending is { Who.Length: 0 }) { _unsure = 0; OpenEar(); Sync(); Changed?.Invoke(); }
        else Rest();
    }

    /// <summary>
    /// "Qual Maria?" ou "Posso enviar?" por voz: ouve a resposta direta, como nas outras perguntas. A escuta breve de depois
    /// não vale como resposta.
    /// </summary>
    void HearChoice()
    {
        if (Pending is { Confirm: true }) { AskToSend(); return; }
        if (!Awake || Pending is not { Options.Count: > 0 } || !Dictates) return;
        OpenEar();
        Changed?.Invoke();
    }

    // ---------------- Quando ouvir (thread da ilha) ----------------

    /// <summary>Passa a seguir os ajustes e deixa a voz do Windows carregada, sem ouvir: o primeiro pedido não espera 10 s.</summary>
    public void Start()
    {
        if (_attached) return;
        _attached = true;
        Settings.ChangedKind += OnSettings;
        Svc.Contacts.Changed += Sync;
        _online = Online().Ready;
        if (Settings.Current.IsOn("orb"))
        {
            if (!LocalEar.Here) _ = PrepareAsync();
            _ = LoadAppsAsync();
        }
        Sync();
    }

    bool _asked;
    /// <summary>Sem ninguém falar com ele por este tempo, o ouvido próprio devolve a memória. Só sem "Escutar sempre".</summary>
    readonly DispatcherTimer _idleT = new() { Interval = TimeSpan.FromMinutes(15) };

    /// <summary>Uns 200 MB que ninguém está usando. O próximo pedido carrega de novo.</summary>
    internal void Unload()
    {
        _idleT.Stop();
        if (!_asked || Requested) return;
        _asked = false;
        Own.Unload();
        _online = Online().Ready;
        Changed?.Invoke();
    }

    /// <summary>O microfone não abriu, ou voltou. Sem este aviso, a ilha diria "Pode falar" sem ouvir ninguém.</summary>
    void OnMic(bool lost)
    {
        if (!lost)
        {
            if (Error == NoMic.Message) { (Error, Fix) = (null, SpeechFix.None); Changed?.Invoke(); }
            return;
        }
        if (!Own.Down || !Requested) return;
        (Error, Fix) = NoMic;
        bool waiting = Awake;
        Drop();
        if (waiting) { Heard = ""; Say("Não consegui ouvir", NoMic.Message); }
        Sync();
        Changed?.Invoke();
    }
    static readonly (string Message, SpeechFix Fix) NoMic = ("Nenhum microfone disponível. Confira se ele está conectado e liberado para os aplicativos.", SpeechFix.Microphone);

    /// <summary>O que já deu para entender, com a pessoa ainda falando: ela vê na hora se foi ouvida.</summary>
    internal void OnDraft(string text)
    {
        if (!Attentive || !Speaking || Brief) return;      // sem o chamado, pode ser a TV
        Draft = WhatsApp.Short(OrbText.Own(text), 110);
        Changed?.Invoke();
    }
    /// <summary>O que já foi entendido da fala em andamento; vazio = nada ainda.</summary>
    public string Draft { get; private set; } = "";

    /// <summary>Carrega o ouvido próprio, se esta versão o traz. Se ele não abrir, quem ouve é o Windows.</summary>
    async Task LoadOwnAsync()
    {
        _asked = true;
        if (!await Own.LoadAsync()) return;
        CaptureRequests.Notify(() =>
        {
            if (!_attached) { Own.Unload(); return; }
            _online = true;
            if (Requested && !Unaided) _ = StartAsync();
            Sync();
        });
    }

    /// <summary>Os nomes dos programas entram na lista de frases quando o Windows os devolve.</summary>
    async Task LoadAppsAsync()
    {
        try
        {
            await AppCatalog.LoadAsync().ConfigureAwait(false);
            CaptureRequests.Notify(() => { if (_attached) Sync(); });
        }
        catch (Exception e) { Log.Write(e); }
    }

    /// <summary>As frases que o ouvido próprio procura. <paramref name="known"/> é só dele: é usado fora da thread da ilha.</summary>
    void Teach(OrbGrammar known)
    {
        Own.Know(known.Words(), known.Spelled());
        // A despedida está completa, mas pode ser só o começo ("obrigado, agora abre o Spotify"). Numa mensagem ditada ela é texto.
        Own.Patience = text => Own.Confirming && OrbGrammar.Answer(text) != OrbConsent.None ? 900 : !Own.Dictating && OrbGrammar.Farewell(text) ? 900 : known.Patience(text);
        Own.Shuts = said => known.Quits(said) is { Length: > 0 };
        Own.Least = said => known.Quits(said) is { } name ? Shuts(name) : LocalEar.IsSame;
        // O nome mais curto que o Orb entende: é ele que aparece na conversa.
        var asks = new System.Collections.Concurrent.ConcurrentDictionary<string, string>();
        string Ask(string app) => asks.GetOrAdd(app, a => OrbGrammar.AppNames(a).Select(n => "fecha o " + n).Where(p => known.Quits(p) == a).OrderBy(p => p.Length).FirstOrDefault() ?? "");
        Own.Closing = bare => OrbGrammar.Closing(Opened(), bare).Select(w => (w.Key, Ask: Ask(w.Value))).Where(w => w.Ask.Length > 0).ToDictionary(w => w.Key, w => w.Ask);
        Own.Writes = text => WhatsApp.Read(text, false) is { Text.Length: > 0 } || WhatsApp.Relay(text) != null;
        Own.Makes = text => OrbGrammar.Plain(text) is "sim" or "nao" || OrbGrammar.Farewell(text) || known.Heard(text) != null || known.Understand(text) is { Count: > 0 };
    }

    bool _online;
    void OnSettings(SettingsChange kind)
    {
        // Ligaram ou desligaram a fala livre: a escuta que dependia dela recomeça.
        if (Online().Ready is var online && online != _online)
        {
            _online = online;
            if (online && Fix == SpeechFix.InstallLanguage) (Error, Fix) = (null, SpeechFix.None);
            if (!online) Online().Close();
            if (!online && Unaided) { _ = StartAsync(); return; }
        }
        Sync();
    }

    /// <summary>PC bloqueado ou suspenso: ninguém está na frente da ilha para pedir nada.</summary>
    public void Sleep(bool asleep)
    {
        _asleep = asleep;
        bool asked = asleep && Pending != null;
        if (asleep) { Drop(); Pending = null; }
        Sync();
        if (asked) Changed?.Invoke();
    }

    /// <summary>Larga o que estava fazendo, sem mexer no microfone.</summary>
    void Drop()
    {
        Voicing.Hush();
        StopGlide();
        Abort();
        _awakeT.Stop();
        CloseEar();
        Awake = _opening = _leaving = _wary = false;
        _unsure = 0;
        _guess = null;
        Own.Choosing = false;
        if (_pending is { Confirm: true, Spoken: true }) Pending = null;       // saiu da tela: um "sim" de depois não a manda
        if (Teaching) { Teaching = false; Ear.EndLesson(); _awakeT.Stop(); _teachT.Stop(); }
    }

    // ---------------- A voz do usuário (thread da ilha) ----------------

    /// <summary>A lição está em andamento: a ilha pede o chamado algumas vezes.</summary>
    public bool Teaching { get; private set; }
    /// <summary>Já aprendeu a voz de quem usa.</summary>
    public bool Knows => Ear.Knows;
    /// <summary>Há uma voz guardada que não serve: as gravações da lição saíram diferentes demais.</summary>
    public bool Muddled => Ear.Kept && !Ear.Knows;
    readonly DispatcherTimer _teachT = new() { Interval = TimeSpan.FromMilliseconds(50) };
    static readonly TimeSpan LessonWait = TimeSpan.FromSeconds(20);

    /// <summary>Começa a lição, ou desiste dela.</summary>
    public void Teach()
    {
        if (!Settings.Current.IsOn("orb") || _requests.Closed) return;
        if (Teaching) { StopTeaching("", ""); return; }
        Drop();
        Unanswer();
        Pending = null;
        Heard = "";
        Teaching = true;
        _understood = 0;
        Ear.Teach();
        Log.Write("orb: lição da voz começou (os chamados esperam ela acabar)");
        if (!_teachTicks) { _teachTicks = true; _teachT.Tick += (_, _) => TeachTick(); }
        _teachT.Start();
        Sync();
        Ask("");
    }
    bool _teachTicks, _teachSpoke;
    int _understood;        // quantos chamados da lição o próprio Windows entendeu

    void TeachTick()
    {
        Voice = Ear.Loud;
        bool spoke = Ear.Progress.Speaking;
        if (spoke == _teachSpoke) return;
        _teachSpoke = spoke;
        if (spoke) Wait(LessonWait);
        Changed?.Invoke();
    }

    /// <summary>O que dizer agora. <paramref name="why"/>: por que a última não valeu.</summary>
    void Ask(string why)
    {
        var (kept, told, _) = Ear.Progress;
        Reply = kept < CallLesson.Calls
            ? ($"Diga \"{OrbText.Lesson}\"", why.Length > 0 ? why : $"{kept + 1} de {CallLesson.Calls}. " + (kept == 0 ? "Do seu jeito, como quando você me chama." : kept == 3 ? "Agora um pouco mais longe, ou mais baixo." : "De novo."))
            : ($"Agora diga: \"{CallLesson.Others[Math.Min(told, CallLesson.Others.Length - 1)]}\"", why.Length > 0 ? why : $"{told + 1} de {CallLesson.Others.Length}. Para eu não confundir com o chamado.");
        Wait(LessonWait);
        Changed?.Invoke();
        Hub.Preview(new InboxItem { Source = "Orb", Title = Reply.Title, Text = Reply.Text, Action = "orb" });
    }

    /// <summary>Um passo da lição valeu: os olhos comemoram.</summary>
    public event Action<bool>? Taught;

    internal void OnLesson(LessonStep step)
    {
        if (!Teaching) return;
        if (step == LessonStep.Done)
        {
            var profile = Ear.EndLesson();
            if (profile is not { Steady: true })
            {
                Log.Write($"orb: a lição não serviu: gravações diferentes demais (o Windows entendeu {_understood} chamados)");
                // A lição é uma ajuda a mais. Quem o Windows já entende não precisa dela, e insistir só cansaria.
                if (_understood >= CallLesson.Calls / 2)
                {
                    StopTeaching("Já entendo o seu chamado", Settings.Current.OrbAlways ? $"Não precisa me ensinar. Diga \"{OrbText.Call}\" e faça o pedido." : "Não precisa me ensinar. Ligue \"Escutar sempre\" para eu ouvir o chamado.");
                    return;
                }
                StopTeaching("Não consegui aprender a sua voz", "Havia barulho, ou o microfone está fraco. Tente mais perto do microfone, com a sala quieta. Enquanto isso, atendo ao chamado normalmente.");
                return;
            }
            Ear.Profile = profile;
            Ear.Save();
            Log.Write($"orb: voz ensinada (sozinha até {profile?.Strict:0.00}, com o Windows até {profile?.Loose:0.00})");
            StopTeaching("Pronto, já conheço o seu chamado", Settings.Current.OrbAlways ? $"Diga \"{OrbText.Lesson}\" e faça o pedido." : "Ligue \"Escutar sempre\" para eu ouvir o chamado.");
            Taught?.Invoke(true);
            return;
        }
        if (step == LessonStep.Kept) Taught?.Invoke(false);
        Ask(step switch
        {
            LessonStep.Short => "Foi curtinho. Diga a frase inteira.",
            LessonStep.Long => $"Foi comprido. Só \"{OrbText.Lesson}\", com uma pausa depois.",
            LessonStep.Odd => "Essa saiu bem diferente das outras. Mais uma vez?",
            LessonStep.Call => "Esse foi o chamado. Agora preciso desta outra frase.",
            _ => ""
        });
    }

    void StopTeaching(string title, string text)
    {
        Teaching = false;
        Ear.EndLesson();
        _teachT.Stop();
        _awakeT.Stop();
        Voice = 0;
        Reply = (title, text);
        Answered();
        Sync();
        Changed?.Invoke();
        if (title.Length > 0) Hub.Preview(new InboxItem { Source = "Orb", Title = title, Text = text, Action = "orb" });
    }

    /// <summary>Esquece a voz: volta a valer só o que o Windows reconhece.</summary>
    public void Unteach()
    {
        Ear.Profile = null;
        Ear.Save();
        SyncWatch();
        Changed?.Invoke();
    }

    long _calledAt = -60_000;
    float[]? _maybe;        // o chamado que abriu esta conversa: se ela der certo, vira mais um molde

    /// <summary>A voz bateu com a aprendida.</summary>
    internal void OnCalled(double far)
    {
        if (Teaching || !Requested || Awake && !Answering) { Ear.Clear(); return; }
        Log.Write($"orb: chamado pela voz ({far:0.00})");
        Greet("Pode falar");
    }

    /// <summary>O ouvido próprio reconheceu o chamado.</summary>
    internal void OnOwnCall(double score)
    {
        bool cut = Voicing.Aloud;
        if (cut) Voicing.Hush();
        if (Teaching || !Requested || Awake && !Answering && !cut) return;
        bool sure = score >= LocalEar.IsSure;
        Log.Write($"orb: chamado (nota {score:0.0}{(sure ? "" : ", incerto")}, {Own.CallMs} ms)");
        Woken(sure);
    }

    internal void Woken(bool sure)
    {
        if (sure) { Greet("Pode falar"); return; }
        Greet("Me chamou?", true);
        _wary = true;
    }

    /// <summary>
    /// A conversa abriu num chamado incerto: o pedido vira pergunta, e só um "sim" ou a repetição o faz. Pode ter sido a sala.
    /// </summary>
    /// <summary>
    /// "Fecha o jato" com o ChatGPT aberto é o ChatGPT: estar aberto já diz muito, e basta um som parecido. Fechado, ou sem nome, pergunta.
    /// </summary>
    internal static Func<string, bool> IsOpen = name => name.Length > 0 && AppCatalog.Find(AppCatalog.LoadAsync().GetAwaiter().GetResult(), name) is { } app && AppWindows.All().Any(w => AppWindows.Belongs(w, app));

    /// <summary>Os programas com janela aberta. Só para reconhecer o nome aqui no PC: nunca vai para a IA nem para o registro.</summary>
    internal static Func<IReadOnlyList<string>> Opened = () =>
    {
        try
        {
            var windows = AppWindows.All();
            return AppCatalog.LoadAsync().GetAwaiter().GetResult().Where(a => windows.Any(w => AppWindows.Belongs(w, a))).Select(a => a.Name).Distinct().ToList();
        }
        catch (Exception e) { Log.Write(e); return []; }
    };

    /// <summary>"Esse aplicativo" é o da frente na hora do pedido: até o "sim", outro pode ter tomado o lugar.</summary>
    static (OrbCommand Command, string Said) Aimed(OrbCommand c) =>
        c is { Verb: OrbVerb.Quit, Arg: "", Text: "" } && AppWindows.Front() is { } front ? (c with { Text = front.Handle.ToInt64().ToString() }, "fechar " + WhatsApp.Short(front.Name, 40)) : (c, OrbSense.Say(c));

    static double Shuts(string name)
    {
        try
        {
            if (IsOpen(name)) return -6;
        }
        catch (Exception e) { Log.Write(e); }
        return double.PositiveInfinity;
    }

    /// <param name="unsure">Dito sem o chamado: fechar a janela da frente ("fecha o aplicativo") pode ter sido para outra pessoa.</param>
    bool Doubted(IReadOnlyList<OrbCommand> asked, bool unsure)
    {
        if (!_wary && !(unsure && asked.Any(c => c is { Verb: OrbVerb.Quit, Arg: "" })) || asked.All(c => c.Verb is OrbVerb.Wake or OrbVerb.Yes or OrbVerb.Cancel or OrbVerb.Dismiss or OrbVerb.Stop)) return false;
        var (one, said) = asked.Count == 1 ? Aimed(asked[0]) : (asked[0], "");
        _ask = null;
        _wary = false;
        _offer = said.Length > 0 ? one : null;
        Heard = "";
        if (said.Length > 0) Attend($"Foi \"{said}\"?", "Diga \"sim\" ou repita o pedido."); else Attend("Me chamou?", "Repita o pedido.");
        return true;
    }

    long _scoresAt = Environment.TickCount64;
    int _scores;
    double _topScore = double.NegativeInfinity;
    /// <summary>Quantas falas foram conferidas e a mais parecida com o chamado, a cada 5 minutos: sem as palavras.</summary>
    void OnScore(double score, int ms) => CaptureRequests.Notify(() =>
    {
        if (score < LocalEar.IsCall) (_scores, _topScore) = (_scores + 1, Math.Max(_topScore, score));
        if (score is < LocalEar.IsCall and > LocalEar.IsNear - 2) Log.Write($"orb: quase um chamado (nota {score:0.0}, {ms} ms)");
        if (Environment.TickCount64 - _scoresAt < 300_000 || _scores == 0) return;
        Log.Write($"orb: {_scores} falas conferidas sem chamado, a mais parecida com nota {_topScore:0.0}");
        (_scoresAt, _scores, _topScore) = (Environment.TickCount64, 0, double.NegativeInfinity);
    });

    /// <summary>Chamou de novo com "Para quem?" no ar: pode ser outro pedido, e a lista de nomes não o ouviria.</summary>
    void DropWho()
    {
        if (Pending is not { Who.Length: 0, Confirm: false } || Transcribes) return;
        Pending = null;
        Sync();
    }

    void Greet(string title, bool brief = false)
    {
        _calledAt = Environment.TickCount64;
        _unsure = 0;
        _guess = null;
        _wary = false;
        DropWho();
        var (said, far) = Ear.Best;
        _maybe = said != null && Ear.Profile is { } p && far <= p.Loose && far > p.Strict * .6 ? said : null;
        Ear.Clear();
        Heard = "";
        if (brief) Attend(title, "Pode falar.", true); else Attend(title);
    }

    /// <summary>O pedido foi entendido: o chamado era mesmo um chamado. Cada um que varia um pouco ajuda os próximos.</summary>
    void Learn()
    {
        if (_maybe is not { } said) return;
        _maybe = null;
        if (Ear.Profile is not { } p) return;
        p.Learn(said);
        Ear.Save();
    }

    /// <summary>Liga ou desliga a escuta conforme os ajustes e o pedido em andamento.</summary>
    void Sync()
    {
        var s = Settings.Current;
        if (!s.IsOn("orb")) Drop();
        // São uns 200 MB: sem "Escutar sempre", só quando alguém falar com ele.
        else if (_attached && !_asked && LocalEar.Here && !Settings.Ephemeral && (s.OrbAlways || Awake)) _ = LoadOwnAsync();
        // Na lição quem ouve é só o ouvido do chamado.
        if (Teaching) { Own.Run(false); Ear.Run(true); return; }
        bool wanted = s.IsOn("orb") && !_asleep && (Awake || (s.OrbAlways && _attached));
        if (!wanted)
        {
            _retryT.Stop(); _tries = 0;
            if (_grammarOf == NamesOnly) { _grammar = null; _grammarOf = ""; }      // a lista de nomes não responde a um pedido escrito
            if (Requested) _ = StopAsync();
        }
        // As frases vêm das seções e dos atalhos: mudou um deles, a lista é outra.
        else if (!Requested || (Listening && _grammarOf != Expected())) _ = StartAsync();
        else Changed?.Invoke();
        SyncWatch();
        Ear.Run(Requested && s.OrbAlways && Ear.Knows && !Own.Ready);
        Own.Run(Requested && Own.Ready);
        if (_asked && !s.IsOn("orb")) Unload();
        else if (!_asked || wanted) _idleT.Stop();
        else if (!_idleT.IsEnabled) _idleT.Start();
        if (OrbVoice.Here && !Settings.Ephemeral)
        {
            if (s.OrbAloud && s.IsOn("orb") && Requested) _ = Voicing.LoadAsync();
            else if (Voicing.Held && !(s.OrbAloud && s.IsOn("orb"))) Voicing.Unload();
        }
    }

    static string Signature()
    {
        var s = Settings.Current;
        return string.Join('\n', Modules.All.Where(m => s.IsOn(m.Id)).Select(m => m.Id).Append("").Concat(s.Shortcuts.Select(x => x.Name)).Append("")
            .Concat(AppCatalog.Known.Select(a => a.Name)).Append("").Concat(Svc.Contacts.Items.Select(c => c.Name).Order()));
    }

    const string NamesOnly = "nomes";
    /// <summary>Perguntou "Para quem?" por voz e não há IA para transcrever: só nomes interessam agora.</summary>
    bool AskingWho => Attentive && Pending is { Who.Length: 0, Confirm: false } && !Transcribes;
    string Expected() => AskingWho ? NamesOnly : Signature();

    /// <summary>
    /// Quem pode ser dito: os contatos e quem mandou mensagem há pouco, pelos avisos que ainda estão na ilha. Estes ficam fora
    /// da <see cref="Signature"/>: entram na próxima renovação, sem trocar a sessão a cada mensagem que chega.
    /// </summary>
    static List<string> People() => WhatsApp.Spoken(Svc.Contacts.Items.Concat(Hub.Inbox.Where(i => i.Reply.Length > 0 && !i.Sample).Select(i => i.Reply).Distinct()
        .Take(20).Select(n => new Contact { Name = n }))).ToList();

    internal void Fixture(OrbGrammar grammar) => _grammar = grammar;
    internal static OrbGrammar Build() => Gather()();
    /// <summary>Copia os nomes na thread da ilha; montar as frases, que demora, pode ser em outra.</summary>
    static Func<OrbGrammar> Gather()
    {
        var s = Settings.Current;
        List<string> modules = Modules.All.Select(m => m.Id).Where(s.IsOn).ToList(), shortcuts = s.Shortcuts.Select(x => x.Name).ToList(),
            apps = AppCatalog.Known.Select(a => a.Name).ToList(), people = People();
        return () => new(modules, shortcuts, apps, people, OrbGrammar.Names);
    }

    /// <summary>Atalho global ou botão do microfone: começa a atender; de novo, desiste.</summary>
    public void Talk()
    {
        if (!Settings.Current.IsOn("orb") || _requests.Closed) return;
        if (Teaching) { StopTeaching("", ""); return; }
        if (Awake && !Answering) { Rest(); return; }       // com a resposta na tela, é outro pedido
        Awake = true;
        _wary = false;
        _unsure = 0;
        Heard = ""; Reply = ("", "");
        Voicing.Hush();
        Unanswer();
        if (Listening && Own.Ready && Own.Down) { Awake = false; (Error, Fix) = NoMic; Say("Não consegui ouvir", NoMic.Message); }
        else if (Listening) Attend("Pode falar");
        else { _opening = true; Sync(); Say("Preparando", "Um instante."); }
    }

    /// <summary>Abre os ouvidos e avisa.</summary>
    void Attend(string title, string text = "Fale com calma. Eu espero você terminar.", bool brief = false)
    {
        Awake = true;
        _opening = false;
        OpenEar(brief);
        Say(title, text);
    }

    // ---------------- Ouvir até o fim (thread da ilha) ----------------

    // Do chamado até a pessoa se calar nada é executado. As frases da lista que o Windows entende no caminho ficam
    // guardadas: podem ser só um pedaço do que ela está dizendo ("manda mensagem PARA…" já encerrou um pedido).

    /// <summary>Silêncio que basta quando o que foi dito já é uma frase da lista inteira.</summary>
    const int KnownPause = 1_200;
    /// <summary>O medidor dá o pico, umas três vezes o volume médio que o <see cref="SpeechGate"/> espera.</summary>
    const double PeakToLevel = .35;
    const int MaxHeld = OrbBrain.MostActions;

    readonly DispatcherTimer _earT = new() { Interval = TimeSpan.FromMilliseconds(50) };
    readonly List<(string Text, OrbCommand Command, double Ms)> _held = new();
    /// <summary>O que o Windows ouviu sem certeza nesta fala, e o palpite que já virou pergunta ("Foi isto?").</summary>
    (string Text, OrbCommand Command)? _doubt, _guess;
    SpeechGate _ear = new();
    long _earAt;

    /// <summary>Ouvindo um pedido: do chamado até a pessoa terminar de falar.</summary>
    public bool Attentive { get; private set; }
    /// <summary>Ela já começou a falar.</summary>
    public bool Speaking { get; private set; }
    /// <summary>Volume da voz agora, de 0 a 1, já suavizado: move os olhos e a aura.</summary>
    public double Voice { get; private set; }
    OrbMood? _shotMood;
    /// <summary>O que o rosto da ilha mostra.</summary>
    public OrbMood Mood => _shotMood ?? (Teaching ? (OrbMood?)(Ear.Progress.Speaking ? OrbMood.Hearing : OrbMood.Waiting) : null) ?? (Attentive ? Speaking ? OrbMood.Hearing : OrbMood.Waiting : Thinking ? OrbMood.Thinking
        : Sending || _doing || _glide != null ? OrbMood.Working : Awake && _opening ? OrbMood.Waking : Answering ? OrbMood.Answering : OrbMood.None);
    /// <summary>A resposta está na tela, para ser lida.</summary>
    public bool Answering { get; private set; }
    /// <summary>Ouvindo mais um pouco, sem o chamado (ou depois de um chamado incerto).</summary>
    public bool Brief { get; private set; }
    /// <summary>Na escuta breve, quanto do tempo já passou, de 0 a 1: os olhos vão ficando com sono.</summary>
    public double Drowsy => Attentive && Brief && !Speaking ? Math.Clamp((Environment.TickCount64 - _opened) / BriefWait.TotalMilliseconds, 0, 1) : 0;
    long _opened, _answeredAt;
    bool _lastWord;             // a resposta não convida a continuar
    bool _leaving;              // dispensado com um pedido em andamento: termina, responde e sai
    /// <summary>A pessoa ainda está lendo (o mouse em cima do balão): a ilha responde.</summary>
    internal Func<bool> Reading = () => false;

    /// <summary>Quanto uma resposta fica na tela: o tempo de ler.</summary>
    internal static TimeSpan ReadTime(string title, string text) => TimeSpan.FromSeconds(Math.Clamp(2.2 + (title.Length + text.Length) / 17.0, 3.2, 16));

    /// <summary>Terminou de atender: a resposta fica o tempo de ler e, por voz, ele ouve mais um pouco (<see cref="Turn"/>).</summary>
    void Answered()
    {
        if (Attentive || Busy || _doing || _opening || _glide != null || Reply.Title.Length == 0) return;
        Answering = true;
        _answeredAt = Environment.TickCount64;
        Wait(ReadTime(Reply.Title, Reply.Text));
        // Quem já emenda outro pedido não espera a resposta sair da tela: o ouvido próprio escuta desde já.
        if (Follows && Own.Ready) Arm(true);
    }

    /// <summary>Depois desta resposta, ele ouve mais um pouco sem o chamado.</summary>
    bool Follows => Awake && Settings.Current.OrbFollow && !_lastWord && !_leaving && Listening;

    /// <summary>A pessoa falou com a resposta ainda na tela: já é o próximo pedido.</summary>
    void Join()
    {
        Unanswer();
        Attentive = Brief = true;
        _ear = new(BriefLongest);
        _opened = _earAt = Environment.TickCount64;
        _earT.Start();
        Reply = ("Ouvindo", "");
    }

    void Unanswer()
    {
        if (!Answering) return;
        Answering = false;
        _awakeT.Stop();
    }

    /// <summary>Acabou o prazo do que estava em cena.</summary>
    internal void Turn()
    {
        if (Teaching) { StopTeaching("Paramos por aqui", "Não ouvi mais nada. Dá para recomeçar na página \"Orb\" das Configurações."); return; }
        if (Awake && Pending is { Confirm: true, Spoken: true } late)
        {
            if (Reading()) Wait(TimeSpan.FromSeconds(1)); else Unsent(late);       // com o mouse em cima, até a pergunta vencer
            return;
        }
        if (Answering)
        {
            if (Reading() && Environment.TickCount64 - _answeredAt < 30_000) { Wait(TimeSpan.FromSeconds(1)); return; }
            Unanswer();
            if (Follows)
            {
                OpenEar(true);
                Reply = ("Ouvindo", "Quer mais alguma coisa? Se não, diga \"dispensar\".");
                Changed?.Invoke();
                return;
            }
        }
        if (Awake) { Rest(); return; }
        _awakeT.Stop();
        Changed?.Invoke();
    }
    /// <summary>Harness: um estado parado, sem microfone.</summary>
    internal void Fixture(OrbMood mood, double voice, string title, string text) { _shotMood = mood; Voice = voice; Reply = (title, text); Changed?.Invoke(); }

    void OpenEar(bool brief = false)
    {
        CloseEar();
        Attentive = true;
        _leaving = false;
        Brief = brief;
        _ear = new(brief ? BriefLongest : SpeechGate.Longest);
        _opened = _earAt = Environment.TickCount64;
        _earT.Start();
        Wait(brief ? BriefWait : FirstWait);
        Arm();
    }

    void CloseEar()
    {
        Attentive = Speaking = Answering = _lastWord = false;
        Draft = "";
        Voice = 0;
        _earT.Stop();
        _held.Clear();
        _doubt = null;
    }

    void EarTick()
    {
        long now = Environment.TickCount64;
        int ms = (int)Math.Clamp(now - _earAt, 1, 500);
        _earAt = now;
        _level ??= MicLevel.Open();
        Loose(EarAsync(_level?.Peak ?? 0, ms));
    }

    /// <summary>Trabalho que ninguém espera: se der errado, fica no Diagnóstico, e o Orb não fica preso no "Pensando".</summary>
    async void Loose(Task work)
    {
        try { await work; }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Log.Write(e);
            if (!Awake) return;
            _ask = null;
            Say("Não consegui fazer isso", "");
        }
    }

    /// <summary>Um pedaço de tempo ouvindo: <paramref name="peak"/> é o pico do microfone nele.</summary>
    internal async Task EarAsync(double peak, int ms)
    {
        // O medidor é o microfone de verdade, com o alto-falante dentro: enquanto o ouvido está tapado, ele não vale.
        if (!Attentive || Voicing.Aloud || Own.Deaf) { _earAt = Environment.TickCount64; return; }
        double voice = Math.Clamp((Math.Sqrt(peak) - .12) / .55, 0, 1);
        Voice += (voice - Voice) * (voice > Voice ? .6 : .2);
        _ear.Push(peak * PeakToLevel, ms);
        bool recording = _clip is { Failed: false };
        // O ouvido próprio sabe o que é voz; para o medidor, uma porta batendo já é alguém falando, e calava a resposta do Orb.
        if (_ear.Started && !Speaking && !(recording && Own.Ready)) Began();
        if (_held.Count > 0 && _ear.Quiet >= KnownPause && (!recording || Covered)) { await RunHeldAsync(_held.ToArray()); return; }
        // Com a IA, quem diz que a fala acabou é a gravação dela.
        if (!recording && _held.Count == 0 && _ear.Ended && !await GuessAsync()) Missed();
    }

    void Began()
    {
        if (!Attentive || Speaking) return;
        Speaking = true;
        Voicing.Hush();
        Wait(TimeSpan.FromMilliseconds(SpeechGate.Longest + 5000));
        Changed?.Invoke();
    }

    /// <summary>As frases guardadas são tudo o que foi dito? Então não é preciso perguntar à IA.</summary>
    // A duração que o Windows informa pode incluir o que ele não entendeu ("pausar o vídeo" com "e abra o Spotify" atrás):
    // vale o tempo que aquelas palavras levam.
    bool Covered => _ear.Span <= _held.Sum(h => Math.Min(h.Ms, h.Text.Length * 70)) + 700;

    /// <summary>Uma frase da lista chegou do microfone. Com a pessoa ainda falando, fica guardada até ela terminar.</summary>
    internal void Catch(string text, SpeechRecognitionConfidence confidence, TimeSpan length)
    {
        if (Teaching)
        {
            // Atender, só depois da lição. Mas o que o Windows entende aqui ajuda a conduzi-la.
            if (confidence is SpeechRecognitionConfidence.High or SpeechRecognitionConfidence.Medium && (_grammar ??= Build()).Heard(text) is { Called: true }) { _understood++; Ear.WasCall(); }
            return;
        }
        // Ninguém o chamou agora: na escuta depois de uma resposta, sobra de conversa não mexe em nada.
        if ((Brief || Answering) && _guess == null && !_wary && confidence != SpeechRecognitionConfidence.High && (_grammar ??= Build()).Casual(text)) return;
        if ((Brief || Answering) && _guess == null && Distant(confidence, length.TotalMilliseconds)) return;
        if (!Attentive) { _ = HearAsync(text, confidence, length.TotalMilliseconds); return; }
        if ((_grammar ??= Build()).Heard(text) is not { } hit) return;
        Note(hit.Command, confidence);
        if (_wary && confidence != SpeechRecognitionConfidence.High && hit.Command.Verb is not (OrbVerb.Wake or OrbVerb.Yes or OrbVerb.Cancel or OrbVerb.Dismiss))
        {
            if (confidence == SpeechRecognitionConfidence.Medium) _doubt = (text, hit.Command);
            return;
        }
        if (confidence is SpeechRecognitionConfidence.Low or SpeechRecognitionConfidence.Rejected) { Doubt(text, hit.Command, confidence); return; }
        if (hit.Command.Verb == OrbVerb.Yes)
        {
            if (_guess is { } meant) _held.Add((meant.Text, meant.Command, Math.Max(length.TotalMilliseconds, 400)));
            return;
        }
        double ms = Math.Max(length.TotalMilliseconds, text.Length * 60);
        if (hit.Command.Verb == OrbVerb.Wake)
        {
            // O mesmo chamado que a voz já atendeu chega aqui meio segundo depois: recomeçar cortaria o pedido.
            if (!_wary && Environment.TickCount64 - _calledAt < 3000) return;
            // Chamou de novo antes de pedir; no meio de uma frase, é só parte dela.
            if (_ear.Span <= ms + 700) _ = HearAsync(text, confidence);
            return;
        }
        // Dispensado: sai na hora, sem esperar o silêncio. No meio de outra fala, segue a ordem do que foi dito.
        if (hit.Command.Verb == OrbVerb.Dismiss && _held.Count == 0 && _ear.Span <= ms + 700) { _ = HearAsync(text, confidence); return; }
        if (_held.Count < MaxHeld) _held.Add((text, hit.Command, ms));
    }

    /// <summary>O que foi entendido, para o Diagnóstico: a ação e a certeza, nunca as palavras, nomes ou mensagens.</summary>
    void Note(OrbCommand c, SpeechRecognitionConfidence confidence)
    {
        if (confidence == SpeechRecognitionConfidence.Rejected || c.Verb is OrbVerb.Wake or OrbVerb.Message) return;
        _timed = c.Verb == OrbVerb.Timer ? Environment.TickCount64 : null;
        string amount = c.Verb is not (OrbVerb.Brightness or OrbVerb.Contrast or OrbVerb.Volume or OrbVerb.Nudge) ? c.Verb == OrbVerb.Timer && c.To is { } time ? $" = {time} s" : "" : c.To is { } to ? $" = {to}" : $" {c.By:+0;-0;0}";
        Log.Write($"orb: entendeu {c.Verb}{amount} ({confidence})");
    }

    /// <summary>
    /// Uma frase da lista, mal ouvida. O "rejeitado" quase sempre é ruído, então só conta para mensagem: ela não faz nada
    /// sozinha, abre a pergunta. O nome mal ouvido não vale, para não escrever à pessoa errada.
    /// </summary>
    void Doubt(string text, OrbCommand command, SpeechRecognitionConfidence confidence)
    {
        // Em resposta a "Para quem?" o nome vale: ele aparece na pergunta seguinte, e nada sai sem a pessoa escrever o texto.
        if (AskingWho) { if (confidence == SpeechRecognitionConfidence.Low && command.Verb == OrbVerb.Message) _doubt = (text, command); return; }
        if (command.Verb == OrbVerb.Message) _doubt ??= ("enviar mensagem", new(OrbVerb.Message));
        else if (confidence == SpeechRecognitionConfidence.Low && command.Verb is not (OrbVerb.Wake or OrbVerb.Cancel or OrbVerb.Dismiss or OrbVerb.Yes)) _doubt = (text, command);
    }

    /// <summary>
    /// A fala acabou e só há um palpite. Mensagem: pergunta para quem. O resto pergunta "Foi isto?" uma vez, e vale com um
    /// "sim" ou com a mesma frase de novo. Devolve false quando não há em que se apoiar.
    /// </summary>
    async Task<bool> GuessAsync()
    {
        // Ninguém o chamou agora: um palpite pode nem ser com ele. Com a IA ligada, quem entende é ela.
        if (_doubt is not { } heard || Brief && !_wary || _leaving || Transcribes) return false;
        if (heard.Command.Verb == OrbVerb.Message && !_wary || _guess?.Command == heard.Command) { await HearAsync(heard.Text, SpeechRecognitionConfidence.High); return true; }
        if (_unsure > 0) return false;
        _unsure++;
        _guess = heard;
        Attend($"Foi \"{heard.Text}\"?", "Diga \"sim\" ou repita o pedido.", _wary);
        return true;
    }

    /// <summary>Atende o que ficou guardado, na ordem em que foi dito.</summary>
    async Task RunHeldAsync(IReadOnlyList<(string Text, OrbCommand Command, double Ms)> held)
    {
        CloseEar();
        var titles = new List<string>();
        foreach (var (text, _, _) in held)
        {
            await HearAsync(text, SpeechRecognitionConfidence.High);
            if (!Awake) return;        // desistiu no meio
            titles.Add(Reply.Title);
        }
        if (titles.Count < 2 || Pending != null || _glide != null) return;
        Reply = (string.Join(" · ", titles.Distinct()), "");
        Answered();
        Changed?.Invoke();
        Utter();
        Hub.Preview(new InboxItem { Source = "Orb", Title = Reply.Title, Text = "", Action = "orb" });
    }

    /// <summary>A pessoa falou e nada foi entendido: pede para repetir uma vez, ouvindo de novo.</summary>
    void Missed(bool unsure = false, string text = "")
    {
        Heard = "";
        Log.Write($"orb: não entendeu ({(Own.Ready ? Own.Last.Ms : _ear.Span)} ms de fala{(Brief ? ", sem o chamado" : "")})");
        // Continuando a conversa, uma fala curta que não fez sentido deve ser um pedido mal ouvido: sumir calado parece defeito. Uma vez só, e fala
        // comprida é conversa.
        if (unsure && Own.Ready && !_wary && !_leaving && Settings.Current.OrbFollow && text.Length > 0 && text.Split(' ').Length <= 9 && _unsure++ == 0)
        {
            OpenEar(true);
            Reply = ("Não entendi", $"Ouvi \"{WhatsApp.Short(text, 80)}\". Se era comigo, repita.");
            Changed?.Invoke();
            return;
        }
        // Ninguém o chamou agora: o que ele não entendeu pode nem ser com ele.
        if (Brief || _leaving || unsure)
        {
            if (_turns.Count > 0 && _turns[^1].Title is "" or "Pensando") _turns.RemoveAt(_turns.Count - 1);
            Reply = ("", "");
            Rest();
            return;
        }
        if (AskingWho)
        {
            // A pergunta continua na ilha, com o campo para escrever: insistir em voz alta só atrapalharia quem já digita.
            if (_unsure++ == 0) { OpenEar(); Reply = ("Para quem?", "Não peguei o nome. Repita, ou escreva na ilha."); Changed?.Invoke(); return; }
            Rest();
            return;
        }
        if (_unsure++ == 0) { Attend("Não entendi", Transcribes ? "Pode repetir?" : "Tente uma frase curta, como \"enviar mensagem\" ou \"pausar a música\"."); return; }
        CloseEar();
        Disarm();
        _lastWord = true;
        Say("Não entendi", Transcribes ? "Chame de novo para tentar outra vez." : "Abra o Orb na ilha para ver o que dá para pedir. Com a fala livre, nas Configurações, você fala do seu jeito.");
    }

    void Wait(TimeSpan time) { _awakeT.Stop(); _awakeT.Interval = time; _awakeT.Start(); }

    /// <summary>
    /// Para de atender. Sem "Escutar sempre", o microfone fecha junto; com ele, a escuta recomeça do zero: o próximo
    /// chamado encontra sempre uma sessão nova, e não uma que o Windows pode ter deixado surda durante o pedido.
    /// </summary>
    internal void Rest()
    {
        bool served = Awake && Listening;
        Drop();
        if (Reply.Title is "Pode falar" or "Preparando" or "Pensando" or "Pesquisando" or "Ouvindo" or "Me chamou?") Reply = ("", "");
        Sync();
        if (served && !Unaided && Requested && Settings.Current.OrbAlways && _attached) Renew();
        Changed?.Invoke();
    }

    /// <summary>A resposta já foi vista: a página volta a mostrar o que dá para pedir.</summary>
    public void Forget()
    {
        if (Awake) return;
        Heard = ""; Reply = ("", "");
    }

    void Say(string title, string text)
    {
        Reply = (title, text);
        if (title.Length > 0 && title is not ("Pode falar" or "Preparando" or "Me chamou?") && (_heard.Length > 0 || title is not ("Pensando" or "Pesquisando")))
        {
            var turn = _heard.Length > 0 && _turns.Count > 0 ? _turns[^1] : AddTurn("");
            (turn.Title, turn.Text) = (title, text);
        }
        Answered();
        Changed?.Invoke();
        if (title.Length > 0) Hub.Preview(new InboxItem { Source = "Orb", Title = title, Text = text, Action = "orb" });
        Utter();
    }

    // ---------------- Responder em voz alta (thread da ilha) ----------------

    /// <summary>A voz do Orb.</summary>
    internal readonly OrbVoice Voicing = new();
    /// <summary>O que a pesquisa achou: aí a resposta é o texto, e o título só repete a pergunta.</summary>
    string _searched = "";
    int _trying;
    /// <summary>O alto-falante e a sala ainda ressoam um pouco depois do fim.</summary>
    internal static TimeSpan Echo = TimeSpan.FromMilliseconds(400);
    int _said;

    /// <summary>
    /// Só quem pediu falando ouve a resposta, e só com o ouvido próprio: o do Windows não dá para tapar, e o Orb obedeceria a si mesmo.
    /// </summary>
    void Utter()
    {
        var s = Settings.Current;
        Voicing.Hush();
        if (!s.OrbAloud || !Voicing.Ready || !Awake || !Listening || !Own.Ready || !(Answering || Attentive) || _wary || _glide != null || Silenced()) return;
        string said = OrbSpeech.Spoken(Reply.Title, Reply.Text, _searched.Length > 0 && Reply.Text == _searched);
        if (said.Length > 0) _ = Voicing.SayAsync(said, s.OrbVoiceKind, (float)s.OrbVoiceVolume);
    }

    /// <summary>O som do PC está desligado; o runner troca, para não depender dele.</summary>
    internal Func<bool> Silenced = () => Svc.Audio.Muted || Svc.Audio.Volume < .01;

    bool VoiceStarts()
    {
        if (_trying > 0) { Own.Cover(); _said++; return true; }
        // Falou enquanto a voz era preparada: a vez é da pessoa.
        if (!Awake || Speaking || !(Answering || Attentive) || !Own.Cover()) return false;
        _said++;
        _awakeT.Stop();
        return true;
    }

    async void VoiceEnds()
    {
        int mine = _said;
        await Task.Delay(Echo);
        if (mine != _said || Voicing.Aloud) return;
        Own.Uncover();
        if (!Awake) return;
        // O prazo de ouvir ou de ler conta do fim da fala.
        if (Attentive && !Speaking)
        {
            _ear = new(Brief ? BriefLongest : SpeechGate.Longest);
            _opened = _earAt = Environment.TickCount64;
            Wait(Brief ? BriefWait : FirstWait);
        }
        else if (Answering)
        {
            var left = (Pending is { Confirm: true } ? ClickWait : ReadTime(Reply.Title, Reply.Text)) - TimeSpan.FromMilliseconds(Environment.TickCount64 - _answeredAt);
            Wait(left > TimeSpan.FromSeconds(1.2) ? left : TimeSpan.FromSeconds(1.2));
        }
    }

    /// <summary>Nas Configurações: ouvir a voz escolhida.</summary>
    internal async Task TryVoiceAsync()
    {
        if (!await Voicing.LoadAsync()) return;
        _trying++;
        try { await Voicing.SayAsync("Oi! É assim que eu falo com você. Volume em vinte por cento.", Settings.Current.OrbVoiceKind, (float)Settings.Current.OrbVoiceVolume); }
        finally { _trying--; }
    }


    // ---------------- Vigia da escuta constante (thread da ilha) ----------------

    // Medido neste projeto: depois de alguns segundos de silêncio o reconhecedor às vezes para de receber o microfone e
    // continua dizendo que está capturando, sem avisar o fim. O sinal é o nível do microfone parado no mesmo valor. A
    // sessão é renovada nesse silêncio, quando não há fala no meio para perder.
    // Outro programa usando o microfone mantém o nível andando e esconde a surdez: por isso a sessão também tem idade.
    MicLevel? _level;
    MicStall _stall = new();
    Recognition? _watched;
    long _since;
    /// <summary>Quantas vezes a sessão foi renovada (harness).</summary>
    internal int Renewals { get; private set; }
    internal bool Watched => _watchT.IsEnabled;
    /// <summary>Tudo o que o Windows reconheceu, antes de qualquer filtro (só o harness assina).</summary>
    internal Action<string, SpeechRecognitionConfidence>? Raw;
    /// <summary>O que o reconhecedor diz de si mesmo (só o harness assina, antes de ouvir).</summary>
    internal Action<string>? Trace;

    /// <summary>
    /// O vigia anda enquanto o microfone é pedido, atendendo ou não. Já foi ligado só pelo aviso de mudança da sessão: uma
    /// renovação no meio de um pedido o desligava, e depois disso a escuta podia ficar surda até religarem a chave.
    /// </summary>
    void SyncWatch()
    {
        bool run = Requested && !_requests.Closed;
        if (run == _watchT.IsEnabled) return;
        if (run) { Fresh(); _watchT.Start(); }
        else { _watchT.Stop(); _level?.Dispose(); _level = null; }
    }

    void Fresh()
    {
        _watched = _recognition;
        _since = Environment.TickCount64;
        _stall = new();
        _level?.Dispose(); _level = null;       // o microfone padrão pode ter mudado
    }

    void Watch()
    {
        if (!ReferenceEquals(_watched, _recognition)) Fresh();
        long age = Environment.TickCount64 - _since;
        Ear.Watch();
        Own.Watch();
        if (Unaided) return;        // não há sessão do Windows para ficar surda
        if (!Listening)
        {
            // Pedido, mas sem sessão nem quem a esteja abrindo.
            if (age > StuckAfter && !Preparing && !_retryT.IsEnabled) Renew();
            return;
        }
        if (age > 5000) _tries = 0;
        // A pessoa está falando com o Orb, ou o Orb com ela: só a surdez de verdade renova.
        _level ??= MicLevel.Open();
        float peak = _level?.Peak ?? 0;
        _peaks.Enqueue((Environment.TickCount64, peak));
        while (_peaks.Count > 40) _peaks.Dequeue();
        bool stop = _level != null && _stall.Step(age, peak, Awake);
        if (stop && (!_stall.Frozen || age >= MicStall.Old)) { Renew(); return; }
        // Nível parado é uma sessão surda ou só silêncio puro (microfone com supressão de ruído). Quem sabe é o Windows.
        long now = Environment.TickCount64;
        if (age < LookFirst || now - _lookedAt < (_deaf == 0 ? LookFirst : Math.Min(LookFirst << _deaf, MicStall.Old))) return;
        _lookedAt = now + (_deaf == 0 ? LookEvery - LookFirst : 0);
        var active = _recognition;
        _ = Task.Run(Flows).ContinueWith(t => CaptureRequests.Notify(() =>
        {
            if (active == null || !IsCurrent(active) || !Listening) return;
            if (t.Result ?? !stop) { _deaf = 0; return; }
            _deaf = Math.Min(_deaf + 1, 6);
            Renew();
        }), TaskScheduler.Default);
    }

    /// <summary>
    /// A primeira conferência de cada sessão, e o intervalo das seguintes. Uma sessão que substitui outra às vezes já nasce
    /// surda, e a idade levava 45 s para trocá-la. Se a nova também não ouvir, a espera dobra.
    /// </summary>
    const long LookFirst = 2000, LookEvery = 5000;
    long _lookedAt;
    int _deaf;
    /// <summary>De onde vem a resposta (o harness finge surdez).</summary>
    internal Func<bool?> Flows = MicLevel.Flowing;

    const long StuckAfter = 30_000;

    void Renew()
    {
        Renewals++;
        Fresh();
        _ = StartAsync();
    }

    // ---------------- O que foi ouvido (thread da ilha) ----------------

    /// <summary>
    /// Uma frase da lista chegou. Sem o chamado, só vale enquanto o Orb está atendendo; frase incerta nunca vira ação.
    /// </summary>
    /// <param name="known">O pedido já entendido pelo sentido, quando a frase não está na lista.</param>
    internal async Task HearAsync(string text, SpeechRecognitionConfidence confidence, double ms = 0, OrbCommand? known = null)
    {
        if ((known != null ? (false, known) : (_grammar ??= Build()).Heard(text)) is not (bool Called, OrbCommand Command) hit) return;
        if (!hit.Called && !Awake) return;
        if (hit.Called && !Awake && _glide == null)
        {
            bool alone = hit.Command.Verb == OrbVerb.Wake, named = OrbGrammar.Bare(text), clear = confidence is SpeechRecognitionConfidence.High or SpeechRecognitionConfidence.Medium;
            if (!Convinced(confidence, alone, ms, named)) return;
            if (!clear || _stranger && alone) { Greet("Me chamou?", true); _wary = true; return; }
            if (alone) { Greet("Pode falar"); return; }
            Note(hit.Command, confidence);
            // Chamado e pedido numa fala só, sem certeza e sem a voz para confirmar: a TV também dá disso. Pergunta antes de mexer.
            if ((_stranger || confidence == SpeechRecognitionConfidence.Medium && (named || !Ear.Knows)) && hit.Command.Verb is not (OrbVerb.Cancel or OrbVerb.Dismiss or OrbVerb.Yes or OrbVerb.Stop))
            {
                string meant = OrbSense.Say(hit.Command);
                Greet("Me chamou?", true);
                _wary = true;
                _guess = (text, hit.Command);
                Say(meant.Length > 0 ? $"Foi \"{meant}\"?" : "Me chamou?", meant.Length > 0 ? "Diga \"sim\" ou repita o pedido." : "Repita o pedido.");
                return;
            }
        }
        if (confidence is SpeechRecognitionConfidence.Low or SpeechRecognitionConfidence.Rejected)
        {
            // Com um ajuste andando, "para" mal ouvido também para: na dúvida, não seguir mexendo.
            if (_glide != null) { StopGlide(); Wait(NextWait); Say(_glided.Title, _glided.Text); return; }
            // A mesma fala está sendo gravada, ou já foi, para a IA: é ela quem responde.
            if (_clip is { Failed: false } || Thinking) return;
            // Pede para repetir uma vez. Uma conversa ou a TV ao fundo também dá frases incertas, e cada uma renovava o
            // prazo: o Orb ficava atendendo até alguém apertar o botão.
            if (Answering) return;      // a resposta na tela vale mais que um ruído parecido com um pedido
            if (Awake && ++_unsure == 1) { Wait(NextWait); Heard = ""; Say("Não entendi", "Pode repetir?"); }
            return;
        }
        if (hit.Command.Verb == OrbVerb.Yes) return;        // um "sim" solto não responde a nada
        _unsure = 0;
        _guess = null;
        _offer = null;
        _wary = false;
        if (hit.Command.Verb == OrbVerb.Wake) { Heard = ""; DropWho(); Attend("Pode falar"); return; }
        // "Só isso" logo depois de um pedido não desiste dele, e muito menos de uma mensagem a caminho. Quem desiste é "cancelar".
        if (hit.Command.Verb == OrbVerb.Dismiss && (Busy || _doing)) { _leaving = true; return; }
        CloseEar();
        Abort();
        bool letter = Pending is { Confirm: true, Spoken: true };
        Pending = null;
        if (hit.Command.Verb is not (OrbVerb.Cancel or OrbVerb.Dismiss)) Learn();
        Heard = text;
        bool gliding = _glide != null;
        StopGlide();
        if (letter && hit.Command.Verb is OrbVerb.Cancel or OrbVerb.Dismiss) { Awake = true; Say("Envio cancelado", "Nada foi enviado."); return; }
        if (hit.Command.Verb is OrbVerb.Cancel or OrbVerb.Dismiss || (hit.Command.Verb == OrbVerb.Stop && !gliding)) { Reply = ("", ""); Rest(); return; }
        Awake = true;
        _opening = false;
        Wait(NextWait);
        // Parou no meio do ajuste contínuo: a resposta é onde ficou.
        if (hit.Command.Verb == OrbVerb.Stop) { Say(_glided.Title, _glided.Text); return; }
        if (OrbGrammar.Continue(hit.Command, _last) is not { } command) { Say("Ajustar o quê?", "Diga, por exemplo, \"diminuir o brilho\"."); return; }
        if (command.Verb is OrbVerb.Brightness or OrbVerb.Contrast or OrbVerb.Volume) _last = command;
        if (hit.Command.Verb == OrbVerb.Glide)
        {
            Wait(GlideLimit);       // quem encerra é o "para", o limite ou o atalho; o prazo é só para o que não responder
            _glide = command;
            _glided = ("", "");
            string noun = command.Verb switch { OrbVerb.Brightness => "o brilho", OrbVerb.Contrast => "o contraste", _ => "o volume" };
            Say((command.By < 0 ? "Diminuindo " : "Aumentando ") + noun, "Diga \"para\" quando estiver bom.");
            await GlideAsync();
            return;
        }
        try
        {
            if (command.Verb == OrbVerb.Message) { await MessageAsync(command, false); return; }
            var (title, said) = await DoAsync(() => Execute(command));
            Say(title, said);
        }
        catch (Exception e) { Log.Write(e); Say("Não consegui fazer isso", text); }
    }

    const int Insist = 8000, ShortestCall = 350, LongestCall = 2200, LongestName = 1500;
    /// <summary>A escuta tem a regra que separa o chamado do resto (<see cref="OrbGrammar.CallRules"/>).</summary>
    internal bool Filtered { get; set; }
    long _doubtAt = -60_000, _loggedAt = -60_000;
    /// <summary>
    /// Esta conversa começou num chamado de que o Orb não tem certeza: pode ser a sala. Um pedido vira pergunta ("Foi isto?"),
    /// e só um "sim", a repetição ou certeza alta o executa. Sem isso, "Me chamou?" mexeu no volume com uma conversa ao fundo.
    /// </summary>
    bool _wary;
    double _raw;            // a certeza do Windows em número, só para o Diagnóstico
    readonly Queue<(long At, float Peak)> _peaks = new();

    /// <summary>O pico do microfone durante a fala que acabou de chegar; NaN = o medidor não disse nada.</summary>
    double Loudest(double ms)
    {
        if (Loudness != null) return Loudness();
        long from = Environment.TickCount64 - (long)ms - 700;
        double top = _peaks.Where(p => p.At >= from).Select(p => (double)p.Peak).DefaultIfEmpty(0).Max();
        return top > 0 ? top : double.NaN;
    }
    /// <summary>O harness diz o volume.</summary>
    internal Func<double>? Loudness;

    /// <summary>
    /// Baixo demais para ser alguém falando com o Orb: gente longe, ou a TV do outro cômodo. É quase o mesmo piso com que ele decide
    /// que alguém começou um pedido (<see cref="SpeechGate"/>). O Windows acha "chamados" até ali: numa sala com conversa, um a cada
    /// 20 s, com pico de 0,006 a 0,017. Só a certeza alta passa.
    /// </summary>
    const double Faraway = .02;
    bool Distant(SpeechRecognitionConfidence confidence, double ms) => confidence != SpeechRecognitionConfidence.High && Loudest(ms) < Faraway;

    /// <summary>O chamado foi claro, mas não se parece com a voz ensinada: o Orb pergunta antes de fazer.</summary>
    bool _stranger;
    /// <summary>
    /// O Windows diz ter ouvido o chamado. Ele erra dos dois lados: perde o de verdade e ouve chamado em ruído. Com a voz
    /// ensinada, ela confirma; um chamado claro que não se parece com ela também acorda, mas só para perguntar
    /// (<see cref="_stranger"/>): a mesma pessoa varia mais do que a comparação aceita (medido: 2,2 a 3,5, com limite 2,5), e
    /// ignorá-la era pior. Sem a regra (<see cref="Filtered"/>), esse só vale repetido. Um chamado incerto só
    /// vale repetido em seguida: bastando um, a conversa de uma sala de verdade acordou o Orb seis vezes em seis minutos, cinco
    /// delas assim. O pedido incerto nunca é executado.
    /// <para>A lição ensina "E aí, Orb": ela nada diz sobre quem chamou só pelo nome. Esse nunca vale por repetição: música dá muitos incertos seguidos.</para>
    /// </summary>
    bool Convinced(SpeechRecognitionConfidence confidence, bool alone, double ms, bool named)
    {
        long now = Environment.TickCount64;
        // "E aí, Orb" leva cerca de um segundo. Comprido demais e sem certeza alta é conversa que o Windows espremeu na frase: só repetido.
        bool drawn = confidence == SpeechRecognitionConfidence.Medium && alone && ms > (named ? LongestName : LongestCall);
        bool clear = !drawn && confidence is (SpeechRecognitionConfidence.High or SpeechRecognitionConfidence.Medium), again = !named && now - _doubtAt < Insist, knows = Ear.Knows && !named;
        double near = Ear.Nearest(4000);
        bool faint = !named && (drawn || confidence == SpeechRecognitionConfidence.Low && alone && ms is >= ShortestCall and <= LongestCall);
        bool far = Distant(confidence, ms);
        bool mine = knows && near <= Ear.Profile!.Loose;
        bool sure = knows ? mine || !far && clear && (Filtered || again) : !far && (clear || faint && again);
        _stranger = sure && knows && !mine && !again;
        // Ruído costuma vir como "rejeitado" e sem duração: não conta nem como primeira vez.
        if (sure) _doubtAt = -60_000;
        else if (!far && (knows ? clear : faint)) _doubtAt = now;
        // Sem as palavras. Ignorados, no máximo um a cada 5 s.
        if (sure || now - _loggedAt > 5000)
        {
            if (!sure) _loggedAt = now;
            Log.Write($"orb: chamado ouvido pelo Windows ({confidence}{(alone ? "" : ", com pedido")}{(named ? ", só o nome" : "")}, {ms:0} ms, certeza {_raw:0.00}, volume {Loudest(ms):0.000}{(knows ? double.IsFinite(near) ? $", voz a {near:0.00}" : ", voz diferente" : "")}) {(sure ? again ? "aceito na repetição" : "aceito" : far ? "ignorado: longe" : "ignorado")}");
        }
        return sure;
    }

    // ---------------- IA (thread da ilha) ----------------

    IClip? _clip;
    CancellationTokenSource? _ask;

    /// <summary>Depois do chamado, guarda na memória a próxima fala para a IA, se houver uma ligada.</summary>
    /// <param name="early">A resposta anterior ainda está na tela.</param>
    void Arm(bool early = false)
    {
        Disarm();
        if (!Requested || !Transcribes) return;
        Online().Warm();
        IClip? clip = null;
        bool unsure = Brief || early;
        if (Own.Ready && !unsure && Beyond().Ready) Beyond().Warm();
        void Begin() => CaptureRequests.Notify(() => { if (_clip != clip) return; if (!Attentive) Join(); Began(); });
        void Done(byte[] wav) => CaptureRequests.Notify(() => { if (_clip == clip) { _clip = null; Loose(AskAsync(null, wav, _held.ToArray(), unsure)); } });
        int longest = unsure ? BriefLongest : SpeechGate.Longest;
        if (Own.Ready && ReferenceEquals(Online(), Own))
        {
            // A resposta a "Para quem?" e o texto da mensagem são ditado: sem puxar para as palavras dos pedidos.
            Own.Dictating = Pending is { Confirm: false };
            Own.Confirming = Pending is { Confirm: true } && !unsure;
            clip = Own.Expect(Begin, Done, longest, unsure);
        }
        else clip = new VoiceClip(Begin, Done, longest);
        _clip = clip;
    }

    /// <summary>A fala foi atendida pela lista, ou o usuário desistiu: nada mais vai para a IA e a resposta a caminho não vale.</summary>
    void Disarm()
    {
        _clip?.Stop();
        _clip = null;
        var ask = _ask;
        _ask = null;
        ask?.Cancel();
    }

    /// <summary>Desiste também da mensagem que ainda não saiu.</summary>
    void Abort()
    {
        Disarm();
        _send?.Cancel();
    }

    internal Task AskAsync(byte[] wav) => AskAsync(null, wav);

    /// <summary>
    /// Manda um pedido, falado ou escrito, para a IA. Se ela só ouviu melhor uma frase da lista, vale a ação da lista; senão ela escolhe ações
    /// ou responde. Resposta de um pedido abandonado é ignorada.
    /// </summary>
    /// <param name="spare">Frases da lista ouvidas na mesma fala: valem se a IA não responder.</param>
    /// <param name="unsure">Dita sem o chamado: pode não ser para o Orb.</param>
    internal async Task AskAsync(string? text, byte[]? wav, IReadOnlyList<(string Text, OrbCommand Command, double Ms)>? spare = null, bool unsure = false)
    {
        bool typed = wav == null;
        CloseEar();
        Disarm();
        bool choosing = Own.Choosing;
        Own.Choosing = false;
        using var ask = _ask = new CancellationTokenSource();
        bool Current() => _ask == ask;
        if (!typed) { Awake = true; Wait(AskLimit + TimeSpan.FromSeconds(5)); Heard = ""; }
        var offer = _offer;
        _offer = null;
        ask.CancelAfter(AskLimit);
        Say("Pensando", "");
        (string Title, string Text) reply;
        try
        {
            var ai = Ai();
            bool heard = false;
            if (!typed && Online().Ready)
            {
                // Sem o serviço, a IA que a pessoa ligou também sabe ouvir.
                try { text = await Online().HearAsync(wav!, ask.Token); heard = true; }
                catch (OrbAiException) when (ai.Ready && Current()) { }
                if (!Current()) return;
                // O prazo da IA começa agora: uma fala comprida já usou parte dele.
                ask.CancelAfter(AskLimit);
                Wait(AskLimit + TimeSpan.FromSeconds(5));
            }
            if (!typed && !heard) text = await ai.HearAsync(wav!, ask.Token);
            if (!Current()) return;
            if (!typed && text != null)
            {
                if (OrbGrammar.Plain(text).Length == 0)
                {
                    _ask = null;
                    if (spare is { Count: > 0 }) await RunHeldAsync(spare); else Missed();
                    return;
                }
                if ((offer == null || !Accepts(text)) && !choosing && !_wary && await BetterAsync(text, wav!, unsure, ask) is { Length: > 0 } better) text = better;
                if (!Current()) return;
                Heard = text;
                if (ai.Ready) _unsure = 0;      // sem ela, quem zera é um pedido entendido: a TV não pode renovar a pergunta sem fim
                Changed?.Invoke();
                if (!unsure && offer != null && Pending == null && Accepts(text)) { _ask = null; await HearAsync(text, SpeechRecognitionConfidence.High, known: offer); return; }
                // Sem o chamado (a TV, outra conversa), a fala não responde à pergunta: viraria o texto da mensagem.
                if (!unsure && Pending != null || ReadMessage(text, ai.Ready) != null)
                {
                    _ask = null;
                    if (!unsure && await FollowAsync(text, false)) return;
                    if (ReadMessage(text, ai.Ready) is { } message) { await MessageAsync(message, false, ask: unsure); return; }
                    _ask = ask;
                }
                if (OrbGrammar.Farewell(text)) { _ask = null; Bye(text, unsure); return; }
                _grammar ??= Build();
                // "Qual programa você quer fechar?" "O Chrome."
                if (choosing && _grammar.Quits(text) == null && _grammar.Quits("fecha o " + System.Text.RegularExpressions.Regex.Replace(OrbGrammar.Plain(text), "^[oa] ", "")) is { Length: > 0 }) text = "fecha o " + System.Text.RegularExpressions.Regex.Replace(OrbGrammar.Plain(text), "^[oa] ", "");
                // "Não, quinze minutos": corrige o timer que acabou de começar.
                if (_timed is { } at && Environment.TickCount64 - at < 30_000 && _grammar.Understand(text) == null && OrbSense.Amended(text) is { } amended && _grammar.Understand(amended) != null) text = amended;
                // "Mais dez por cento" e "no máximo" continuam o último ajuste; sem o chamado, podem ser da TV.
                if ((unsure ? _grammar.Resolve(text) : _grammar.Heard(text)) is { } said)
                {
                    Note(said.Command, SpeechRecognitionConfidence.High);
                    if (Doubted([said.Command], unsure)) return;
                    _ask = null;
                    await HearAsync(text, SpeechRecognitionConfidence.High);
                    return;
                }
                // Sem o chamado pode ser a TV: com uma IA, só as frases da lista passam direto, e o resto ela julga.
                // Fechar é daqui mesmo: a IA não sabe o que está aberto.
                if ((unsure && ai.Ready ? _grammar.ResolveAll(text) ?? (_grammar.Quits(text) is { Length: > 0 } ? _grammar.Understand(text) : null) : _grammar.Understand(text)) is { } all)
                {
                    foreach (var c in all) Note(c, SpeechRecognitionConfidence.High);
                    if (Doubted(all, unsure)) return;
                    _ask = null;
                    if (all.Count == 1) { await HearAsync(text, SpeechRecognitionConfidence.High, known: all[0]); return; }
                    _unsure = 0; Learn(); StopGlide(); Wait(NextWait);
                    await AllAsync(all, false);
                    return;
                }
                if (!ai.Ready || OrbGrammar.Shutting(text) || Own.Ready && Own.Guess is { } like && _grammar.Quits(like) is { Length: > 0 }) { _ask = null; await PuzzledAsync(text, unsure); return; }
            }
            var sections = Modules.All.Where(m => Settings.Current.IsOn(m.Id)).ToDictionary(m => m.Title, m => m.Id);
            string? from = AiNow();
            var answer = await ai.AskAsync(text, text == null ? wav : null, sections, ask.Token, typed, Recent(from), unsure);
            if (!Current()) return;
            if (_heard.Length > 0 && _turns.Count > 0) (_turns[^1].From, _turns[^1].Answer, _turns[^1].Generated) = (from, answer.Commands.Count > 0 ? "Feito." : answer.Text,
                answer.Commands.Count == 0 ? answer.Text.Length > 0 : answer.More.Length > 0 || answer.Commands.Any(c => c.Verb == OrbVerb.Search));
            if (!typed) answer = answer with { Text = answer.Text == OrbBrain.NotMine ? "" : OrbText.Own(answer.Text), More = OrbText.Own(answer.More), Commands = answer.Commands.Select(c => c with { Text = OrbText.Own(c.Text) }).ToList() };
            if (!typed && (answer.Commands.Count > 0 || answer.Text.Length > 0)) Learn();
            // "Abra o WhatsApp e mande…": mandar já abre, e abrir antes só o colocaria na frente.
            bool sends = answer.Commands.Any(c => c.Verb == OrbVerb.Message);
            var replies = new List<(string Title, string Text)>();
            string more = answer.Cut ? "Não consegui ver se faltou algo. Peça de novo o que não foi feito." : answer.More;
            for (int i = 0; i < answer.Commands.Count; i++)
            {
                var command = answer.Commands[i];
                if (command.Verb == OrbVerb.Quit)
                {
                    // A IA só repassa um nome: vale se é um programa daqui, e sem pergunta só se a pessoa o disse.
                    if ((_grammar ??= Build()).Quits("fecha o " + command.Arg) is not { Length: > 0 } app) { replies.Add(($"Não achei \"{WhatsApp.Short(command.Arg, 40)}\" neste PC", "")); continue; }
                    bool named = text != null && !unsure && !_wary && (" " + OrbGrammar.Plain(text) + " ").Contains(" " + OrbGrammar.Plain(command.Arg) + " ");
                    command = new(OrbVerb.Quit, Arg: app);
                    if (!named && answer.Commands.Count > 1) { replies.Add(($"Para fechar {app}, peça só isso", "")); continue; }
                    if (!named)
                    {
                        _ask = null; _wary = false; _offer = command;
                        string asks = $"Você quis dizer \"{OrbSense.Say(command)}\"?";
                        if (typed) Say(asks, "Responda \"sim\" para eu fazer, ou escreva de outro jeito."); else Attend(asks, "Diga \"sim\" ou peça de outro jeito.");
                        return;
                    }
                }
                if (sends && command.Verb == OrbVerb.App && OrbGrammar.Plain(command.Arg).Contains("whats")) continue;
                if (command.Verb == OrbVerb.Message)
                {
                    // Daqui em diante quem manda é o envio, com o prazo dele.
                    ask.CancelAfter(Timeout.InfiniteTimeSpan);
                    replies.Add(await MessageAsync(command, typed, ai: true, ask: unsure));
                    if (Pending != null)
                    {
                        // A pergunta fica na tela; o que não depende da resposta é feito agora.
                        foreach (var rest in answer.Commands.Skip(i + 1).Where(c => c.Verb is not (OrbVerb.Message or OrbVerb.Search)))
                            if (Current()) await PartAsync(rest);
                    }
                    if (Pending != null)
                    {
                        int left = answer.Commands.Skip(i + 1).Count(c => c.Verb == OrbVerb.Message);
                        string missed = left == 0 ? "" : (left == 1 ? "Outra mensagem deste pedido ficou de fora" : left + " mensagens deste pedido ficaram de fora") + ": peça de novo depois.";
                        if (Pending is { Confirm: true, Spoken: true } shown) (Pending, missed) = (shown with { More = missed }, "");
                        if (Current()) { _ask = null; if (!typed) HearChoice(); }
                        if (missed.Length > 0) Say(Reply.Title, $"{Reply.Text}\n\n{missed}");
                        Answered(); Changed?.Invoke(); return;
                    }
                }
                else replies.Add(command.Verb == OrbVerb.Search ? await SearchAsync(ai, command, ask) : answer.Commands.Count > 1 ? await PartAsync(command) : await Execute(command));
                if (!Current()) return;
                if (command.Verb is OrbVerb.Brightness or OrbVerb.Contrast or OrbVerb.Volume) _last = command;
            }
            // A mensagem já deu a resposta dela.
            if (sends && replies.Count == 1 && more.Length == 0) { _ask = null; Answered(); Changed?.Invoke(); return; }
            if (!typed && replies.Count == 0 && answer.Text.Length == 0) { _ask = null; Missed(); return; }
            reply = replies.Count switch
            {
                0 => answer.Text.Length > 0 ? ("Orb", answer.Text) : ("Não entendi", "Pode repetir?"),
                _ => Joined(replies, more)
            };
        }
        catch (OrbAiException) when (!typed && text == null && spare is { Count: > 0 } && Current()) { _ask = null; await RunHeldAsync(spare); return; }
        catch (OrbAiException e) { reply = e.Why; }
        // Cancelada pelo usuário, a fala já não é a atual; cancelada pelo prazo, é preciso dizer.
        catch (OperationCanceledException) { reply = !typed && text == null && Online().Ready ? ("A transcrição demorou demais", "Confira a internet e tente de novo.") : ("A IA demorou demais", "Tente de novo."); }
        catch (Exception e) { Log.Write(e); reply = ("Não consegui fazer isso", Heard); }
        if (Current()) Finish(reply);

        void Finish((string Title, string Text) said)
        {
            _ask = null;
            Say(said.Title, said.Text);
        }
    }

    /// <summary>
    /// A fala chegou em texto, não há IA e o pedido não foi entendido por inteiro. Mostra o que ouviu e pergunta pelo mais
    /// parecido; sem o chamado, pode nem ser com ele.
    /// </summary>
    async Task PuzzledAsync(string text, bool unsure)
    {
        var known = _grammar ??= Build();
        bool own = Own.Ready && ReferenceEquals(Online(), Own);
        // "Fecha o autocado": o nome só parecido vira pergunta, e só se esse programa está aberto.
        var ends = own && Own.Guess is { } guess && known.Quits(guess) is { Length: > 0 } ? known.Understand(guess)![0] : known.Ending(text);
        if (ends != null && ends.Arg != "navegador" && !await Task.Run(() => IsOpen(ends.Arg))) ends = null;
        // Mandou fechar, e nem o som diz o quê: pergunta qual, com os nomes na tela.
        if (ends == null && OrbGrammar.Shutting(text) && !_wary && !_leaving && _unsure++ == 0)
        {
            var open = await Task.Run(Opened);
            if (!Awake) return;
            if (open.Count == 0) { Attend("Nenhum programa aberto para fechar", $"Ouvi \"{WhatsApp.Short(text, 80)}\"."); return; }
            Own.Choosing = true;
            Attend("Qual programa você quer fechar?", "Diga só o nome. Abertos: " + string.Join(", ", open.Take(6).Select(a => OrbGrammar.Shown(a))) + ".");
            return;
        }
        if (unsure)
        {
            if (ends == null || _wary || _leaving || _unsure++ > 0) { Missed(true, text); return; }
            Log.Write("orb: fechar ouvido sem certeza, pergunta");
            _offer = ends;
            Attend($"Você quis dizer \"{OrbSense.Say(ends)}\"?", "Diga \"sim\" ou peça de outro jeito.");
            return;
        }
        Log.Write($"orb: pedido que não fez sentido ({(Own.Ready ? $"{Own.Last.Ms} ms, volume {Own.Last.Peak:0.000}" : $"{_ear.Span} ms")})");
        if (WhatsApp.Relay(text) is { } relay) { await MessageAsync(relay, false, ask: true); return; }
        if (_unsure++ == 0)
        {
            // O pedido que soa parecido vale mais que o palpite pelas palavras: elas foram mal lidas.
            var near = (own && Own.Guess is { } like && known.Understand(like) is [var one] ? one : null) ?? ends ?? known.Nearly(text);
            string said = "";
            if (near != null) (near, said) = Aimed(near);
            _offer = said.Length > 0 ? near : null;
            if (near == null && OrbSense.Missing(text) is { } absent) Attend($"Não achei \"{WhatsApp.Short(absent, 40)}\" neste PC", "Diga o nome como aparece no menu Iniciar.");
            else if (said.Length > 0) Attend($"Você quis dizer \"{said}\"?", "Diga \"sim\" ou peça de outro jeito.");
            else Attend("Não entendi", $"Ouvi \"{WhatsApp.Short(text, 80)}\". Pode pedir de outro jeito?");
            return;
        }
        CloseEar();
        Disarm();
        _lastWord = true;
        Say("Ainda não sei fazer isso", $"Ouvi \"{WhatsApp.Short(text, 80)}\". Abra o Orb na ilha para ver o que dá para pedir.");
    }

    /// <summary>Quanto se espera pela segunda escuta. Passou disso, vale o que o PC entendeu.</summary>
    internal static TimeSpan BetterLimit = TimeSpan.FromSeconds(6);

    /// <summary>Há quem ouça de novo, com a permissão da pessoa: a fala livre da Microsoft, ou a IA dela com <see cref="AppSettings.OrbAiListens"/>.</summary>
    bool Doubles => Own.Ready && ReferenceEquals(Online(), Own) && (Beyond().Ready || Settings.Current.OrbAiListens && Ai() is { Ready: true, Hears: true });

    /// <summary>
    /// O ouvido do PC é bom no chamado e nos pedidos da lista, e fraco em frase livre. O que ele não entendeu, dito a quem foi chamado, é
    /// ouvido de novo por um reconhecedor grande, se a pessoa permitiu. O que é daqui (fechar programa, um nome da agenda, "sim") não sai do PC.
    /// null = fica o texto que já havia.
    /// </summary>
    async Task<string?> BetterAsync(string text, byte[] wav, bool unsure, CancellationTokenSource ask)
    {
        if (unsure || !Doubles || OrbGrammar.Farewell(text) || OrbGrammar.Plain(text) is "sim" or "nao") return null;
        var known = _grammar ??= Build();
        bool body = Pending is { Confirm: false, Who.Length: > 0, Options.Count: 0 };
        if (body ? known.Resolve(text) is { Command.Verb: OrbVerb.Cancel or OrbVerb.Dismiss } : Pending != null) return null;
        bool message = !body && WhatsApp.Read(text, false) is { Text.Length: > 0 };
        if (!body && !message && (known.Heard(text) != null || known.Understand(text) != null || OrbGrammar.Shutting(text) || Own.Guess is { } like && known.Quits(like) is { Length: > 0 }
            || _timed is { } at && Environment.TickCount64 - at < 30_000 && OrbSense.Amended(text) != null)) return null;
        using var soon = CancellationTokenSource.CreateLinkedTokenSource(ask.Token);
        soon.CancelAfter(BetterLimit);
        string? heard = null;
        try { heard = Beyond().Ready ? await Beyond().HearAsync(wav, soon.Token) : await Ai().HearAsync(wav, soon.Token); }
        catch (OrbAiException e) { Log.Write("orb: segunda escuta: " + e.Why.Title); }
        catch (OperationCanceledException) when (!ask.IsCancellationRequested) { Log.Write("orb: segunda escuta: demorou"); }
        if (_ask != ask) return null;
        ask.CancelAfter(AskLimit);
        Wait(AskLimit + TimeSpan.FromSeconds(5));
        if (string.IsNullOrWhiteSpace(heard) || OrbGrammar.Plain(heard).Length == 0) return null;
        // Quem ouviu de novo tem de concordar que era uma mensagem: o destinatário nunca some por causa de outra leitura.
        if (message && WhatsApp.Read(heard, false) is not { Text.Length: > 0, Arg.Length: > 0 }) return null;
        Log.Write($"orb: segunda escuta: {(OrbGrammar.Plain(heard) == OrbGrammar.Plain(text) ? "igual" : "outra leitura")}");
        return heard;
    }

    /// <summary>"Valeu, era isso": responde e encerra a conversa. Sem o chamado pode ser da sala: só sai de cena.</summary>
    void Bye(string text, bool unsure)
    {
        if (unsure || _wary)
        {
            if (_turns.Count > 0 && _turns[^1].Title is "" or "Pensando") _turns.RemoveAt(_turns.Count - 1);
            Heard = ""; Reply = ("", "");
            Rest();
            return;
        }
        CloseEar();
        Disarm();
        _lastWord = true;
        Say(OrbGrammar.Goodbye(text), "");
    }

    async Task<(string, string)> SearchAsync(OrbAi ai, OrbCommand command, CancellationTokenSource ask)
    {
        Say("Pesquisando", command.Arg);
        string? found = await ai.SearchAsync(command.Arg, ask.Token);
        // Esta IA não pesquisa: o navegador, sim.
        if (found == null) return _ask == ask ? await Execute(command with { Verb = OrbVerb.Browse }) : default;
        return (command.Arg, _searched = found.Length > 0 ? found : "Não encontrei uma resposta.");
    }

    // ---------------- Ajuste contínuo ("vai diminuindo o brilho") ----------------

    (string Title, string Text) _glided = ("", "");

    void StopGlide() { _glideT.Stop(); _glide = null; }

    /// <summary>Um passo. Termina sozinho quando o valor não muda mais: chegou a 0 ou a 100.</summary>
    internal async Task GlideAsync()
    {
        if (_glide is not { } command) return;
        try
        {
            var now = await Execute(command);
            if (!ReferenceEquals(_glide, command)) return;      // pararam enquanto a tela respondia
            bool end = now == _glided;
            _glided = now;
            if (!end) { _glideT.Start(); return; }
        }
        catch (Exception e) { Log.Write(e); _glided = ("Não consegui fazer isso", Heard); }
        StopGlide();
        Wait(NextWait);
        Say(_glided.Title, _glided.Text);
    }

    // ---------------- Reconhecimento do Windows ----------------

    // O primeiro reconhecedor do processo leva uns 10 s para nascer (medido: 10,6 s; os seguintes, menos de 10 ms).
    // Criado na thread da ilha ele a congelava por esse tempo e, preso a ela, também deixava de entregar os resultados
    // e o fim da sessão. Por isso TUDO aqui nasce no pool, e um reconhecedor parado fica guardado: é ele que mantém os
    // próximos instantâneos. Existir não abre o microfone; quem abre é o StartAsync da sessão.
    readonly object _engineSync = new();
    Task<SpeechRecognizer>? _engine;

    Task<SpeechRecognizer> EngineAsync(string language)
    {
        lock (_engineSync)
        {
            if (_engine is { IsFaulted: false, IsCanceled: false } ready) return ready;
            return _engine = Task.Run(() => new SpeechRecognizer(new Windows.Globalization.Language(language)));
        }
    }

    /// <summary>Qual das frases que o Windows ouviu vale, e com que certeza.</summary>
    /// <param name="others">As outras possibilidades, da mais para a menos provável.</param>
    /// <param name="awake">Já está atendendo: um chamado em segundo lugar não interessa, e trocar por ele apagaria o pedido.</param>
    internal static (string Text, SpeechRecognitionConfidence Confidence) Choose(OrbGrammar grammar, string text, SpeechRecognitionConfidence confidence, Func<IEnumerable<string>> others, bool awake)
    {
        bool doubtful = confidence is SpeechRecognitionConfidence.Low or SpeechRecognitionConfidence.Rejected;
        // O chamado pode ter ficado em segundo lugar, atrás de uma frase parecida: vale como incerto.
        if (doubtful && !awake && grammar.Heard(text) is not { Called: true } && others().FirstOrDefault(o => grammar.Heard(o) is { Called: true }) is { } call)
            return (call, SpeechRecognitionConfidence.Rejected);
        // Dormindo, o que o Windows achou ser outra coisa é outra coisa: procurar um chamado no meio dela acordaria à toa.
        if (awake && grammar.Heard(text) == null && others().FirstOrDefault(o => grammar.Heard(o) != null) is { } near)
            return (near, confidence == SpeechRecognitionConfidence.Rejected ? confidence : SpeechRecognitionConfidence.Low);
        return (text, confidence);
    }

    /// <summary>
    /// Uma regra para o reconhecedor (<see cref="OrbGrammar.LevelRules"/>, <see cref="OrbGrammar.CallRules"/>). O Windows só a aceita
    /// num arquivo. null = não deu para gravar: a lista de frases prontas entra no lugar.
    /// </summary>
    static async Task<Windows.Storage.StorageFile?> RuleAsync(string name, string rule)
    {
        try
        {
            string file = Path.Combine(Settings.Ephemeral ? Path.GetTempPath() : Settings.DataDir, $"orb-{name}.grxml");
            if (!File.Exists(file) || File.ReadAllText(file) != rule) File.WriteAllText(file, rule);
            return await Windows.Storage.StorageFile.GetFileFromPathAsync(file).AsTask().ConfigureAwait(false);
        }
        catch (Exception e)
        {
            if (!_noRules) Log.Write($"orb: a regra \"{name}\" não pôde ser gravada: {e.Message}");
            _noRules = true;
            return null;
        }
    }
    static bool _noRules;

    static Task<string?> SpokenAsync() =>
        Task.Run(() => SpeechHelp.Pick(SpeechHelp.Language, SpeechRecognizer.SupportedGrammarLanguages.Select(l => l.LanguageTag)));

    /// <summary>Carrega o reconhecimento antes do primeiro pedido. Não ouve nada.</summary>
    public async Task PrepareAsync()
    {
        try { if (await SpokenAsync().ConfigureAwait(false) is { } spoken) await EngineAsync(spoken).ConfigureAwait(false); }
        catch (Exception e) { Log.Write(e); }       // o primeiro pedido tenta de novo e explica
    }

    /// <summary>Ilha de teste usada com o mouse de verdade: um clique no Mini Orb não pode abrir o microfone de quem está na sala.</summary>
    internal bool Shut { get; set; }
    internal int Kept { get; private set; }

    internal async Task StartAsync()
    {
        if (Shut) { Kept++; Awake = _opening = false; return; }
        var token = _requests.Request(true);
        _retryT.Stop();
        Error = null; Fix = SpeechFix.None;
        _grammarOf = Expected();
        bool names = _grammarOf == NamesOnly;
        var grammar = _grammar = names ? OrbGrammar.Answers(People().Concat(OrbGrammar.Names)) : Build();
        NotifyChanged();
        try { await _requests.Gate.WaitAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        Recognition? next = null;
        try
        {
            token.ThrowIfCancellationRequested();
            // O ouvido próprio leva uns 3 s para carregar: abrir o do Windows só por esse tempo custaria a memória dos dois.
            if (_attached && _asked && LocalEar.Here && !Own.Ready) await Own.LoadAsync().WaitAsync(LoadLimit, token).ConfigureAwait(false);
            // Perguntar antes evita a exceção do construtor, e outra variante da mesma língua já serve.
            bool own = Own.Ready;
            if (own)
            {
                var (expected, make) = await CaptureRequests.OnUiAsync(() => (Expected(), Gather()), token).ConfigureAwait(false);
                Teach(make());
                var mine = make();
                await CaptureRequests.OnUiAsync(() => { if (_requests.Current(token)) (_grammarOf, _grammar) = (expected, mine); return 0; }, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
            }
            string? spoken = own ? null : await SpokenAsync().ConfigureAwait(false);
            if (own || spoken == null && Online().Ready)
            {
                // Com o ouvido próprio, ou sem o português do Windows, quem ouve o pedido é a fala livre. Sem o próprio, o chamado fica com a voz ensinada.
                StopCore();
                Unaided = Listening = true;
                CaptureRequests.Notify(() => { if (_requests.Current(token) && Awake && _opening) Attend("Pode falar"); });
                return;
            }
            if (spoken == null) { Fail(token, SpeechHelp.MissingLanguage); return; }
            var engine = EngineAsync(spoken);
            if (!engine.IsCompleted)
            {
                Preparing = true;
                NotifyChanged();
            }
            // Desistir no meio volta na hora: o Windows termina de carregar por trás e serve para a próxima vez.
            await engine.WaitAsync(LoadLimit, token).ConfigureAwait(false);
            Preparing = false;
            // No pool de propósito (ver EngineAsync).
            Recognition? made = null;
            var making = Task.Run(() =>
            {
                var rec = new SpeechRecognizer(new Windows.Globalization.Language(spoken));
                made = new Recognition(rec, token);
                // Com a saída "outra coisa", o nome de alguém sumiria nela: na pergunta "Para quem?" vai a lista simples.
                var calls = names ? null : RuleAsync("chamado", OrbGrammar.CallRules).GetAwaiter().GetResult();
                rec.Constraints.Add(calls != null ? new SpeechRecognitionGrammarFileConstraint(calls, "chamado")
                    : new SpeechRecognitionListConstraint(OrbGrammar.CallLines, "chamado"));
                if (!names) Filtered = calls != null;
                var levels = names ? null : RuleAsync("ajustes", OrbGrammar.LevelRules).GetAwaiter().GetResult();
                rec.Constraints.Add(new SpeechRecognitionListConstraint(grammar.Lines(levels == null), "orb"));
                if (levels != null) rec.Constraints.Add(new SpeechRecognitionGrammarFileConstraint(levels, "ajuste"));
                return rec.CompileConstraintsAsync().AsTask(token);
            }, token);
            SpeechRecognitionCompilationResult comp;
            try { comp = await making.WaitAsync(OpenLimit, token).ConfigureAwait(false); }
            // Passou do prazo: ela ainda pode nascer, e o microfone e a memória ficariam com uma sessão que ninguém mais usa.
            catch { _ = making.ContinueWith(_ => Release(made), TaskScheduler.Default); throw; }
            next = made;
            token.ThrowIfCancellationRequested();
            if (comp.Status != SpeechRecognitionResultStatus.Success)
            {
                Log.Write("orb: preparação terminou em " + comp.Status);
                Fail(token, SpeechHelp.Explain(comp.Status) ?? ("O reconhecimento de voz não pôde ser preparado. Tente de novo.", SpeechFix.None));
                StopCore();
                return;
            }
            // A sessão nova já está pronta quando a anterior sai: numa renovação o microfone fica fechado só o tempo de abrir.
            StopCore();
            var active = _recognition = next!;
            next = null;
            active.Session = active.Recognizer.ContinuousRecognitionSession;
            // Cada sessão responde pelos próprios eventos: comparar o remetente dependia de o Windows devolver o mesmo objeto.
            void OnResult(SpeechContinuousRecognitionSession session, SpeechContinuousRecognitionResultGeneratedEventArgs e)
            {
                if (e.Result.Status != SpeechRecognitionResultStatus.Success) return;
                var length = e.Result.PhraseDuration;
                var (text, confidence) = Choose(grammar, e.Result.Text, e.Result.Confidence, () => e.Result.GetAlternates(4).Select(a => a.Text), Awake);
                double raw = e.Result.RawConfidence;
                CaptureRequests.Notify(() => { if (IsCurrent(active)) { _raw = raw; Raw?.Invoke(text, confidence); Catch(text, confidence, length); } });
            }
            void OnEnd(SpeechContinuousRecognitionSession _, SpeechContinuousRecognitionCompletedEventArgs e) => OnCompleted(active, e.Status);
            active.Session.ResultGenerated += OnResult;
            active.Session.Completed += OnEnd;
            active.Detach = () => { active.Session.ResultGenerated -= OnResult; active.Session.Completed -= OnEnd; };
            if (Trace != null)
            {
                active.Recognizer.StateChanged += (_, e) => Trace?.Invoke("estado " + e.State);
                active.Recognizer.RecognitionQualityDegrading += (_, e) => Trace?.Invoke("qualidade " + e.Problem);
            }
            await active.Session.StartAsync().AsTask(token).WaitAsync(OpenLimit, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            Listening = true;
            _logged = 0;
            // Só agora o tempo do pedido começa: a carga da primeira vez não pode gastá-lo.
            CaptureRequests.Notify(() => { if (IsCurrent(active) && Awake && _opening) Attend("Pode falar"); });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Uma renovação interrompida por outro início não derruba a escuta: quem pediu depois decide.
            if (!_requests.Wanted) StopCore();
        }
        catch (Exception e)
        {
            // "Escutar sempre" tenta de novo a cada 30 s: o mesmo erro entra uma vez no Diagnóstico, não 120 por hora.
            if (_logged != e.HResult) { _logged = e.HResult; Log.Write(e); }
            Fail(token, SpeechHelp.Explain(e));
            StopCore();
        }
        finally
        {
            Release(next);
            Preparing = false;
            _requests.Gate.Release();
            NotifyChanged();
        }
    }

    void Fail(CancellationToken token, (string Message, SpeechFix Fix) problem)
    {
        if (!_requests.Current(token)) return;
        (Error, Fix) = problem;
        _requests.Failed(token);
        CaptureRequests.Notify(() => Stumble(problem.Message));
    }

    /// <summary>A escuta caiu: avisa quem estava falando e, em "Escutar sempre", tenta de novo daqui a pouco.</summary>
    void Stumble(string? message)
    {
        bool waiting = Awake;
        Drop();
        if (waiting && message != null) { Heard = ""; Say("Não consegui ouvir", message); }
        // Fone desligado e religado é o caso comum. Pacote de fala que falta não aparece sozinho.
        if (Settings.Current.OrbAlways && Settings.Current.IsOn("orb") && !_asleep && Fix != SpeechFix.InstallLanguage)
        {
            _retryT.Interval = TimeSpan.FromSeconds(RetrySeconds[Math.Min(_tries++, RetrySeconds.Length - 1)]);
            _retryT.Start();
        }
        SyncWatch();
        Changed?.Invoke();
    }

    bool IsCurrent(Recognition active) => ReferenceEquals(active, _recognition) && _requests.Current(active.Token);

    void NotifyChanged() => CaptureRequests.Notify(() => { SyncWatch(); Changed?.Invoke(); });

    void OnCompleted(Recognition active, SpeechRecognitionResultStatus status)
    {
        CaptureRequests.Notify(() =>
        {
            if (!IsCurrent(active)) return;
            Listening = false;
            // O Windows encerra a sessão depois de um tempo de silêncio: quem escuta sempre recomeça.
            if (status == SpeechRecognitionResultStatus.TimeoutExceeded) { _ = StartAsync(); return; }
            Log.Write("orb: a sessão terminou em " + status);
            var problem = SpeechHelp.Explain(status);
            if (problem is { } p) (Error, Fix) = p;
            _ = StopAsync();
            Stumble(problem?.Message);
        });
    }

    internal Task StopAsync() => StopRequestedAsync(false);
    /// <summary>A parte da saída que só vale na thread da interface: a página da transcrição recusa outra thread, e ficava aberta.</summary>
    internal void Detach()
    {
        if (!_attached) return;
        _attached = false;
        Settings.ChangedKind -= OnSettings; Svc.Contacts.Changed -= Sync;
        Svc.OnlineEar.Close();
    }

    public Task ShutdownAsync()
    {
        Detach();
        Drop();
        _retryT.Stop(); _watchT.Stop();
        Ear.Run(false);
        Own.Unload();
        _level?.Dispose(); _level = null;
        return StopRequestedAsync(true);
    }

    async Task StopRequestedAsync(bool shutdown)
    {
        var token = _requests.Request(false, shutdown);
        NotifyChanged();
        try { await _requests.Gate.WaitAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        try { if (_requests.Current(token)) StopCore(); }
        finally { _requests.Gate.Release(); NotifyChanged(); }
    }

    void StopCore()
    {
        var active = _recognition;
        _recognition = null;
        Unaided = Listening = false;
        Release(active);
    }

    /// <summary>
    /// Fecha o microfone descartando o reconhecedor (medido: 3 ms). O StopAsync da sessão não serve: quando ela emudeceu,
    /// ele nunca volta e o microfone ficava aberto até o prazo.
    /// </summary>
    static void Release(Recognition? session)
    {
        if (session == null) return;
        _ = Task.Run(() =>
        {
            try
            {
                session.Detach?.Invoke();
                // Descartar não devolve as frases compiladas (medido: uns 30 MB que esperavam a coleta de lixo, que parado quase não vem).
                foreach (var list in session.Recognizer.Constraints.OfType<SpeechRecognitionListConstraint>()) list.Commands.Clear();
                session.Recognizer.Constraints.Clear();
            }
            catch (Exception e) { Log.Write(e); }
            try { session.Recognizer.Dispose(); } catch (Exception e) { Log.Write(e); }
        });
    }

    /// <summary>
    /// Pede ao Windows o pacote de fala em português. O download é do próprio Windows (DISM), numa janela que mostra o
    /// andamento, depois que o usuário aceita o pedido de administrador.
    /// </summary>
    public async Task InstallLanguageAsync()
    {
        if (Installing) return;
        Installing = true;
        NotifyChanged();
        try
        {
            string dism = Path.Combine(Environment.SystemDirectory, "dism.exe");
            var ask = new System.Diagnostics.ProcessStartInfo(dism, $"/Online /Add-Capability /CapabilityName:{SpeechHelp.Capability}") { UseShellExecute = true, Verb = "runas" };
            // Fora da thread da ilha: a chamada só volta quando o usuário responde ao pedido de administrador.
            using var setup = await Task.Run(() => System.Diagnostics.Process.Start(ask)).ConfigureAwait(false);
            if (setup == null) return;
            await setup.WaitForExitAsync().ConfigureAwait(false);
            Log.Write($"orb: instalação do pacote de fala terminou com {setup.ExitCode}");
            (Error, Fix) = setup.ExitCode switch
            {
                0 => ((string?)null, SpeechFix.None),
                3010 => ("Pacote de fala instalado. Reinicie o computador para usar o Orb.", SpeechFix.None),
                _ => ("O Windows não conseguiu baixar o pacote de fala. Confira a internet e tente de novo.", SpeechFix.InstallLanguage)
            };
            if (Error == null) CaptureRequests.Notify(Sync);
        }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) { }     // recusou o pedido de administrador
        catch (Exception e)
        {
            Log.Write(e);
            (Error, Fix) = ("Não foi possível iniciar a instalação do pacote de fala.", SpeechFix.InstallLanguage);
        }
        finally { Installing = false; NotifyChanged(); }
    }
}

/// <summary>Nível do microfone padrão, sem abrir captura nem ler som: é o mesmo medidor do painel de som do Windows.</summary>
sealed class MicLevel : IDisposable
{
    readonly NAudio.CoreAudioApi.MMDevice _device;
    MicLevel(NAudio.CoreAudioApi.MMDevice device) => _device = device;

    public static MicLevel? Open()
    {
        try
        {
            using var en = new NAudio.CoreAudioApi.MMDeviceEnumerator();
            return new(en.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Capture, NAudio.CoreAudioApi.Role.Console));
        }
        catch { return null; }      // sem microfone: o próprio reconhecedor avisa
    }

    /// <summary>0 a 1; 0 também quando o aparelho some no meio.</summary>
    public float Peak { get { try { return _device.AudioMeterInformation.MasterPeakValue; } catch { return 0; } } }

    public void Dispose() { try { _device.Dispose(); } catch { } }

    /// <summary>
    /// O reconhecedor do Windows está puxando o microfone? É o sinal certo da surdez: a sessão surda diz que está ouvindo,
    /// mas o fluxo dela parou. null = não deu para saber.
    /// </summary>
    internal static bool? Flowing()
    {
        try
        {
            bool? flowing = null;
            var ids = System.Diagnostics.Process.GetProcessesByName("SpeechRuntime").Select(p => { using (p) return (uint)p.Id; }).ToHashSet();
            if (ids.Count == 0) return null;
            using var en = new NAudio.CoreAudioApi.MMDeviceEnumerator();
            foreach (var device in en.EnumerateAudioEndPoints(NAudio.CoreAudioApi.DataFlow.Capture, NAudio.CoreAudioApi.DeviceState.Active))
                using (device)
                {
                    var sessions = device.AudioSessionManager.Sessions;
                    for (int i = 0; i < sessions.Count; i++)
                        using (var session = sessions[i])
                            if (ids.Contains(session.GetProcessID))
                                flowing = flowing == true || session.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive;
                }
            return flowing;
        }
        catch (Exception) { return null; }
    }
}

/// <summary>
/// Decide quando renovar a escuta: nível parado no mesmo valor por <see cref="Still"/> leituras seguidas, com a sessão
/// já velha. Voz e ruído nunca repetem o valor, então isto não corta uma frase no meio. Sem esse sinal, a sessão ainda é
/// trocada por idade: na primeira pausa depois de <see cref="Old"/>, ou de qualquer jeito em <see cref="Oldest"/>.
/// Pura, para o runner.
/// </summary>
public struct MicStall
{
    internal const int Still = 5;            // 1 s a cada 200 ms
    internal const long MinAge = 5000, Oldest = 180_000;
    /// <summary>O harness encurta para não esperar.</summary>
    internal static long Old = 45_000;
    internal const float Hush = .03f;        // abaixo disto ninguém está falando perto do microfone
    float _last;
    int _same, _quiet;
    public MicStall() { _last = -1; _same = _quiet = 0; }
    /// <summary>O nível parou no mesmo valor: silêncio puro ou uma sessão surda.</summary>
    public readonly bool Frozen => _same >= Still;

    /// <param name="busy">Atendendo um pedido: a troca por idade espera.</param>
    public bool Step(long age, float peak, bool busy = false)
    {
        _same = peak == _last ? _same + 1 : 0;
        _quiet = peak < Hush ? _quiet + 1 : 0;
        _last = peak;
        return age >= MinAge && Frozen || !busy && (age >= Oldest || age >= Old && _quiet >= Still);
    }
}
