using System.Text.RegularExpressions;

namespace TzOrbity;

/// <summary>
/// Entende o pedido pelo sentido, e não pela frase: acha a ação, o alvo e o valor em qualquer ordem, com gíria, número em
/// algarismo e "por favor". Roda no PC, sem IA.
/// <para>A regra que evita ação errada: toda palavra precisa ter explicação. "Abaixa o volume quando a música acabar" tem palavras
/// que ninguém explicou, então não vira "abaixar o volume": no máximo vira uma pergunta (<see cref="Nearly"/>).</para>
/// Pura: sem microfone, sem janela e sem serviço.
/// </summary>
/// <param name="open">O que dá para abrir, pelo nome sem acento: seções ligadas, atalhos e programas.</param>
/// <param name="modules">Ids das seções ligadas.</param>
public sealed class OrbSense(IReadOnlyDictionary<string, OrbCommand> open, IReadOnlySet<string> modules)
{
    readonly IReadOnlyDictionary<string, OrbCommand> _open = open;
    readonly IReadOnlySet<string> _modules = modules;

    static HashSet<string> Set(string words) => new(words.Split(' '));

    // ---------------- Palavras ----------------

    static readonly HashSet<string>
        Small = Set("o a os as um uma de do da dos das no na nos nas em ao aos e pra pras pro pros para por que mim me ai agora ja la aqui esse essa este esta isso meu minha meus minhas seu sua seus suas so pela pelo com"),
        Up = Set("aumentar aumenta aumente subir sobe suba levantar levanta aumentada subida aumentadinha"),
        Down = Set("diminuir diminui diminua abaixar abaixa abaixe baixar baixa baixe reduzir reduz reduza abaixada abaixadinha diminuida baixada"),
        Rising = Set("aumentando subindo"), Falling = Set("diminuindo abaixando baixando reduzindo"),
        Put = Set("colocar coloca coloque botar bota bote por poe ponha deixar deixa deixe setar seta ajustar ajusta ajuste definir define defina mudar muda mude meter mete ficar fica fique passar passa passe"),
        On = Set("ligar liga ligue ativar ativa ative habilitar habilita religar religa"),
        Off = Set("desligar desliga desligue desativar desativa desative desabilitar desabilita"),
        Begin = Set("iniciar inicia inicie comecar comeca comece criar cria crie fazer faz faca marcar marca marque contar conta conte programar programa programe disparar dispara abrir abre rodar roda"),
        End = Set("cancelar cancela cancele parar pare encerrar encerra encerre interromper interrompe interrompa terminar termina termine apagar apaga apague remover remove zerar zera zere acabar acaba finalizar finaliza"),
        Take = Set("tirar tira tire cortar corta corte remover remove sair sai saia"),
        Again = Set("voltar volta volte retornar retorna devolver devolve restaurar restaura"),
        Ask = Set("qual quais que quem como quanto quanta quantos quantas"), Tell = Set("dizer diz diga falar fala fale ver saber sabe mostrar mostra informar informa"),
        Is = Set("e to estou esta ta estao tao ser sao ficou anda estamos"),
        Music = Set("musica musicas faixa faixas video videos clipe cancao player spotify youtube filme episodio serie podcast som reproducao"),
        Playing = Set("musica musicas video videos filme clipe cancao podcast"),
        Sound = Set("volume som audio"), Light = Set("brilho luminosidade claridade"), Panel = Set("tela telas monitor monitores"),
        Little = Set("pouco pouquinho tiquinho bocadinho levemente"), Lot = Set("bastante muito bem demais"),
        Machine = Set("pc computador notebook windows sistema"),
        Not = Set("nao nunca nem jamais");

    /// <summary>Começos e fins que não mudam o pedido: "você pode…", "tem como…", "… pra mim", "… por favor".</summary>
    static readonly Regex
        Head = new(@"^(?:(?:orb|orbe|orbi|ei|oi|ola|opa|e ai|ai|por favor|faz favor|entao|agora|ok|okay|beleza|certo|bom|olha|escuta|cara|mano|ah|hum|vamos|bora|tambem|depois|em seguida"
            + @"|sera que(?: (?:voce|vc|da pra|tem como))?|(?:voce|vc|tu) (?:pode|poderia|podia|consegue)|pode|poderia|podia|consegue|tem como(?: (?:voce|vc))?|da pra(?: (?:voce|vc))?|daria pra"
            + @"|(?:eu )?(?:quero|queria|gostaria|preciso)(?: (?:que(?: (?:voce|vc))?|de))?|me faz um favor(?: e)?|nao (?:to|estou|consigo|da pra) (?:ouvindo|ouvir|escutando|escutar|vendo|ver|enxergando|enxergar)(?: nada| direito)?|nao gostei(?: (?:dessa|desse|dela|dele))?(?: (?:musica|video))?|faz um favor(?: e)?|e so) )+", RegexOptions.CultureInvariant),
        Tail = new(@"(?: (?:por favor|faz favor|pfv|pra mim|para mim|pra gente|agora|agora mesmo|ja|ai|la|obrigado|obrigada|valeu|viu|hein|cara|mano|orb|rapidinho|de uma vez|logo|ta bom|ta|fazendo favor|se der|se puder|ne))+$", RegexOptions.CultureInvariant);

    /// <summary>"Preciso do Word": só vale se o resto for algo que dá para abrir.</summary>
    static readonly Regex Need = new("^(?:eu )?preciso d[oa] (.+?)(?: abert[oa])?$", RegexOptions.CultureInvariant);

