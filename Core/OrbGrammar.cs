using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace TzOrbity;

public enum OrbVerb
{
    Wake, Cancel, Dismiss, Brightness, Contrast, Volume, Again, Nudge, Glide, Stop, Mute, Unmute, Play, Pause, Next, Previous, NowPlaying,
    Timer, TimerStop, PomodoroStart, PomodoroStop, DndOn, DndOff, Open, Close, Settings, Launch, App, Search, Browse, Message,
    Water, Time, Date, Weather, Battery, Yes,
    /// <summary>Fechar um programa; sem nome, o que está na frente.</summary>
    Quit
}

/// <summary>
/// De qual tela o pedido fala. Default = a mesma que o widget Monitores mostra; First e Secondary são contadas a partir
/// do notebook, quando há um (ver <see cref="DisplayDevice.Seconds"/>).
/// </summary>
public enum OrbScreen { Default, Primary, First, Secondary, Internal, All }

/// <summary>
/// Um pedido entendido. <paramref name="To"/> é o valor final (0 a 100, ou segundos no timer); sem ele,
/// <paramref name="By"/> é quanto somar.
/// <para>Again, Nudge e Glide continuam o último ajuste, então não sabem ainda de quê: neles <paramref name="By"/> é o
/// tamanho (1 pouco, 2 normal, 3 bastante) com o sinal da direção, e Again segue a direção do ajuste anterior.</para>
/// <para>Message: <paramref name="Arg"/> é para quem e <paramref name="Text"/>, o que escrever; com <paramref name="Formal"/>, o jeito informal dos ajustes não se aplica.</para>
/// </summary>
public sealed record OrbCommand(OrbVerb Verb, int? To = null, int By = 0, OrbScreen Screen = OrbScreen.Default, string Arg = "", string Text = "", bool Formal = false);

/// <summary>A resposta a "Posso enviar?".</summary>
internal enum OrbConsent { None, Yes, No, Fix }

/// <summary>
/// Tudo o que o Orb entende: uma lista fechada de frases. É ela que faz o reconhecimento rodar no próprio PC (o Windows
/// só manda áudio para fora no modo de ditado livre) e que deixa cada frase ligada a uma ação, sem interpretação.
/// Pura: sem microfone, sem janela e sem serviço.
/// </summary>
public sealed class OrbGrammar
{
    /// <summary>Jeitos de chamar. "órbi" e "orbe" são como quem fala português costuma dizer "Orb".</summary>
    public static readonly string[] Wakes = { "orb", "órbi", "orbe", "e aí orb", "e aí órbi", "e aí orbe", "ei orb" };
    /// <summary>Só o chamado, sem pedido atrás: multiplicar a lista inteira por cada jeito custaria caro a cada renovação.</summary>
    static readonly string[] Calls = { "ei órbi", "ei orbe", "oi orb", "oi órbi", "oi orbe", "olá orb", "olá orbe", "e aê orb", "e aê orbe", "iaí orb", "iaí orbe", "aí orb", "ô orb", "fala orb", "ok orb" };
    /// <summary>
    /// Cumprimentos parecidos com o chamado. Estão na lista só para o reconhecedor ter onde encaixá-los: sem eles, "e aí,
    /// beleza?" era empurrado para a frase mais próxima, a do Orb.
    /// </summary>
    internal static readonly string[] Others = { "e aí tudo bem", "e aí beleza", "e aí cara", "e aí gente", "e aí pessoal", "e aí mano", "e aí amor", "e aí o que foi", "e agora", "ei você" };

    /// <summary>Chamou só pelo nome, sem "e aí" na frente.</summary>
    internal static bool Bare(string text) => Plain(text).Split(' ')[0] is "orb" or "orbi" or "orbe";

    readonly Dictionary<string, OrbCommand> _phrases = new();
    readonly List<string> _said = new();
    /// <summary>Só valem depois do chamado, numa fala à parte: repeti-las com cada jeito de chamar encareceria a lista.</summary>
    readonly List<string> _loose = new();
    /// <summary>O que dá para abrir, pelo nome.</summary>
    readonly Dictionary<string, OrbCommand> _open = new();
    readonly OrbSense _sense;

    /// <summary>Frases sem o chamado, na forma em que são faladas.</summary>
    public IReadOnlyList<string> Commands => _said;

    /// <param name="modules">Ids das seções ligadas.</param>
    /// <param name="shortcuts">Nomes dos atalhos do usuário (Produtividade).</param>
    /// <param name="apps">Nomes dos programas instalados, como aparecem no menu Iniciar.</param>
    /// <param name="people">Nomes dos contatos, como se diz (ver <see cref="WhatsApp.Spoken"/>).</param>
    /// <param name="names">Nomes comuns: quem ainda não tem contato guardado também precisa ser ouvido.</param>
    public OrbGrammar(IEnumerable<string> modules, IEnumerable<string> shortcuts, IEnumerable<string>? apps = null,
        IEnumerable<string>? people = null, IEnumerable<string>? names = null)
    {
        Levels();
        Media();
        Clocks();
        Questions();
        Add(new(OrbVerb.DndOn), "não perturbar", "ligar não perturbar", "ativar não perturbar", "liga o não perturbar");
        Add(new(OrbVerb.DndOff), "desligar não perturbar", "desativar não perturbar", "desliga o não perturbar", "pode perturbar");
        Add(new(OrbVerb.Water), "bebi água", "bebi um copo de água", "tomei água");
        Add(new(OrbVerb.Close), "fechar a ilha", "recolher a ilha", "fecha a ilha");
        Add(new(OrbVerb.Settings), "abrir configurações", "abrir as configurações", "abre as configurações");
        Add(new(OrbVerb.Cancel), "cancelar", "deixa pra lá", "nada não", "esquece");
        // Terminou a conversa. "Obrigado" e "valeu" ficam de fora: são texto comum de mensagem ditada.
        Add(new(OrbVerb.Dismiss), "dispensar", "dispensado", "dispensa", "pode dispensar", "só isso", "é só isso", "era só isso", "só isso mesmo", "mais nada", "nada mais", "pode ir", "pode sair", "pode fechar");
        Add(new(OrbVerb.Yes), "sim", "isso mesmo", "foi isso");
        Messages();
        foreach (var id in modules)
            if (Sections.TryGetValue(id, out var titles))
                foreach (var name in titles)
                {
                    Add(new(OrbVerb.Open, Arg: id), "abrir " + name, "abre " + name);
                    _open.TryAdd(Plain(name), new(OrbVerb.Open, Arg: id));
                }
        foreach (var name in people ?? Array.Empty<string>()) Person(name, true);
        foreach (var name in names ?? Array.Empty<string>()) Person(name, false);
        // Do usuário por último: um nome dele não toma o lugar de uma frase da ilha.
        foreach (var name in shortcuts)
            if (Speakable(name) is { } said)
            {
                Add(new(OrbVerb.Launch, Arg: name), "abrir " + said, "abre " + said, said);
                _open.TryAdd(Plain(said), new(OrbVerb.Launch, Arg: name));
            }
        foreach (var name in apps ?? Array.Empty<string>())
            foreach (var said in AppNames(name))
            {
                Add(new(OrbVerb.App, Arg: name), "abrir " + said, "abre " + said, "abrir o " + said, "abre o " + said);
                _open.TryAdd(Plain(said), new(OrbVerb.App, Arg: name));
            }
        _sense = new(_open, modules.ToHashSet());
        // Só no fim: um jeito a mais de falar não toma o lugar de uma frase da lista.
        foreach (var said in Everyday)
            if (_sense.Read(said) is [var one]) Loose(one, said);
    }

