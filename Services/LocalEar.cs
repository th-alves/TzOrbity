using System.Threading.Channels;
using NAudio.Wave;

namespace TzOrbity;

/// <summary>Um modelo de fala que roda no PC. Usado por uma thread de cada vez.</summary>
internal abstract class SpeechModel : IDisposable
{
    /// <summary>Amostras por pedaço do <see cref="Voice"/>: 32 ms.</summary>
    public const int Chunk = 512;
    /// <summary>A chance de haver voz neste pedaço, de 0 a 1. Os pedaços vêm em ordem.</summary>
    public abstract float Voice(ReadOnlySpan<float> pcm);
    /// <summary>Quanto o começo do som combina com o chamado (perto de 0 ou mais = é ele), e onde ele termina.</summary>
    /// <param name="anywhere">Procura também no meio.</param>
    public abstract (double Score, int EndMs) Call(ReadOnlySpan<float> pcm, bool anywhere = false);
    /// <summary>As leituras possíveis, a melhor primeiro.</summary>
    public abstract IReadOnlyList<(string Text, double Log)> Read(ReadOnlySpan<float> pcm, SpeechHints? hints);
    /// <summary>
    /// O pedido da lista que melhor explica a última fala lida, e a distância dele para a leitura livre: 0 = tão bom quanto ela; quanto
    /// mais abaixo, menos parecido.
    /// </summary>
    public (string Text, double Gap)? Among(SpeechList list) => Ranked(list) is [var best, ..] ? best : null;
    /// <summary>Todos os que explicam o som, o melhor primeiro.</summary>
    public virtual IReadOnlyList<(string Text, double Gap)> Ranked(SpeechList list) => [];
    public abstract void Dispose();
}

/// <summary>A gravação de um pedido, que pode ser largada no meio.</summary>
internal interface IClip
{
    /// <summary>O microfone não abriu: esta fala não vai chegar.</summary>
    bool Failed { get; }
    void Stop();
}

/// <summary>
/// O ouvido que não depende do reconhecedor do Windows nem da internet. Trabalha em etapas, como os assistentes de celular: percebe
/// que alguém falou (<see cref="SpeechCut"/>), confere se foi o chamado (<see cref="SpeechModel.Call"/>) e só então passa a fala
/// para texto livre, que o <see cref="OrbSense"/> interpreta. O reconhecedor do Windows escolhe sempre alguma frase da lista,
/// mesmo quando ninguém falou com ele; aqui, o que não é pedido continua sendo só texto e nada acontece.
/// <para>O som fica na memória, no máximo a fala em andamento, e nunca vai para o disco nem para a rede.</para>
/// </summary>
internal sealed class LocalEar : OnlineEar
{
    const int Rate = 16000, PerMs = Rate / 1000;
    /// <summary>Em ms: o que se guarda antes da voz, e quanto do som é comparado com o chamado de cada vez.</summary>
    const int Lead = 450, Look = 2600;
    /// <summary>
    /// Pausa em que já vale conferir o chamado; e, numa fala sem pausa (a TV ligada), de quanto em quanto tempo conferir.
    /// </summary>
    const int CallPause = 260, CallEvery = 800, CallFirst = 1100;
    /// <summary>Quanto de voz já pode ser "Orb": dito depressa, é uma sílaba só.</summary>
    const int CallVoice = 160;
    /// <summary>Pausa em que o pedido é lido, e a que encerra o que ainda não faz sentido. Entre uma e outra, decide <see cref="Patience"/>.</summary>
    const int KnownPause = 550, ThinkPause = 1500;
    /// <summary>
    /// A nota que vale como chamado, e a que só vale repetida em seguida. O chamado é só "Orb" e só vale no começo de uma fala, depois de um
    /// silêncio: em 31/12/2026, o "E aí, Orb" procurado em qualquer ponto acordou sozinho seis vezes em meia hora, cinco delas no meio de conversa.
    /// Medido no mesmo dia com 12 vozes sintetizadas: ver docs/DESENVOLVIMENTO.md. Voz sintética não prova a sala de verdade: as notas de lá vão
    /// para o Diagnóstico.
    /// </summary>
    internal const double IsCall = -5, IsNear = -6.5;
    /// <summary>Daqui para cima não há dúvida. Abaixo, o Orb pergunta "Me chamou?" e confirma o pedido antes de fazer.</summary>
    internal const double IsSure = -2.5;
    /// <summary>Com som saindo do PC, só isto vale: um vídeo também começa frases.</summary>
    internal const double IsLoud = -2;
    const int Insist = 8000;
    long _nearAt = -60_000;
    int _speech, _nearSpeech;
    /// <summary>Onde a fala em andamento começa no som guardado; negativo = o começo já foi solto.</summary>
    int _head;
    /// <summary>O alto-falante do PC está tocando algo? Chamado fora da thread da ilha.</summary>
    public Func<bool> Playing = () => false;
    /// <summary>Quantos chamados valeram.</summary>
    internal int Calls { get; private set; }
    /// <summary>Nota de chamado que não valeu, e se havia som no PC.</summary>
    internal Action<double, bool>? Refused;

