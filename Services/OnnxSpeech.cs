using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace TzOrbity;

/// <summary>
/// Abre um modelo. No formato .ort (feito por tools/banca-voz/mapear) ele é lido direto do arquivo, sem cópia na memória: a voz e o ouvido juntos
/// caem de uns 300 MB para menos de 80, com o mesmo resultado. Sem o .ort, vale o .onnx.
/// </summary>
internal static class OnnxFile
{
    static string At(string folder, string name, string kind) => Path.Combine(folder, name + kind);
    public static bool Here(string folder, params string[] names) => names.All(n => File.Exists(At(folder, n, ".ort")) || File.Exists(At(folder, n, ".onnx")));

    /// <param name="pack">Deixa uma cópia arrumada para o processador. Sem ela, algumas contas arredondam de outro jeito.</param>
    public static InferenceSession Open(string folder, string name, int threads, bool pack = true)
    {
        // Sem a reserva de memória: ela guardava 200 MB depois de uma fala comprida.
        using var o = new SessionOptions { IntraOpNumThreads = threads, InterOpNumThreads = 1, EnableCpuMemArena = false, EnableMemoryPattern = false, LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR };
        o.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        if (!pack) o.AddSessionConfigEntry("session.disable_prepacking", "1");
        if (!File.Exists(At(folder, name, ".ort"))) return new(At(folder, name, ".onnx"), o);
        o.AddSessionConfigEntry("session.use_memory_mapped_ort_model", "1");
        o.AddSessionConfigEntry("session.use_ort_model_bytes_for_initializers", "1");
        return new(At(folder, name, ".ort"), o);
    }
}

/// <summary>
/// O modelo de fala em português que roda no próprio PC (TinyASR, Apache 2.0, e Silero VAD, MIT). Uma coisa de cada vez: quem usa
/// é a thread do <see cref="LocalEar"/>.
/// </summary>
internal sealed class OnnxSpeech : SpeechModel
{
    const int Rate = 16000;
    readonly InferenceSession _hear, _tell, _join, _voice;
    readonly string[] _pieces;
    readonly Dictionary<(int, int), float[]> _tails = new();
    readonly CallTree _call;

    public OnnxSpeech(string folder)
    {
        // Neste, a cópia arrumada custava 50 MB e não mudava nem o resultado nem o tempo (medido em 21 falas).
        _hear = OnnxFile.Open(folder, "encoder.int8", 2, pack: false);
        _tell = OnnxFile.Open(folder, "decoder.int8", 1);
        _join = OnnxFile.Open(folder, "joiner.int8", 1);
        _voice = OnnxFile.Open(folder, "silero_vad", 1);
        _pieces = File.ReadAllLines(Path.Combine(folder, "tokens.txt")).Select(l => l[..l.LastIndexOf(' ')]).ToArray();
        _call = new(this);
    }

    public static bool Here(string folder) => OnnxFile.Here(folder, "encoder.int8", "decoder.int8", "joiner.int8", "silero_vad") && File.Exists(Path.Combine(folder, "tokens.txt"));

    // ---------------- Há voz? ----------------

    float[] _state = new float[256];
    readonly float[] _past = new float[64];
    public override float Voice(ReadOnlySpan<float> pcm)
    {
        var x = new float[64 + Chunk];
        _past.CopyTo(x, 0);
        pcm.CopyTo(x.AsSpan(64));
        pcm[^64..].CopyTo(_past);
        using var r = _voice.Run(new[]
        {
            NamedOnnxValue.CreateFromTensor("input", new DenseTensor<float>(x, new[] { 1, x.Length })), NamedOnnxValue.CreateFromTensor("state", new DenseTensor<float>(_state, new[] { 2, 1, 128 })),
            NamedOnnxValue.CreateFromTensor("sr", new DenseTensor<long>(new long[] { Rate }, Array.Empty<int>()))
        });
        _state = r.First(v => v.Name == "stateN").AsTensor<float>().ToArray();
        return r.First(v => v.Name == "output").AsTensor<float>().First();
    }

    // ---------------- O que foi dito ----------------

    readonly record struct Sound(float[] Out, int Frames, int Width) { public ReadOnlySpan<float> At(int t) => Out.AsSpan(t * Width, Width); }