    /// <summary>
    /// O dia a dia, como se fala. O reconhecedor do Windows só ouve o que está escrito numa lista; o que cada frase pede quem diz
    /// é o <see cref="OrbSense"/>.
    /// </summary>
    internal static IReadOnlyList<string> Everyday => _everyday ??= Spread(
        "abaixa|aumenta|diminui o som|volume; abaixa|aumenta um pouco o som|volume; abaixa|aumenta o som um pouco; abaixa|aumenta o som|volume bastante; zera|zerar o volume|brilho; abaixa|aumenta a música; coloca|bota|deixa o volume|brilho no máximo|mínimo; coloca|bota|deixa o volume|brilho na metade; " +
        "tá muito alto|baixo; o som tá muito alto|baixo; a tela tá muito clara|escura; deixa a tela mais clara|escura; clareia|escurece a tela; abaixa|aumenta mais um pouco; " +
        "muta; muta o som; tira|corta|desliga|liga|volta o som; coloca|bota|deixa no mudo; tira do mudo; desmuta; " +
        "pausa; pausa aí; pausa isso; para de tocar; despausa; continua; dá play; dá um play; solta o som; volta a tocar; coloca uma música; " +
        "pula; pula a música|faixa; passa a música|faixa; pula pra próxima; próxima faixa; troca de música; muda a música; volta uma música; volta pra anterior; volta pra música anterior; " +
        "qual música tá tocando; que música tá tocando; o que tá tocando; quem canta essa música; quem tá cantando; qual o nome dessa música; " +
        "cancela|tira|zera|desliga o timer|temporizador|alarme; inicia|começa o pomodoro; quero focar; modo foco; ativa|desativa o modo foco; " +
        "ativa|desativa o não perturbar; coloca|tira do não perturbar; modo silencioso; ativa|desativa o modo silencioso; não quero receber avisos|notificações; silencia os avisos; silencia as notificações; " +
        "me diz as horas; que horas são agora; que dia é hoje; hoje é que dia; que dia da semana é hoje; qual a data de hoje; " +
        "como tá o tempo|clima; vai chover hoje; qual a temperatura; tá frio lá fora; como tá a bateria; quanto de bateria eu tenho; tá carregando; " +
        "tomei um copo de água; bebi um copo d'água; anota um copo de água; acabei de beber água; " +
        "mostra|abre minhas tarefas|notas; mostra minha agenda; mostra os avisos; mostra as notificações; vai pras configurações; abre os ajustes; abre o navegador; esconde a ilha").Concat(Waits()).ToArray();
    static string[]? _everyday;

    /// <summary>"abaixa|aumenta o som" são duas frases.</summary>
    static IEnumerable<string> Spread(string all)
    {
        foreach (var line in all.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            IEnumerable<string> made = new[] { "" };
            foreach (var word in line.Split(' ')) made = made.SelectMany(m => word.Split('|').Select(w => m.Length == 0 ? w : m + " " + w)).ToList();
            foreach (var said in made) yield return said;
        }
    }

    static IEnumerable<string> Waits()
    {
        foreach (int n in new[] { 1, 2, 3, 5, 10, 15, 20, 25, 30, 40, 45, 50 })
            foreach (var lead in new[] { "me avisa em ", "me avisa daqui a ", "coloca um timer de ", "marca ", "timer " }) yield return lead + Words(n) + (n == 1 ? " minuto" : " minutos");
        for (int n = 0; n <= 100; n += 10)
            foreach (var lead in new[] { "coloca o volume em ", "deixa o volume em ", "volume ", "coloca o brilho em ", "deixa o brilho em ", "brilho " }) yield return lead + Words(n);
    }


    // ---------------- Mensagens ----------------

    static readonly string[] Senders = { "mandar", "manda", "mande", "enviar", "envia", "envie", "escrever", "escreve", "escreva" };

    /// <summary>Pedir uma mensagem sem dizer para quem: o Orb pergunta. Cada pessoa usa um verbo.</summary>
    void Messages()
    {
        var command = new OrbCommand(OrbVerb.Message);
        foreach (var send in Senders)
        {
            Add(command, send + " mensagem", send + " uma mensagem", send + " mensagem no whatsapp", send + " uma mensagem no whatsapp");
            Loose(command, send + " mensagem pelo whatsapp", send + " uma mensagem pelo whatsapp", send + " mensagem no zap", send + " uma mensagem no zap");
        }
        Add(command, "nova mensagem", "mensagem no whatsapp");
        Loose(command, "mensagem", "quero mandar uma mensagem", "quero enviar uma mensagem", "quero mandar mensagem", "quero enviar mensagem",
            "mandar um whatsapp", "mandar um zap", "mensagem no zap", "whatsapp");
    }

    /// <param name="known">Já é um contato: vale em mais jeitos de pedir, e "manda um oi" pode ir direto.</param>
    void Person(string name, bool known)
    {
        var command = new OrbCommand(OrbVerb.Message, Arg: name);
        if (!known)
        {
            // São centenas de nomes, e o Windows prepara a lista de novo a cada renovação: só os jeitos mais comuns.
            // Quem disser de outro jeito cai em "Para quem?".
            foreach (var to in new[] { "para ", "pra ", name[^1] is 'a' or 'ã' ? "para a " : "para o ", name[^1] is 'a' or 'ã' ? "à " : "pro " })
                Loose(command, "mandar mensagem " + to + name, "enviar mensagem " + to + name, "enviar uma mensagem " + to + name);
            Loose(command, "manda mensagem para " + name, "manda mensagem pra " + name, "enviar mensagem para " + name + " no whatsapp");
            return;
        }
        foreach (var to in new[] { "para ", "para a ", "para o ", "pra ", "pro " })
        {
            Add(command, "mandar mensagem " + to + name, "enviar mensagem " + to + name, "manda mensagem " + to + name);
            Add(command, "mensagem " + to + name);
            Loose(command, "envia mensagem " + to + name, "mandar uma mensagem " + to + name, "enviar uma mensagem " + to + name, "manda uma mensagem " + to + name);
        }
        foreach (var to in new[] { "para ", "pra " })
        {
            Loose(command, "enviar mensagem " + to + name + " no whatsapp", "mandar mensagem " + to + name + " no whatsapp");
            foreach (var (said, text) in new[] { ("um oi", "Oi"), ("bom dia", "Bom dia"), ("boa tarde", "Boa tarde"), ("boa noite", "Boa noite") })
                Loose(command with { Text = text }, $"manda {said} {to}{name}", $"mandar {said} {to}{name}", $"enviar {said} {to}{name}");
        }
    }

    OrbGrammar(IEnumerable<string> names)
    {
        _sense = new(_open, new HashSet<string>());
        Add(new(OrbVerb.Cancel), "cancelar", "deixa pra lá", "nada não", "esquece");
        Add(new(OrbVerb.Dismiss), "dispensar", "pode dispensar", "mais nada");
        foreach (var name in names)
            Loose(new(OrbVerb.Message, Arg: name), name, "para " + name, "para a " + name, "para o " + name, "pra " + name, "pro " + name);
    }

    /// <summary>
    /// A resposta a "Para quem?". Uma lista à parte, só enquanto a pergunta está no ar: soltos no meio dos pedidos, os
    /// nomes tomariam o lugar deles ("mais" e Thaís, "para" e Sara).
    /// </summary>
    internal static OrbGrammar Answers(IEnumerable<string> names) => new(names);

