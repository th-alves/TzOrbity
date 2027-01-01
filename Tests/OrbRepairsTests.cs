using System.IO;
using NAudio.Wave;

namespace TzOrbity.Tests;

/// <summary>O que o pente fino de 30/12/2026 achou: surdez, microfone que não abre, a segunda escuta e a despedida.</summary>
static partial class Program
{
    sealed class LiveMic : IWaveIn
    {
        public WaveFormat WaveFormat { get; set; } = new(16000, 16, 1);
        public event EventHandler<WaveInEventArgs>? DataAvailable;
        public event EventHandler<StoppedEventArgs>? RecordingStopped;
        public bool Broken;
        public void StartRecording() { if (Broken) throw new InvalidOperationException("sem microfone"); }
        public void StopRecording() => RecordingStopped?.Invoke(this, new StoppedEventArgs());
        public void Dispose() { }
        public void Feed(int ms, float loudness)
        {
            for (; ms > 0; ms -= 40)
            {
                var bytes = new byte[40 * 32];
                for (int i = 0; i < bytes.Length; i += 2) BitConverter.TryWriteBytes(bytes.AsSpan(i), (short)(loudness * 32767));
                DataAvailable?.Invoke(this, new WaveInEventArgs(bytes, bytes.Length));
            }
        }
    }

    static bool Soon(Func<bool> done, int ms = 4000) => SpinWait.SpinUntil(done, ms);

    /// <summary>Sem "Escutar sempre", 15 minutos parado: o modelo sai da memória, e o atalho o traz de volta, com o microfone (de mentira) aberto nele.</summary>
    static void BackFromIdle(string folder, FakeModel model)
    {
        var s = Settings.Current;
        var before = (Settings.DataDir, Settings.Ephemeral, s.OrbAlways, s.OrbAloud, s.OrbOnline, On: s.IsOn("orb"));
        if (System.Windows.Application.Current == null) _ = new System.Windows.Application();
        static bool Until(Func<bool> done)
        {
            for (long end = Environment.TickCount64 + 6000; Environment.TickCount64 < end; Thread.Sleep(15))
            {
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                if (done()) return true;
            }
            return false;
        }
        int loads = 0, mics = 0;
        LocalEar.Source = () => { Interlocked.Increment(ref loads); return model; };
        var orb = new OrbService { Beyond = () => new FakeEar { On = false } };
        orb.Own.Device = () => { Interlocked.Increment(ref mics); return new LiveMic(); };
        try
        {
            Directory.CreateDirectory(folder);
            (Settings.DataDir, Settings.Ephemeral) = (folder, false);
            (s.OrbAlways, s.OrbAloud, s.OrbOnline, s.Modules["orb"]) = (false, false, false, true);
            orb.Start();
            orb.Talk();
            bool first = Until(() => orb.Attentive) && orb.Own.Ready && loads == 1;
            orb.Rest();
            bool idle = Until(() => !orb.Requested);
            orb.Unload();
            bool empty = !orb.Own.Ready;
            int opened = mics;
            orb.Talk();
            bool preparing = orb.Reply.Title == "Preparando";
            bool back = Until(() => orb.Attentive && mics > opened);
            Check("depois de 15 minutos parado, o atalho recarrega o ouvido e volta a ouvir", first && idle && empty && preparing && back && loads == 2 && orb.Own.Ready && orb.Unaided && !orb.Own.Failed,
                $"primeiro {first}, parou {idle}, vazio {empty}, preparando {preparing}, voltou {back}, cargas {loads}, microfones {mics}, {orb.Reply}");
        }
        finally
        {
            var end = orb.ShutdownAsync();
            Until(() => end.IsCompleted);
            (Settings.DataDir, Settings.Ephemeral, s.OrbAlways, s.OrbAloud, s.OrbOnline) = (before.DataDir, before.Ephemeral, before.OrbAlways, before.OrbAloud, before.OrbOnline);
            s.Modules["orb"] = before.On;
            LocalEar.Source = () => model;
        }
    }

