namespace TzOrbity.Tests;

/// <summary>O ouvido próprio do Orb: quando começa e termina uma fala, o chamado e o pedido, com um modelo de mentira.</summary>
static partial class Program
{
    /// <summary>O som diz o que é: o volume de cada trecho é a voz, e a altura marca o chamado.</summary>
    sealed class FakeModel : SpeechModel
    {
        public double Score = -40;
        public int CallEnd = 900, Calls, Reads, Asked;
        public bool Anywhere;
        public List<(string, double)> Said = new() { ("", 0) };
        public SpeechHints? Hints;
        public float[] Heard = [];
        public Action? Each;
        public override float Voice(ReadOnlySpan<float> pcm) { Each?.Invoke(); return Loud(pcm); }
        static float Loud(ReadOnlySpan<float> pcm) => Math.Abs(pcm[0]) > .001f ? .9f : .05f;
        public override (double Score, int EndMs) Call(ReadOnlySpan<float> pcm, bool anywhere = false) { Calls++; Asked = pcm.Length / 16; Anywhere = anywhere; return (Score, CallEnd); }
        public override IReadOnlyList<(string Text, double Log)> Read(ReadOnlySpan<float> pcm, SpeechHints? hints) { Reads++; Hints = hints; Heard = pcm.ToArray(); return Said; }
        public (string Text, double Gap)? Like;
        public (string Text, double Gap)[]? Ranks;
        public override IReadOnlyList<(string Text, double Gap)> Ranked(SpeechList list) => Ranks != null ? Ranks : Like is { } like ? [like] : [];
        public bool Gone;
        public override void Dispose() => Gone = true;
    }