    /// <summary>Jeitos de dizer que valem por outro mais simples.</summary>
    static readonly (Regex From, string To)[] Ways = new[]
    {
        ("pra (?:caramba|caralho|cacete)", "muito"), (@"\btres quartos de hora", "45 minutos"), (@"\bum quarto de hora", "15 minutos"), ("guarda chuva", "chuva"), ("(?<=(?:avisa|avise|chama|chame|lembra|lembre) )quando (?:der|passar|passarem|completar) ", ""),
        // Trocas de quem transcreve: "sobe o" vira "só vi o", e "bota" vira "volta".
        ("^so vi (?=(?:o |um )?(?:volume|som|audio|brilho|contraste)\\b)", "sobe "), ("^sobre (?=(?:o )?(?:volume|som|audio|brilho|contraste)\\b)", "sobe "), ("\\bcolume\\b", "volume"), ("\\bpor (?:sento|sentos|100)$", "por cento"), ("\\bsem por (?:sento|cento)\\b", "100 por cento"), ("^volu\\w* (?=(?:maximo|minimo)$)", "volume no "),
        ("^pausava (?=musica|video)", "pausa a "), ("^(?:coloca|bota|poe) (?:no |o )?(youtube|netflix|instagram|twitch|tiktok)$", "abre o $1"), ("^fala mais (baixo|alto)$", "mais $1"),
        ("^(?:coloca|bota|poe|joga) (?:o |a )?(volume|som|brilho) la em cima$", "$1 no maximo"), ("^(?:coloca|bota|poe|joga) (?:o |a )?(volume|som|brilho) la em baixo$", "$1 no minimo"),
        ("^(?:volta|solta|joga|jogar|jogue|taca) (?=(?:o |a )?(?:volume|som|audio|brilho|contraste) .*(?:[0-9]|vinte|trinta|quarenta|cinquenta|enta|dez|quinze|cem|zero|maximo|minimo|metade|talo))", "coloca "), ("^volta mais (?=volume|som|brilho)", "mais "),
        ("\\bate (?:uns|umas|os|cerca de|mais ou menos) ", "ate "), ("\\bpode ficar (?=em |no |na |a )", "fica "),
        ("^(?:tira|tirar|tire|sai|sair) (?:da|do) pausa", "despausa"), ("^(?:tira|tirar|tire) do mute", "desmuta"), ("^tira o mudo", "desmuta"), ("^hora de ", ""), ("^horas$", "que horas sao"), ("^mais (?=(?:um|uma|dois|duas|tres|[0-9]+) copos? )", "anota "), ("^da um toque ", "avisa "), ("^me da um toque ", "avisa "), ("^ser avisad[oa] ", "avisa "), ("^passa ess[ae]$", "pula essa"), ("^o que (?:eu )?tem na (?:minha )?agenda(?: hoje| de hoje)?$", "abre a agenda"), ("^me (?=abr|mostr|abra|v)", ""),
        (@"\bluz(?= (?:da tela|do monitor|do notebook))", "brilho"), ("^nao (?:precisa|quero|preciso) mais (?:do|de|o) (?=timer|alarme|temporizador)", "cancela o "),
        ("^(?:(?:bota|coloca|deixa|poe) )?(.+?) (?:abert[oa]|pra abrir)$", "abre $1"), ("^o que (?:eu )?tenho (?:pra|para) (?:fazer )?hoje$", "abre as tarefas"),
        ("^(?:quais sao|tem|tenho|chegou) (?:as |os |minhas |meus |algum |alguma |novas |novos |as minhas |os meus )*(notificacao|notificacoes|aviso|avisos|tarefas|compromissos)(?: novas?| novos?)?$", "mostra $1"),
        ("^((?:abr|mostr|ve).*) de hoje$", "$1"), ("(?<=.) (?:pra|para) eu (?:jogar|ver|usar|trabalhar|ouvir|escutar)$", "")
    }.Select(w => (new Regex(w.Item1, RegexOptions.CultureInvariant), w.Item2)).ToArray();

    static readonly Dictionary<string, int> Figures = new()
    {
        ["zero"] = 0, ["dois"] = 2, ["duas"] = 2, ["tres"] = 3, ["quatro"] = 4, ["cinco"] = 5, ["seis"] = 6, ["sete"] = 7, ["oito"] = 8, ["nove"] = 9, ["dez"] = 10, ["onze"] = 11, ["doze"] = 12, ["treze"] = 13,
        ["quatorze"] = 14, ["catorze"] = 14, ["quinze"] = 15, ["dezesseis"] = 16, ["dezessete"] = 17, ["dezoito"] = 18, ["dezenove"] = 19, ["vinte"] = 20, ["trinta"] = 30, ["quarenta"] = 40,
        ["cinquenta"] = 50, ["sessenta"] = 60, ["setenta"] = 70, ["oitenta"] = 80, ["noventa"] = 90, ["cem"] = 100, ["cento"] = 100
    };
    static readonly Dictionary<string, int> Units = new()
    {
        ["segundo"] = 1, ["segundos"] = 1, ["seg"] = 1, ["s"] = 1, ["minuto"] = 60, ["minutos"] = 60, ["min"] = 60, ["mins"] = 60, ["m"] = 60, ["minutinho"] = 60, ["minutinhos"] = 60, ["hora"] = 3600, ["horas"] = 3600, ["h"] = 3600
    };

    /// <summary>As palavras que ele explica, para quem transcreve dar preferência a elas.</summary>
    internal static IEnumerable<string> Words => typeof(OrbSense).GetNestedTypes(System.Reflection.BindingFlags.NonPublic).Append(typeof(OrbSense))
        .SelectMany(t => t.GetFields(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)).SelectMany(f => f.FieldType == typeof(HashSet<string>) ? (HashSet<string>)f.GetValue(null)! : Enumerable.Empty<string>())
        .Concat(Figures.Keys).Concat(Units.Keys).Distinct();

    /// <summary>Os apelidos de programas e os sites que sabe abrir.</summary>
    internal static IEnumerable<string> Places => Phrase.Named;

    internal static IReadOnlyList<string> Browsers => Phrase.AllBrowsers;

    /// <summary>O número da frase, em algarismos ou por extenso ("vinte e cinco"); -1 = nenhum.</summary>
    internal static int Digits(string text)
    {
        int sum = -1;
        foreach (string w in OrbGrammar.Plain(text).Split(' '))
            if (int.TryParse(w, out int n) || Figures.TryGetValue(w, out n) || w is "um" or "uma" && (n = 1) == 1) sum = Math.Max(sum, 0) + n;
        return sum;
    }

    /// <summary>"Não, quinze minutos" logo depois de um timer: o que faltou foi só o tempo. null = a frase não é essa.</summary>
    internal static string? Amended(string text)
    {
        var m = Regex.Match(OrbGrammar.Plain(Spaced(text)), "^(?:(?:nao|era|eram|sao|e|eh|eu|disse|falei|quis dizer|na verdade|errado|de|um|timer) )*((?:[a-z0-9]+ e )?[a-z0-9]+(?: (?:minuto|minutos|segundos|hora|horas))?)$", RegexOptions.CultureInvariant);
        if (!m.Success || Digits(m.Groups[1].Value) is not > 0) return null;
        string rest = m.Groups[1].Value;
        return "timer de " + rest + (Regex.IsMatch(rest, "minuto|segundo|hora") ? "" : " minutos");
    }

    /// <summary>A frase já traz um número.</summary>
    internal static bool Counts(IEnumerable<string> words) => words.Any(w => char.IsAsciiDigit(w[0]) || Figures.ContainsKey(w) && w is not ("um" or "uma"));

    // ---------------- Entrada ----------------

    /// <summary>Os pedidos da frase, na ordem. null = alguma palavra ficou sem explicação; aí nada é feito.</summary>
    public IReadOnlyList<OrbCommand>? Read(string text)
    {
        var (words, starts) = OrbGrammar.Split(Spaced(text));
        var all = words.Count is 0 or > 40 ? null : Walk(words, starts, Called(words), "", true);
        return OrbGrammar.Once(all);
    }

    /// <summary>"Fecha o autocado": o programa de nome parecido, só para perguntar.</summary>
    internal OrbCommand? Ending(string text)
    {
        var (words, _) = OrbGrammar.Split(Spaced(text));
        return words.Count is 0 or > 12 || words.Any(Not.Contains) ? null : new Phrase(this, words.Skip(Called(words)), true).Ending();
    }

    /// <summary>
    /// O pedido mais provável de uma frase que não foi entendida por inteiro, para perguntar "Foi isto?". Nunca para fazer direto.
    /// </summary>
    public OrbCommand? Nearly(string text)
    {
        var (words, _) = OrbGrammar.Split(Spaced(text));
        if (words.Count is 0 or > 25 || words.Any(Not.Contains)) return null;
        return new Phrase(this, words.Skip(Called(words)), true).Command() is { Verb: not (OrbVerb.App or OrbVerb.Nudge or OrbVerb.Glide) } near ? near : null;
    }