    /// <summary>A voz chega baixa num notebook: o modelo ouve sempre no mesmo volume.</summary>
    static float[] Level(ReadOnlySpan<float> pcm)
    {
        float top = 1e-3f;
        foreach (float v in pcm) top = Math.Max(top, Math.Abs(v));
        var x = pcm.ToArray();
        for (int i = 0; i < x.Length; i++) x[i] *= .6f / top;
        return x;
    }

    Sound Listen(ReadOnlySpan<float> pcm)
    {
        var bands = SpeechBands.Of(Level(pcm), out int n);
        using var r = _hear.Run(new[] { NamedOnnxValue.CreateFromTensor("x", new DenseTensor<float>(bands, new[] { 1, n, SpeechBands.Bands })), NamedOnnxValue.CreateFromTensor("x_lens", new DenseTensor<long>(new long[] { n }, new[] { 1 })) });
        var o = r[0].AsTensor<float>();
        return new(o.ToArray(), (int)r[1].AsTensor<long>()[0], o.Dimensions[2]);
    }

    /// <summary>O que o modelo espera depois dos dois últimos pedaços escritos. São poucos e se repetem: ficam guardados.</summary>
    float[] After(int a, int b)
    {
        if (_tails.TryGetValue((a, b), out var known)) return known;
        if (_tails.Count > 6000) _tails.Clear();
        using var r = _tell.Run(new[] { NamedOnnxValue.CreateFromTensor("y", new DenseTensor<long>(new long[] { a, b }, new[] { 1, 2 })) });
        return _tails[(a, b)] = r[0].AsTensor<float>().ToArray();
    }

    float[][] Next(ReadOnlySpan<float> sound, IReadOnlyList<float[]> after)
    {
        int n = after.Count, d = sound.Length;
        float[] a = new float[n * d], b = new float[n * d];
        for (int i = 0; i < n; i++) { sound.CopyTo(a.AsSpan(i * d)); after[i].CopyTo(b, i * d); }
        using var r = _join.Run(new[] { NamedOnnxValue.CreateFromTensor("encoder_out", new DenseTensor<float>(a, new[] { n, d })), NamedOnnxValue.CreateFromTensor("decoder_out", new DenseTensor<float>(b, new[] { n, d })) });
        var all = ((DenseTensor<float>)r[0].AsTensor<float>()).Buffer.Span;
        int w = all.Length / n;
        var to = new float[n][];
        for (int i = 0; i < n; i++)
        {
            var v = to[i] = all.Slice(i * w, w).ToArray();
            float top = v.Max();
            double sum = 0;
            foreach (float x in v) if (x > top - 20) sum += Math.Exp(x - top);
            float less = top + (float)Math.Log(sum);
            for (int k = 0; k < w; k++) v[k] -= less;
        }
        return to;
    }

    sealed class Reading { public int A, B; public double Log, Bonus; public string Text = "", Word = ""; public double Rank => Log + Bonus; }

    public override IReadOnlyList<(string Text, double Log)> Read(ReadOnlySpan<float> pcm, SpeechHints? hints)
    {
        const int Beam = 6;
        var sound = _last = Listen(pcm);
        var now = new List<Reading> { new() };
        for (int t = 0; t < sound.Frames; t++)
        {
            var next = new Dictionary<string, Reading>();
            var live = now;
            for (int k = 0; k < 3 && live.Count > 0; k++)
            {
                var odds = Next(sound.At(t), live.Select(h => After(h.A, h.B)).ToList());
                var grown = new List<Reading>();
                for (int i = 0; i < live.Count; i++)
                {
                    var h = live[i];
                    var p = odds[i];
                    double stay = h.Log + p[0];
                    if (next.TryGetValue(h.Text, out var same)) same.Log = Add(same.Log, stay);
                    else next[h.Text] = new() { A = h.A, B = h.B, Log = stay, Bonus = h.Bonus, Text = h.Text, Word = h.Word };
                    foreach (int piece in Top(p, Beam))
                    {
                        if (p[piece] < -9) continue;
                        var (word, bonus) = hints?.Step(h.Word, _pieces[piece]) ?? ("", 0);
                        grown.Add(new() { A = h.B, B = piece, Log = h.Log + p[piece], Bonus = h.Bonus + bonus, Text = h.Text + _pieces[piece], Word = word });
                    }
                }
                double floor = next.Values.Max(h => h.Rank) - 8;
                live = grown.Where(h => h.Rank > floor).OrderByDescending(h => h.Rank).Take(Beam).ToList();
            }
            now = next.Values.OrderByDescending(h => h.Rank).Take(Beam).ToList();
        }
        _best = now.Max(h => h.Log);
        return now.OrderByDescending(h => h.Rank + (hints?.End(h.Word) ?? 0)).Select(h => (h.Text.Replace('▁', ' ').Trim(), h.Log)).ToList();
    }