    /// <summary>Quem monta o modelo; nulo = esta versão não o traz.</summary>
    internal static Func<SpeechModel?> Source = Bundled;
#if VOZ_LOCAL
    static string Folder => Path.Combine(AppContext.BaseDirectory, "voz");
    /// <summary>Esta versão traz o modelo.</summary>
    internal static bool Here => OnnxSpeech.Here(Folder);
    static SpeechModel? Bundled() => Here ? new OnnxSpeech(Folder) : null;
#else
    internal static bool Here => false;
    static SpeechModel? Bundled() => null;
#endif

    /// <summary>Ouviu o chamado (na thread da ilha), com a nota.</summary>
    public Action<double>? Called;
    /// <summary>Este texto é um pedido que o Orb sabe atender? Chamado fora da thread da ilha.</summary>
    public Func<string, bool> Makes = _ => false;
    /// <summary>Já se lê uma mensagem com o texto junto: procurar um pedido parecido na lista só atrasaria a pergunta.</summary>
    public Func<string, bool> Writes = _ => false;
    /// <summary>A frase manda fechar um programa pelo nome.</summary>
    public Func<string, bool> Shuts = _ => false;
    /// <summary>Todo jeito de fechar os programas abertos agora, e o pedido de cada um. Lido a cada fala que manda fechar; fora da thread da ilha.</summary>
    public Func<bool, IReadOnlyDictionary<string, string>> Closing = _ => new Dictionary<string, string>();
    /// <summary>O Orb perguntou qual programa fechar: basta o nome.</summary>
    public volatile bool Choosing;
    /// <summary>Perguntou "Posso enviar?": procura um sim ou um não no que foi lido. Nunca pelo som: um parecido mandaria a mensagem.</summary>
    public volatile bool Confirming;
    /// <summary>Quanto som tinha o último chamado aceito (ms): perto do teto, veio no meio de fala corrida.</summary>
    public int CallMs { get; private set; }
    /// <summary>
    /// Entre os abertos, o som decide com mais folga que na lista inteira. Medido com 10 vozes e ruído: 183 de 190 certos (a leitura livre, 90), nenhum
    /// programa trocado por outro. Só vale para quem disse "fecha" e um nome que não é coisa da casa: "fecha o zíper" fica em -5,5 do Zap, e fecharia o
    /// WhatsApp. O resto pergunta.
    /// </summary>
    internal const double Shuttable = -6, Askable = -12, Apart = 3;
    /// <summary>A que distância a segunda passada faz o pedido sem perguntar; abaixo dela, pergunta.</summary>
    public Func<string, double> Least = _ => IsSame;
    /// <summary>Quanto silêncio, em ms, encerra uma fala com este texto. Também fora da thread da ilha.</summary>
    public Func<string, int> Patience;
    public LocalEar() => Patience = text => Makes(text) ? KnownPause : ThinkPause;
    /// <summary>O último pedido, para o Diagnóstico: duração e pico do som. Nunca as palavras.</summary>
    public (int Ms, float Peak) Last { get; private set; }

    readonly object _sync = new(), _using = new(), _feeding = new(), _swap = new();
    /// <summary>Trocado só com a trava <see cref="_swap"/>, e descartado só com a <see cref="_using"/>: quem está no meio de uma conta termina antes.</summary>
    volatile SpeechModel? _model;
    Task<bool>? _load;
    int _loads;
    volatile SpeechHints? _hints;
    /// <summary>Sem o empurrão nas palavras dos pedidos: a pessoa está ditando uma mensagem ou um nome.</summary>
    public volatile bool Dictating;