    /// <summary>
    /// "Pra vinte por cento", "mais dez por cento", "no máximo": o resto de um ajuste que já começou. Só vale com um ajuste antes
    /// (<see cref="OrbGrammar.Continue"/>).
    /// </summary>
    internal static OrbCommand? Rest(string text)
    {
        var words = OrbGrammar.Split(Spaced(text)).Words;
        if (words.Count == 0) return null;      // um ruído que não virou palavra
        if (string.Join(' ', words) is "no maximo" or "no minimo" or "na metade") return new(OrbVerb.Nudge, words[^1] switch { "maximo" => 100, "minimo" => 0, _ => 50 });
        bool percent = words.Count > 2 && words[^2] == "por" && words[^1] == "cento", signed = words[0] is "mais" or "menos";
        var said = Phrase.Count(words);
        if (said.Count == 0 || Phrase.Number(said[^1]) is not (>= 0 and <= 100 and var n)) return null;
        var lead = said.SkipLast(1).ToList();
        if (percent && signed && lead.Count == 1) return new(OrbVerb.Nudge, By: words[0] == "mais" ? n : -n, Arg: OrbGrammar.Exactly);
        if (lead.Count > 0 && (Up.Contains(lead[0]) || Down.Contains(lead[0]) || Put.Contains(lead[0]))) lead.RemoveAt(0);
        else if (lead.Count == 0 && !percent) return null;
        return lead.Count == 0 && percent || lead is ["para" or "pra" or "ate" or "em" or "no"] ? new(OrbVerb.Nudge, n) : null;
    }

    /// <summary>"10min", "1h30" e "30%" em pedaços.</summary>
    static string Spaced(string text) => Regex.Replace(Regex.Replace(Regex.Replace(text, @"(?<=\p{L}\s)-\s?(?=\d)", "menos "), @"(?<=\d)(?=\p{L})|(?<=\p{L})(?=\d)", " "), @"(?<=\d)\s*%", " por cento");

    /// <summary>Quantas palavras são o chamado.</summary>
    static int Called(List<string> words)
    {
        string all = string.Join(' ', words) + " ";
        return OrbGrammar.CallLines.Select(OrbGrammar.Plain).Where(c => all.StartsWith(c + " ", StringComparison.Ordinal)).Select(c => c.Split(' ').Length).DefaultIfEmpty(0).Max();
    }

    /// <summary>O pedaço mais comprido primeiro, e depois o resto: o "e" de "uma hora e meia" não separa dois pedidos.</summary>
    List<OrbCommand>? Walk(List<string> words, List<bool> starts, int at, string verb, bool whole)
    {
        for (int end = words.Count; end > at; end--)
        {
            bool last = end == words.Count;
            if (!last && !starts[end] && words[end] is not ("e" or "depois" or "tambem")) continue;
            var part = words.GetRange(at, end - at);
            // "Aumenta o volume e o brilho", "abre o Spotify e o Chrome": o segundo usa o verbo do primeiro.
            var first = new Phrase(this, part).Command() ?? (verb.Length > 0 ? new Phrase(this, part.Prepend(verb)).Command() : null);
            if (first == null || !(whole && last) && !OrbGrammar.Joins(first)) continue;
            if (last) return new() { first };
            int next = end;
            while (next < words.Count && words[next] is "e" or "depois" or "tambem") next++;
            if (next < words.Count && Walk(words, starts, next, Head.Replace(string.Join(' ', part), "").Split(' ')[0], false) is { } rest) { rest.Insert(0, first); return rest; }
        }
        return null;
    }

    // ---------------- Um pedido ----------------

    /// <param name="lax">Ignora as palavras sem explicação: só para sugerir.</param>
    sealed class Phrase
    {
        readonly OrbSense _known;
        readonly bool _lax;
        readonly List<string> _raw;
        /// <summary>As palavras com os números juntos ("vinte e cinco" vira "#25").</summary>
        readonly List<string> _w;

        public Phrase(OrbSense known, IEnumerable<string> words, bool lax = false)
        {
            _known = known; _lax = lax;
            string said = Need.Replace(string.Join(' ', words), "abre $1"), before;
            do { before = said; said = Tail.Replace(Head.Replace(said + " ", "").TrimEnd(), ""); } while (said != before);
            foreach (var (from, to) in Ways) said = from.Replace(said, to);
            _raw = said.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            _w = Count(_raw);
        }

        bool Any(HashSet<string> set) => _w.Any(set.Contains);
        bool Any(params string[] words) => _w.Any(words.Contains);
        string First => _w.Count > 0 ? _w[0] : "";
        /// <summary>Toda palavra está nestes grupos, ou é das que só ligam as outras.</summary>
        bool Only(IEnumerable<string> words, params HashSet<string>[] sets) => _lax || words.All(x => Small.Contains(x) || sets.Any(s => s.Contains(x)));
        bool Only(params HashSet<string>[] sets) => Only(_w, sets);

        public OrbCommand? Command()
        {
            if (_w.Count == 0) return null;
            if (Quiet() is { } quiet) return quiet;
            if (Any(Not)) return null;         // "não pausa a música" nunca pode pausar
            var level = Timer() ?? Focus() ?? Mute() ?? Level();
            // "Aumenta o brilho para ser" (era "cem"): havia um valor, e ele se perdeu. Mexer 20 pontos seria chutar.
            if (level is { Verb: OrbVerb.Brightness or OrbVerb.Contrast or OrbVerb.Volume, To: null } && Regex.IsMatch(string.Join(' ', _raw), @"\b(?:volume|som|audio|brilho|contraste)\b.* (?:ate .+|(?:para|pra|pro) (?!mim$|gente$|nos$|ele$|ela$|ca$|la$|baixo$|cima$|frente$)\w+)$")) return null;
            return level ?? Media() ?? Question() ?? Water() ?? Close() ?? Quit() ?? Open();
        }

        // ---------------- Números ----------------

        internal static List<string> Count(List<string> raw)
        {
            var w = new List<string>();
            for (int i = 0; i < raw.Count; i++)
            {
                string word = raw[i], next = i + 1 < raw.Count ? raw[i + 1] : "";
                if (word == "por" && next is "cento") { i++; continue; }
                if (word is "porcento") continue;
                // "Um" quase sempre é artigo; é número antes de uma unidade ou depois de "monitor".
                if (word is "um" or "uma") { w.Add(Units.ContainsKey(next) || next == "por" || w.Count > 0 && Panel.Contains(w[^1]) && !Little.Contains(next) ? "#1" : word); continue; }
                if (word.All(char.IsAsciiDigit)) { w.Add(word.Length <= 5 ? "#" + int.Parse(word) : word); continue; }
                if (!Figures.TryGetValue(word, out int n)) { w.Add(word); continue; }
                while (n >= 20 && i + 2 < raw.Count && raw[i + 1] == "e" && (raw[i + 2] is "um" or "uma" ? 1 : Figures.GetValueOrDefault(raw[i + 2])) is > 0 and var more && more < (n % 100 == 0 ? 100 : 10)) { n += more; i += 2; }
                w.Add("#" + n);
            }
            return w;
        }