    Sound _last;
    double _best;
    string[]? _spelled;
    sealed class Way { public int A, B, At; public double Log; }

    public override IReadOnlyList<(string Text, double Gap)> Ranked(SpeechList list)
    {
        const int Beam = 24;
        const double Lost = 14;
        if (_last.Frames == 0) return [];
        var spelled = _spelled ??= _pieces.Select(SpeechList.Spell).ToArray();
        var now = new List<Way> { new() };
        for (int t = 0; t < _last.Frames; t++)
        {
            var next = new Dictionary<(int, int, int), Way>();
            var live = now;
            for (int k = 0; k < 3 && live.Count > 0; k++)
            {
                var odds = Next(_last.At(t), live.Select(h => After(h.A, h.B)).ToList());
                for (int i = 0; i < live.Count; i++)
                {
                    var h = live[i];
                    if (next.TryGetValue((h.At, h.A, h.B), out var same)) same.Log = Add(same.Log, h.Log + odds[i][0]);
                    else next[(h.At, h.A, h.B)] = new() { A = h.A, B = h.B, At = h.At, Log = h.Log + odds[i][0] };
                }
                double floor = next.Values.Max(h => h.Log) - Lost;
                var grown = new List<Way>();
                for (int i = 0; i < live.Count; i++)
                {
                    var h = live[i];
                    var p = odds[i];
                    // Os três primeiros são marcas do modelo, não letras.
                    for (int piece = 3; piece < p.Length; piece++)
                        if (h.Log + p[piece] > floor && list.Step(h.At, spelled[piece]) is >= 0 and var to) grown.Add(new() { A = h.B, B = piece, At = to, Log = h.Log + p[piece] });
                }
                live = grown.OrderByDescending(h => h.Log).Take(Beam).ToList();
            }
            now = next.Values.OrderByDescending(h => h.Log).Take(Beam).ToList();
        }
        // O mesmo pedido escrito de dois jeitos soma.
        return now.Where(h => list.End(h.At) != null).GroupBy(h => h.At).Select(g => (Text: list.End(g.Key)!, Gap: g.Select(h => h.Log).Aggregate(Add) - _best)).OrderByDescending(e => e.Gap).ToList();
    }

    static int[] Top(float[] p, int n)
    {
        Span<int> best = stackalloc int[n];
        int c = 0;
        for (int i = 1; i < p.Length; i++)
        {
            if (c == n && p[i] <= p[best[n - 1]]) continue;
            int j = c < n ? c++ : n - 1;
            for (; j > 0 && p[best[j - 1]] < p[i]; j--) best[j] = best[j - 1];
            best[j] = i;
        }
        return best[..c].ToArray();
    }

    static double Add(double a, double b) => a < b ? (double.IsNegativeInfinity(a) ? b : b + Math.Log(1 + Math.Exp(a - b))) : double.IsNegativeInfinity(b) ? a : a + Math.Log(1 + Math.Exp(b - a));

    // ---------------- É o chamado? ----------------

    public override (double Score, int EndMs) Call(ReadOnlySpan<float> pcm, bool anywhere = false) => _call.Of(Listen(pcm), anywhere);

    /// <summary>
    /// "Orb" não existe em português, e quem transcreve escreve "óbvio" ou "ordem". Por isso o chamado não é procurado no texto:
    /// mede-se quanto o começo do som combina com ele, comparado à melhor leitura livre do mesmo som. Perto de zero ou acima, é o
    /// chamado; conversa fica muito abaixo.
    /// </summary>
    sealed class CallTree
    {
        sealed class Node { public int Piece, Parent; public (int, int) After; public bool End; public readonly Dictionary<int, int> Next = new(); }
        const double Lost = -16;        // um caminho tão atrás não volta: economiza conta
        readonly List<Node> _nodes = new();
        readonly OnnxSpeech _model;