    /// <summary>
    /// Nomes e apelidos comuns no Brasil. O reconhecedor só ouve o que está na lista: sem eles, quem nunca mandou nada pela
    /// ilha não conseguia dizer nome nenhum.
    /// </summary>
    internal static readonly string[] Names = (
        "mãe pai amor vó vô tia tio " +
        "adriana adriano alan alessandra alessandro alex alexandre alice aline allan amanda ana anderson andré andréa andressa ângela antônio ariel arthur augusto " +
        "bárbara beatriz benício bernardo bia bianca breno bruna bruno caio camila carla carlos carol carolina caroline cauã cecília célia celso césar cíntia clara " +
        "cláudia cláudio cristiane cristiano cristina daiane daniel daniela danielle danilo davi débora denise diana diego diogo douglas edson eduarda eduardo elaine " +
        "eliane elias elisa emanuel emily enzo érica eric érico ester eva evandro fabiana fabiano fábio fabrício felipe fernanda fernando flávia flávio francisca francisco " +
        "gabi gabriel gabriela geovana gilberto giovana giovanni gisele glória guilherme gustavo heitor helena henrique hugo igor ingrid isaac isabel isabela isadora ivan " +
        "jaqueline jean jefferson jéssica joana joão joaquim jonas jonathan jorge josé josiane júlia juliana juliano júlio júnior karen karina kátia kauê kelly " +
        "laís lara larissa laura leandro leonardo letícia levi lívia lorena lorenzo luan luana lucas lúcia luciana luciano luísa luiz luiza marcela marcelo márcia márcio " +
        "marcos margarida maria mariana marina mário marta mateus matheus maurício mayara melissa michel michele miguel milena mirela mônica murilo natália nathan nicolas nicole " +
        "noah olívia otávio pablo paloma patrícia paula paulo pedro pietra priscila rafa rafael rafaela raquel raul rebeca regina renan renata renato ricardo rita roberta " +
        "roberto rodrigo rogério rosana rose ruan sabrina samuel sandra sara sebastião sérgio silvana sílvia simone sofia sônia stefany suelen tainá talita tamires tatiana " +
        "tatiane thaís thales thiago tomás valentina valéria vanessa vera vicente victor vinícius vitória viviane wagner wallace wellington wesley william yara yasmin yuri").Split(' ');

    static readonly string[] Makers = { "google", "microsoft", "mozilla", "adobe" };

    /// <summary>O nome do programa e, sem a marca na frente, o jeito curto: "Google Chrome" também é "chrome".</summary>
    internal static IEnumerable<string> AppNames(string name)
    {
        if (Speakable(name) is not { } said) yield break;
        yield return said;
        int cut = said.IndexOf(' ');
        if (cut > 0 && Makers.Contains(said[..cut]) && said.Length - cut > 3) yield return said[(cut + 1)..];
        if (Brief(said) is { } brief) yield return brief;
    }

    /// <summary>O nome para mostrar, sem o ano nem o idioma, com as maiúsculas dele.</summary>
    internal static string Shown(string name) => System.Text.RegularExpressions.Regex.Replace(name, @"( \d{4})?( - (English|Portugu.*))?( App| Browser)?$", "") is { Length: > 2 } brief ? brief : name;

    static readonly HashSet<string> Trailing = new("english inglês português browser app aplicativo desktop bit bits x64 x86".Split(' '));
    static readonly HashSet<string> Errands = new("export exportar import importar install instalar uninstall reset redefinir migrate start stop manage change license".Split(' '));

    /// <summary>
    /// "AutoCAD 2027 English" é o "autocad", e "Opera GX Browser", o "opera gx": ninguém diz o ano nem o idioma. O que não é o programa
    /// ("Reset AutoCAD Settings…") fica só com o nome inteiro.
    /// </summary>
    static string? Brief(string said)
    {
        var words = said.Split(' ').ToList();
        if (Errands.Contains(words[0])) return null;
        int all = words.Count;
        while (words.Count > 1 && (Trailing.Contains(words[^1]) || words[^1].All(char.IsDigit))) words.RemoveAt(words.Count - 1);
        string brief = string.Join(' ', words);
        return words.Count < all && brief.Length >= 4 ? brief : null;
    }

    static readonly Dictionary<string, string[]> Sections = new()
    {
        ["home"] = new[] { "início", "o início" },
        ["media"] = new[] { "mídia", "a mídia", "a música" },
        ["focus"] = new[] { "foco", "o foco" },
        ["ambience"] = new[] { "ambientação", "a ambientação" },
        ["inbox"] = new[] { "avisos", "os avisos", "notificações", "as notificações" },
        ["productivity"] = new[] { "produtividade", "a produtividade", "as tarefas", "as notas", "a agenda" },
        ["clipboard"] = new[] { "prateleira", "a prateleira" },
        ["mixer"] = new[] { "mixer", "o mixer" },
        ["system"] = new[] { "sistema", "o sistema" },
        ["ai"] = new[] { "agentes", "os agentes" },
#if !LOJA
        // "Discord" sozinho é o programa: quem quer a seção diz que é a seção.
#endif
#if !LOJA
        ["discord"] = new[] { "seção do discord", "a seção do discord" },
#endif
        ["mirror"] = new[] { "espelho", "o espelho", "a câmera" },
    };

    static readonly (OrbScreen Screen, string Said)[] Screens =
    {
        (OrbScreen.Default, ""), (OrbScreen.Default, " do monitor"), (OrbScreen.Default, " da tela"),
        (OrbScreen.Secondary, " do segundo monitor"), (OrbScreen.Secondary, " da segunda tela"),
        (OrbScreen.Secondary, " do monitor dois"), (OrbScreen.Secondary, " do monitor externo"), (OrbScreen.Secondary, " do outro monitor"),
        (OrbScreen.First, " do primeiro monitor"), (OrbScreen.First, " do monitor um"),
        (OrbScreen.Primary, " do monitor principal"), (OrbScreen.Primary, " da tela principal"),
        (OrbScreen.Internal, " do notebook"), (OrbScreen.Internal, " da tela do notebook"),
        (OrbScreen.All, " dos monitores"), (OrbScreen.All, " de todos os monitores"), (OrbScreen.All, " das telas"),
    };

    static readonly string[] Up = { "aumentar", "aumenta", "aumente", "subir" };
    static readonly string[] Down = { "diminuir", "diminui", "diminua", "abaixar", "abaixa", "baixar" };
    static readonly (string Said, int Size)[] Amounts = { ("", 2), (" um pouco", 1), (" bastante", 3) };

    /// <summary>Quanto vale um ajuste pequeno (1), normal (2) ou grande (3). Na tela o olho mal nota menos de 10%.</summary>
    internal static int Step(OrbVerb verb, int size)
    {
        int[] by = verb == OrbVerb.Volume ? new[] { 5, 15, 30 } : new[] { 10, 20, 40 };
        return Math.Sign(size) * by[Math.Clamp(Math.Abs(size), 1, 3) - 1];
    }

    void Levels()
    {
        foreach (var (verb, noun) in new[] { (OrbVerb.Brightness, "brilho"), (OrbVerb.Contrast, "contraste") })
            foreach (var (screen, where) in Screens) Level(verb, noun, where, screen);
        Level(OrbVerb.Volume, "volume", "", OrbScreen.Default);
        // Continuar o que acabou de ser ajustado, sem repetir a frase inteira.
        Add(new(OrbVerb.Again, By: 2), "mais", "de novo", "mais uma vez");
        Add(new(OrbVerb.Again, By: 1), "mais um pouco", "só mais um pouco", "um pouco mais");
        Add(new(OrbVerb.Again, By: 3), "bem mais", "muito mais");
        Add(new(OrbVerb.Nudge, By: -2), "menos", "diminuir", "diminui", "abaixar", "abaixa");
        Add(new(OrbVerb.Nudge, By: -1), "menos um pouco", "um pouco menos", "diminuir um pouco");
        Add(new(OrbVerb.Nudge, By: -3), "bem menos", "muito menos");
        Add(new(OrbVerb.Nudge, By: 2), "aumentar", "aumenta", "subir");
        Add(new(OrbVerb.Nudge, By: 1), "aumentar um pouco", "aumenta um pouco");
        Add(new(OrbVerb.Glide, By: 1), "vai aumentando", "vai subindo");
        Add(new(OrbVerb.Glide, By: -1), "vai diminuindo", "vai abaixando");
        Add(new(OrbVerb.Stop), "para", "parar", "pode parar", "parou", "chega", "tá bom", "está bom", "aí está bom");
        Add(new(OrbVerb.Volume, By: 15), "mais alto");
        Add(new(OrbVerb.Volume, By: -15), "mais baixo");
        Add(new(OrbVerb.Mute), "silenciar", "silencia", "silenciar o som", "tirar o som", "mudo");
        Add(new(OrbVerb.Unmute), "ativar o som", "voltar o som", "ligar o som");
    }