        internal static int? Number(string word) => word.Length > 1 && word[0] == '#' ? int.Parse(word.AsSpan(1)) : null;

        /// <summary>A duração dita, em segundos, e as palavras que sobraram.</summary>
        (int Seconds, List<string> Others)? Duration()
        {
            for (int at = 0; at < _w.Count; at++)
            {
                int i = at, total = 0, unit = 0;
                while (i < _w.Count)
                {
                    int j = i > at && _w[i] == "e" ? i + 1 : i;
                    if (j >= _w.Count) break;
                    string next = j + 1 < _w.Count ? _w[j + 1] : "";
                    if (_w[j] is "meia" or "meio" && Units.TryGetValue(next, out int half) && half > 1) { total += half / 2; unit = half; i = j + 2; }
                    else if (Number(_w[j]) is { } n && Units.TryGetValue(next, out int size)) { if (n > 20_000) return null; total += n * size; unit = size; i = j + 2; }
                    else if (unit > 1 && j > i && _w[j] is "meia" or "meio" && unit > 1 && j > i) { total += unit / 2; i = j + 1; break; }
                    else if (unit > 1 && Number(_w[j]) is > 0 and < 60 and var left) { total += left * unit / 60; i = j + 1; break; }       // "uma hora e quinze"
                    else break;
                }
                if (unit > 0) return (total, _w.Take(at).Concat(_w.Skip(i)).ToList());
            }
            return null;
        }

        // ---------------- Relógios ----------------

        static readonly HashSet<string> Clock = Set("cronometrar cronometra timer time temporizador alarme cronometro contagem regressiva despertador"),
            Warn = Set("avisar avisa avise lembrar lembra lembre chamar chama chame acordar acorda acorde daqui dentro depois passar passarem tempo"),
            Trivial = Set("novo nova outro uns umas cerca");

        OrbCommand? Timer()
        {
            if (Any("timer", "temporizador") && _w.Count(x => Number(x) != null) == 1 && _w.All(x => Number(x) is null or (> 0 and <= 180)) && Duration() == null)
            {
                // "Timer de quinze": sem unidade, são minutos.
                int minutes = _w.Select(Number).First(n => n != null)!.Value;
                return !Any(End) && !Any(Take) && Only(_w.Where(x => Number(x) == null), Clock, Warn, Begin, Put, On, Trivial) ? new(OrbVerb.Timer, minutes * 60) : null;
            }
            if (Duration() is { } long_)
            {
                bool asked = Any("colocar", "coloca", "coloque", "botar", "bota", "bote", "por", "poe", "ponha") || Any(Clock) || Any(Warn) || Any("marca", "marque", "marcar", "conta", "conte", "contar");
                return asked && (_lax || !Any(End) && !Any(Take)) && Only(long_.Others, Clock, Warn, Begin, Put, On, Trivial) ? new(OrbVerb.Timer, long_.Seconds) : null;
            }
            if (!Any(Clock) || Any("despertador")) return null;
            if (Any(End) || Any(Off) || Any(Take) || First == "para" || Any("esquece", "esquecer")) return Only(Clock, End, Off, Take, Set("esquece esquecer")) ? new(OrbVerb.TimerStop) : null;
            return (Any(Begin) || Any(On) || Any(Put)) && !Any("alarme") && Only(Clock, Begin, On, Put, Trivial) ? new(OrbVerb.Timer) : null;
        }

        static readonly HashSet<string> Focused = Set("pomodoro foco focar concentrar concentrado concentracao modo sessao trabalho");
        OrbCommand? Focus()
        {
            if (!Any("pomodoro", "foco", "focar", "concentrar", "concentracao")) return null;
            if (Any(End) || Any(Off) || Any(Take) || Any("pausar", "pausa", "pause") || First == "para") return Only(Focused, End, Off, Take, Set("pausar pausa pause")) ? new(OrbVerb.PomodoroStop) : null;
            // "Abre o foco" é a seção da ilha.
            bool start = Any(On) || Any(Put) || Any("pomodoro", "focar", "concentrar", "modo") || Any(Begin) && !Any("abre", "abrir");
            return start && !Any("abre", "abrir") && Only(Focused, Begin, On, Put, Set("entrar entra")) ? new(OrbVerb.PomodoroStart) : null;
        }

        // ---------------- Não perturbar ----------------

        static readonly HashSet<string> Disturb = Set("perturbar perturbe perturba incomodar incomode incomoda atrapalhar atrapalhe perturbado perturbada incomodado incomodada"), Notices = Set("aviso avisos notificacao notificacoes alerta alertas"),
            Silent = Set("silenciar silencia silencie silencioso modo mutar muta mute"), Get = Set("receber recebe quero quer mais ver nenhum nenhuma mostrar mostre mostra");
        OrbCommand? Quiet()
        {
            bool leave = Any(Off) || Any(Take) || Any(End) || First == "para";
            if (Any(Disturb))
                return Any(Not) || Any("modo") ? Only(Not, Disturb, On, Off, Put, Take, End, Set("modo entrar entra ninguem quero ser")) ? new(leave ? OrbVerb.DndOff : OrbVerb.DndOn) : null
                    : Any("pode") && Only(Disturb, Set("pode")) ? new(OrbVerb.DndOff) : null;
            if (Any("silencioso") && Any("modo")) return Only(Silent, On, Off, Put, Take, End, Set("entrar entra")) ? new(leave ? OrbVerb.DndOff : OrbVerb.DndOn) : null;
            if (!Any(Notices)) return null;
            if (Any(Not)) return Any(Get) && Only(Not, Notices, Get, Set("mandar manda mande")) ? new(OrbVerb.DndOn) : null;
            if (Any("silenciar", "silencia", "silencie", "mutar", "muta", "segurar", "segura", "segure", "bloquear", "bloqueia", "bloqueie", "pausar", "pausa") || Any(Off) || First is "para" or "pare" or "parar") return Only(Silent, Notices, Off, Get, Set("pare parar mandar todos todas segurar segura segure bloquear bloqueia bloqueie pausar pausa")) ? new(OrbVerb.DndOn) : null;
            return Any(On) || Any(Again) || Any("liberar", "libera", "libere") ? Only(Notices, On, Again, Set("liberar libera libere")) ? new(OrbVerb.DndOff) : null : null;
        }

        // ---------------- Volume, brilho e contraste ----------------

        static readonly HashSet<string> Muted = Set("mudo mutar muta mute silenciar silencia silencie silencio calar cala"), Unmuted = Set("desmutar desmuta desmute"), All = Set("tudo todo todos geral");
        OrbCommand? Mute()
        {
            if (Any(Panel) || Any(Light)) return null;
            bool sound = Any(Sound);
            if (Any(Unmuted) || Any("mudo") && Any(Take) && Any("do") || sound && (Any(On) || Any(Again)))
                return Only(Unmuted, Muted, Take, Sound, On, Again, Machine, Music) ? new(OrbVerb.Unmute) : null;
            if (Any(Muted) || sound && (Any(Off) || Any(Take)) || Any("sem") && Any("som", "audio"))
                return Only(Muted, Off, Take, Sound, Put, Machine, Music, All, Set("sem modo")) ? new(OrbVerb.Mute) : null;
            return null;
        }