    static void LocalEarTests()
    {
        Console.WriteLine("Orb: ouvido próprio");
        var cut = new SpeechCut();
        cut.Push(.9f);
        bool lone = cut.Open;
        cut.Push(.1f); cut.Push(.9f);
        bool begun = cut.Push(.9f);
        for (int i = 0; i < 10; i++) cut.Push(.4f);
        int voiced = cut.Voiced;
        for (int i = 0; i < 5; i++) cut.Push(.1f);
        Check("um estalo não abre a fala, e a voz que enfraquece não a fecha", !lone && begun && voiced == 12 * SpeechCut.Step && cut.Quiet == 5 * SpeechCut.Step, $"{lone} {begun} {voiced} {cut.Quiet}");

        cut = new SpeechCut();
        for (int i = 0; i < 40; i++) cut.Push(.9f, .02f);           // a TV
        bool jumped = false;
        for (int i = 0; i < 40; i++) { cut.Push(.9f, .1f); jumped |= cut.Nearby; }
        int near = cut.Quiet;
        for (int i = 0; i < 25; i++) cut.Push(.9f, .02f);
        Check("a pessoa fala por cima da TV, e a TV que continua conta como silêncio", jumped && near == 0 && cut.Quiet >= 600, $"{jumped} {near} {cut.Quiet}");
        cut = new SpeechCut();
        jumped = false;
        for (int i = 0; i < 60; i++) { cut.Push(.9f, i % 6 < 4 ? .1f : .03f); jumped |= cut.Nearby; }
        var after = new SpeechCut();
        for (int i = 0; i < 12; i++) after.Push(.9f, .2f);          // "Orb!", e o pedido mais baixo
        after.Relevel();
        for (int i = 0; i < 8; i++) after.Push(.1f, .002f);
        bool leapt = false;
        int calm = 0;
        for (int i = 0; i < 40; i++) { after.Push(.9f, i < 20 ? .05f : .03f); leapt |= after.Nearby; calm = Math.Max(calm, after.Quiet); }
        Check("depois do chamado forte, o pedido mais baixo não conta como silêncio", !leapt && calm == 0, $"{leapt} {calm}");
        Check("as sílabas fracas da mesma voz não encerram nem recomeçam a fala", !jumped && cut.Quiet == 0, $"{jumped} {cut.Quiet}");

        var hints = new SpeechHints(new[] { "bota", "brilho" });
        double Total(params string[] pieces) { string word = ""; double sum = 0; foreach (string p in pieces) { (word, double b) = hints.Step(word, p); sum += b; } return sum + hints.End(word); }
        Check("palavra de pedido ganha o empurrão, inteira e uma vez só", Math.Abs(Total("▁bo", "ta") - SpeechHints.Worth) < 1e-9 && Math.Abs(Total("▁Bo", "ta", "▁bri", "lho", ".") - 2 * SpeechHints.Worth) < 1e-9 && Math.Abs(Total("▁bo", "lo")) < 1e-9 && Math.Abs(Total("▁vol", "ta")) < 1e-9,
            $"{Total("▁bo", "ta")} {Total("▁bo", "lo")}");

        var tone = Enumerable.Range(0, 16000).Select(i => (float)Math.Sin(2 * Math.PI * 1000 * i / 16000) * .3f).ToArray();
        var bands = SpeechBands.Of(tone, out int frames);
        int loud = Enumerable.Range(0, SpeechBands.Bands).MaxBy(b => bands[50 * SpeechBands.Bands + b]);
        Check("um tom de 1 kHz cai na faixa dele, em quadros de 10 ms", frames == 100 && loud is 27 or 28 or 29, $"{frames} quadros, faixa {loud}");

        var source = LocalEar.Source;
        var model = new FakeModel();
        LocalEar.Source = () => model;
        try
        {
            var g = new OrbGrammar(new[] { "media" }, [], [], [], []);
            var ear = new LocalEar { Makes = t => g.Understand(t) is { Count: > 0 } };
            Check("sem o modelo, não está pronto", !ear.Ready);
            ear.LoadAsync().GetAwaiter().GetResult();
            Check("com ele, está, e não depende da internet", ear.Ready && !Settings.Current.OrbOnline);
            var scores = new List<double>();
            ear.Scored = (s, _) => scores.Add(s);
            void Sound(int ms, float loudness = 0) => ear.Push(Enumerable.Repeat(loudness, ms * 16).ToArray());
            string? said = null;
            bool started = false;
            IClip Expect(int longest = 60_000) { (said, started) = (null, false); return ear.Expect(() => started = true, w => said = ear.HearAsync(w, default).GetAwaiter().GetResult(), longest); }

            Sound(3000);
            Check("em silêncio, não faz conta nenhuma", model.Calls == 0 && model.Reads == 0);
            Sound(900, .1f); Sound(1500);
            Check("uma fala é conferida uma vez, na pausa, e o texto dela nunca é lido", scores is [-40] && model.Reads == 0, $"{scores.Count} {model.Reads}");
            scores.Clear(); Sound(6000, .1f); Sound(1500);
            Check("de uma conversa sem pausa só o começo é conferido", scores.Count is >= 1 and <= 3 && model.Reads == 0 && model.Asked <= 2600, $"{scores.Count}, {model.Asked} ms");

            // O que pode ser um chamado, e com que nota.
            var refused = new List<bool>();
            ear.Refused = (_, playing) => refused.Add(playing);
            int Calls(double score, bool playing, int before = 0)
            {
                Sound(1500); int calls = ear.Calls; refused.Clear(); ear.Playing = () => playing;
                Sound(before, .1f); model.Score = score; Sound(900, .1f); Sound(1500);
                model.Score = -40; ear.Playing = () => false;
                return ear.Calls - calls;
            }
            Check("chamado curto e duvidoso ainda vale", Calls(-3.8, false) == 1);
            Check("no meio de uma fala corrida, nem o chamado mais claro", Calls(3, false, 4000) == 0);
            Sound(1500); model.Score = -40; Sound(3500, .1f); Sound(900); model.Score = 1; int then = ear.Calls; Sound(500, .1f); Sound(400);
            Check("depois de uma pausa, vale de novo", ear.Calls == then + 1);
            model.Score = -40; Sound(1500); Sound(4000, .02f); model.Score = 1; then = ear.Calls; Sound(500, .3f); Sound(400, .02f); Sound(1500);
            Check("e quem fala bem mais alto que a TV também começa uma fala", ear.Calls == then + 1);
            Check("com som saindo do PC, o duvidoso não vale, e fica anotado", Calls(-3, true) == 0 && refused.Count > 0 && !refused.Contains(false), string.Join(",", refused));
            Check("mas o chamado claro vale com o vídeo tocando", Calls(-1, true) == 1);
            Check("chamado fraco sozinho não vale; repetido em outra fala, vale", Calls(-6, false) == 0 && Calls(-6, false) == 1);
            Check("e, com o vídeo tocando, nem repetido", Calls(-6, true) == 0 && Calls(-6, true) == 0);
            Check("\"obrigado\" (-7) nem repetido", Calls(-7, false) == 0 && Calls(-7, false) == 0);
            ear.Refused = null;
            scores.Clear();

            // O pedido depois do chamado.
            model.Said = new() { ("Abaixa o volume.", -1) };
            Expect(); Sound(500);
            bool early = started;
            Sound(1200, .1f); Sound(700);
            Check("pedido que faz sentido termina numa pausa curta", !early && started && said == "Abaixa o volume." && model.Hints == null, $"{started} {said}");
            Sound(1500);
            model.Said = new() { ("Eu queria que você", -1) };
            Expect(); Sound(1000, .1f); Sound(900);
            bool waits = said == null;
            ear.Patience = g.Patience;
            Sound(800, .1f);
            model.Said = new() { ("Eu queria que você abaixasse a voz", -1) };
            Sound(1700);
            Check("quem para no meio da frase não é cortado", waits && said == "Eu queria que você abaixasse a voz", $"{waits} {said}");
            Sound(1500);

            model.Said = new() { ("Causa a música.", -1), ("Pausa a música.", -3.5), ("Pula a música.", -9) };
            Expect(); Sound(1000, .1f); Sound(1700);
            Check("entre duas leituras quase iguais, fica a que é um pedido", said == "Pausa a música.", said ?? "");
            Sound(1500);
            model.Said = new() { ("Ela disse que sim.", -1), ("Pausa a música.", -8) };
            Expect(); Sound(1000, .1f); Sound(1700);
            Check("mas nunca troca o que foi dito com clareza", said == "Ela disse que sim.", said ?? "");
            Sound(1500);
            model.Said = new() { ("Abaixa o volume para", -1) };
            Expect(); Sound(1000, .1f); Sound(1900);
            bool holds = said == null;
            model.Said = new() { ("Abaixa o volume para 20.", -1) };
            Sound(500, .1f); Sound(700);
            Check("pausa antes do número: espera, e faz o pedido inteiro", holds && said == "Abaixa o volume para 20.", $"{holds} {said}");
            Sound(1500);
            int reads = model.Reads;
            model.Said = new() { ("Aumenta o volume.", -1) };
            Expect(); Sound(1000, .1f); Sound(800);
            holds = said == null; Sound(500);
            Check("sem número, espera só mais um instante, sem ler outra vez", holds && said == "Aumenta o volume." && model.Reads == reads + 1, $"{holds} {said} {model.Reads - reads}");
            Sound(1500);
            // O Orb fala, e o ouvido é destapado no meio de um bloco: o que já entrou é a voz dele.
            model.Said = new() { ("Volume em 20.", -1) };
            Expect();
            ear.Cover();
            Sound(1200, .1f); Sound(100);
            bool deaf = said == null && !started;
            int blocks = 0;
            model.Each = () => { if (++blocks == 3) ear.Uncover(); };
            Sound(1000);
            model.Each = null;
            Sound(1500);
            Check("destapado no meio de um bloco, o Orb não obedece à própria voz", deaf && said == null && !started, $"{deaf} {said} {started}");
            Sound(1000, .1f); Sound(700);
            Check("e o pedido seguinte da pessoa é ouvido", said == "Volume em 20.", said ?? "");
            Sound(1500);
            Expect();
            ear.Cover(); Sound(300, .1f);
            long before = Environment.TickCount64 - 1000;
            ear.Uncover();
            ear.Push(Enumerable.Repeat(.1f, 1200 * 16).ToArray(), before); ear.Push(new float[700 * 16], before);
            deaf = said == null && !started;
            Sound(1000, .1f); Sound(700);
            Check("com o PC ocupado, a voz dele que ficou atrasada na fila também não vale", deaf && said == "Volume em 20." && model.Heard.Length < 1900 * 16, $"{deaf} {said} {model.Heard.Length / 16}");
            Sound(1500);
            // O próximo pedido começou antes de alguém esperar por ele.
            model.Said = new() { ("Pausa a música.", -1) };
            Sound(600, .1f);
            (said, started) = (null, false);
            ear.Expect(() => started = true, w => said = ear.HearAsync(w, default).GetAwaiter().GetResult(), 60_000, true);
            Sound(600, .1f); Sound(700);
            Check("pedido emendado antes de a resposta sair chega inteiro", started && said == "Pausa a música." && model.Heard.Length >= 1200 * 16, $"{said} {model.Heard.Length / 16}");
            Sound(1500);
            var wait = new (string Text, int Ms)[] { ("Volume em 20.", 550), ("Abaixa o volume para vinte por cento", 550), ("Aumenta o volume em 10", 550), ("Aumenta o volume", 1100), ("Abaixa o brilho para", 2600), ("Diminui o", 2600), ("Abre a", 2600), ("Próxima música", 550), ("sim", 550), ("Eu queria que você", 1500) };
            Check("quanto esperar depende do que já foi dito", wait.All(w => g.Patience(w.Text) == w.Ms), string.Join(" ", wait.Where(w => g.Patience(w.Text) != w.Ms).Select(w => $"{w.Text}={g.Patience(w.Text)}")));
            Check("programa que não está no PC é dito pelo nome", OrbSense.Missing("Abre o bloco de notas.") == "bloco de notas" && OrbSense.Missing("Abaixa o volume") == null && OrbSense.Missing("Abre a janela que está calor aqui dentro hoje") == null);
            var pc = new OrbGrammar(["media"], [], ["AutoCAD 2027 - English", "AutoCAD Architecture 2027 - English", "Reset AutoCAD Settings to Default", "SketchUp 2026", "Opera GX Browser", "Control Panel", "Control Center", "OneDrive", "Git Bash", "Git GUI"], [], []);
            string Opens(string said) => pc.Understand(said) is [{ Verb: OrbVerb.App or OrbVerb.Browse } c] ? c.Arg : "";
            var opens = new[] { ("Abre o AutoCAD.", "AutoCAD 2027 - English"), ("Abre o autocadinho", "AutoCAD 2027 - English"), ("Abre o Sketchup", "SketchUp 2026"), ("Abre o ópera", "Opera GX Browser"), ("Abre o painel de controle", "Control Panel"),
                ("Abre o andrive", "OneDrive"), ("Abre o YouTube", "youtube"), ("Abre o git", ""), ("Abre o portão da garagem", ""), ("Abre a geladeira", ""), ("Vai pro control", ""), ("Liga o one drives", "") };
            Check("fechar não adivinha: porta, conta, boca e nome só parecido não fecham nada", new[] { "Fecha a porta", "Fecha a boca", "Fecha a loja", "Fecha a janela", "Fecha a conta", "Fecha o autocadinho", "Fecha o andrives", "Sai daqui", "Sai da frente", "Fecha a janela do quarto", "Não fecha o Opera" }.All(s => pc.Understand(s) == null),
                string.Join(" ", new[] { "Fecha a porta", "Fecha a boca", "Fecha a conta", "Fecha o autocadinho", "Fecha o andrives", "Sai daqui", "Sai da frente", "Fecha a janela do quarto", "Não fecha o Opera" }.Where(s => pc.Understand(s) != null)));
            Check("o ouvido sabe quando a frase manda fechar, e o quê", pc.Quits("fecha o ópera") == "Opera GX Browser" && pc.Quits("fecha o aplicativo") == "" && pc.Quits("abre o ópera") == null);
            Check("\"não, quinze minutos\" corrige o timer", OrbSense.Amended("Não, 15 minutos.") == "timer de 15 minutos" && OrbSense.Amended("Eu disse quinze") == "timer de quinze minutos" && OrbSense.Amended("Não, vinte e cinco minutos") == "timer de vinte e cinco minutos" && OrbSense.Amended("abre o ópera") == null && OrbSense.Amended("não quero isso") == null,
                $"{OrbSense.Amended("Não, 15 minutos.")} | {OrbSense.Amended("Eu disse quinze")} | {OrbSense.Amended("Não, vinte e cinco minutos")} | {OrbSense.Amended("abre o ópera")}");
            Check("nome só parecido serve para perguntar", pc.Ending("Fecha o autocado.")?.Arg.StartsWith("AutoCAD") == true && new[] { "Fecha a porta", "Fecha a janela", "Fecha o portão", "Fecha a geladeira", "Fecha a planilha", "Fecha o contrato" }.All(s => pc.Ending(s) == null), string.Join(" ", new[] { "Fecha o autocado.", "Fecha a porta", "Fecha a janela", "Fecha o portão", "Fecha a geladeira", "Fecha a planilha", "Fecha o contrato" }.Select(s => $"{s}={pc.Ending(s)?.Arg}")));
            var chrome = new InstalledApp("Google Chrome", "Chrome");
            AppWindows.Shown Window(string id, string file, string about) => new(1, "x", id, file, about, false);
            Check("a janela é achada pelo identificador, pelo arquivo ou pelo nome do programa, e um site instalado não é o navegador",
                AppWindows.Belongs(Window("Chrome", @"C:\g\chrome.exe", "Google Chrome"), chrome) && AppWindows.Belongs(Window("Chrome.Profile1", "", ""), chrome) && !AppWindows.Belongs(Window("Chrome._crx_abc", @"C:\g\chrome.exe", "Google Chrome"), chrome) && AppWindows.Belongs(Window("", @"C:\Windows\explorer.exe", "Windows Explorer"), new("File Explorer", "Microsoft.Windows.Explorer")) && !AppWindows.Belongs(Window("Chrome._crx_abc", @"C:\g\chrome.exe", "Google Chrome"), new("Meet", "Meet"))
                && !AppWindows.Belongs(Window("MSEdge", @"C:\e\msedge.exe", "Microsoft Edge"), chrome) && AppWindows.Belongs(Window("", @"C:\a\acad.exe", "AutoCAD Application"), new("AutoCAD 2027 - English", "Microsoft.AutoGenerated.{1}"))
                && AppWindows.Belongs(Window("", @"D:\s\SketchUp.exe", ""), new("SketchUp 2026", @"{6D80}\SketchUp\SketchUp.exe")));
            Check("o programa abre pelo nome que as pessoas dizem", opens.All(o => Opens(o.Item1) == o.Item2), string.Join(" ", opens.Where(o => Opens(o.Item1) != o.Item2).Select(o => $"{o.Item1}={Opens(o.Item1)}")));
            var list = new SpeechList(["Som no máximo", "som no mínimo", "volume em 20%"]);
            int end = list.Step(list.Step(list.Step(0, " som"), " no"), " maximo");
            Check("a lista de pedidos anda por letras, sem acento", list.End(end) == "Som no máximo" && list.Step(0, " sou") == -1 && list.End(list.Step(0, "volume em 20%")) == "volume em 20%" && SpeechList.Spell("▁Máximo,") == " maximo");
            ear.Know(["volume"], ["som no máximo"]);
            model.Said = new() { ("Timer de 11 minutos.", -1) }; model.Ranks = [("Timer de 11 minutos.", 0), ("Timer de 15 minutos.", -1.5)];
            Expect(); Sound(1000, .1f); Sound(1700);
            Check("onze quase empatado com quinze: vale o redondo", said == "Timer de 15 minutos.", said ?? "");
            Sound(1500); model.Ranks = [("Timer de 11 minutos.", 0), ("Timer de 15 minutos.", -8)];
            Expect(); Sound(1000, .1f); Sound(1700);
            Check("onze dito com clareza continua onze", said == "Timer de 11 minutos.", said ?? "");
            ear.Least = _ => double.PositiveInfinity; model.Said = new() { ("Fecha o jato.", -1) }; model.Ranks = [("fecha o chatgpt", -1)];
            Sound(1500); Expect(); Sound(1000, .1f); Sound(1700);
            Check("pedido que exige certeza vira pergunta mesmo parecido", said == "Fecha o jato." && ear.Guess == "fecha o chatgpt", $"{said} {ear.Guess}");
            ear.Least = _ => -6; model.Ranks = [("fecha o chatgpt", -5)];
            Sound(1500); Expect(); Sound(1000, .1f); Sound(1700);
            Check("e, com o programa aberto, basta um som parecido", said == "fecha o chatgpt", said ?? "");
            ear.Shuts = s => s.StartsWith("fecha"); model.Ranks = [("fecha o chatgpt", -1)];
            void Follow() { (said, started) = (null, false); ear.Expect(() => started = true, w => said = ear.HearAsync(w, default).GetAwaiter().GetResult(), 60_000, true); Sound(1000, .1f); Sound(1700); }
            Sound(1500); Follow();
            Check("sem o chamado, fechar programa aberto vira pergunta, nunca ação", said == "Fecha o jato." && ear.Guess == "fecha o chatgpt", $"{said} {ear.Guess}");
            ear.Least = _ => double.PositiveInfinity; Sound(1500); Follow();
            Check("e, com o programa fechado, nem pergunta", said == "Fecha o jato." && ear.Guess == null, $"{said} {ear.Guess}");
            ear.Shuts = _ => false; ear.Least = _ => LocalEar.IsSame;
            // Entre os programas abertos.
            var ways = OrbGrammar.Closing(["NVIDIA App", "Google Chrome", "Opera GX Browser"]);
            Check("o nome como sai em português e o apelido valem; o que serve a dois programas, não", ways["fecha o enividia"] == "NVIDIA App" && ways["fechar o google"] == "Google Chrome" && ways["fecha o opera"] == "Opera GX Browser"
                && !ways.ContainsKey("fecha o navegador") && !ways.ContainsKey("google") && OrbGrammar.Closing(["Google Chrome"], true)["o google"] == "Google Chrome");
            ear.Closing = _ => new Dictionary<string, string> { ["fecha o enividia"] = "fecha o nvidia", ["fecha o crome"] = "fecha o chrome" };
            model.Said = new() { ("Fecha a nível.", -1) }; model.Ranks = [("fecha o enividia", -5), ("fecha o crome", -9)];
            Sound(1500); Expect(); Sound(1000, .1f); Sound(1700);
            Check("nome mal lido, com o som de um programa aberto: fecha esse", said == "fecha o nvidia", said ?? "");
            Sound(1500); Follow();
            Check("sem o chamado, o mesmo som vira pergunta", said == "Fecha a nível." && ear.Guess == "fecha o nvidia", $"{said} {ear.Guess}");
            model.Ranks = [("fecha o enividia", -2), ("fecha o crome", -9)]; Sound(1500); Follow();
            Check("e, bem claro, fecha", said == "fecha o nvidia", said ?? "");
            model.Ranks = [("fecha o enividia", -4), ("fecha o crome", -5)]; Sound(1500); Expect(); Sound(1000, .1f); Sound(1700);
            Check("entre dois parecidos, pergunta", said == "Fecha a nível." && ear.Guess == "fecha o nvidia", $"{said} {ear.Guess}");
            model.Ranks = [("fecha o enividia", -14)]; Sound(1500); Expect(); Sound(1000, .1f); Sound(1700);
            Check("longe de todos, nem palpite", said == "Fecha a nível." && ear.Guess == null, $"{said} {ear.Guess}");
            (string? Said, string? Guess) Hear(string read, double gap, bool choosing = false) { model.Said = new() { (read, -1) }; model.Ranks = [("fecha o enividia", gap)]; ear.Choosing = choosing; Sound(1500); Expect(); Sound(1000, .1f); Sound(1700); ear.Choosing = false; return (said, ear.Guess); }
            Check("quem não disse fecha nunca fecha direto: pergunta", Hear("Deixa no vídeo.", -5) is { Said: "Deixa no vídeo.", Guess: not null }, $"{said} {ear.Guess}");
            Check("coisa da casa não fecha programa, por mais parecida", Hear("Fecha o zíper.", -5) is { Said: "Fecha o zíper." } && Hear("Fecha o zíper.", -1) is { Said: "Fecha o zíper." }, $"{said} {ear.Guess}");
            Check("na pergunta de qual programa, nome parecido confirma antes, e claro fecha", Hear("Em vídeo.", -5, true) == ("Em vídeo.", "fecha o nvidia") && Hear("Em vídeo.", -2, true).Said == "fecha o nvidia", $"{said} {ear.Guess}");
            ear.Closing = _ => new Dictionary<string, string>();
            Sound(1500); model.Ranks = null;
            model.Said = new() { ("Sou no máximo.", -1) }; model.Like = ("som no máximo", -2);
            Expect(); Sound(1000, .1f); Sound(1700);
            Check("lido errado, mas com o som de um pedido: vale o pedido", said == "som no máximo" && ear.Guess == null, $"{said} {ear.Guess}");
            Sound(1500); model.Like = ("som no máximo", -6);
            Expect(); Sound(1000, .1f); Sound(1700);
            Check("só parecido: guarda para perguntar", said == "Sou no máximo." && ear.Guess == "som no máximo", $"{said} {ear.Guess}");
            Sound(1500); model.Like = ("som no máximo", -9);
            Expect(); Sound(1000, .1f); Sound(1700);
            Check("longe de qualquer pedido: é só conversa", said == "Sou no máximo." && ear.Guess == null, $"{said} {ear.Guess}");
            Sound(1500); model.Like = ("som no máximo", -1);
            (said, started) = (null, false);
            ear.Expect(() => started = true, w => said = ear.HearAsync(w, default).GetAwaiter().GetResult(), 60_000, true); Sound(1000, .1f); Sound(1700);
            Check("sem o chamado, nunca procura o pedido mais parecido", said == "Sou no máximo." && ear.Guess == null, $"{said} {ear.Guess}");
            Sound(1500); model.Like = null;
            Check("a segunda passada não leva mensagem, confirmação nem despedida", g.Spelled().Any() && g.Spelled().All(s => g.Understand(s) is { Count: > 0 } all && all.All(c => c.Verb is not (OrbVerb.Message or OrbVerb.Yes or OrbVerb.Dismiss or OrbVerb.Cancel or OrbVerb.Wake))),
                string.Join("; ", g.Spelled().Where(s => g.Understand(s) is not { Count: > 0 }).Take(5)));
            Check("valor perdido na leitura não vira um ajuste qualquer", g.Understand("Aumentar o brilho para ser") == null && g.Understand("Aumenta o volume até uma cinco") == null && g.Understand("Aumenta o volume pra mim") is [{ By: > 0 }] && g.Understand("Sobre o brilho para 40") is [{ To: 40 }]);
            ear.Know(["volume"]); ear.Dictating = true;
            model.Said = new() { ("Causa a música.", -1), ("Pausa a música.", -2) };
            Expect(); Sound(1000, .1f); Sound(1700);
            Check("mensagem ditada fica como foi dita", said == "Causa a música." && model.Hints == null, said ?? "");
            ear.Dictating = false;
            Sound(1500);
            var left = Expect(); left.Stop(); Sound(1000, .1f); Sound(1700);
            Check("pedido largado não chega", said == null && !started);

            // Chamado e pedido na mesma fala.
            Expect(); model.Score = 3; model.Said = new() { ("", -1) };
            Sound(800, .1f); Sound(1700);
            Check("chamar de novo no lugar do pedido volta como chamado", said == "e aí orb", said ?? "");
            model.Said = new() { ("Abaixa o volume.", -1) };
            Sound(1500); Expect(); Sound(2400, .1f); Sound(1700);
            Check("o chamado repetido sai da frente do pedido", said == "Abaixa o volume." && model.Heard.Length < 2400 * 16, $"{said} {model.Heard.Length / 16}");
            ear.Unload();
            Check("fechado, volta a não estar pronto", !ear.Ready);
        }
        finally { LocalEar.Source = source; }
    }
}