    void Level(OrbVerb verb, string noun, string where, OrbScreen screen)
    {
        foreach (var (amount, size) in Amounts)
        {
            int by = Step(verb, size);
            foreach (var up in Up) Add(new(verb, By: by, Screen: screen), $"{up} o {noun}{where}{amount}");
            foreach (var down in Down) Add(new(verb, By: -by, Screen: screen), $"{down} o {noun}{where}{amount}");
            if (amount.Length == 0 || verb == OrbVerb.Contrast) continue;
            // "Diminuir um pouco o brilho…": tão natural quanto deixar para o fim.
            Add(new(verb, By: by, Screen: screen), $"aumentar{amount} o {noun}{where}", $"aumenta{amount} o {noun}{where}");
            Add(new(verb, By: -by, Screen: screen), $"diminuir{amount} o {noun}{where}", $"diminui{amount} o {noun}{where}");
        }
        // Arg diz qual ajuste: o próprio Glide não teria onde guardar.
        Add(new(OrbVerb.Glide, By: 1, Screen: screen, Arg: verb.ToString()), $"vai aumentando o {noun}{where}", $"vai subindo o {noun}{where}");
        Add(new(OrbVerb.Glide, By: -1, Screen: screen, Arg: verb.ToString()), $"vai diminuindo o {noun}{where}", $"vai abaixando o {noun}{where}");
        for (int n = 0; n <= 100; n += 5) Add(new(verb, n, Screen: screen), $"{noun}{where} em {Words(n)} por cento");
        for (int n = 0; n <= 100 && verb != OrbVerb.Contrast; n += 10)
            Add(new(verb, n, Screen: screen), $"aumentar o {noun}{where} para {Words(n)} por cento", $"diminuir o {noun}{where} para {Words(n)} por cento");
        Add(new(verb, 100, Screen: screen), $"{noun}{where} no máximo");
        Add(new(verb, 0, Screen: screen), $"{noun}{where} no mínimo");
        Add(new(verb, 50, Screen: screen), $"{noun}{where} na metade");
    }

    void Media()
    {
        Add(new(OrbVerb.Pause), "pausar", "pausar a música", "pausa a música", "parar a música", "para a música",
            "pausar vídeo", "pausar o vídeo", "pausa o vídeo", "parar o vídeo", "para o vídeo");
        Add(new(OrbVerb.Play), "tocar música", "tocar", "continuar a música", "continua a música", "dar play",
            "continuar vídeo", "continuar o vídeo", "continua o vídeo", "dar play no vídeo");
        Add(new(OrbVerb.Next), "próxima", "próxima música", "pular música", "pula essa música", "próximo vídeo", "pular vídeo", "pular o vídeo", "pula esse vídeo");
        Add(new(OrbVerb.Previous), "música anterior", "voltar música", "volta a música", "vídeo anterior");
        Add(new(OrbVerb.NowPlaying), "que música é essa", "o que está tocando", "qual é essa música", "que vídeo é esse", "qual é esse vídeo");
    }

    void Clocks()
    {
        void For(int seconds, params string[] times)
        {
            foreach (var time in times) Add(new(OrbVerb.Timer, seconds), "timer de " + time, "temporizador de " + time);
        }
        // Os segundos precisam estar na lista: sem eles, o Windows escolhia a frase mais parecida, a dos minutos.
        for (int n = ShortestTimer; n < 60; n++) For(n, Words(n) + " segundos");
        foreach (int n in Enumerable.Range(1, 60).Append(90).Append(120)) For(n * 60, Words(n) + (n == 1 ? " minuto" : " minutos"));
        for (int n = 1; n <= 10; n++)
        {
            string whole = Words(n) + (n == 1 ? " minuto" : " minutos");
            For(n * 60 + 30, whole + " e meio", whole + " e trinta segundos");
        }
        For(30, "meio minuto");
        For(30 * 60, "meia hora");
        For(3600, "uma hora");
        For(90 * 60, "uma hora e meia", "uma hora e trinta minutos");
        For(2 * 3600, "duas horas");
        For(150 * 60, "duas horas e meia");
        For(LongestTimer, "três horas");
        Add(new(OrbVerb.TimerStop), "cancelar o timer", "parar o timer", "para o timer");
        Add(new(OrbVerb.PomodoroStart), "iniciar pomodoro", "começar o pomodoro", "iniciar o foco", "começar a focar");
        Add(new(OrbVerb.PomodoroStop), "pausar o pomodoro", "parar o pomodoro", "parar o foco");
    }

    /// <summary>Limites do timer da ilha, em segundos (os mesmos de FocusService.TimerSet).</summary>
    internal const int ShortestTimer = 5, LongestTimer = 3 * 3600;

    /// <summary>Duração como se fala: "5 segundos", "1 minuto e 30 segundos", "2 horas".</summary>
    internal static string TimeText(int seconds)
    {
        static string Part(int n, string one) => n == 0 ? "" : $"{n} {one}{(n == 1 ? "" : "s")}";
        return string.Join(" e ", new[] { Part(seconds / 3600, "hora"), Part(seconds / 60 % 60, "minuto"), Part(seconds % 60, "segundo") }.Where(p => p.Length > 0));
    }

    void Questions()
    {
        Add(new(OrbVerb.Time), "que horas são", "que hora é");
        Add(new(OrbVerb.Date), "que dia é hoje", "qual a data de hoje");
        Add(new(OrbVerb.Weather), "como está o tempo", "como está o clima", "previsão do tempo");
        Add(new(OrbVerb.Battery), "quanto tem de bateria", "como está a bateria");
    }

    // ---------------- Brilho, volume e contraste: a regra ----------------