        /// <summary>De qual tela a frase fala; tira as palavras dela.</summary>
        OrbScreen Screen(List<string> w)
        {
            OrbScreen Cut(OrbScreen which, Predicate<string> words) { w.RemoveAll(x => Panel.Contains(x) || words(x)); return which; }
            int two = w.FindIndex(x => Panel.Contains(x)) is >= 0 and var p && p + 1 < w.Count ? Number(w[p + 1]) ?? 0 : 0;
            if (two is 1 or 2) { w.RemoveAt(w.FindIndex(x => Panel.Contains(x)) + 1); return Cut(two == 1 ? OrbScreen.First : OrbScreen.Secondary, _ => false); }
            if (w.Contains("segundo") || w.Contains("segunda") || w.Contains("externo") || w.Contains("externa") || w.Contains("outro") || w.Contains("outra") || w.Contains("secundario") || w.Contains("secundaria"))
                return Cut(OrbScreen.Secondary, x => x is "segundo" or "segunda" or "externo" or "externa" or "outro" or "outra" or "secundario" or "secundaria");
            if (w.Contains("primeiro") || w.Contains("primeira")) return Cut(OrbScreen.First, x => x is "primeiro" or "primeira");
            if (w.Contains("principal")) return Cut(OrbScreen.Primary, x => x == "principal");
            if (w.Contains("notebook") || w.Contains("note") || w.Contains("laptop")) return Cut(OrbScreen.Internal, x => x is "notebook" or "note" or "laptop");
            if (w.Contains("telas") || w.Contains("monitores") || w.Contains("ambos") || w.Contains("ambas")) return Cut(OrbScreen.All, x => x is "todos" or "todas" or "ambos" or "ambas" or "#2");
            return Cut(OrbScreen.Default, _ => false);
        }

        static readonly HashSet<string> Extremes = Set("maximo maxima minimo minima metade talo topo total tudo todo inteiro"), Size = Set("mais menos nivel ate ainda pontos outro vez"),
            Loud = Set("alto alta"), Faint = Set("baixo baixinho baixinha fraco fraca"), Bright = Set("claro clara brilhante forte"), Dark = Set("escuro escura"),
            Lighten = Set("clarear clareia clareie"), Darken = Set("escurecer escurece escureca");

        OrbCommand? Level()
        {
            var w = _w.ToList();
            bool shade = w.Any(x => Bright.Contains(x) || Dark.Contains(x) || Lighten.Contains(x) || Darken.Contains(x));
            // "Aumenta a tela", "deixa a tela em 60": da tela, o que sobe e desce é o brilho. Em "tela 2" o número é o nome dela.
            int figure = w.FindIndex(x => Number(x) != null);
            bool amount = figure > 0 && !Panel.Contains(w[figure - 1]) || w.Any(x => x is "maximo" or "minimo" or "metade" or "talo");
            bool lit = w.Any(Light.Contains) || w.Any(Panel.Contains) && !w.Any(Sound.Contains) && !w.Contains("contraste") && (w.Any(Up.Contains) || w.Any(Down.Contains) || amount) || (w.Any(Panel.Contains) || w.Any(Put.Contains) && !w.Any(Sound.Contains)) && shade, contrast = w.Contains("contraste");
            if ((w.Any(Sound.Contains) ? 1 : 0) + (w.Any(Light.Contains) ? 1 : 0) + (contrast ? 1 : 0) > 1) return null;      // são dois pedidos
            var screen = lit || contrast ? Screen(w) : OrbScreen.Default;
            bool Has(HashSet<string> set) => w.Any(set.Contains);
            int way = (Has(Up) || Has(Lighten) ? 1 : 0) - (Has(Down) || Has(Darken) ? 1 : 0), slide = Has(Rising) ? 1 : Has(Falling) ? -1 : 0;
            if ((Has(Up) || Has(Lighten)) && (Has(Down) || Has(Darken))) return null;
            int figured = w.FindIndex(x => Number(x) != null);
            // "Volume mais 20", "volume menos 20": é quanto mudar, e não onde parar. Com um verbo na frente que diz o contrário, é preciso perguntar.
            int sign = figured > 0 ? w[figured - 1] switch { "mais" => 1, "menos" => -1, _ => 0 } : 0;
            if (sign != 0 && way != 0 && sign != way) return null;
            if (way == 0 && !Has(Put)) way = sign;
            bool acted = way != 0, sound = Has(Sound) || Has(Loud) || Has(Faint) || (way != 0 || slide != 0) && Has(Playing);
            OrbVerb? what = contrast ? OrbVerb.Contrast : lit ? OrbVerb.Brightness : sound ? OrbVerb.Volume : null;

            if (slide != 0) return Only(w, Rising, Falling, Sound, Light, Playing, Set("contraste vai ir va")) ? new(OrbVerb.Glide, By: slide, Screen: screen, Arg: what?.ToString() ?? "") : null;

            // O valor: um número, "no máximo", "na metade".
            int at = w.FindIndex(x => Number(x) != null);
            int? value = at >= 0 ? Number(w[at]) : null;
            if (value > 100 || w.Count(x => Number(x) != null) > 1) return null;
            int? edge = w.Contains("maximo") || w.Contains("maxima") || w.Contains("talo") || w.Contains("topo") || w.Contains("total") ? 100 : w.Contains("minimo") || w.Contains("minima") || w.Any(x => x is "zera" or "zerar" or "zere") ? 0
                : w.Contains("metade") ? 50 : acted && (w.Contains("tudo") || w.Contains("todo")) ? 100 : null;
            if (value != null && edge != null) return null;

            if (way == 0)
            {
                int high = w.Any(x => Loud.Contains(x) || Bright.Contains(x)) ? 1 : 0, low = w.Any(x => Faint.Contains(x) || Dark.Contains(x)) ? 1 : 0;
                if (high + low == 2) return null;
                way = high - low;
                bool wish = Has(Put) || w.Contains("mais") || w.Contains("menos");
                // "A tela está muito clara" é uma queixa: o pedido é o contrário.
                if (way != 0 && !wish) { if (!w.Any(x => x is "muito" or "muita" or "demais" or "bem")) return null; way = -way; w.RemoveAll(Lot.Contains); }
                else if (way != 0 && w.Contains("menos")) way = -way;
                else if (way == 0) way = w.Contains("menos") ? -1 : w.Contains("mais") ? 1 : 0;
            }
            if (!Only(w.Where(x => Number(x) == null), Up, Down, Put, Sound, Light, Extremes, Size, Little, Lot, Loud, Faint, Bright, Dark, Lighten, Darken, Is, what == OrbVerb.Volume ? Playing : Panel, what == OrbVerb.Volume ? Machine : Panel, Set("contraste muita zera zerar zere"))) return null;
            int size = Has(Little) ? 1 : Has(Lot) && !(Has(Loud) || Has(Faint) || shade) ? 3 : 2;       // "tá alto demais, abaixa" é um passo comum

            if (what is not { } verb)
            {
                // "Abaixa mais um pouco": continua o último ajuste.
                return acted && !shade && value == null && edge == null ? new(OrbVerb.Nudge, By: way * size) : null;
            }
            // "Abaixa o volume ao máximo" é o mais baixo que der.
            if (edge is { } final) return new(verb, final == 100 && acted && way < 0 ? 0 : final, Screen: screen);
            if (value is { } n)
            {
                string prep = at > 0 ? w[at - 1] : "";
                bool to = !acted || prep is "para" or "pra" or "pro" or "ate" or "no" or "ao" or "nos" or "a" || n == 0;
                return to ? new(verb, n, Screen: screen) : new(verb, By: way * n, Screen: screen);
            }
            return way == 0 ? null : new(verb, By: OrbGrammar.Step(verb, way * size), Screen: screen);
        }

