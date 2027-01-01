using System.Globalization;
using System.Text;

namespace TzOrbity;

/// <summary>As 80 faixas de som que o modelo de fala espera: janela de 25 ms a cada 10 ms, como no Kaldi. 16 kHz, mono.</summary>
public static class SpeechBands
{
    public const int Bands = 80, Hop = 160, Window = 400;
    const int Fft = 512;
    static readonly double[] Shape = Enumerable.Range(0, Window).Select(i => Math.Pow(.5 - .5 * Math.Cos(2 * Math.PI * i / (Window - 1)), .85)).ToArray();
    static readonly (int From, float[] Weights)[] Mel = Filters();

    static (int, float[])[] Filters()
    {
        static double M(double hz) => 1127 * Math.Log(1 + hz / 700);
        double low = M(20), step = (M(7600) - low) / (Bands + 1);
        return Enumerable.Range(0, Bands).Select(b =>
        {
            double left = low + b * step, center = left + step, right = center + step;
            var weights = Enumerable.Range(0, Fft / 2).Select(k => M(k * 16000.0 / Fft)).Select(m => m <= left || m >= right ? 0f : (float)(m <= center ? (m - left) / step : (right - m) / step)).ToArray();
            int from = Array.FindIndex(weights, w => w > 0), to = Array.FindLastIndex(weights, w => w > 0);
            return from < 0 ? (0, Array.Empty<float>()) : (from, weights[from..(to + 1)]);
        }).ToArray();
    }

    public static float[] Of(ReadOnlySpan<float> pcm, out int frames)
    {
        frames = (pcm.Length + Hop / 2) / Hop;
        var to = new float[frames * Bands];
        double[] x = new double[Window], re = new double[Fft], im = new double[Fft];
        for (int f = 0; f < frames; f++)
        {
            int at = f * Hop + Hop / 2 - Window / 2;
            double mean = 0;
            for (int i = 0; i < Window; i++)
            {
                int k = at + i;
                while (k < 0 || k >= pcm.Length) k = k < 0 ? -k - 1 : 2 * pcm.Length - 1 - k;       // nas pontas, espelha
                mean += x[i] = pcm[k];
            }
            mean /= Window;
            Array.Clear(re); Array.Clear(im);
            for (int i = Window - 1; i >= 0; i--) re[i] = (x[i] - mean - .97 * (x[Math.Max(i - 1, 0)] - mean)) * Shape[i];
            Transform(re, im);
            for (int b = 0; b < Bands; b++)
            {
                var (from, weights) = Mel[b];
                double sum = 0;
                for (int k = 0; k < weights.Length; k++) sum += weights[k] * (re[from + k] * re[from + k] + im[from + k] * im[from + k]);
                to[f * Bands + b] = (float)Math.Log(Math.Max(sum, 1.1920929e-7));
            }
        }
        return to;
    }

    static readonly (double Re, double Im)[] Turns = Enumerable.Range(0, Fft / 2).Select(k => (Math.Cos(-2 * Math.PI * k / Fft), Math.Sin(-2 * Math.PI * k / Fft))).ToArray();
    static void Transform(double[] re, double[] im)
    {
        for (int i = 1, j = 0; i < Fft; i++)
        {
            int bit = Fft >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int len = 2; len <= Fft; len <<= 1)
            for (int k = 0; k < len / 2; k++)
            {
                var (wr, wi) = Turns[k * (Fft / len)];
                for (int i = k; i < Fft; i += len)
                {
                    int j = i + len / 2;
                    double a = re[j] * wr - im[j] * wi, b = re[j] * wi + im[j] * wr;
                    re[j] = re[i] - a; im[j] = im[i] - b;
                    re[i] += a; im[i] += b;
                }
            }
    }
}

/// <summary>
/// As palavras que os pedidos usam. Entre dois sons parecidos ("bota" e "volta", "sobe o" e "só vi o"), quem transcreve dá um
/// empurrão nelas: é o que os assistentes fazem com as palavras que conhecem.
/// </summary>
public sealed class SpeechHints
{
    public const double Worth = 2;
    readonly HashSet<string> _words = new(), _starts = new();

    public SpeechHints(IEnumerable<string> words)
    {
        foreach (string w in words.Select(Letters).Where(w => w.Length > 2))
            if (_words.Add(w))
                for (int i = 1; i <= w.Length; i++) _starts.Add(w[..i]);
    }

    static string Letters(string s) => string.Concat(s.ToLowerInvariant().NormalizeAny(NormalizationForm.FormD).Where(char.IsLetter));
    // O que a palavra em andamento já ganhou: metade pelo caminho, o resto ao fechar.
    double Part(string word) => word.Length > 1 && _starts.Contains(word) ? Worth * .5 * Math.Min(1, word.Length / 4.0) : 0;
    /// <summary>O acerto de contas quando a palavra termina.</summary>
    public double End(string word) => (_words.Contains(word) ? Worth : 0) - Part(word);
    /// <param name="piece">O pedaço que o modelo escreveu; "▁" abre palavra nova.</param>
    public (string Word, double Bonus) Step(string word, string piece)
    {
        string letters = Letters(piece);
        if (piece[0] == '▁' || !char.IsLetter(piece[0])) return (letters, End(word) + Part(letters));
        string all = word + letters;
        return (all, Part(all) - Part(word));
    }
}

