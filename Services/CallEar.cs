using NAudio.Wave;

namespace TzOrbity;

/// <summary>
/// O ouvido do chamado: abre o microfone e compara o que ouve com a voz aprendida (<see cref="CallSpotter"/>), ou conduz a
/// lição (<see cref="CallLesson"/>). O som passa pela memória e some; só os timbres da lição vão para o disco, cifrados pelo
/// Windows em orb-voz.bin, fora dos ajustes e dos backups.
/// </summary>
internal sealed class CallEar
{
    public const string FileName = "orb-voz.bin";
    static string VoiceFile => Path.Combine(Settings.DataDir, FileName);

    readonly object _sync = new();
    readonly CallSpotter _spot = new();
    MicSession? _in;
    CallFrames? _frames;
    CallLesson? _lesson;
    CallProfile? _profile;
    bool _loaded;
    volatile bool _run;
    int _generation;
    long _heardAt, _openedAt;
    double _loud;

    /// <summary>Chegou perto o bastante para valer sozinho (na thread da ilha).</summary>
    public Action<double>? Called;
    /// <summary>Um passo da lição (na thread da ilha).</summary>
    public Action<LessonStep>? Stepped;

    /// <summary>A voz do usuário já foi ensinada, e dá para confiar nela.</summary>
    public bool Knows => Profile is { Steady: true };
    /// <summary>Há uma voz guardada, sirva ou não.</summary>
    public bool Kept => Profile != null;
    public CallProfile? Profile
    {
        get
        {
            if (_loaded) return _profile;
            _loaded = true;
            // Nas ferramentas e no runner, a voz guardada do usuário não entra.
            if (Settings.Ephemeral) return null;
            try { if (File.Exists(VoiceFile)) _profile = CallProfile.Load(Dpapi.Unprotect(File.ReadAllBytes(VoiceFile))); }
            catch (Exception e) { Log.Write("orb: voz ensinada ilegível: " + e.GetType().Name); }
            if (_profile is { Steady: false }) Log.Write("orb: a voz ensinada não serve (gravações diferentes demais): vale só o reconhecimento do Windows");
            return _profile;
        }
        set { (_loaded, _profile) = (true, value); lock (_sync) { _spot.Profile = value; _spot.Clear(); } }
    }

    public void Save()
    {
        if (Settings.Ephemeral) return;
        try
        {
            if (_profile is { } p) { AtomicFile.Write(VoiceFile, Dpapi.Protect(p.Save())); return; }
            // A cópia de segurança do arquivo também é a voz da pessoa.
            File.Delete(VoiceFile);
            File.Delete(VoiceFile + ".bak");
        }
        catch (Exception e) { Log.Write("orb: a voz ensinada não foi gravada: " + e.Message); }
    }

    public (int Kept, int Told, bool Speaking) Progress { get { lock (_sync) return _lesson is { } l ? (l.Kept, l.Told, l.Speaking) : default; } }
    /// <summary>O microfone está entregando som, mesmo que seja silêncio.</summary>
    public bool Hears => _run && Environment.TickCount64 - Interlocked.Read(ref _heardAt) < 500;
    /// <summary>Volume agora, de 0 a 1, para a onda da lição.</summary>
    public double Loud => _loud;

    /// <summary>O mais perto que se chegou do chamado há pouco.</summary>
    public double Nearest(int ms) { lock (_sync) return _spot.Nearest(ms); }
    /// <summary>O trecho mais parecido desde a última limpeza.</summary>
    public (float[]? Said, double Far) Best { get { lock (_sync) return _spot.Best; } }
    public void Clear() { lock (_sync) _spot.Clear(); }

    public void Teach() { lock (_sync) _lesson = new(); }
    /// <summary>Na lição, o Windows entendeu a fala de agora como o chamado.</summary>
    public void WasCall() { lock (_sync) _lesson?.Called(); }
    public CallProfile? EndLesson() { lock (_sync) { var p = _lesson?.Profile; _lesson = null; _spot.Clear(); return p; } }

    /// <summary>Liga ou desliga, conforme o que se precisa ouvir.</summary>
    public void Run(bool on)
    {
        if (on == _run) return;
        _run = on;
        if (on) { lock (_sync) { _spot.Profile = Profile; _spot.Clear(); } Open(); }
        else Close();
    }

    /// <summary>O fone saiu e voltou, ou o Windows parou de entregar som: abre de novo. Chamado pelo vigia da escuta.</summary>
    public void Watch()
    {
        long now = Environment.TickCount64;
        if (!_run || now - _openedAt < 4000 || now - Interlocked.Read(ref _heardAt) < 3000) return;
        Close();
        Open();
    }

    void Open()
    {
        _openedAt = Environment.TickCount64;
        int generation = Interlocked.Increment(ref _generation);
        // Abrir o microfone pode demorar: fora da interface.
        _ = Task.Run(() =>
        {
            MicSession? session = null;
            try
            {
                var mic = new WaveInEvent { DeviceNumber = -1, WaveFormat = new WaveFormat(CallPrint.Rate, 16, 1), BufferMilliseconds = 40 };
                session = new MicSession(mic);
                var frames = new CallFrames(OnFrame);
                mic.DataAvailable += (_, e) =>
                {
                    lock (_sync)
                    {
                        if (!ReferenceEquals(_in, session)) return;
                        Interlocked.Exchange(ref _heardAt, Environment.TickCount64);
                        _frames!.Push(e.Buffer.AsSpan(0, e.BytesRecorded));
                    }
                };
                lock (_sync)
                {
                    if (!_run || generation != _generation || _in != null) { session.Stop(); return; }
                    (_in, _frames) = (session, frames);
                }
                session.Start();
            }
            catch (Exception e)
            {
                lock (_sync) if (ReferenceEquals(_in, session)) { _in = null; _frames = null; }
                session?.Stop();
                // O vigia tenta de novo a cada poucos segundos: sem o registro repetido.
                if (e.Message != _why) Log.Write("orb: microfone do chamado: " + (_why = e.Message));
            }
        });
    }
    string _why = "";

    void Close()
    {
        Interlocked.Increment(ref _generation);
        MicSession? mic;
        lock (_sync) { mic = _in; _in = null; _frames = null; _spot.Clear(); }
        _loud = 0;
        if (mic != null) _ = Task.Run(mic.Stop);
    }

    // Já com a trava: vem de dentro de Push.
    void OnFrame(float[] timbre, float loud)
    {
        double level = Math.Clamp((Math.Sqrt(loud) - .1) / .4, 0, 1);
        _loud += (level - _loud) * (level > _loud ? .3 : .06);
        if (_lesson is { } lesson)
        {
            var step = lesson.Push(timbre, loud);
            if (step != LessonStep.None) CaptureRequests.Notify(() => Stepped?.Invoke(step));
            return;
        }
        double far = _spot.Push(timbre, loud);
        if (_spot.Profile is not { } p || far > p.Strict) return;
        CaptureRequests.Notify(() => Called?.Invoke(far));
    }
}