        // ---------------- Música e vídeo ----------------

        static readonly HashSet<string> Halt = Set("pausar pausa pause parar pare interromper interrompe segurar segura congelar congela pausada pausadinha"), PlayOn = Set("ouvir escutar tocar toca toque play despausar despausa despause despausado continuar continua continue tocando retomar retoma retome reproduzir reproduz soltar solta solte"),
            Skip = Set("pular pula pule avancar avanca avance trocar troca troque"), Following = Set("proxima proximo seguinte frente outra outro"), Former = Set("anterior anteriores passada tras antes atras ultima"),
            Heard = Set("tocando cantando canta toca rolando ouvindo passando chama se nome artista cantor cantora banda autor dessa desse quem eu ouvir escutar escutando");

        OrbCommand? Media()
        {
            bool named = Any(Music);
            bool asks = Any(Ask) || Any("nome");
            if (asks && (named || Any("tocando", "cantando", "canta", "ouvindo", "escutando", "banda", "cantor", "cantora", "artista")) && !Any(Up) && !Any(Down)) return Only(Ask, Tell, Is, Music, Heard) ? new(OrbVerb.NowPlaying) : null;

            bool ahead = Any("proxima", "proximo", "seguinte") || named && Any("outra", "outro"), behind = Any("anterior") || named && Any("passada", "antes");
            if (!ahead && !behind && (Any(Again) && Any("tocar") || Any(PlayOn) && !Any(Halt) && First != "para" || Any(Put) && Any("musica") && !Any(Following) && !Any(Former) && !Any("muda", "mudar", "mude", "passa", "passar", "passe")))
                return !Any(Following) && !Any(Former) && Only(PlayOn, Music, Again, Put, Set("dar apertar aperta algo alguma novo")) ? new(OrbVerb.Play) : null;
            if (ahead || Any(Skip) && (named || First is "pula" or "pular" or "pule" && _w.Skip(1).All(Small.Contains)) || named && (Any("passa", "passar", "passe", "muda", "mudar", "mude")))
                return !Any(Former) && Only(Skip, Following, Music, Put, PlayOn, Set("ir vai va")) ? new(OrbVerb.Next) : null;
            if (behind || Any(Again) && named)
                return Only(Again, Former, Music, Put, PlayOn, Set("ir vai va")) ? new(OrbVerb.Previous) : null;
            bool stops = Any("pausar", "pausa", "pause", "pausada", "pausadinha") || (Any(Halt) || First == "para" || Any(Off) || Any(Take) || Any(End)) && (Any("tocar") || _w.Any(x => Music.Contains(x) && x != "som") || Any("som") && First is "para" or "pare" or "parar");
            return stops && Only(Halt, Music, Off, Take, End, Set("tocar musica dar da aperta apertar negocio coisa")) ? new(OrbVerb.Pause) : null;
        }

        // ---------------- Perguntas ----------------

        static readonly HashSet<string> Sky = Set("tempo clima temperatura previsao chover chovendo chuva chove frio calor sol quente graus nublado"),
            Outside = Set("hoje fora fazendo faz vai ir ficar dia muito fazer previsto preve lado precisa preciso levar"), Charge = Set("bateria carga carregando carregado carregada"),
            Left = Set("tem tenho resta restando sobrou sobra ainda eu nivel porcentagem falta acabar");

        OrbCommand? Question()
        {
            bool asks = Any(Ask) || Any(Tell);
            if (Any("hora", "horas") && (asks || First == "tem") && !_w.Any(x => Number(x) != null)) return Only(Ask, Tell, Is, Set("hora horas certa certas exata tem eu")) ? new(OrbVerb.Time) : null;
            if (Any("dia", "data") && (asks || Any("hoje")) && !Any(Sky)) return Only(Ask, Tell, Is, Set("dia data hoje semana mes numero atual gente")) ? new(OrbVerb.Date) : null;
            if (Any(Sky) && (asks || Any("clima", "previsao", "esta", "ta", "vai", "faz") || Any("hoje") || Any("fora")))
                return !Any("quanto") && Only(Ask, Tell, Is, Sky, Outside) ? new(OrbVerb.Weather) : null;
            if (Any(Charge)) return Only(Ask, Tell, Is, Charge, Left, Machine, Set("quanto quanta como")) && (_w.Count == 1 || asks || Any(Is) || Any(Left) || Any("esta")) ? new(OrbVerb.Battery) : null;
            return null;
        }

        static readonly HashSet<string> Drank = Set("bebi tomei acabei beber tomar bebendo tomando"), Write = Set("anotar anota anote registrar registra registre marcar marca marque adicionar adiciona adicione somar soma contar conta"), Glass = Set("eu copo copos agua d garrafa mais");
        OrbCommand? Water()
        {
            if (!Any("agua") || !(Any("bebi", "tomei", "acabei") || Any(Write) || Any(Put) && Any("copo", "copos"))) return null;
            var numbers = _w.Select(Number).Where(n => n != null).ToList();
            if (numbers.Count > 1 || numbers is [< 1 or > 12] || Any("garrafa")) return null;
            return Only(_w.Where(x => Number(x) == null), Drank, Write, Glass, Put) ? new(OrbVerb.Water, By: numbers is [{ } n] ? n : 0) : null;
        }

        // ---------------- Abrir e fechar ----------------

        static readonly HashSet<string> Shut = Set("fechar fecha feche recolher recolhe recolha esconder esconde esconda minimizar minimiza ocultar oculta"),
            Enter = Set("abrir abre abra mostrar mostra mostre exibir exibe ver veja ve mexer entrar entra entre iniciar inicia inicie executar executa execute rodar roda ir vai va acessar acessa cade ligar liga"),
            Thing = Set("app aplicativo programa aba pagina secao lista tela painel janela parte jogo pasta");

        OrbCommand? Close() => Any(Shut) && Any("ilha") && Only(Shut, Set("ilha")) ? new(OrbVerb.Close) : null;

