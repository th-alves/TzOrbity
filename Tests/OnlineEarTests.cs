using System.IO;

namespace TzOrbity.Tests;

/// <summary>A fala em texto pela internet: o aceite, as falhas e o caminho até a ação, com um ouvido de mentira.</summary>
static partial class Program
{
    sealed class FakeEar : OnlineEar
    {
        public bool On = true, Down;
        public readonly Queue<string> Said = new();
        public int Asked;
        public override bool Ready => On;
        public override void Warm() { }
        public override Task<string> HearAsync(byte[] wav, CancellationToken token)
        {
            Asked++;
            return Down ? Task.FromException<string>(new OrbAiException(null, Why(true))) : Task.FromResult(Said.Dequeue());
        }
    }

    /// <summary>O ouvido de verdade, com a primeira conexão caindo porque a pessoa desligou a fala livre.</summary>
    sealed class RevokedEar : OnlineEar
    {
        public bool On = true;
        public int Sent;
        public override bool Ready => On;
        internal override Task<(string Text, string Error)> OnceAsync(byte[] wav, CancellationToken token)
        {
            Sent++; On = false;
            return Task.FromResult(("", "network"));
        }
    }

    static void OnlineEarTests()
    {
        Console.WriteLine("Orb: a fala em texto pela internet");
        Check("vem desligada, e sem o aceite não ouve", !new AppSettings().OrbOnline && !new OnlineEar().Ready);
        Check("quem liga lê para onde o áudio vai, quando, e que dá para desligar", new[] { "Microsoft", "Ouvindo…", "desligar" }.All(SettingsPage.OnlineTerms.Contains));
        Check("o erro diz se falta a permissão do Windows ou a internet", OnlineEar.Why(false).Item2.Contains("Reconhecimento de fala online") && OnlineEar.Why(true).Item2.Contains("internet"));

        var revoked = new RevokedEar();
        try { revoked.HearAsync(new byte[44], default).GetAwaiter().GetResult(); } catch (OrbAiException) { }
        Check("desligada no meio, o áudio não é mandado de novo", revoked.Sent == 1, revoked.Sent.ToString());

        var ear = new FakeEar();
        var web = new FakeAi();
        var orb = new OrbService { Ai = () => new OrbAi(web), Online = () => ear };
        var done = new List<OrbCommand>();
        orb.Execute = c => { done.Add(c); return Task.FromResult(($"fiz {c.Verb}", "")); };
        string ia = Settings.Current.OrbAi;
        Settings.Current.OrbAi = "";
        void Say(string text, bool unsure = false) { ear.Said.Enqueue(text); orb.AskAsync(null, new byte[44], null, unsure).GetAwaiter().GetResult(); }
        void Fresh() { orb.Rest(); done.Clear(); }
        try
        {
            Say("Abaixa um pouco o som aí, por favor.");
            Check("falado do seu jeito, faz, sem IA", done is [{ Verb: OrbVerb.Volume, By: -5 }] && web.Asked.Count == 0 && orb.Reply.Title == "fiz Volume" && orb.Heard.StartsWith("Abaixa um pouco"), orb.Reply.ToString());
            Fresh(); Say("Pausa a música e coloca um timer de 10 minutos.");
            Check("dois pedidos numa fala", done is [{ Verb: OrbVerb.Pause }, { Verb: OrbVerb.Timer, To: 600 }], string.Join(",", done));
            Fresh(); Say("Abaixa o volume quando a música acabar.");
            Check("com um pedaço que não entende, pergunta e continua ouvindo", done.Count == 0 && orb.Reply.Title.StartsWith("Você quis dizer") && orb.Attentive, orb.Reply.ToString());
            Say("Sim.");
            Check("o sim falado faz", done is [{ Verb: OrbVerb.Volume, By: < 0 }], string.Join(",", done));
            Fresh(); Say("Abaixa o volume quando a música acabar."); Say("Pausa a música.");
            Check("outro pedido no lugar do sim vale por ele mesmo", done is [{ Verb: OrbVerb.Pause }], string.Join(",", done));
            Fresh(); Say("Qual é a capital da França?");
            Check("o que não sabe, mostra o que ouviu e deixa tentar de novo", done.Count == 0 && orb.Reply is { Title: "Não entendi" } r && r.Text.Contains("capital da França") && orb.Attentive, orb.Reply.ToString());
            Say("Quem descobriu o Brasil?");
            Check("na segunda vez ele para de perguntar", done.Count == 0 && orb.Reply.Title == "Ainda não sei fazer isso" && !orb.Attentive, orb.Reply.ToString());
            Fresh(); Say("Abaixa o volume quando a música acabar.", unsure: true);
            Check("sem o chamado, não pergunta nada", done.Count == 0 && !orb.Attentive && !orb.Awake, orb.Reply.ToString());
            Fresh(); Say("Abaixa mais um pouco o som.", unsure: true);
            Check("mas um pedido inteiro, emendado depois da resposta, vale", done is [{ Verb: OrbVerb.Volume, By: < 0 }], string.Join(",", done));
            Fresh(); orb.Woken(false); Say("Abaixa o volume.", unsure: true);
            Check("depois de um chamado incerto, o pedido vira pergunta e nada é feito", done.Count == 0 && orb.Reply.Title.StartsWith("Foi \"") && orb.Attentive, orb.Reply.ToString());
            Say("Sim.");
            Check("e só o sim o faz", done is [{ Verb: OrbVerb.Volume, By: < 0 }], string.Join(",", done));
            Fresh(); orb.Woken(false); Say("Pausa a música e coloca um timer de 10 minutos.", unsure: true);
            Check("dois pedidos incertos também esperam", done.Count == 0 && orb.Attentive, orb.Reply.ToString());
            Say("Pausa a música.");
            Check("e a repetição vale", done is [{ Verb: OrbVerb.Pause }], string.Join(",", done));
            Fresh(); orb.Woken(false); Say("A gente precisa sair logo.", unsure: true);
            Check("conversa depois de um chamado incerto não vira nada", done.Count == 0 && !orb.Awake, orb.Reply.ToString());
            Fresh(); Say("Fecha o aplicativo.", unsure: true);
            Check("fechar o aplicativo da frente, dito sem o chamado, pergunta antes", done.Count == 0 && orb.Reply.Title.StartsWith("Foi \"fechar") && orb.Attentive, orb.Reply.ToString());
            Say("Sim.");
            Check("e o sim fecha", done is [{ Verb: OrbVerb.Quit, Arg: "" }], string.Join(",", done));
            var reallyOpen = OrbService.IsOpen;
            var opened = OrbService.Opened;
            OrbService.Opened = () => ["Google Chrome", "WhatsApp"];
            foreach (bool open in new[] { true, false })
            {
                Fresh(); OrbService.IsOpen = _ => open; orb.Fixture(new OrbGrammar(["home"], [], ["AutoCAD 2027 - English"], [], []));
                Say("Fecha o autocado.", unsure: true);
                if (!open) { Check("com o programa fechado, não pergunta se é para fechar", done.Count == 0 && orb.Reply.Title == "Qual programa você quer fechar?" && !orb.Reply.Text.Contains("AutoCAD"), orb.Reply.ToString()); continue; }
                Check("nome mal lido, sem o chamado: pergunta se é para fechar o programa aberto", done.Count == 0 && orb.Attentive && orb.Reply.Title == "Você quis dizer \"fechar AutoCAD 2027 - English\"?", orb.Reply.ToString());
                Say("Sim.");
                Check("e o sim fecha esse programa", done is [{ Verb: OrbVerb.Quit, Arg: "AutoCAD 2027 - English" }], string.Join(",", done));
            }
            orb.Fixture(new OrbGrammar(["home"], [], ["Google Chrome", "WhatsApp", "NVIDIA App"], [], []));
            Fresh(); Say("Fechar o nível.");
            Check("nome que não deu para entender: pergunta qual, com os abertos na tela", done.Count == 0 && orb.Attentive && orb.Reply == ("Qual programa você quer fechar?", "Diga só o nome. Abertos: Google Chrome, WhatsApp."), orb.Reply.ToString());
            Say("O WhatsApp.");
            Check("e só o nome já o fecha", done is [{ Verb: OrbVerb.Quit, Arg: "WhatsApp" }], string.Join(",", done));
            Fresh(); Say("Fechar o nível."); Say("Pausa a música.");
            Check("outro pedido no lugar do nome vale por ele mesmo", done is [{ Verb: OrbVerb.Pause }], string.Join(",", done));
            Fresh(); Say("O WhatsApp.");
            Check("sem a pergunta, o nome solto não fecha nada", done.Count == 0, string.Join(",", done));
            Fresh(); Say("Fecha a porta.");
            Check("fechar a porta não é um programa", done.Count == 0 && orb.Reply.Title != "Qual programa você quer fechar?", orb.Reply.ToString());
            // Com uma IA ligada, fechar continua sendo daqui.
            string data = Settings.DataDir, temporary = Path.Combine(Path.GetTempPath(), "tzorbity-fechar-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temporary);
            Settings.DataDir = temporary;
            var ai = new OrbAi(web);
            orb.Ai = () => ai;
            Settings.Current.OrbAi = "groq"; ai.SetKey("chave-de-teste");
            Fresh(); web.Asked.Clear(); Say("Fechar o Google.", unsure: true);
            Check("com a IA ligada e sem repetir o chamado, fecha sem perguntar a ela", done is [{ Verb: OrbVerb.Quit, Arg: "Google Chrome" }] && web.Asked.Count == 0, $"{string.Join(",", done)} {web.Asked.Count} {orb.Reply}");
            Fresh(); web.Asked.Clear(); Say("Fechar o nível.");
            Check("e o nome mal lido também não vai para ela", done.Count == 0 && web.Asked.Count == 0 && orb.Reply.Title == "Qual programa você quer fechar?", $"{web.Asked.Count} {orb.Reply}");
            Fresh(); web.Asked.Clear(); web.Calls(("fechar_programa", "{\"nome\":\"WhatsApp\"}")); Say("Me faz sumir com o WhatsApp da tela.");
            Check("dito do seu jeito, a IA manda fechar o programa que a pessoa disse", done is [{ Verb: OrbVerb.Quit, Arg: "WhatsApp" }] && web.Asked[0].Body.Contains("fechar_programa") && !web.Asked[0].Body.Contains("Chrome"), $"{string.Join(",", done)} {orb.Reply}");
            Fresh(); web.Calls(("fechar_programa", "{\"nome\":\"Chrome\"}")); Say("Tira aquele negócio da minha frente.");
            Check("se o nome é palpite da IA, pergunta antes", done.Count == 0 && orb.Attentive && orb.Reply.Title == "Você quis dizer \"fechar Google Chrome\"?", orb.Reply.ToString());
            Say("Sim.");
            Check("e o sim fecha", done is [{ Verb: OrbVerb.Quit, Arg: "Google Chrome" }], string.Join(",", done));
            Fresh(); web.Calls(("fechar_programa", "{\"nome\":\"Photoshop\"}")); Say("Me faz sumir com o Photoshop da tela.");
            Check("programa que não existe aqui: diz que não achou", done.Count == 0 && orb.Reply.Title == "Não achei \"Photoshop\" neste PC", orb.Reply.ToString());
            Settings.Current.OrbAi = "";
            Settings.DataDir = data; Directory.Delete(temporary, true);
            OrbService.IsOpen = reallyOpen; OrbService.Opened = opened; orb.Fixture(OrbService.Build());
            Fresh(); Say("Timer de 11 minutos."); Say("Não, quinze minutos.", unsure: true);
            Check("o timer entendido errado se corrige falando só o tempo", done is [{ Verb: OrbVerb.Timer, To: 660 }, { Verb: OrbVerb.Timer, To: 900 }], string.Join(",", done));
            Fresh(); Say("Abaixa o volume."); Say("Quinze minutos.", unsure: true);
            Check("sem timer antes, o tempo solto não vira timer", done.Count == 1, string.Join(",", done));
            Fresh(); orb.Woken(true); Say("Abaixa o volume.");
            Check("chamado certo faz direto", done is [{ Verb: OrbVerb.Volume, By: < 0 }], string.Join(",", done));
            Fresh(); Say("Avisa a Maria que eu cheguei.");
            Check("mensagem falada espera a confirmação", done.Count == 0 && orb.Pending is { Confirm: true, Text: "Eu cheguei." }, $"{orb.Reply} {orb.Pending}");
            orb.Refuse();
            Fresh(); Say("");
            Check("silêncio não é pedido", done.Count == 0 && orb.Reply.Title == "Não entendi");
            var held = new[] { ("pausar a música", new OrbCommand(OrbVerb.Pause), 900.0) };
            Fresh(); ear.Said.Enqueue(""); orb.AskAsync(null, new byte[44], held).GetAwaiter().GetResult();
            Check("se o texto volta vazio, vale o que o Windows ouviu", done is [{ Verb: OrbVerb.Pause }], orb.Reply.ToString());
            ear.Down = true;
            Fresh(); orb.AskAsync(null, new byte[44], held).GetAwaiter().GetResult();
            Check("sem internet, também", done is [{ Verb: OrbVerb.Pause }], orb.Reply.ToString());
            Fresh(); orb.AskAsync(null, new byte[44]).GetAwaiter().GetResult();
            Check("e sem nada do Windows, explica", done.Count == 0 && orb.Reply == OnlineEar.Why(true), orb.Reply.ToString());
            ear.Down = false;
            ear.On = false; ear.Asked = 0; Fresh();
            orb.WriteAsync("aumenta o som").GetAwaiter().GetResult();
            Check("escrever não usa o ouvido", ear.Asked == 0 && done.Count == 1);
        }
        finally { Settings.Current.OrbAi = ia; orb.ShutdownAsync().GetAwaiter().GetResult(); }
    }
}
