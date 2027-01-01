using System.Runtime.InteropServices;
using System.Text;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace TzOrbity;

/// <summary>
/// A voz do Orb, feita no próprio PC (Supertonic 3: código MIT, modelo OpenRAIL-M). O texto vira duração, depois um rascunho que se limpa em
/// poucos passos, e por fim som. Uma fala de cada vez: quem usa é o <see cref="OrbVoice"/>.
/// </summary>
internal sealed class OnnxVoice : VoiceModel
{
    const int Hop = 512 * 6, Depth = 24 * 6, Voices = 10, Look = 50 * 256, Pace = 8 * 16;
    readonly InferenceSession _length, _text, _shape, _sound;
    readonly int[] _letters;
    readonly float[] _styles;

    public override int Rate => 44100;

    public OnnxVoice(string folder, int threads = 4)
    {
        InferenceSession Load(string name) => OnnxFile.Open(folder, name + ".int8", threads);
        (_length, _text, _shape, _sound) = (Load("duration_predictor"), Load("text_encoder"), Load("vector_estimator"), Load("vocoder"));
        _letters = MemoryMarshal.Cast<byte, int>(File.ReadAllBytes(Path.Combine(folder, "unicode_indexer.bin"))).ToArray();
        // Seis números de 8 bytes com o formato, depois os dois estilos de cada voz: o timbre e o ritmo.
        _styles = MemoryMarshal.Cast<byte, float>(File.ReadAllBytes(Path.Combine(folder, "voice.bin")).AsSpan(48)).ToArray();
        if (_styles.Length != Voices * (Look + Pace)) throw new InvalidDataException("voice.bin");
    }

    public static bool Here(string folder) => OnnxFile.Here(folder, "duration_predictor.int8", "text_encoder.int8", "vector_estimator.int8", "vocoder.int8")
        && new[] { "unicode_indexer.bin", "voice.bin" }.All(f => File.Exists(Path.Combine(folder, f)));

    /// <param name="voice">0 a 4, femininas; 5 a 9, masculinas.</param>
    public override float[] Say(string text, int voice, float speed, int steps, CancellationToken token)
    {
        var ids = $"<pt>{text}</pt>".NormalizeAny(NormalizationForm.FormKD).Select(c => (long)_letters[c]).Where(i => i >= 0).ToArray();
        if (ids.Length < 10) return [];
        int n = ids.Length;
        voice = Math.Clamp(voice, 0, Voices - 1);
        NamedOnnxValue F(string name, float[] v, params int[] size) => NamedOnnxValue.CreateFromTensor(name, new DenseTensor<float>(v, size));
        var letters = NamedOnnxValue.CreateFromTensor("text_ids", new DenseTensor<long>(ids, new[] { 1, n }));
        var there = F("text_mask", Enumerable.Repeat(1f, n).ToArray(), 1, 1, n);
        var look = F("style_ttl", _styles.AsSpan(voice * Look, Look).ToArray(), 1, 50, 256);
        var pace = F("style_dp", _styles.AsSpan(Voices * Look + voice * Pace, Pace).ToArray(), 1, 8, 16);

        float seconds;
        using (var r = _length.Run(new[] { letters, pace, there })) seconds = r[0].AsTensor<float>().First() / speed;
        token.ThrowIfCancellationRequested();
        float[] meaning; int[] size;
        using (var r = _text.Run(new[] { letters, look, there })) { var t = r[0].AsTensor<float>(); (meaning, size) = (t.ToArray(), t.Dimensions.ToArray()); }

        int frames = Math.Max(1, (int)Math.Ceiling(seconds * Rate / Hop));
        // Sempre o mesmo sorteio: a mesma frase sai sempre igual.
        var rng = new Random(7);
        var draft = new float[Depth * frames];
        for (int i = 0; i < draft.Length; i++) draft[i] = (float)(Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble()));
        var all = F("latent_mask", Enumerable.Repeat(1f, frames).ToArray(), 1, 1, frames);
        var sense = F("text_emb", meaning, size);
        for (int step = 0; step < steps; step++)
        {
            token.ThrowIfCancellationRequested();
            using var r = _shape.Run(new[] { F("noisy_latent", draft, 1, Depth, frames), sense, look, there, all, F("total_step", new float[] { steps }, 1), F("current_step", new float[] { step }, 1) });
            draft = r[0].AsTensor<float>().ToArray();
        }
        token.ThrowIfCancellationRequested();
        using var s = _sound.Run(new[] { F("latent", draft, 1, Depth, frames) });
        var pcm = s[0].AsTensor<float>().ToArray();
        return pcm[..Math.Min(pcm.Length, (int)(seconds * Rate))];
    }

    public override void Dispose() { _length.Dispose(); _text.Dispose(); _shape.Dispose(); _sound.Dispose(); }
}