        static readonly HashSet<string> Ends = Set("fechar fecha feche encerrar encerra encerre");
        static readonly HashSet<string> Front = Set("aplicativo app programa janela isso isto");
        /// <summary>
        /// "Fecha o Chrome", "fecha esse aplicativo". O nome tem de bater: no "abre", errar abre uma janela a mais; aqui, fecharia o trabalho de alguém.
        /// </summary>
        OrbCommand? Quit()
        {
            if (_raw.Count < 2 || !(Ends.Contains(_raw[0]) || _raw[0] is "sair" or "sai" or "saia" && _raw[1] is "do" or "da")) return null;
            var name = _raw.Skip(1).ToList();
            while (name.Count > 1 && Small.Contains(name[^1])) name.RemoveAt(name.Count - 1);      // "aí", "agora", "pra mim"
            while (name.Count > 1 && Small.Contains(name[0]) && name[0] is not ("esse" or "essa" or "este" or "esta" or "isso")) name.RemoveAt(0);
            bool ends = Ends.Contains(_raw[0]);
            if (ends && name is [var one] && (Front.Contains(one) && one != "janela" || one is "esse" or "essa") || ends && name is ["esse" or "essa" or "este" or "esta", var it] && Front.Contains(it)) return new(OrbVerb.Quit);
            // "Fecha a janela" sozinho é a do quarto.
            if (ends && name is ["aplicativo" or "app" or "programa", "aberto" or "atual"] or ["aplicativo" or "app" or "programa", "da", "frente"]) return new(OrbVerb.Quit);
            while (name.Count > 1 && (Small.Contains(name[0]) || name[0] is "aplicativo" or "app" or "programa" or "janela" or "jogo")) name.RemoveAt(0);
            string want = string.Join(' ', name);
            if (want is "loja") return null;      // "a loja fecha às seis"
            if (want is "navegador") return new(OrbVerb.Quit, Arg: want);      // qual, só dá para saber pelo que está aberto
            foreach (var other in Nicknames.GetValueOrDefault(want, []).Prepend(want)) if (_known._open.TryGetValue(other, out var hit)) return hit.Verb == OrbVerb.App ? new(OrbVerb.Quit, Arg: hit.Arg) : null;
            return ends && want.Length >= 4 && Begun(want) is { Verb: OrbVerb.App } begun ? new(OrbVerb.Quit, Arg: begun.Arg) : null;
        }

        /// <summary>Como as pessoas chamam as seções e alguns programas.</summary>
        static readonly Dictionary<string, string> Sections = new()
        {
            ["tarefas"] = "productivity", ["tarefa"] = "productivity", ["afazeres"] = "productivity", ["pendencias"] = "productivity", ["notas"] = "productivity", ["anotacoes"] = "productivity", ["agenda"] = "productivity",
            ["calendario"] = "productivity", ["compromissos"] = "productivity", ["notificacao"] = "inbox", ["aviso"] = "inbox", ["avisos"] = "inbox", ["notificacoes"] = "inbox", ["mensagens recebidas"] = "inbox", ["musica"] = "media", ["player"] = "media",
            ["pomodoro"] = "focus", ["timer"] = "focus", ["camera"] = "mirror", ["webcam"] = "mirror", ["area de transferencia"] = "clipboard", ["arquivos da prateleira"] = "clipboard", ["inicio"] = "home", ["mixer de volume"] = "mixer"
        };
        static readonly HashSet<string> Preferences = Set("configuracoes configuracao ajustes preferencias opcoes");
        static readonly Dictionary<string, string[]> Nicknames = new()
        {
            ["navegador"] = ["google chrome", "microsoft edge", "firefox", "mozilla firefox", "opera", "brave"], ["vs code"] = ["visual studio code"], ["vscode"] = ["visual studio code"], ["code"] = ["visual studio code"],
            ["zap"] = ["whatsapp"], ["whats"] = ["whatsapp"], ["wpp"] = ["whatsapp"], ["zapzap"] = ["whatsapp"], ["explorador de arquivos"] = ["explorador de arquivos", "file explorer"], ["insta"] = ["instagram"],
            // O Windows em português ainda guarda alguns com o nome em inglês.
            ["painel de controle"] = ["control panel"], ["prompt de comando"] = ["command prompt"], ["terminal"] = ["windows terminal", "windows powershell", "command prompt"], ["limpeza de disco"] = ["disk cleanup"],
            ["teclado virtual"] = ["on screen keyboard"], ["lupa"] = ["magnifier"], ["narrador"] = ["narrator"], ["mapa de caracteres"] = ["character map"], ["loja"] = ["microsoft store"], ["loja do windows"] = ["microsoft store"],
            ["calculadora"] = ["calculator"], ["bloco de notas"] = ["notepad"], ["opera"] = ["opera gx browser"], ["andrive"] = ["onedrive"], ["one drive"] = ["onedrive"], ["gerenciador de tarefas"] = ["task manager"]
        };

        /// <summary>
        /// Sites que se pedem como se fossem programas. O programa instalado, se houver, vem antes. WhatsApp, Spotify e Discord ficam fora: sem o
        /// programa no PC, é melhor dizer que não achou do que abrir outra coisa.
        /// </summary>
        static readonly HashSet<string> Sites = Set("youtube netflix instagram facebook gmail google tiktok twitch twitter");

        OrbCommand? Open()
        {
            if (_raw is ["volta" or "voltar" or "volte", .., "inicio"] && _raw.Skip(1).SkipLast(1).All(Small.Contains) && _known._modules.Contains("home")) return new(OrbVerb.Open, Arg: "home");
            // Pelas palavras como foram ditas: "Office 365" e "7 Zip" têm número no nome.
            if (_raw.Count < 2 || !Enter.Contains(_raw[0])) return null;
            int from = 1;
            while (from < _raw.Count - 1 && Small.Contains(_raw[from])) from++;
            // "Painel" e "programa" sobram na frente do nome, mas em "painel de controle" são o nome.
            string whole = string.Join(' ', _raw.Skip(from));
            foreach (var other in Nicknames.GetValueOrDefault(whole, []).Prepend(whole)) if (_known._open.TryGetValue(other, out var named)) return named;
            while (from < _raw.Count - 1 && (Small.Contains(_raw[from]) || Thing.Contains(_raw[from]) || _raw[from] is "estao")) from++;
            if (_raw[from] is "estao" or "esta") return null;
            var name = _raw.Skip(from).ToList();
            if (name.Count > 1 && name[^1] is "windows" or "ilha" && name[^2] is "do" or "da") name.RemoveRange(name.Count - 2, 2);
            if (name.Count > 5) return null;
            string want = string.Join(' ', name);
            if (Preferences.Contains(want)) return new(OrbVerb.Settings);
            if (Sections.TryGetValue(want, out var id) && _known._modules.Contains(id)) return new(OrbVerb.Open, Arg: id);
            if (_known._open.TryGetValue(want, out var hit)) return hit;
            foreach (var other in Nicknames.GetValueOrDefault(want, [])) if (_known._open.TryGetValue(other, out hit)) return hit;
            // Uma letra trocada por quem transcreve; só se um único nome fica tão perto.
            if (want.Length >= 5)
            {
                var near = _known._open.Where(o => Math.Abs(o.Key.Length - want.Length) <= 1 && Near(o.Key, want)).Select(o => o.Value).Distinct().Take(2).ToList();
                if (near.Count == 1) return near[0];
            }
            if (Sites.Contains(want)) return new(OrbVerb.Browse, Arg: want);
            if (want == "insta") return new(OrbVerb.Browse, Arg: "instagram");
            // "Vai pro centro" e "liga o ventilador" são conversa: adivinhar o nome, só com quem disse "abre".
            return want.Length < 4 || !_raw[0].StartsWith("ab", StringComparison.Ordinal) ? null : Begun(want) ?? Alike(want);
        }