/// <summary>
/// Os pedidos conhecidos, letra por letra, para a segunda passada: a leitura livre escreveu "sou no máximo", que não é nada; entre os
/// pedidos, qual explica o mesmo som, e quão perto fica da leitura livre?
/// </summary>
public sealed class SpeechList
{
    // (nó, letra) numa chave só: um dicionário por nó gastaria dezenas de MB.
    readonly Dictionary<long, int> _next = new();
    static long Key(int at, char c) => (long)at << 16 | c;
    readonly Dictionary<int, string> _ends = new();

    public SpeechList(IEnumerable<string> phrases)
    {
        foreach (string phrase in phrases)
        {
            int at = 0;
            foreach (char c in Spell(phrase))
            {
                if (!_next.TryGetValue(Key(at, c), out int to)) to = _next[Key(at, c)] = _next.Count + 1;
                at = to;
            }
            if (at > 0) _ends.TryAdd(at, phrase);
        }
    }

    public int Size => _next.Count;

    /// <summary>Só letras sem acento, algarismos, "%" e um espaço entre as palavras.</summary>
    public static string Spell(string text)
    {
        var sb = new System.Text.StringBuilder();
        foreach (char c in text.ToLowerInvariant().NormalizeAny(NormalizationForm.FormD))
            if (char.IsAsciiLetterOrDigit(c) || c == '%') sb.Append(c);
            else if (c is ' ' or '▁') sb.Append(' ');
        return sb.ToString();
    }

    /// <summary>Anda pelas letras de um pedaço; -1 = nenhum pedido segue por aí.</summary>
    public int Step(int at, string letters)
    {
        foreach (char c in letters)
        {
            if (c == ' ' && at == 0) continue;
            if (!_next.TryGetValue(Key(at, c), out at)) return -1;
        }
        return at;
    }

    public string? End(int at) => _ends.GetValueOrDefault(at);
}

/// <summary>
/// Onde uma fala começa e termina, pela chance de haver voz em cada pedaço de 32 ms. Não olha o volume: num notebook, a voz de quem
/// está a um metro chega quase tão baixa quanto a sala. O volume só serve para comparar a fala com ela mesma: a TV que continua depois
/// de a pessoa terminar vem bem mais baixa, e conta como silêncio.
/// </summary>
public sealed class SpeechCut
{
    public const int Step = 32;
    int _streak;
    /// <summary>Alguém está falando (ou acabou de falar, e o silêncio ainda não encerrou).</summary>
    public bool Open { get; private set; }
    /// <summary>Em ms: a voz ouvida nesta fala, e há quanto tempo ela parou.</summary>
    public int Voiced { get; private set; }
    public int Quiet { get; private set; }

    /// <summary>Quanto da voz mais alta desta fala ainda é a mesma pessoa (-10 dB), e quanto acima do que se ouvia já é outra, mais perto (+8 dB).</summary>
    const float Same = .32f, Nearer = 2.5f;
    readonly float[] _levels = new float[5];
    // A voz mais alta até uns 300 ms atrás: quem começa a falar sobe aos poucos.
    readonly float[] _before = new float[10];
    int _turn;
    float _loud;
    int _since;
    /// <summary>Neste pedaço entrou uma voz bem mais alta que a que se ouvia: a pessoa começou a falar por cima da TV.</summary>
    public bool Nearby { get; private set; }

    /// <param name="level">O volume do pedaço, em qualquer escala.</param>
    /// <returns>Verdadeiro no instante em que a fala começa.</returns>
    /// <param name="apart">Trata a voz bem mais baixa como silêncio. Só no pedido: no chamado, comeria o fim fraco de "Orb".</param>
    public bool Push(float voice, float level = 1, bool apart = true)
    {
        _levels[_turn++ % _levels.Length] = level;
        float now = _levels.Average();
        Nearby = false;
        if (Open)
        {
            _since += Step;
            float past = _before[_turn % _before.Length];
            // Depois do chamado, a primeira voz é um começo: quem começa a falar sobe aos poucos.
            if (_loud == 0 && voice >= .5f) { (_loud, _since) = (now, 0); Array.Fill(_before, now); past = now; }
            else if (voice >= .5f && now > _loud) _loud = now;
            if (_since >= 500 && _loud > past * Nearer) { Nearby = true; _since = 0; Voiced = 0; }
            _before[_turn % _before.Length] = _loud;
            if (apart && now < _loud * Same) voice = 0;
        }
        if (voice >= (Open ? .35f : .5f)) { _streak++; Quiet = 0; if (Open) Voiced += Step; }
        else { _streak = 0; Quiet += Step; }
        if (Open || _streak < 2) return false;
        Open = true;
        Voiced = _streak * Step;
        (_loud, _since) = (now, 0);
        Array.Fill(_before, now);
        return true;
    }

    /// <summary>A fala continua, mas o volume dela é medido de novo: um nome chamado sai mais forte que o pedido que vem depois.</summary>
    public void Relevel() => _loud = 0;

    public void Close() { Open = false; Voiced = _streak = 0; _loud = 0; }
}