    static void OrbRepairs()
    {
        Console.WriteLine("Orb: ouvido que não para, segunda escuta e despedida");
        var source = LocalEar.Source;
        var (ia, listens, limit, data) = (Settings.Current.OrbAi, Settings.Current.OrbAiListens, OrbService.BetterLimit, Settings.DataDir);
        string temporary = Path.Combine(Path.GetTempPath(), "tzorbity-ouvido-" + Guid.NewGuid().ToString("N"));
        try
        {
            // ---------- o ouvido ----------
            var model = new FakeModel { Said = new() { ("Volume em 20.", -1) } };
            LocalEar.Source = () => model;
            var mics = new List<LiveMic>();
            bool broken = false;
            var lost = new List<bool>();
            var ear = new LocalEar { Makes = _ => true, Lost = lost.Add };
            ear.Device = () => { var m = new LiveMic { Broken = broken }; lock (mics) mics.Add(m); return m; };
            ear.LoadAsync().GetAwaiter().GetResult();
            string? said = null;
            void Expect() { said = null; ear.Expect(() => { }, w => said = ear.HearAsync(w, default).GetAwaiter().GetResult(), 60_000); }
            LiveMic Mic() { lock (mics) return mics[^1]; }
            int fed = 0;
            model.Each = () => Interlocked.Increment(ref fed);
            void Feed(int ms, float loudness) { int before = Volatile.Read(ref fed); Mic().Feed(ms, loudness); Soon(() => Volatile.Read(ref fed) >= before + ms / 32 - 2, 2000); }

            ear.Run(true);
            Soon(() => mics.Count == 1); Thread.Sleep(60);
            Expect(); Feed(1000, .1f); Feed(1000, 0);
            Check("o som do microfone chega ao pedido", Soon(() => said == "Volume em 20."), said);

            bool trips = true;
            model.Each = () => { Interlocked.Increment(ref fed); if (trips) { trips = false; throw new InvalidOperationException("a conta falhou (de propósito)"); } };
            Feed(400, 0);
            Expect(); Feed(1000, .1f); Feed(1000, 0);
            Check("um erro no meio não deixa o Orb surdo", !trips && Soon(() => said == "Volume em 20."), said);

            // O erro acontece já com a pessoa falando: ela recebe uma resposta, e não um silêncio sem fim.
            int until = -1;
            model.Each = () => { if (Interlocked.Increment(ref fed) == Volatile.Read(ref until)) throw new InvalidOperationException("a conta falhou (de propósito, no pedido)"); };
            Feed(600, 0);
            Expect(); until = Volatile.Read(ref fed) + 20; Feed(1000, .1f);
            Check("erro no meio do pedido devolve texto vazio, para pedir de novo", Soon(() => said == ""), said);
            until = -1;

            // Fechado e reaberto: o resto da fila de antes não entra no som de agora.
            var old = Mic();
            ear.Run(false); ear.Run(true);
            Soon(() => mics.Count == 2); Thread.Sleep(60);
            int reads = model.Reads;
            Expect(); old.Feed(1200, .1f); old.Feed(900, 0); Thread.Sleep(200);
            Check("o som da abertura anterior do microfone é descartado", said == null && model.Reads == reads, said);
            Feed(1000, .1f); Feed(1000, 0);
            Check("e o de agora vale", Soon(() => said == "Volume em 20."), said);

            broken = true;
            ear.Run(false); lost.Clear(); ear.Run(true);
            var clip = ear.Expect(() => { }, _ => { }, 60_000);
            Check("microfone que não abre é percebido e avisado uma vez", Soon(() => lost.Count > 0) && ear.Down && clip.Failed && lost is [true], string.Join(",", lost));
            broken = false;
            ear.Run(false); ear.Run(true);
            Soon(() => mics.Count == 4); Thread.Sleep(60); Feed(100, 0);
            Check("reaberto, volta a valer", !ear.Down && !clip.Failed);
            ear.Unload();
            Check("descarregado, dá para carregar de novo", !ear.Ready && ear.LoadAsync().GetAwaiter().GetResult() && ear.Ready);
            ear.Unload();
            using (var hold = new ManualResetEventSlim())
            {
                LocalEar.Source = () => { hold.Wait(3000); return model; };
                var loading = ear.LoadAsync();
                ear.Unload(); hold.Set();
                Check("desligado durante a carga, o modelo não fica aberto", !loading.GetAwaiter().GetResult() && !ear.Ready);
            }
            // Desligado e religado durante a carga: a primeira termina por último e não pode levar a segunda junto.
            using (var hold = new ManualResetEventSlim())
            {
                FakeModel first = new(), second = new();
                int turn = 0;
                LocalEar.Source = () => { if (Interlocked.Increment(ref turn) > 1) return second; hold.Wait(4000); return first; };
                var slow = ear.LoadAsync();
                Soon(() => Volatile.Read(ref turn) == 1);
                ear.Unload();
                bool ready = ear.LoadAsync().GetAwaiter().GetResult();
                hold.Set();
                Check("desligar e ligar durante a carga não deixa o Orb surdo", ready && !slow.GetAwaiter().GetResult() && ear.Ready && first.Gone && !second.Gone, $"{ready} {ear.Ready} {first.Gone} {second.Gone}");
                ear.Unload();
            }
            LocalEar.Source = () => model;
            if (LocalEar.Here) BackFromIdle(temporary, model);

            // ---------- a segunda escuta ----------
            Directory.CreateDirectory(temporary);
            Settings.DataDir = temporary;
            Settings.Current.OrbAi = "";
            Settings.Current.OrbAiListens = false;
            var far = new FakeEar { On = false };
            var web = new FakeAi();
            var ai = new OrbAi(web);
            var orb = new OrbService { Ai = () => ai, Beyond = () => far };
            orb.Own.LoadAsync().GetAwaiter().GetResult();
            orb.Own.Makes = t => OrbService.Build().Understand(t) is { Count: > 0 } || OrbGrammar.Farewell(t);
            var done = new List<OrbCommand>();
            orb.Execute = c => { done.Add(c); return Task.FromResult(($"fiz {c.Verb}", "")); };
            var speech = new byte[44 + 32000];
            void Say(string local, bool unsure = false) { model.Said = new() { (local, -1) }; orb.AskAsync(null, speech, null, unsure).GetAwaiter().GetResult(); }
            void Fresh() { orb.Rest(); orb.Turn(); done.Clear(); far.Asked = 0; far.Said.Clear(); web.Asked.Clear(); web.Replies.Clear(); }

            Say("Capitão da França.");
            Check("sem permissão, o som não sai do PC", far.Asked == 0 && web.Asked.Count == 0 && done.Count == 0 && orb.Reply.Title == "Não entendi", orb.Reply.ToString());
            far.On = true;
            Fresh(); far.Said.Enqueue("Abaixa o volume para 20%."); Say("A baixa vou lume pra vim.");
            Check("com a fala livre ligada, o que o PC não entendeu é ouvido de novo", far.Asked == 1 && done is [{ Verb: OrbVerb.Volume, To: 20 }] && orb.Heard.StartsWith("Abaixa o volume"), $"{far.Asked} {string.Join(",", done)} {orb.Reply}");
            Fresh(); Say("Pausa a música.");
            Check("o que ele entendeu não sai do PC", far.Asked == 0 && done is [{ Verb: OrbVerb.Pause }], $"{far.Asked} {string.Join(",", done)}");
            Fresh(); Say("A gente precisa sair logo.", unsure: true);
            Check("dito sem o chamado, nunca sai", far.Asked == 0 && done.Count == 0, $"{far.Asked}");
            Fresh(); Say("Fecha o nível.");
            Check("fechar programa é assunto só do PC", far.Asked == 0 && done.Count == 0, $"{far.Asked} {orb.Reply}");
            Fresh(); far.Down = true; Say("Capitão da França.");
            Check("sem internet, segue com o que ouviu", far.Asked == 1 && orb.Reply.Title == "Não entendi" && orb.Reply.Text.Contains("Capitão"), orb.Reply.ToString());
            far.Down = false;
            Fresh(); far.Said.Enqueue(""); Say("Capitão da França.");
            Check("se a segunda escuta volta vazia, também", orb.Reply.Text.Contains("Capitão"), orb.Reply.ToString());
            Fresh(); far.Said.Enqueue("Já estou chegando aí."); orb.Fixture(new OrbPending("Bia", "", Array.Empty<string>(), false)); Say("Já tô xegano.");
            Check("mensagem ditada é ouvida de novo", far.Asked == 1 && orb.Turns.Any(t => t.You.Contains("chegando")), $"{far.Asked} {orb.Turns[^1].You}");
            far.On = false;

            Settings.Current.OrbAi = "groq"; ai.SetKey("chave-de-teste");
            Fresh(); web.Says("Pode ser."); Say("Capitão da França.");
            Check("com a IA ligada mas sem deixá-la ouvir, vai só o texto", web.Asked.Count == 1 && web.Asked[0].Url.EndsWith("/chat/completions") && !web.Asked[0].Body.Contains("RIFF"), string.Join(" ", web.Asked.Select(a => a.Url)));
            Settings.Current.OrbAiListens = true;
            Fresh(); web.Replies.Enqueue((200, "{\"text\":\"Qual é a capital da França?\"}")); web.Says("Paris."); Say("Capitão da França.");
            Check("deixando, ela ouve e depois responde ao que foi dito", web.Asked.Count == 2 && web.Asked[0].Url.EndsWith("/audio/transcriptions") && orb.Reply.Text == "Paris." && orb.Heard == "Qual é a capital da França?", $"{string.Join(" ", web.Asked.Select(a => a.Url))} {orb.Reply}");
            Settings.Current.OrbAi = ""; Settings.Current.OrbAiListens = false;

            // ---------- a despedida ----------
            Fresh(); Say("Valeu, era isso.");
            Check("\"valeu, era isso\" encerra a conversa com educação", done.Count == 0 && orb.Reply.Title == "Por nada!" && !orb.Attentive, orb.Reply.ToString());
            Fresh(); Say("Tchau, Orb.");
            Check("tchau também", orb.Reply.Title == "Até mais!", orb.Reply.ToString());
            Fresh(); Say("Obrigado.", unsure: true);
            Check("sem o chamado, só sai de cena", orb.Reply.Title == "" && !orb.Awake, orb.Reply.ToString());
            Check("só vale se a frase inteira é despedida", new[] { "Obrigado!", "muito obrigada", "valeu, Orb", "falou", "até mais", "era só isso, obrigado" }.All(OrbGrammar.Farewell)
                && !new[] { "obrigado pela carona", "ele falou", "boa noite", "tá bom", "falou com a Maria", "valeu a pena", "", "era", "isso", "abre o até logo" }.Any(OrbGrammar.Farewell),
                string.Join("; ", new[] { "obrigado pela carona", "ele falou", "boa noite", "tá bom", "falou com a Maria", "valeu a pena", "", "era", "isso", "abre o até logo" }.Where(OrbGrammar.Farewell)));

            // ---------- na tela enquanto fala ----------
            Fresh(); orb.FixtureAttentive(); orb.OnDraft("abre o");
            Check("antes de a pessoa falar, não há o que mostrar", orb.Draft == "");
            for (int i = 0; i < 20; i++) orb.EarAsync(.9, 50).GetAwaiter().GetResult();
            orb.OnDraft("abaixa o volume para");
            Check("o que já foi entendido aparece enquanto ela fala", orb.Speaking && orb.Draft == "abaixa o volume para", orb.Draft);
            orb.Rest();
            Check("e some depois", orb.Draft == "");
            // Uma porta batendo: o medidor sobe, mas o ouvido próprio não ouviu voz.
            orb.Fixture("pedido", "Pronto", ""); orb.FixtureAttentive();
            for (int i = 0; i < 40; i++) orb.EarAsync(.9, 50).GetAwaiter().GetResult();
            Check("com o ouvido próprio, barulho no medidor não é a pessoa falando", orb.Attentive && !orb.Speaking);
            orb.Rest();
            orb.ShutdownAsync().GetAwaiter().GetResult();

            // ---------- frases ----------
            var g = new OrbGrammar(["media"], []);
            string Does(string text) => g.Understand(text) is { } all ? string.Join(",", all.Select(Short)) : "-";
            var want = new[] { ("abaixa o som, tá muito alto", "Volume-15"), ("tá muito alto, abaixa o som", "Volume-15"), ("volume menos 20", "Volume-20"), ("volume mais 20", "Volume+20"), ("volume -20", "Volume-20"), ("volume 20", "Volume=20"), ("brilho menos 10", "Brightness-10"),
                ("aumenta o volume menos 20", "-"), ("aumenta mais 10 o volume", "Volume+10"), ("abaixa o volume, né", "Volume-15"), ("abaixa o volume e o brilho", "Volume-15,Brightness-20") };
            Check("o ajuste não é dobrado, nem vira o contrário do que foi dito", want.All(w => Does(w.Item1) == w.Item2), string.Join("; ", want.Where(w => Does(w.Item1) != w.Item2).Select(w => $"{w.Item1} = {Does(w.Item1)}")));
            Check("resposta comprida sem espaço não derruba a voz", OrbSpeech.Spoken("Orb", new string('a', 300), true).Length is > 100 and <= 241 && OrbSpeech.Spoken("Orb", string.Concat(Enumerable.Repeat("😀", 200)), true) is not null);
            Check("PC no plural é lido certo", OrbSpeech.Spoken("Orb", "Os PCs e o PC.", true) == "Os computadores e o computador.", OrbSpeech.Spoken("Orb", "Os PCs e o PC.", true));
            Check("resposta torta da IA não vira erro", new[] { "[]", "{\"choices\":[\"x\"]}", "{\"choices\":[{\"message\":null}]}", "{\"choices\":[{\"message\":{\"tool_calls\":[\"x\",{\"function\":1}]}}]}" }.All(j => OrbBrain.Read(j, new Dictionary<string, string>()) is { Text: "", Commands.Count: 0 }));
        }
        finally
        {
            LocalEar.Source = source;
            (Settings.Current.OrbAi, Settings.Current.OrbAiListens, OrbService.BetterLimit, Settings.DataDir) = (ia, listens, limit, data);
            if (Directory.Exists(temporary)) Directory.Delete(temporary, true);
        }
    }
}