    /// <summary>
    /// Como se pede um ajuste. Uma lista de frases prontas não cabe todas as combinações, e o reconhecedor escolhe sempre a
    /// mais parecida do que tem: "abaixa o brilho pra zero" virava "abaixa o brilho", e descia um passo por vez.
    /// <para>Cada linha é uma opção: palavras, <c>&lt;outra regra&gt;</c> e, com <c>?</c>, o que pode faltar. O número na frente é o peso.</para>
    /// Toda frase daqui precisa ser entendida por <see cref="Heard"/> (o runner sorteia milhares).
    /// </summary>
    internal static IReadOnlyDictionary<string, string[]> LevelParts => _levelParts ??= new Dictionary<string, string[]>
    {
        // Um fim opcional ("por favor", "aí") parece inofensivo e não é: com ruído ele derrubava os acertos em um terço, porque o
        // reconhecedor ouve um fim em qualquer chiado. No começo não atrapalha.
        ["pedido"] = ["30 <chamado>? <ajuste>", "3 <antes> <ajuste>", "2 <resto>"],
        ["chamado"] = Wakes,
        ["antes"] = ["pode", "você pode", "por favor", "quero", "eu quero", "quero que você", "dá pra"],
        ["ajuste"] =
        [
            "30 <mexer> <coisa>", "3 <mexer> <coisa> <quanto>", "3 <mexer> <antesdela> <coisa>", "30 <mexer> <coisa> <ate> <valor>", "4 <mexer> <coisa> em <valor>",
            "4 <subir> <coisa> <alto>", "4 <descer> <coisa> <fundo>", "<mexer> <coisa> <meio>",
            "30 <por> <coisa> <em> <valor>", "6 <por> <coisa> <alto>", "6 <por> <coisa> <fundo>", "2 <por> <coisa> <meio>",
            "2 <por> <valor> de <nome>", "2 <coisa> <em> <valor>", "2 <mexer> tudo <coisa>", "3 <zerar> o <nome>", "3 <maismenos> <nome>", "3 <por> <maismenos> <nome>",
            "15 <nome> <em>? <valor>", "6 <nome> <alto>", "6 <nome> <fundo>", "2 <nome> <meio>"
        ],
        // Continua o ajuste anterior, ou a frase que a pessoa cortou no meio.
        ["resto"] = ["<mexer> <ate> <valor>", "<por> <em> <valor>", "<ate> <valor>", "<numero> por cento", "mais <numero> por cento", "menos <numero> por cento", "no máximo", "no mínimo", "na metade"],
        ["mexer"] = ["<subir>", "<descer>"],
        ["subir"] = ["aumentar", "aumenta", "aumente", "subir", "sobe", "suba"],
        ["descer"] = ["diminuir", "diminui", "diminua", "abaixar", "abaixa", "abaixe", "baixar", "baixa", "reduzir", "reduz"],
        ["por"] = ["colocar", "coloca", "coloque", "botar", "bota", "deixar", "deixa", "põe", "ajustar", "ajusta", "mudar", "muda"],
        ["quanto"] = ["3 um pouco", "um pouquinho", "bastante"],
        ["antesdela"] = ["3 um pouco", "um pouquinho", "bastante", "2 mais", "2 mais um pouco"],
        ["maismenos"] = ["mais", "menos"],
        ["zerar"] = ["zera", "zerar", "zere"],
        ["ate"] = ["para", "pra", "até"],
        ["em"] = ["10 em", "6 para", "6 pra", "no"],
        ["alto"] = ["2 no máximo", "no talo", "ao máximo", "até o máximo", "pro máximo"],
        ["fundo"] = ["no mínimo", "ao mínimo", "até o mínimo", "pro mínimo"],
        ["meio"] = ["na metade", "pela metade", "até a metade"],
        ["coisa"] = ["40 o <nome>", "esse <nome>", "2 a tela", "2 a luz da tela"],
        ["nome"] = ["30 volume", "15 som", "30 brilho", "2 brilho <tela>", "volume do computador", "2 contraste", "contraste <tela>"],
        ["tela"] = Screens.Where(s => s.Said.Length > 0).Select(s => s.Said.Trim()).ToArray(),
        ["valor"] = ["<redondo>", "4 <numero> por cento"],
        // Quase todo mundo pede de dez em dez ou de cinco em cinco: na dúvida, o redondo. Um e dois ficam de fora: ninguém pede 2%, e
        // "brilho do monitor dois" já quer dizer outra coisa.
        ["numero"] = Enumerable.Range(0, 101).Where(n => n is not (1 or 2)).Select(n => (n % 10 == 0 ? "200 " : n % 5 == 0 ? "60 " : "1 ") + Words(n)).ToArray(),
        ["redondo"] = Enumerable.Range(0, 21).Select(n => (n % 2 == 0 ? "3 " : "1 ") + Words(n * 5)).ToArray()
    };

    static Dictionary<string, string[]>? _levelParts;

    /// <summary>A regra no formato que o Windows lê (SRGS).</summary>
    internal static string LevelRules => _levelRules ??= Srgs();
    static string? _levelRules;