    public override bool Ready => _model != null;
    /// <summary>O modelo não abriu: quem ouve é o Windows.</summary>
    public bool Failed { get; private set; }
    public override void Warm() { }
    public override void Close() { }

    /// <summary>Carrega o modelo (uns 2 s, fora da interface). Falso = não há modelo, ou ele não abriu.</summary>
    public Task<bool> LoadAsync() { lock (_swap) return _load ??= LoadAsync(_loads); }
    Task<bool> LoadAsync(int load) => Task.Run(() =>
    {
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            if (Source() is not { } model) return false;
            // Desligaram o Orb enquanto carregava: são 200 MB que ninguém devolveria. E, religado, o modelo que vale já é outro: não se mexe nele.
            bool late;
            lock (_swap) { late = load != _loads; if (!late) _model = model; }
            if (late) { model.Dispose(); return false; }
            if (!Settings.Ephemeral) Log.Write($"orb: ouvido próprio pronto em {clock.ElapsedMilliseconds} ms");
            return true;
        }
        catch (Exception e) { Failed = true; Log.Write("orb: ouvido próprio: " + e.Message); return false; }
    });

    public void Know(IEnumerable<string> words, IEnumerable<string>? requests = null) => (_hints, _list) = (new(words), requests == null ? null : new(requests));

    volatile SpeechList? _list;
    /// <summary>
    /// A segunda passada, quando a leitura livre não dá em pedido nenhum ("sou no máximo"): a distância em que o pedido da lista vale como dito, e
    /// a em que só vale perguntar. Medido em 30/12/2026, duas vozes e três ruídos: das 408 falas de conversa, a mais próxima ficou em -4,6 (era "isso
    /// mesmo", fora da lista desde então) e as outras abaixo de -8; dos pedidos, até -3,5 nenhum saiu trocado, e entre -3,5 e -8 um em cada cinco.
    /// </summary>
    internal const double IsSame = -3.5, IsLike = -8;
    /// <summary>A distância do pedido mais parecido, para o Diagnóstico. Nunca as palavras.</summary>
    internal Action<double, bool>? Matched;
    /// <summary>O pedido parecido com a última fala, para perguntar "Você quis dizer?"; nulo = nenhum.</summary>
    public string? Guess { get; private set; }

    // ---------------- Microfone ----------------

    MicSession? _mic;
    volatile bool _run;
    /// <summary>O harness entrega o som: o microfone não é aberto.</summary>
    internal bool Fed;
    int _generation;
    long _heardAt, _openedAt;
    string _why = "";
    /// <summary>Quem abre o microfone; o runner troca por um de mentira.</summary>
    internal Func<IWaveIn> Device = () => new WaveInEvent { DeviceNumber = -1, WaveFormat = new WaveFormat(Rate, 16, 1), BufferMilliseconds = 40 };
    volatile bool _down;
    /// <summary>O microfone não abriu: ninguém está ouvindo.</summary>
    public bool Down => _down;
    /// <summary>O microfone deixou de abrir (verdadeiro) ou voltou a entregar som. Chamado fora da thread da ilha, uma vez por mudança.</summary>
    internal Action<bool>? Lost;

    /// <summary>Abre ou fecha o microfone.</summary>
    public void Run(bool on)
    {
        if (on == _run) return;
        _run = on;
        _down = false;
        if (on) Open(); else Shut();
    }

    /// <summary>O fone saiu e voltou, ou o Windows parou de entregar som: abre de novo.</summary>
    public void Watch()
    {
        long now = Environment.TickCount64;
        if (!_run || Fed || now - _openedAt < 4000 || now - Interlocked.Read(ref _heardAt) < 3000) return;
        Shut();
        Open();
    }

    void Open()
    {
        if (Fed) return;
        _openedAt = Environment.TickCount64;
        int generation = Interlocked.Increment(ref _generation);
        _ = Task.Run(() =>
        {
            MicSession? session = null;
            try
            {
                var mic = Device();
                session = new MicSession(mic);
                // Quem entrega o som não espera a conta: ela corre atrás, na ordem.
                var queue = Channel.CreateBounded<(float[] Pcm, long At)>(new BoundedChannelOptions(250) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest });
                mic.DataAvailable += (_, e) =>
                {
                    Interlocked.Exchange(ref _heardAt, Environment.TickCount64);
                    if (_down && generation == _generation) { _down = false; _why = ""; Lost?.Invoke(false); }
                    var pcm = new float[e.BytesRecorded / 2];
                    for (int i = 0; i < pcm.Length; i++) pcm[i] = BitConverter.ToInt16(e.Buffer, i * 2) / 32768f;
                    queue.Writer.TryWrite((pcm, Environment.TickCount64));
                };
                mic.RecordingStopped += (_, _) => queue.Writer.TryComplete();
                lock (_sync)
                {
                    if (!_run || generation != _generation) { session.Stop(); return; }
                    _mic = session;
                }
                _ = Task.Run(async () =>
                {
                    // Um pedaço que dá errado não pode calar o ouvido: o som continuaria chegando, e ninguém perceberia a surdez.
                    await foreach (var (pcm, at) in queue.Reader.ReadAllAsync())
                        try { Push(pcm, at, generation); }
                        catch (Exception e) { Stumble(e); }
                });
                session.Start();
            }
            catch (Exception e)
            {
                bool mine;
                lock (_sync) { if (ReferenceEquals(_mic, session)) _mic = null; mine = _run && generation == _generation && !_down; if (mine) _down = true; }
                session?.Stop();
                if (e.Message != _why) Log.Write("orb: microfone do ouvido próprio: " + (_why = e.Message));
                if (mine) Lost?.Invoke(true);
            }
        });
    }

    string _tripped = "";
    /// <summary>A conta deu errado: larga a fala em andamento. Quem esperava por ela recebe um texto vazio, e o Orb pede para repetir.</summary>
    void Stumble(Exception e)
    {
        if (e.Message != _tripped) { _tripped = e.Message; Log.Write(e); }
        Clip? clip = null;
        byte[] wav = Wav([]);
        lock (_sync)
        {
            _rest.Clear(); _sound.Clear();
            Reset();
            if (_clip is { Told: true } && !_deaf) { clip = _clip; _clip = null; _ready = (wav, ""); }
        }
        try { clip?.Done(wav); } catch (Exception x) { Log.Write(x); }
    }

    void Shut()
    {
        Interlocked.Increment(ref _generation);
        MicSession? mic;
        lock (_sync) { mic = _mic; _mic = null; _sound.Clear(); _cut.Close(); _rest.Clear(); _found = false; }
        if (mic != null) _ = Task.Run(mic.Stop);
    }

    // ---------------- A fala em andamento (uma thread, com a trava) ----------------

    readonly List<float> _rest = new(), _sound = new();
    readonly SpeechCut _cut = new();
    /// <summary>Nesta fala: já ouviu o chamado; quando conferiu por último; onde começa o que veio depois dele.</summary>
    bool _found;
    int _looked, _from, _voicedAt;
    Clip? _clip;

    sealed class Clip(LocalEar ear, Action started, Action<byte[]> done, int longest, bool running) : IClip
    {
        /// <summary>Ninguém o chamou para esta fala: pode ser a TV, e procurar o pedido mais parecido é o que fazia o Windows errar.</summary>
        public readonly bool Uncalled = running;
        public Action Started = started;
        public Action<byte[]> Done = done;
        public int Longest = longest;
        public bool Told;
        /// <summary>O que já foi lido desta fala, e o silêncio que a encerra. Voltou a falar: lê de novo.</summary>
        public (float[] Pcm, string Text, int Need)? Draft;
        public bool Failed => ear._down;
        public void Stop() { lock (ear._sync) if (ear._clip == this) ear._clip = null; }
    }

    /// <summary>
    /// O próximo pedido inteiro, em WAV. Se a pessoa emendou o pedido no chamado ("Orb, volume em vinte"), é o que ela já
    /// está dizendo.
    /// </summary>
    /// <param name="running">Vale também a fala que já corria: a pessoa emendou outro pedido antes de o Orb terminar de responder.</param>
    public IClip Expect(Action started, Action<byte[]> done, int longest, bool running = false)
    {
        var clip = new Clip(this, started, done, longest, running);
        lock (_sync)
        {
            // Uma fala que já corria sem o chamado não é o pedido: era conversa.
            if (_cut.Open && !_found && !running) { _from = _sound.Count; _voicedAt = _cut.Voiced; }
            _clip = clip;
        }
        return clip;
    }

    int Ms(int samples) => samples / PerMs;

    // ---------------- Enquanto o próprio Orb fala ----------------

    // "Volume em 20%" saindo do alto-falante é um pedido perfeito: sem isto, ele obedeceria a si mesmo. Enquanto fala, nenhum pedido recebe som, e só
    // o chamado claro é ouvido, para calá-lo.
    volatile bool _deaf, _wipe;
    long _clearAt;

    /// <summary>O ouvido está tapado, inclusive no instante depois do fim da fala.</summary>
    public bool Deaf => _deaf;

    /// <summary>Tapa o ouvido. Falso = a pessoa já está falando, e quem se cala é o Orb.</summary>
    public bool Cover()
    {
        lock (_sync) { if (_clip is { Told: true } && !_deaf && !_wipe) return false; _deaf = true; _wipe = false; return true; }
    }

    /// <summary>
    /// Volta a ouvir, sem nada do que tocou. Vale só no próximo bloco gravado daqui em diante: com o PC ocupado, o som espera na fila, e o que já
    /// estava nela ainda é a voz do Orb.
    /// </summary>
    public void Uncover() { lock (_sync) { if (!_deaf) return; _deaf = false; _wipe = true; _clearAt = Environment.TickCount64; } }

    /// <summary>Um pedaço de som do microfone (ou do harness), a 16 kHz.</summary>
    /// <param name="at">Quando foi gravado; vazio = agora.</param>
    internal void Push(ReadOnlySpan<float> pcm, long? at = null) => Push(pcm, at, _generation);

    /// <param name="generation">De que abertura do microfone este som é: o que sobrou na fila da anterior não se mistura com a de agora.</param>
    void Push(ReadOnlySpan<float> pcm, long? at, int generation)
    {
        lock (_feeding)
        {
            if (_model is not { } model) return;
            lock (_sync)
            {
                if (generation != _generation || !Heed(at)) return;
                foreach (float v in pcm) _rest.Add(v);
            }
            while (true)
            {
                float[] chunk;
                lock (_sync)
                {
                    if (generation != _generation || _rest.Count < SpeechModel.Chunk) return;
                    chunk = _rest.GetRange(0, SpeechModel.Chunk).ToArray();
                    _rest.RemoveRange(0, SpeechModel.Chunk);
                }
                float voice;
                lock (_using) { if (!ReferenceEquals(model, _model)) return; voice = model.Voice(chunk); }
                Step(model, chunk, voice, generation);
            }
        }

        // Com a trava. Falso = ainda é a voz do próprio Orb.
        bool Heed(long? at)
        {
            if (_wipe)
            {
                if (at < _clearAt) return false;
                _wipe = false;
                _rest.Clear();
                Reset();
                _sound.Clear();
                if (_clip is { } waiting) { waiting.Draft = null; waiting.Told = false; }
            }
            return true;
        }
    }

    void Step(SpeechModel model, float[] chunk, float voice, int generation)
    {
        float[]? look = null, said = null;
        Clip? clip;
        bool begin = false, over = false, deaf;
        if (_cut.Open) _ = Playing();      // o medidor só sabe do instante: é preciso olhar enquanto se ouve
        lock (_sync)
        {
            if (generation != _generation) return;
            deaf = _deaf || _wipe;
            var asked = deaf ? null : _clip;
            _sound.AddRange(chunk);
            float sum = 0;
            foreach (float v in chunk) sum += v * v;
            bool opened = _cut.Push(voice, MathF.Sqrt(sum / chunk.Length) + 1e-5f, asked != null);
            // Falou por cima da TV: o pedido começa aqui, não no que ela dizia.
            if (_cut.Nearby && asked != null && !_found) { _from = Math.Max(_from, _sound.Count - 350 * PerMs); _voicedAt = 0; asked.Draft = null; }
            if (!_cut.Open || opened)
            {
                if (_sound.Count > Lead * PerMs) _sound.RemoveRange(0, _sound.Count - Lead * PerMs);
                if (!opened) return;
                (_found, _looked, _from, _voicedAt, _head) = (false, 0, 0, 0, 0);
                _speech++;
                if (asked != null) asked.Draft = null;
            }
            // A pessoa começou a falar por cima da TV: para o chamado, é aqui que a fala começa.
            if (_cut.Nearby && asked == null && !_found) (_head, _looked) = (Math.Max(0, _sound.Count - 350 * PerMs), 0);
            clip = asked;
            int length = Ms(_sound.Count);
            if (clip != null)
            {
                if (!clip.Told && _cut.Voiced - _voicedAt >= 160) clip.Told = begin = true;
                // Pedido não passa disso; só uma mensagem ditada. Sem pausa nenhuma, é a TV alta demais para separar.
                over = length - Ms(_from) > (Dictating ? clip.Longest : Math.Min(clip.Longest, 20_000));
                if (_cut.Quiet == 0 && !over) clip.Draft = null;       // voltou a falar: a próxima pausa lê de novo
                else if (clip.Told && clip.Draft == null && (over || _cut.Quiet >= KnownPause))
                {
                    int end = _sound.Count - Math.Max(0, _cut.Quiet - 300) * PerMs, from = Math.Max(0, _from);
                    if (end > from) said = _sound.GetRange(from, end - from).ToArray();
                }
            }
            else if (!_found && _cut.Voiced >= CallVoice && (deaf || _head >= 0))
            {
                // O chamado é a primeira coisa dita: passado o começo, o resto da fala não é conferido. Só por cima da voz do Orb vale em qualquer ponto.
                int head = deaf ? Math.Max(0, _sound.Count - Look * PerMs) : _head, since = length - Ms(deaf ? 0 : head);
                bool pause = _cut.Quiet is >= CallPause and < CallPause + SpeechCut.Step;
                if ((deaf || since <= Look) && (pause || _cut.Quiet == 0 && since - _looked >= (_looked == 0 ? CallFirst + Lead : CallEvery)))
                {
                    _looked = since;
                    look = _sound.GetRange(head, _sound.Count - head).ToArray();
                }
            }
        }
        if (begin) clip!.Started();
        if (look != null)
        {
            (double Score, int EndMs) call;
            lock (_using) { if (!ReferenceEquals(model, _model)) return; call = model.Call(look, deaf); }
            Scored?.Invoke(call.Score, Ms(look.Length));
            long now = Environment.TickCount64;
            // Insistir é chamar de novo, não a mesma fala conferida duas vezes.
            bool playing = Playing() || deaf;
            bool called = call.Score >= (playing ? IsLoud : IsCall) || !playing && call.Score >= IsNear && _nearSpeech != _speech && now - _nearAt < Insist;
            if (!playing && !called && call.Score >= IsNear) (_nearAt, _nearSpeech) = (now, _speech);
            if (!called && call.Score >= IsCall) Refused?.Invoke(call.Score, playing);
            if (called)
            {
                _nearAt = -60_000;
                Calls++;
                CallMs = Ms(look.Length);
                lock (_sync)
                {
                    if (generation != _generation) return;
                    _found = true;
                    _deaf = _wipe = false;
                    _cut.Relevel();
                    // O pedido emendado começa logo depois do chamado.
                    _from = Math.Max(0, _sound.Count - look.Length + call.EndMs * PerMs);
                    int tail = Ms(_sound.Count - _from);
                    _voicedAt = Math.Max(0, _cut.Voiced - Math.Max(0, tail - _cut.Quiet));
                }
                CaptureRequests.Notify(() => Called?.Invoke(call.Score));
            }
        }
        if (said != null)
        {
            var text = Understand(model, said, !clip!.Uncalled);
            clip!.Draft = (said, text, over ? 0 : Math.Max(Patience(text), _unread is { } raw ? Patience(raw) : 0));
            if (text.Length > 0 && !over) Drafted?.Invoke(text);
        }
        if (clip?.Draft is { } draft)
        {
            byte[] wav;
            lock (_sync)
            {
                if (_clip != clip || _cut.Quiet < draft.Need) return;
                wav = Wav(draft.Pcm);
                _clip = null;
                _ready = (wav, draft.Text);
                Last = (Ms(draft.Pcm.Length), draft.Pcm.Max(Math.Abs));
                Reset();
            }
            clip.Done(wav);
            return;
        }
        lock (_sync)
        {
            // Fala encerrada sem pedido, ou conversa comprida: solta o som.
            if ((_clip == null || deaf) && _cut.Quiet >= 700 || _clip is { Told: false } && _cut.Quiet >= ThinkPause) Reset();
            else if ((_clip == null || deaf) && !_found && _sound.Count > 2 * Look * PerMs) { int extra = _sound.Count - Look * PerMs; _sound.RemoveRange(0, extra); _head -= extra; if (deaf) _looked -= Ms(extra); }
        }
    }

    void Reset()
    {
        _cut.Close();
        (_found, _looked, _from, _voicedAt, _head) = (false, 0, 0, 0, 0);
        if (_sound.Count > Lead * PerMs) _sound.RemoveRange(0, _sound.Count - Lead * PerMs);
    }

    /// <summary>A nota de cada fala conferida e a duração dela, para o Diagnóstico e os testes. Nunca as palavras.</summary>
    internal Action<double, int>? Scored;

    // ---------------- Texto ----------------

    /// <summary>O que já entendeu, com a pessoa ainda podendo continuar: aparece na ilha enquanto ela fala. Fora da thread da ilha.</summary>
    internal Action<string>? Drafted;

    /// <summary>O último pedido. Trocado de uma vez só: a ilha o lê de outra thread.</summary>
    volatile Tuple<byte[], string>? _last;
    (byte[]? Wav, string Text) _ready { get => _last is { } l ? (l.Item1, l.Item2) : default; set => _last = value.Wav == null ? null : new(value.Wav, value.Text); }

    static byte[] Wav(float[] pcm)
    {
        var bytes = new byte[pcm.Length * 2];
        for (int i = 0; i < pcm.Length; i++) BitConverter.TryWriteBytes(bytes.AsSpan(i * 2), (short)(Math.Clamp(pcm[i], -1, 1) * 32767));
        return SpeechGate.Wav(bytes, Rate);
    }

    /// <summary>Quanto uma leitura pior pode valer mais que a primeira, só por fazer sentido como pedido.</summary>
    const double Slack = 4;
    /// <summary>
    /// "Quinze" e "onze" soam parecido num microfone fraco. Medido em 30/12/2026: lido certo, o segundo número fica 4 ou mais atrás; trocado, quase
    /// colado. Um número quebrado só fica se nenhum redondo (o que se pede quase sempre) estiver tão perto.
    /// </summary>
    const double Rounder = 3;
    static readonly System.Text.RegularExpressions.Regex Figure = new(@"\d+", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    static string Settle(SpeechModel model, string text)
    {
        if (Figure.Matches(text) is not [var said] || !int.TryParse(said.Value, out int n) || n is < 6 or > 100 || n % 5 == 0) return text;
        if (!System.Text.RegularExpressions.Regex.IsMatch(OrbGrammar.Plain(text), @"\b(?:timer|minutos|volume|som|brilho|contraste)\b|%")) return text;
        string With(string number) => text[..said.Index] + number + text[(said.Index + said.Length)..];
        var ways = new Dictionary<string, int>();
        foreach (int k in Enumerable.Range(1, 20).Select(i => i * 5).Append(n)) { ways.TryAdd(With(k.ToString()), k); ways.TryAdd(With(OrbGrammar.Words(k)), k); }
        var ranked = model.Ranked(new SpeechList(ways.Keys));
        double own = ranked.Where(r => ways[r.Text] == n).Select(r => r.Gap).DefaultIfEmpty(double.NegativeInfinity).Max();
        return ranked.FirstOrDefault(r => ways[r.Text] != n) is { Text: { } rival } round && round.Gap >= own - Rounder ? With(ways[rival].ToString()) : text;
    }

    /// <summary>O que a leitura livre dizia antes de a segunda passada trocar: é ela que diz se a pessoa parou no meio.</summary>
    string? _unread;
    /// <param name="match">Se a leitura não der em pedido, procura o mais parecido. Só depois do chamado.</param>
    string Understand(SpeechModel model, float[] pcm, bool match = true)
    {
        (Guess, _unread) = (null, null);
        if (pcm.Length < Rate / 5) return "";
        lock (_using)
        {
            if (!ReferenceEquals(model, _model)) return "";
            // Chamou de novo no lugar de pedir, ou o pedido veio junto com outro chamado.
            var head = pcm.AsSpan(0, Math.Min(pcm.Length, Look * PerMs));
            string name = "";
            if (!Dictating && model.Call(head) is { Score: >= IsCall } call)
            {
                name = "e aí orb";
                pcm = pcm[Math.Min(pcm.Length, call.EndMs * PerMs)..];
                if (pcm.Length < Rate * .35) return name;
            }
            var read = model.Read(pcm, Dictating ? null : _hints);
            if (read.Count == 0) return name;
            double best = read.Max(r => r.Log);
            if (Dictating) return read[0].Text.Length == 0 ? name : read[0].Text;
            if (Confirming)
            {
                // "Não envia" lido como "na envia" tem o "não" logo na leitura seguinte: ele vence.
                var near = read.Where(r => r.Log > best - Slack).ToList();
                return near.Select(r => r.Text).FirstOrDefault(t => OrbGrammar.Answer(t) is OrbConsent.No or OrbConsent.Fix) ?? near.Select(r => r.Text).FirstOrDefault(t => OrbGrammar.Answer(t) == OrbConsent.Yes)
                    ?? near.Select(r => r.Text).FirstOrDefault(Makes) ?? (read[0].Text.Length == 0 ? name : read[0].Text);
            }
            string? made = read.Where(r => r.Log > best - Slack).Select(r => r.Text).FirstOrDefault(Makes);
            string text = made != null ? Settle(model, made) : read[0].Text;
            if (made == null && text.Length > 0 && Writes(text)) return text;
            bool shut = OrbGrammar.Plain(text).StartsWith("fech", StringComparison.Ordinal);
            if (made == null && text.Length > 0 && (shut || match || Choosing) && Closing(Choosing) is { Count: > 0 } ways)
            {
                var near = model.Ranked(new SpeechList(ways.Keys)).Where(r => ways.ContainsKey(r.Text)).GroupBy(r => ways[r.Text]).Select(r => (Ask: r.Key, Gap: r.Max(x => x.Gap))).OrderByDescending(r => r.Gap).ToList();
                // Quem não disse "fecha" pode ter pedido outra coisa parecida.
                double other = shut || Choosing || near.Count == 0 || _list is not { } whole || model.Among(whole) is not { } rival || Shuts(rival.Text) ? double.NegativeInfinity : rival.Gap;
                if (near.Count > 0 && near[0].Gap > other)
                {
                    bool sure = near[0].Gap >= (Choosing || !match ? IsSame : Shuttable) && (Choosing || OrbGrammar.Shutting(text)) && (near.Count == 1 || near[0].Gap - near[1].Gap >= Apart);
                    Matched?.Invoke(near[0].Gap, sure);
                    if (sure) { _unread = text; return near[0].Ask; }
                    if (near[0].Gap >= (shut || Choosing ? Askable : IsLike)) { Guess = near[0].Ask; return text; }
                }
            }
            // Sem o chamado, só quem disse "fecha…" é conferido, e o resultado é sempre pergunta: depois do "abre", é o pedido mais comum de emendar.
            bool ends = !match && OrbGrammar.Plain(text).StartsWith("fech", StringComparison.Ordinal);
            if (ends && made == null && _list is { } all && model.Among(all) is { } end)
            {
                bool open = Shuts(end.Text) && end.Gap >= IsLike && !double.IsInfinity(Least(end.Text));
                Matched?.Invoke(end.Gap, false);
                if (open) Guess = end.Text;
            }
            if (match && made == null && text.Length > 0 && _list is { } list && model.Among(list) is { } hit)
            {
                bool same = hit.Gap >= Least(hit.Text);
                Matched?.Invoke(hit.Gap, same);
                if (same) { _unread = text; return hit.Text; }
                if (hit.Gap >= IsLike) Guess = hit.Text;
            }
            return text.Length == 0 ? name : text;
        }
    }

    public override Task<string> HearAsync(byte[] wav, CancellationToken token)
    {
        if (_ready is { Wav: { } known } ready && ReferenceEquals(known, wav)) { _ready = default; return Task.FromResult(ready.Text); }
        if (_model is not { } model) return Task.FromResult("");
        return Task.Run(() =>
        {
            var pcm = new float[Math.Max(0, wav.Length - 44) / 2];
            for (int i = 0; i < pcm.Length; i++) pcm[i] = BitConverter.ToInt16(wav, 44 + i * 2) / 32768f;
            return Understand(model, pcm);
        }, token);
    }

    public void Unload()
    {
        Run(false);
        SpeechModel? model;
        lock (_swap) { _loads++; (_load, model, _model) = (null, _model, null); }
        // Fora da interface: a trava pode estar com uma conta longa.
        if (model != null) _ = Task.Run(() => { lock (_using) model.Dispose(); });
    }
}
