using NAudio.Wave;

namespace TzOrbity;

/// <summary>Quem transforma texto em fala. Uma coisa de cada vez.</summary>
internal abstract class VoiceModel : IDisposable
{
    public abstract int Rate { get; }
    public abstract float[] Say(string text, int voice, float speed, int steps, CancellationToken token);
    public abstract void Dispose();
}

/// <summary>
/// A voz do Orb: prepara a fala fora da interface, toca e avisa quando começa e quando acaba. Uma fala nova cala a anterior. Nada sai do PC.
/// </summary>
internal sealed class OrbVoice
{
    /// <summary>Cinco passos bastam: com oito, a diferença é pequena e a espera cresce metade.</summary>
    const int Steps = 5, Kept = 24;
    /// <summary>Quanto som guardar, em amostras: um minuto. Sem este teto, falas compridas ocupavam dezenas de MB.</summary>
    internal const int Room = 60 * 44100;
    const float Pace = 1.05f;

    /// <summary>Quem monta o modelo; nulo = esta versão não o traz.</summary>
    internal static Func<VoiceModel?> Source = Bundled;
#if VOZ_LOCAL
    static string Folder => Path.Combine(AppContext.BaseDirectory, "fala");
    internal static bool Here => OnnxVoice.Here(Folder);
    static VoiceModel? Bundled() => Here ? new OnnxVoice(Folder) : null;
#else
    internal static bool Here => false;
    static VoiceModel? Bundled() => null;
#endif

    internal static readonly string[] Names = Enumerable.Range(1, 5).Select(i => "Feminina " + i).Concat(Enumerable.Range(1, 5).Select(i => "Masculina " + i)).ToArray();

    /// <summary>Toca e só volta no fim. Os testes trocam por um que não faz som.</summary>
    internal Func<float[], int, float, CancellationToken, Task> Play = PlayAsync;
    /// <summary>Na thread de quem pediu: vai começar a sair som (falso = desista), e acabou.</summary>
    internal Func<bool> Starting = () => true;
    internal Action Ended = () => { };

    readonly SemaphoreSlim _one = new(1);
    /// <summary>Em 16 bits, como sai no alto-falante: metade do tamanho.</summary>
    readonly Dictionary<(string, int), short[]> _made = new();
    readonly Queue<(string, int)> _order = new();
    internal int Stored => _made.Values.Sum(v => v.Length);
    readonly object _swap = new();
    /// <summary>Trocado só com a trava <see cref="_swap"/>, junto com a carga que vale (<see cref="_loads"/>).</summary>
    volatile VoiceModel? _model;
    Task<bool>? _load;
    int _loads;
    CancellationTokenSource? _now;

    public bool Ready => _model != null;
    /// <summary>Pronta ou ainda carregando: há o que devolver.</summary>
    public bool Held { get { lock (_swap) return _load != null; } }
    /// <summary>Preparando ou falando.</summary>
    public bool Busy => _now != null;
    /// <summary>O som está saindo.</summary>
    public bool Aloud => _aloud != null;
    CancellationTokenSource? _aloud;

    public Task<bool> LoadAsync() { lock (_swap) return _load ??= LoadAsync(_loads); }
    Task<bool> LoadAsync(int load) => Task.Run(() =>
    {
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            if (Source() is not { } model) return false;
            model.Say("Olá.", 0, 1, 1, default);        // a primeira é bem mais lenta
            // Desligaram a voz enquanto carregava: ninguém devolveria este modelo.
            bool late;
            lock (_swap) { late = load != _loads; if (!late) _model = model; }
            if (late) { model.Dispose(); return false; }
            if (!Settings.Ephemeral) Log.Write($"orb: voz pronta em {clock.ElapsedMilliseconds} ms");
            return true;
        }
        catch (Exception e) { Log.Write("orb: voz: " + e.Message); return false; }
    });

    public void Unload()
    {
        Hush();
        VoiceModel? model;
        lock (_swap) { _loads++; (_load, model, _model) = (null, _model, null); }
        if (model == null) return;
        _ = Task.Run(async () => { await _one.WaitAsync(); try { _made.Clear(); _order.Clear(); model.Dispose(); } finally { _one.Release(); } });
    }

    public void Hush() { var now = _now; _now = null; now?.Cancel(); }

    /// <summary>Diz o texto. Chamado na thread da ilha.</summary>
    public async Task SayAsync(string text, int voice, float volume)
    {
        Hush();
        if (text.Length == 0 || volume <= 0 || _model is not { } model) return;
        using var mine = new CancellationTokenSource();
        _now = mine;
        bool began = false;
        try
        {
            var pcm = await Task.Run(async () =>
            {
                await _one.WaitAsync(mine.Token);
                try { return Make(model, text, voice, mine.Token); }
                finally { _one.Release(); }
            });
            if (mine.IsCancellationRequested || pcm.Length == 0 || !Starting()) return;
            began = true;
            _aloud = mine;
            await Play(pcm, model.Rate, volume, mine.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log.Write("orb: voz: " + e.Message); }
        finally
        {
            if (_now == mine) _now = null;
            // Outra fala pode já ter começado: quem encerra o som é ela.
            if (_aloud == mine) _aloud = null;
            if (began) Ended();
        }
    }

    float[] Make(VoiceModel model, string text, int voice, CancellationToken token)
    {
        if (_made.TryGetValue((text, voice), out var known)) return Array.ConvertAll(known, v => v / 32767f);
        var pcm = model.Say(text, voice, Pace, Steps, token);
        // O modelo fala mais alto em umas vozes que em outras.
        float top = pcm.Length == 0 ? 0 : pcm.Max(Math.Abs);
        if (top > 0) for (int i = 0; i < pcm.Length; i++) pcm[i] *= .8f / top;
        if (pcm.Length > Room) return pcm;
        while (_order.Count >= Kept || _order.Count > 0 && Stored + pcm.Length > Room) _made.Remove(_order.Dequeue());
        _made[(text, voice)] = Array.ConvertAll(pcm, v => (short)(v * 32767));
        _order.Enqueue((text, voice));
        return pcm;
    }

    static async Task PlayAsync(float[] pcm, int rate, float volume, CancellationToken token)
    {
        var bytes = new byte[pcm.Length * 2];
        for (int i = 0; i < pcm.Length; i++) BitConverter.TryWriteBytes(bytes.AsSpan(i * 2), (short)(Math.Clamp(pcm[i] * volume, -1, 1) * 32767));
        using var stream = new RawSourceWaveStream(bytes, 0, bytes.Length, new WaveFormat(rate, 16, 1));
        using var player = new WaveOutEvent { DesiredLatency = 120 };
        var over = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        player.PlaybackStopped += (_, _) => over.TrySetResult();
        player.Init(stream);
        player.Play();
        // Um aparelho que some no meio não pode deixar o Orb surdo para sempre.
        using var cancel = token.Register(() => over.TrySetResult());
        await Task.WhenAny(over.Task, Task.Delay(pcm.Length * 1000 / rate + 1500));
        player.Stop();
    }
}