    static string Srgs()
    {
        static string Ref(string token) => $"<ruleref uri=\"#{token.Trim('<', '>', '?')}\"/>";
        var xml = new StringBuilder($"<?xml version=\"1.0\" encoding=\"utf-8\"?><grammar version=\"1.0\" xml:lang=\"{SpeechHelp.Language}\" root=\"pedido\" xmlns=\"http://www.w3.org/2001/06/grammar\">");
        foreach (var (name, options) in LevelParts)
        {
            xml.Append($"<rule id=\"{name}\"{(name == "pedido" ? " scope=\"public\"" : "")}><one-of>");
            foreach (var option in options)
            {
                var (weight, tokens) = Option(option);
                xml.Append(weight == 1 ? "<item>" : $"<item weight=\"{weight}\">")
                    .Append(string.Join(' ', tokens.Select(t => t[0] != '<' ? t : t[^1] == '?' ? $"<item repeat=\"0-1\">{Ref(t)}</item>" : Ref(t)))).Append("</item>");
            }
            xml.Append("</one-of></rule>");
        }
        return xml.Append("</grammar>").ToString();
    }

    internal static (int Weight, string[] Tokens) Option(string option)
    {
        var tokens = option.Split(' ');
        return int.TryParse(tokens[0], out int weight) ? (weight, tokens[1..]) : (1, tokens);
    }

    /// <summary>
    /// O que o reconhecedor devolveu: uma frase da lista ou um ajuste feito com a regra. Só para o que foi ouvido por ele;
    /// texto escrito ou transcrito passa por <see cref="Understand"/>.
    /// </summary>
    public (bool Called, OrbCommand Command)? Heard(string text)
    {
        if (Resolve(text) is { } hit) return hit;
        string said = Plain(text);
        string? call = Wakes.Select(Plain).FirstOrDefault(c => said.StartsWith(c + " ", StringComparison.Ordinal));
        if (call != null) said = said[(call.Length + 1)..];
        if (_sense.Read(said) is [{ Verb: OrbVerb.Brightness or OrbVerb.Contrast or OrbVerb.Volume } level]) return (call != null, level);
        return call == null && OrbSense.Rest(said) is { } rest ? (false, rest) : null;
    }

    /// <summary>As palavras dos pedidos, com os nomes de programas, seções e pessoas (<see cref="SpeechHints"/>).</summary>
    /// <summary>
    /// Os pedidos do dia a dia por extenso, para a segunda passada do ouvido próprio (<see cref="SpeechList"/>). Sem mensagens: a pessoa e o
    /// texto só valem ditos com clareza.
    /// </summary>
    // Uma palavra só ("mais", "para") se parece com pedaço de qualquer frase: fica de fora.
    public IEnumerable<string> Spelled() => Dictated().Where(s => s.Contains(' ') && s.Length >= 7);

    IEnumerable<string> Dictated()
    {
        foreach (var said in _said.Concat(_loose))
            if (_phrases[Plain(said)].Verb is not (OrbVerb.Message or OrbVerb.Wake or OrbVerb.Yes or OrbVerb.Dismiss or OrbVerb.Cancel)) yield return said;
        foreach (var said in Everyday) if (Understand(said) is { } known && known.All(c => c.Verb is not (OrbVerb.Message or OrbVerb.Yes or OrbVerb.Dismiss or OrbVerb.Cancel))) yield return said;
        foreach (var name in _open.Keys.Concat(OrbSense.Places))
            foreach (var lead in new[] { "abre ", "abre o ", "abre a ", "abrir o ", "abrir a " }) if (Understand(lead + name) != null) yield return lead + name;
        foreach (var name in _open.Where(o => o.Value.Verb == OrbVerb.App).Select(o => o.Key))
            foreach (var lead in new[] { "fecha o ", "fecha a ", "fechar o ", "fechar a " }) if (Understand(lead + name) is [{ Verb: OrbVerb.Quit }]) yield return lead + name;
        foreach (int n in new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 12, 15, 20, 25, 30, 35, 40, 45, 50, 60 })
            foreach (var lead in new[] { "iniciar timer de ", "inicia um timer de ", "iniciar o timer de ", "timer de ", "coloca um timer de ", "põe um timer de ", "coloca timer de " })
            {
                yield return $"{lead}{n} {(n == 1 ? "minuto" : "minutos")}";
                yield return $"{lead}{Words(n)} {(n == 1 ? "minuto" : "minutos")}";
            }
        string[] verbs = ["", "coloca o ", "bota o ", "põe o ", "deixa o ", "abaixa o ", "diminui o ", "aumenta o ", "sobe o "];
        foreach (var verb in verbs)
            foreach (var noun in new[] { "volume", "som", "brilho" })
            {
                foreach (var end in new[] { "no máximo", "no mínimo", "na metade" }) yield return $"{verb}{noun} {end}";
                foreach (var way in new[] { " ", " em ", " para ", " pra " })
                    for (int n = 0; n <= 100; n += 5)
                    {
                        yield return verb + noun + way + n;
                        yield return verb + noun + way + n + "%";
                        yield return verb + noun + way + Words(n);
                        yield return verb + noun + way + Words(n) + " por cento";
                    }
            }
    }

    public IEnumerable<string> Words() => Lines(true).SelectMany(l => l.Split(' ')).Concat(OrbSense.Words).Distinct();

    /// <summary>
    /// Um ajuste dito de um jeito que conversa e TV também têm: só o resto da frase ("cinquenta por cento") ou um começo comum
    /// ("você pode…"). Fora do meio de um pedido, só vale ouvido com clareza.
    /// </summary>
    public bool Casual(string text)
    {
        string said = Plain(text);
        if (Find(said) != null || Heard(text) is not { Called: false }) return false;
        return OrbSense.Rest(said) != null || LevelParts["antes"].Any(a => said.StartsWith(Plain(a) + " ", StringComparison.Ordinal));
    }

    void Add(OrbCommand command, params string[] phrases)
    {
        foreach (var phrase in phrases)
            if (_phrases.TryAdd(Plain(phrase), command)) _said.Add(phrase);
    }

    void Loose(OrbCommand command, params string[] phrases)
    {
        foreach (var phrase in phrases)
            if (_phrases.TryAdd(Plain(phrase), command)) _loose.Add(phrase);
    }

    /// <summary>O chamado sozinho: vai numa lista à parte, com peso maior no reconhecedor.</summary>
    public static IEnumerable<string> CallLines => Wakes.Concat(Calls);

    /// <summary>
    /// O chamado com uma saída ao lado: "isto é outra coisa" (GARBAGE). Uma lista só de frases empurra qualquer conversa para a mais
    /// parecida, e a mais curta costuma ser o chamado. Na bancada, conversa comum que o acordava caiu de 44 para 1 em 360.
    /// </summary>
    internal static string CallRules => _callRules ??= $"<?xml version=\"1.0\" encoding=\"utf-8\"?><grammar version=\"1.0\" xml:lang=\"{SpeechHelp.Language}\" root=\"chamado\" xmlns=\"http://www.w3.org/2001/06/grammar\">"
        + $"<rule id=\"chamado\" scope=\"public\"><one-of>{string.Concat(CallLines.Select(c => $"<item>{c}</item>"))}<item><ruleref special=\"GARBAGE\"/></item></one-of></rule></grammar>";
    static string? _callRules;

    /// <summary>
    /// A lista para o reconhecedor: cada chamado com cada pedido logo atrás e os pedidos soltos (que só valem depois do
    /// chamado ou do atalho).
    /// </summary>
    /// <param name="levels">Com os ajustes de brilho, volume e contraste. Sem eles quando a regra vai junto (<see cref="LevelRules"/>).</param>
    public List<string> Lines(bool levels = true)
    {
        var lines = new List<string>(Others);
        var said = levels ? _said : _said.Where(s => !Ruled(s)).ToList();
        foreach (var wake in Wakes) lines.AddRange(said.Select(s => wake + " " + s));
        lines.AddRange(said);
        lines.AddRange(levels ? _loose : _loose.Where(s => !Ruled(s)));
        return lines;
    }

    /// <summary>A regra já cobre esta frase? As que não dizem o nome do ajuste ("mais alto", "a tela tá clara") continuam na lista.</summary>
    bool Ruled(string phrase) => _phrases[Plain(phrase)].Verb is OrbVerb.Brightness or OrbVerb.Contrast or OrbVerb.Volume
        && Plain(phrase).Split(' ') is var words && (words.Contains("brilho") || words.Contains("contraste") || words.Contains("volume"));

    /// <summary>
    /// O que a frase reconhecida pede. <c>Called</c> diz se veio com o chamado; só o chamado devolve
    /// <see cref="OrbVerb.Wake"/>. Fora da lista = null.
    /// </summary>
    public (bool Called, OrbCommand Command)? Resolve(string text)
    {
        string said = Plain(text);
        if (Calls.Any(c => Plain(c) == said)) return (true, new(OrbVerb.Wake));
        foreach (var wake in Wakes)
        {
            string call = Plain(wake);
            if (said == call) return (true, new(OrbVerb.Wake));
            if (said.StartsWith(call + " ", StringComparison.Ordinal))
                return Find(said[(call.Length + 1)..]) is { } asked ? (true, asked) : null;
        }
        return Find(said) is { } loose ? (false, loose) : null;
    }

    /// <summary>"Pause o vídeo" é "pausar o vídeo": quem escreve, e quem transcreve, usa o verbo de outro jeito.</summary>
    static readonly Dictionary<string, string[]> Forms = new()
    {
        ["pause"] = ["pausar", "pausa"], ["pausa"] = ["pausar"], ["pare"] = ["parar", "para"], ["toque"] = ["tocar"], ["toca"] = ["tocar"],
        ["continue"] = ["continuar", "continua"], ["pule"] = ["pular", "pula"], ["pula"] = ["pular"], ["volte"] = ["voltar", "volta"],
        ["abra"] = ["abrir", "abre"], ["feche"] = ["fechar", "fecha"], ["recolha"] = ["recolher"], ["ligue"] = ["ligar", "liga"], ["desligue"] = ["desligar", "desliga"],
        ["ative"] = ["ativar"], ["desative"] = ["desativar"], ["inicie"] = ["iniciar"], ["inicia"] = ["iniciar"], ["comece"] = ["comecar"], ["cancele"] = ["cancelar"], ["cancela"] = ["cancelar"],
        ["silencie"] = ["silenciar"], ["silencia"] = ["silenciar"], ["tire"] = ["tirar"], ["abaixe"] = ["abaixar"], ["suba"] = ["subir"]
    };

    OrbCommand? Find(string said)
    {
        if (_phrases.TryGetValue(said, out var exact)) return exact;
        int cut = said.IndexOf(' ');
        if (Forms.TryGetValue(cut < 0 ? said : said[..cut], out var others))
            foreach (var other in others)
                if (_phrases.TryGetValue(cut < 0 ? other : other + said[cut..], out var same)) return same;
        return null;
    }

    // ---------------- Vários pedidos numa frase ----------------

    /// <summary>O que liga um pedido ao outro, ou só é educação.</summary>
    static readonly HashSet<string> Glue = new() { "e", "depois", "tambem", "entao", "ai", "em seguida", "por favor" };
    /// <summary>Completos sozinhos. "Mais", "para" ou uma mensagem no meio de uma frase podem ser parte dela.</summary>
    internal static bool Joins(OrbCommand c) => c.Verb is not (OrbVerb.Wake or OrbVerb.Cancel or OrbVerb.Dismiss or OrbVerb.Stop or OrbVerb.Again or OrbVerb.Nudge or OrbVerb.Glide or OrbVerb.Message or OrbVerb.Yes);

    /// <summary>
    /// "Pause o vídeo e abra o Spotify": cada pedido, na ordem. null = algum pedaço não está na lista; aí nenhum vale, para
    /// não fazer só uma parte sem avisar.
    /// </summary>
    public IReadOnlyList<OrbCommand>? ResolveAll(string text)
    {
        var (words, starts) = Split(text);
        string all = string.Join(' ', words);
        int from = 0;
        foreach (var call in Wakes.Concat(Calls).Select(Plain))
            if (all.StartsWith(call + " ", StringComparison.Ordinal)) { from = call.Split(' ').Length; break; }
        return Once(Walk(words, starts, from));
    }

    /// <summary>"Abaixa o som, tá muito alto" é um pedido com o motivo, e não dois.</summary>
    internal static List<OrbCommand>? Once(List<OrbCommand>? all)
    {
        for (int i = (all?.Count ?? 0) - 1; i > 0; i--)
            if (all![i] == all[i - 1] && all[i] is { To: null, Verb: OrbVerb.Volume or OrbVerb.Brightness or OrbVerb.Contrast }) all.RemoveAt(i);
        return all;
    }

    /// <summary>
    /// O pedido escrito ou transcrito, do jeito que a pessoa falou: a lista primeiro, depois o sentido (<see cref="OrbSense"/>).
    /// null = não foi entendido por inteiro, e nada deve ser feito.
    /// </summary>
    public IReadOnlyList<OrbCommand>? Understand(string text) => Resolve(text) is { } hit ? new[] { hit.Command } : ResolveAll(text) ?? _sense.Read(text);

    static readonly HashSet<string> Thanks = new("obrigado obrigada brigado brigada valeu tchau falou".Split(' ')),
        Small = new("orb e ai muito muita por enquanto so era isso mais nada ta bom ok okay certo beleza cara mano viu entao pode ir demais mesmo pela ajuda hoje boa noite ate logo amanha".Split(' '));
    /// <summary>
    /// A resposta a "Posso enviar?". O sim precisa que todas as palavras sejam de um sim: "pode ser que chova" não manda mensagem. Um "não" em
    /// qualquer lugar vence.
    /// </summary>
    internal static OrbConsent Answer(string text)
    {
        string said = Regex.Replace(Plain(text), @"^e ai orb\b ?", "");
        var words = said.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length is 0 or > 9) return OrbConsent.None;
        if (words.Any(w => w is "corrige" or "corrigir" or "corrija" or "errado" or "errada" or "errou" or "muda" or "mudar" or "mude" or "troca" or "trocar" or "troque" or "refaz" or "refazer")) return OrbConsent.Fix;
        if (words.Any(w => w is "nao" or "cancela" or "cancelar" or "cancele" or "cancelado" or "desiste" or "desisto" or "esquece" or "negativo" or "dispensar") || said == "para" || said.StartsWith("deixa", StringComparison.Ordinal)) return OrbConsent.No;
        return words.Any(Sure.Contains) && words.All(w => Sure.Contains(w) || Beside.Contains(w)) && !said.EndsWith("enviar mensagem", StringComparison.Ordinal) ? OrbConsent.Yes : OrbConsent.None;
    }
    static readonly HashSet<string> Sending = new("envia enviar envie manda mandar mande".Split(' ')),
        Sure = new(Sending.Concat("sim pode ok isso confirma confirmo confirmar claro perfeito certo".Split(' '))),
        Beside = new("orb mesmo ai la e por favor pra para ela ele agora ja vai ta esta bom beleza a essa mensagem".Split(' '));
    /// <summary>O sim diz o que é para fazer ("pode enviar"), e não só "sim", que qualquer vídeo tocando também diz.</summary>
    internal static bool Sends(string text) => Plain(text).Split(' ').Any(Sending.Contains);

    /// <summary>
    /// "Valeu, era isso", "obrigado, Orb", "tchau": a conversa acabou. Todas as palavras têm de ser de despedida: "obrigado pela carona" não é
    /// com o Orb. Fica fora da lista de frases porque é também texto comum de mensagem ditada: quem chama confere antes.
    /// </summary>
    internal static bool Farewell(string text)
    {
        string said = Plain(text);
        var words = said.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length is > 0 and <= 8 && (words.Any(Thanks.Contains) || Leaving(said) || said is "era isso" or "era so isso") && words.All(w => Thanks.Contains(w) || Small.Contains(w));
    }
    static bool Leaving(string said) => Regex.IsMatch(said, @"\b(?:tchau|ate (?:mais|logo|amanha))\b", RegexOptions.CultureInvariant);
    internal static string Goodbye(string text) => Leaving(Plain(text)) ? "Até mais!" : "Por nada!";

    /// <summary>Palavras em que ninguém termina uma frase: a pessoa parou para pensar no que vem depois.</summary>
    static readonly HashSet<string> Hanging = new("o a os as um uma pra para pro pros em no na nos nas num numa de do da dos das ate por pelo pela com e que ou ao meu minha".Split(' '));

    /// <summary>
    /// Quanto silêncio, em ms, encerra este pedido. "Volume em vinte" está completo. "Aumenta o volume" pode ainda ganhar um valor, e
    /// "abaixa o brilho para" com certeza vai: fazer já seria mexer 15 pontos no lugar do que a pessoa ia dizer.
    /// </summary>
    public int Patience(string text)
    {
        string said = Plain(text);
        string[] words = said.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length > 1 && Hanging.Contains(words[^1])) return 2600;
        if (said is "sim" or "nao") return 550;
        var asked = Heard(text) is { } hit ? new[] { hit.Command } : Understand(text);
        if (asked is not { Count: > 0 }) return 1500;
        bool open = asked[^1] is { Verb: OrbVerb.Brightness or OrbVerb.Contrast or OrbVerb.Volume or OrbVerb.Nudge, To: null } && !OrbSense.Counts(words)
            || words.Length == 1 && asked[^1].Verb is (OrbVerb.Stop or OrbVerb.Pause);
        // "Aumenta um pouco" nem disse o quê.
        return !open ? 550 : asked[^1].Verb == OrbVerb.Nudge ? 1600 : 1100;
    }

    /// <summary>O programa que a frase manda fechar ("" = o da frente); null = não é isso.</summary>
    public string? Quits(string text) => Understand(text) is [{ Verb: OrbVerb.Quit } quit] ? quit.Arg : null;

    /// <summary>Como o nome estrangeiro sai em português, e como as pessoas chamam o programa quando ele está na frente delas.</summary>
    static readonly Dictionary<string, string[]> Aloud = new()
    {
        ["nvidia"] = ["enividia", "nividia", "envidia", "inevidia", "enevidia"], ["whatsapp"] = ["zap", "whats", "uatizap"], ["google chrome"] = ["google", "gugol", "gugou", "crome", "navegador"], ["chatgpt"] = ["chat gpt", "chat", "chat gepeto"],
        ["claude"] = ["cloud", "clode", "claudi"], ["opencode"] = ["open code"], ["opera gx"] = ["opera", "navegador"], ["microsoft edge"] = ["navegador"], ["autocad"] = ["auto cad", "autocade"],
        ["file explorer"] = ["explorador de arquivos", "explorador", "pasta"], ["calculator"] = ["calculadora"], ["notepad"] = ["bloco de notas"], ["control panel"] = ["painel de controle"], ["sketchup 2026"] = ["sketchup", "esquete up"],
        ["spotify"] = ["espotifai"], ["discord"] = ["discorde"], ["microsoft store"] = ["loja"], ["visual studio code"] = ["vs code"]
    };

    /// <summary>
    /// Todo jeito de mandar fechar estes programas, e qual cada um fecha. Só o que está aberto pode ser fechado: com meia dúzia de candidatos, dá para
    /// reconhecer pelo som um nome que a leitura errou. Um jeito que serviria a dois programas fica de fora.
    /// </summary>
    /// <param name="bare">A pergunta foi "qual programa?": vale só o nome.</param>
    internal static Dictionary<string, string> Closing(IEnumerable<string> open, bool bare = false)
    {
        var owners = new Dictionary<string, HashSet<string>>();
        foreach (string app in open.Distinct())
            foreach (string name in AppNames(app).ToList().SelectMany(n => Aloud.GetValueOrDefault(Plain(n), []).Prepend(n)))
                foreach (string lead in new[] { "fecha o ", "fecha a ", "fecha ", "fechar o ", "fechar a ", "fechar ", "feche o ", "feche a " }.Concat(bare ? ["", "o ", "a "] : []))
                    (owners.TryGetValue(lead + name, out var set) ? set : owners[lead + name] = new()).Add(app);
        return owners.Where(o => o.Value.Count == 1).ToDictionary(o => o.Key, o => o.Value.First());
    }

    static readonly HashSet<string> Household = new("porta portas portao janela janelas loja boca olho olhos conta negocio mes gas torneira geladeira ziper livro cortina mochila caixa ai isso aqui".Split(' '));
    /// <summary>"Fecha o" e um nome curto, que não é coisa da casa: é um programa, mesmo que a leitura tenha errado qual.</summary>
    internal static bool Shutting(string text) => Plain(text).Split(' ') is { Length: >= 2 and <= 6 } words && words[0] is "fecha" or "feche" or "fechar" or "encerra" or "encerre" or "encerrar"
        && !words.Contains("e") && !Household.Contains(words[^1]);

    /// <summary>"Fecha" e um nome só parecido com o de um programa, também só para perguntar.</summary>
    internal OrbCommand? Ending(string text) => _sense.Ending(text);

    /// <summary>O que a frase parece pedir, só para perguntar.</summary>
    public OrbCommand? Nearly(string text) => _sense.Nearly(text);

    /// <summary>A frase termina com um pedido da lista ("mande um oi para a Ana e abra o Spotify")?</summary>
    public bool Trails(string text)
    {
        var (words, starts) = Split(text);
        for (int i = 1; i < words.Count; i++)
            if ((starts[i] || Skip(words, i) > i) && Walk(words, starts, i) != null) return true;
        return false;
    }

    /// <summary>As palavras, e quais vêm logo depois de uma pontuação.</summary>
    internal static (List<string> Words, List<bool> Starts) Split(string text)
    {
        var (words, starts) = (new List<string>(), new List<bool>());
        foreach (var part in Regex.Split(text, @"[,;.!?\n]+"))
        {
            var said = Plain(part).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < said.Length; i++) { words.Add(said[i]); starts.Add(i == 0); }
        }
        return (words, starts);
    }

    static int Skip(List<string> words, int at)
    {
        while (at < words.Count)
            if (Glue.Contains(words[at])) at++;
            else if (at + 1 < words.Count && Glue.Contains(words[at] + " " + words[at + 1])) at += 2;
            else break;
        return at;
    }

    /// <summary>A frase mais comprida primeiro: "timer de um minuto e meio" não é "timer de um minuto" e mais alguma coisa.</summary>
    List<OrbCommand>? Walk(List<string> words, List<bool> starts, int at)
    {
        at = Skip(words, at);
        int end = at + 1;
        while (end < words.Count && !starts[end]) end++;
        for (; end > at && at < words.Count; end--)
        {
            int next = Skip(words, end);
            if (next == end && end < words.Count && !starts[end]) continue;
            if (Find(string.Join(' ', words.GetRange(at, end - at))) is not { } first || !Joins(first)) continue;
            if (next >= words.Count) return new() { first };
            if (Walk(words, starts, next) is { } rest) { rest.Insert(0, first); return rest; }
        }
        return null;
    }

    /// <summary>
    /// Completa um pedido que continua o anterior ("mais", "menos", "vai diminuindo") com o que estava sendo ajustado.
    /// null = não havia nada para continuar. Pedido completo volta como veio.
    /// </summary>
    internal static OrbCommand? Continue(OrbCommand asked, OrbCommand? last) => asked.Verb switch
    {
        // Depois de "diminuir", "mais" é diminuir mais; depois de um valor exato, é aumentar.
        OrbVerb.Again when last != null => last with { To = null, By = Step(last.Verb, last.By < 0 ? -asked.By : asked.By) },
        OrbVerb.Nudge when last != null && asked.To is { } to => last with { To = to, By = 0 },
        OrbVerb.Nudge when last != null && asked.Arg == Exactly => last with { To = null, By = asked.By },
        OrbVerb.Nudge when last != null => last with { To = null, By = Step(last.Verb, asked.By) },
        OrbVerb.Glide when Enum.TryParse<OrbVerb>(asked.Arg, out var verb) => new(verb, By: asked.By * GlideStep, Screen: asked.Screen),
        OrbVerb.Glide when last != null => last with { To = null, By = asked.By * GlideStep },
        OrbVerb.Again or OrbVerb.Nudge or OrbVerb.Glide => null,
        _ => asked
    };

    /// <summary>No <see cref="OrbCommand.Arg"/> de um Nudge: By já é a quantidade dita ("mais dez por cento"), e não um tamanho.</summary>
    internal const string Exactly = "exato";

    /// <summary>Quanto o ajuste contínuo anda a cada passo.</summary>
    internal const int GlideStep = 4;

    /// <summary>Minúsculas, sem acento nem pontuação e com um espaço entre as palavras.</summary>
    internal static string Plain(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (char c in text.Replace('İ', 'i').ToLowerInvariant().NormalizeAny(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c)) sb.Append(c);
            else if (sb.Length > 0 && sb[^1] != ' ') sb.Append(' ');
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// O nome como soa: Tiago e Thiago, Luís e Luiz, Mateus e Matheus dão o mesmo. Só para comparar; juntar nomes a mais aqui faz o
    /// Orb perguntar, nunca errar de pessoa.
    /// </summary>
    internal static string Sound(string name)
    {
        string s = Plain(name);
        foreach (var (from, to) in Sounds) s = System.Text.RegularExpressions.Regex.Replace(s, from, to);
        return s;
    }

    static readonly (string From, string To)[] Sounds =
    {
        ("chr", "cr"), ("ph", "f"), ("(?<![cln])h", ""), ("ck", "k"), ("ct(?=[aeiou])", "t"), ("qu(?=[ei])", "k"), (@"c(?=[aourl]|\b)", "k"),
        ("y", "i"), ("w", "v"), ("g(?=[ei])", "j"), ("z", "s"), (@"m\b", "n"), (@"([a-z])\1+", "$1")
    };

    /// <summary>Nome dado pelo usuário em forma falável; null se não sobra nada que se diga.</summary>
    internal static string? Speakable(string name)
    {
        var sb = new StringBuilder();
        foreach (char c in name)
            if (char.IsLetterOrDigit(c)) sb.Append(c);
            else if (sb.Length > 0 && sb[^1] != ' ') sb.Append(' ');
        string said = sb.ToString().Trim();
        return said.Length is >= 2 and <= 40 && said.Any(char.IsLetter) ? said.ToLowerInvariant() : null;
    }

    static readonly string[] Units = { "zero", "um", "dois", "três", "quatro", "cinco", "seis", "sete", "oito", "nove", "dez", "onze", "doze", "treze",
        "quatorze", "quinze", "dezesseis", "dezessete", "dezoito", "dezenove" };
    static readonly string[] Tens = { "", "", "vinte", "trinta", "quarenta", "cinquenta", "sessenta", "setenta", "oitenta", "noventa" };

    /// <summary>Número por extenso, de 0 a 199.</summary>
    internal static string Words(int n) => n switch
    {
        < 0 or > 199 => n.ToString(CultureInfo.InvariantCulture),
        < 20 => Units[n],
        < 100 => n % 10 == 0 ? Tens[n / 10] : Tens[n / 10] + " e " + Units[n % 10],
        100 => "cem",
        _ => "cento e " + Words(n - 100)
    };
}