        public CallTree(OnnxSpeech model)
        {
            _model = model;
            _nodes.Add(new() { Parent = -1 });
            // O vocabulário repete por língua: valem as partes comuns e as do português.
            var ids = new Dictionary<string, List<int>>();
            int own = Array.FindIndex(model._pieces, p => p.StartsWith("<dup:pt:", StringComparison.Ordinal));
            for (int i = 3; i < model._pieces.Length; i++)
                if (i < 1038 || own >= 0 && i >= own) (ids.TryGetValue(model._pieces[i], out var same) ? same : ids[model._pieces[i]] = new()).Add(i);
            foreach (string name in new[] { "orb", "Orb", "orbe", "Orbe", "órbi", "orbi", "órb" }) Grow("▁" + name, ids);
        }

        void Grow(string said, Dictionary<string, List<int>> ids)
        {
            var ways = new List<int[]>();
            void Go(int at, List<int> so)
            {
                if (at == said.Length) { ways.Add(so.ToArray()); return; }
                if (so.Count > 9) return;
                for (int k = 1; k <= Math.Min(6, said.Length - at); k++)
                    foreach (int id in ids.GetValueOrDefault(said.Substring(at, k), [])) { so.Add(id); Go(at + k, so); so.RemoveAt(so.Count - 1); }
            }
            Go(0, new());
            if (ways.Count == 0) return;
            int least = ways.Min(w => w.Length);
            foreach (var way in ways.Where(w => w.Length <= least + 1))
            {
                int at = 0, prev = 0;
                foreach (int piece in way)
                {
                    if (!_nodes[at].Next.TryGetValue(piece, out int to))
                    {
                        to = _nodes.Count;
                        _nodes.Add(new() { Piece = piece, Parent = at, After = (prev, piece) });
                        _nodes[at].Next[piece] = to;
                    }
                    (prev, at) = (piece, to);
                }
                _nodes[at].End = true;
            }
        }

        public (double, int) Of(Sound sound, bool anywhere)
        {
            int n = _nodes.Count;
            var odds = new double[n];
            Array.Fill(odds, double.NegativeInfinity);
            odds[0] = 0;
            double free = 0, best = double.NegativeInfinity;
            int at = 0, a = 0, b = 0;
            for (int t = 0; t < sound.Frames; t++)
            {
                // A leitura livre anda junto, um pedaço por vez.
                double before = free;
                for (int k = 0; k < 3; k++)
                {
                    var p = _model.Next(sound.At(t), [_model.After(a, b)])[0];
                    int top = 0;
                    for (int i = 1; i < p.Length; i++) if (p[i] > p[top]) top = i;
                    if (top == 0) { before = free; free += p[0]; break; }
                    free += p[top]; before = free;
                    (a, b) = (b, top);
                }
                // Só entra na conta quem ainda tem chance, e o que pode vir logo depois dele.
                double floor = before + Lost;
                var known = new Dictionary<(int, int), int>();
                var after = new List<float[]>();
                for (int i = 0; i < n; i++)
                    if ((odds[i] > floor || i > 0 && odds[_nodes[i].Parent] > floor) && known.TryAdd(_nodes[i].After, after.Count)) after.Add(_model.After(_nodes[i].After.Item1, _nodes[i].After.Item2));
                if (after.Count == 0) break;
                var next = _model.Next(sound.At(t), after);
                double call = double.NegativeInfinity;
                for (int i = 1; i < n; i++)
                {
                    var node = _nodes[i];
                    double from = odds[node.Parent];
                    if (from > floor && known.TryGetValue(_nodes[node.Parent].After, out int k)) odds[i] = Add(odds[i], from + next[k][node.Piece]);
                    if (node.End) call = Add(call, odds[i]);
                }
                if (call - before > best) { best = call - before; at = t; }
                for (int i = 0; i < n; i++) odds[i] = odds[i] > floor && known.TryGetValue(_nodes[i].After, out int k) ? odds[i] + next[k][0] : double.NegativeInfinity;
                // Por cima da voz do próprio Orb, o chamado vem depois de outra coisa.
                if (anywhere) odds[0] = Math.Max(odds[0], free);
            }
            return (best, (at + 1) * 40);
        }
    }
    public override void Dispose() { _hear.Dispose(); _tell.Dispose(); _join.Dispose(); _voice.Dispose(); }
}