        /// <summary>"Fecha o autocado": o programa de nome parecido, só para perguntar.</summary>
        internal OrbCommand? Ending()
        {
            if (_raw.Count < 2 || !Ends.Contains(_raw[0])) return null;
            var name = _raw.Skip(1).SkipWhile(w => Small.Contains(w) || w is "aplicativo" or "programa").ToList();
            while (name.Count > 1 && Small.Contains(name[^1])) name.RemoveAt(name.Count - 1);
            string want = string.Join(' ', name);
            return name.Count is > 0 and <= 4 && want.Length >= 5 && Alike(want) is { Verb: OrbVerb.App } app ? new(OrbVerb.Quit, Arg: app.Arg) : null;
        }

        internal static IReadOnlyList<string> AllBrowsers => Nicknames["navegador"].Concat(Nicknames["opera"]).ToList();
        internal static IEnumerable<string> Named => Nicknames.Keys.Concat(Sites);

        /// <summary>Só o começo do nome: "nvidia" é o NVIDIA App, se nada mais instalado começa assim.</summary>
        OrbCommand? Begun(string want)
        {
            var begun = _known._open.Where(o => o.Key.StartsWith(want + " ", StringComparison.Ordinal)).Select(o => o.Value).Distinct().Take(2).ToList();
            return begun.Count == 1 ? begun[0] : null;
        }

        /// <summary>
        /// O nome estrangeiro como o português o escreve: "andrive" é o OneDrive, e "autocadinho", o AutoCAD. Vale o mais parecido de ouvido, se nenhum
        /// outro empata com ele.
        /// </summary>
        OrbCommand? Alike(string want)
        {
            static string Ear(string s) => OrbGrammar.Sound(s).Replace(" ", "");
            string said = Ear(want);
            if (said.Length < 6) return null;
            var near = _known._open.Select(o => (o.Value, Name: Ear(o.Key))).Where(o => o.Name.Length >= 6)
                .Select(o => (o.Value, Far: o.Name.Length >= 7 && said.StartsWith(o.Name, StringComparison.Ordinal) && said.Length - o.Name.Length <= 4 ? 1 : Apart(o.Name, said), o.Name.Length))
                .Where(o => o.Far <= Math.Min(o.Length, said.Length) / 4).OrderBy(o => o.Far).ToList();
            return near.Count > 0 && near.All(o => o.Far > near[0].Far || o.Value == near[0].Value) ? near[0].Value : null;
        }

        /// <summary>Quantas letras separam as duas palavras.</summary>
        static int Apart(string a, string b)
        {
            var row = Enumerable.Range(0, b.Length + 1).ToArray();
            for (int i = 1; i <= a.Length; i++)
            {
                int corner = row[0];
                row[0] = i;
                for (int j = 1; j <= b.Length; j++)
                {
                    int next = Math.Min(Math.Min(row[j], row[j - 1]) + 1, corner + (a[i - 1] == b[j - 1] ? 0 : 1));
                    (corner, row[j]) = (row[j], next);
                }
            }
            return row[b.Length];
        }

        /// <summary>Iguais a menos de uma letra trocada, sobrando ou faltando.</summary>
        static bool Near(string a, string b)
        {
            if (a.Length < b.Length) (a, b) = (b, a);
            int i = 0;
            while (i < b.Length && a[i] == b[i]) i++;
            return i > 0 && a[(i + 1)..] == b[(a.Length == b.Length ? i + 1 : i)..];
        }
    }

    /// <summary>"Abre o Fulano", que não está no PC: o nome, para dizer isso em vez de "não entendi". null = a frase não é essa.</summary>
    internal static string? Missing(string text)
    {
        var m = Regex.Match(OrbGrammar.Plain(text), "^(?:abre|abrir|abra|inicia|iniciar|executa|executar|fecha|fechar|feche) (?:o |a |os |as )?(?:app |aplicativo |programa )?(?:do |da |de )?([a-z0-9]{3,}(?: [a-z0-9]+){0,3})$", RegexOptions.CultureInvariant);
        return m.Success ? m.Groups[1].Value : null;
    }

    // ---------------- Dizer de volta ----------------

    /// <summary>O pedido numa frase que o próprio Orb entende: para perguntar "Foi isto?".</summary>
    public static string Say(OrbCommand c)
    {
        string noun = c.Verb switch { OrbVerb.Brightness => "o brilho", OrbVerb.Contrast => "o contraste", _ => "o volume" };
        string where = c.Verb == OrbVerb.Volume ? "" : c.Screen switch
        {
            OrbScreen.Primary => " do monitor principal", OrbScreen.First => " do primeiro monitor", OrbScreen.Secondary => " do segundo monitor", OrbScreen.Internal => " do notebook", OrbScreen.All => " de todos os monitores", _ => ""
        };
        return c.Verb switch
        {
            OrbVerb.Brightness or OrbVerb.Contrast or OrbVerb.Volume => c.To is { } to ? $"colocar {noun}{where} em {to}%" : $"{(c.By < 0 ? "diminuir" : "aumentar")} {noun}{where} em {Math.Abs(c.By)}%",
            OrbVerb.Timer => c.To is { } time ? "timer de " + OrbGrammar.TimeText(time) : "iniciar o timer",
            OrbVerb.TimerStop => "cancelar o timer", OrbVerb.PomodoroStart => "iniciar pomodoro", OrbVerb.PomodoroStop => "parar o pomodoro",
            OrbVerb.Mute => "silenciar o som", OrbVerb.Unmute => "ativar o som", OrbVerb.Play => "tocar música", OrbVerb.Pause => "pausar a música", OrbVerb.Next => "próxima música", OrbVerb.Previous => "música anterior",
            OrbVerb.NowPlaying => "que música é essa", OrbVerb.DndOn => "ligar não perturbar", OrbVerb.DndOff => "desligar não perturbar", OrbVerb.Water => c.By > 1 ? $"bebi {c.By} copos de água" : "bebi água",
            OrbVerb.Time => "que horas são", OrbVerb.Date => "que dia é hoje", OrbVerb.Weather => "como está o tempo", OrbVerb.Battery => "como está a bateria", OrbVerb.Settings => "abrir configurações", OrbVerb.Close => "fechar a ilha",
            OrbVerb.Open => "abrir " + Modules.Title(c.Arg).ToLowerInvariant(), OrbVerb.App or OrbVerb.Launch or OrbVerb.Browse => "abrir " + c.Arg, OrbVerb.Quit => c.Arg.Length > 0 ? "fechar " + c.Arg : "fechar esse aplicativo",
            _ => ""
        };
    }
}
