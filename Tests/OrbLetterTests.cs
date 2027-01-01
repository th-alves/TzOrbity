using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows.Threading;

namespace TzOrbity.Tests;

static partial class Program
{
    /// <summary>"Posso enviar?": nenhuma mensagem pedida por voz sai sem um sim de quem pediu.</summary>
    static void OrbLetterTests()
    {
        Console.WriteLine("Orb: a mensagem falada pergunta antes de sair");
        foreach (var (kind, all) in new[]
        {
            (OrbConsent.Yes, "Sim.|Pode enviar.|Sim, pode enviar!|Envia.|Pode mandar|Isso, pode enviar|Manda|Pode|Ok|Confirma|Envia para ela|Pode sim|Envia a mensagem|E aí, Orb, pode enviar"),
            (OrbConsent.No, "Não.|Não envia.|Não, pode deixar|Cancelar|Cancela isso|Deixa pra lá|Esquece|Para|Pode não enviar|Não sei"),
            (OrbConsent.Fix, "Corrigir|Está errado|Não, tá errado|Muda o texto"),
            (OrbConsent.None, "|Tá bom, tchau|Pode ser que chova|Sim senhor, disse o ministro|Enviar mensagem|Manda o relatório pro chefe|Quem enviou essa conta|Assim que ele chegou|Isso aí é outra coisa|Ele pode ir amanhã|Pausa a música")
        })
            foreach (string one in all.Split('|'))
                Check($"\"{one}\" é {kind}", OrbGrammar.Answer(one) == kind, OrbGrammar.Answer(one).ToString());
        Check("um \"sim\" solto não diz o que é para fazer", !OrbGrammar.Sends("Sim.") && !OrbGrammar.Sends("Pode") && OrbGrammar.Sends("Sim, pode enviar"));
        Check("texto que não cabe no balão vai para a página", ChatCard.Fits(new string('a', 230)) && !ChatCard.Fits(new string('a', 500)) && !ChatCard.Fits(string.Join('\n', Enumerable.Repeat("- item", 12))));

        var (launch, search, installed, grace) = (WhatsApp.Launch, WhatsApp.Search, WhatsApp.Installed, OrbService.Grace);
        var (ia, data) = (Settings.Current.OrbAi, Settings.DataDir);
        var contacts = Svc.Contacts.Items;
        string temporary = Path.Combine(Path.GetTempPath(), "tzorbity-enviar-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporary);
        Settings.DataDir = temporary;
        // Os programas de verdade deste PC não entram: mudariam a lista de frases dos testes seguintes.
        var (isOpen, opened) = (OrbService.IsOpen, OrbService.Opened);
        (OrbService.IsOpen, OrbService.Opened) = (_ => false, () => []);
        var ear = new FakeEar();
        var web = new FakeAi();
        var ai = new OrbAi(web);
        var orb = new OrbService { Ai = () => ai, Online = () => ear };
        var done = new List<OrbCommand>();
        orb.Execute = c => { done.Add(c); return Task.FromResult(($"fiz {c.Verb}", "")); };
        try
        {
            var sent = new List<(string Who, string? Exact, string Text)>();
            WhatsAppFound? answer = null;
            TaskCompletionSource? hold = null;
            WhatsApp.Installed = () => true;
            WhatsApp.Launch = _ => { };
            WhatsApp.Search = async (who, exact, text, open, token) =>
            {
                sent.Add((who, exact, text)); open();
                if (hold != null) await hold.Task;
                return token.IsCancellationRequested ? new(WhatsAppPick.Cancelled, []) : answer != null && exact == null ? answer : new(WhatsAppPick.Sent, [], exact ?? who);
            };
            OrbService.Grace = TimeSpan.FromSeconds(30);       // a contagem não vale mais para o que foi falado
            Settings.Current.OrbAi = "";
            Svc.Contacts.Replace([]);
            void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            void Say(string text, bool unsure = false) { ear.Said.Enqueue(text); orb.AskAsync(null, new byte[44], null, unsure).GetAwaiter().GetResult(); }
            void Fresh() { orb.Rest(); orb.NewChat(); done.Clear(); sent.Clear(); web.Replies.Clear(); web.Asked.Clear(); answer = null; }
            const string ask = "Manda mensagem para a Maria dizendo cheguei em casa.";

            Say(ask);
            Check("falada, a mensagem aparece e ele pergunta", sent.Count == 0 && orb is { Attentive: true, Brief: false, Sending: false } && orb.Reply.Title == "Posso enviar para Maria?"
                && orb.Letter is { Who: "Maria", Stage: ReplyStage.Confirm } shown && shown.Text.StartsWith("Cheguei em casa") && shown.Note.Contains("\"sim\""), $"{orb.Reply} {orb.Letter}");
            Check("a pergunta é dita em voz alta com o nome, e o texto não", OrbSpeech.Spoken(orb.Reply.Title, orb.Reply.Text) == "Posso enviar para Maria?");
            string seen = orb.Letter!.Text;
            Say("Sim.");
            Check("o sim manda exatamente o que estava na tela", sent is [("Maria", null, var went)] && went == seen && orb.Letter is { Stage: ReplyStage.Sent } && orb.Pending == null, $"{string.Join(",", sent)} {orb.Letter} {orb.Reply}");
            Say("Sim.", unsure: true); Say("Pode enviar.", unsure: true);
            Check("outro sim não manda de novo", sent.Count == 1, string.Join(",", sent));

            foreach (string no in new[] { "Não.", "Cancelar.", "Não envia não." })
            {
                Fresh(); Say(ask); Say(no);
                Check($"\"{no}\" não manda e avisa", sent.Count == 0 && orb is { Pending: null, Letter: null } && orb.Reply.Title == "Envio cancelado", orb.Reply.ToString());
            }
            Fresh(); Say(ask); Say("O cinema fechou mais cedo.");
            Check("resposta que não entende: a mensagem fica e ele pergunta de novo", sent.Count == 0 && orb.Attentive && orb.Letter is { Stage: ReplyStage.Confirm } again && again.Note.StartsWith("Não entendi"), $"{orb.Reply} {orb.Letter}");
            Say("A panela está no fogo.");
            Check("na segunda vez desiste, sem mandar", sent.Count == 0 && orb is { Pending: null, Attentive: false } && orb.Reply.Title == "Não enviei para Maria", orb.Reply.ToString());
            Fresh(); Say(ask); Say("O cinema fechou mais cedo."); Say("Pode enviar.");
            Check("ou aceita o sim da segunda vez", sent.Count == 1);
            Fresh(); Say(ask); Say("Abaixa o volume.");
            Check("pedir outra coisa faz a outra coisa, e a mensagem não sai", sent.Count == 0 && done is [{ Verb: OrbVerb.Volume }] && orb.Pending == null, string.Join(",", done));

            Fresh(); Say(ask); orb.Turn();
            Check("sem resposta, a mensagem não sai e ele diz", sent.Count == 0 && orb.Pending == null && orb.Reply.Title == "Não enviei para Maria", orb.Reply.ToString());
            Say("Sim.");
            Check("e um sim atrasado não a manda", sent.Count == 0);
            Fresh(); Say(ask); orb.Reading = () => true; orb.Turn();
            Check("com o mouse em cima, ela continua esperando", orb.Pending is { Confirm: true } && orb.Letter != null);
            orb.Reading = () => false; orb.Rest();
            Check("dispensada pelo atalho, some e não fica guardada", orb is { Pending: null, Letter: null } && sent.Count == 0);

            // Os botões.
            Fresh(); Say(ask); orb.ConfirmAsync().GetAwaiter().GetResult(); orb.ConfirmAsync().GetAwaiter().GetResult();
            Check("dois cliques em Enviar mandam uma vez, e a escuta fecha", sent.Count == 1 && !orb.Attentive && orb.Letter is { Stage: ReplyStage.Sent }, $"{sent.Count} {orb.Letter}");
            Fresh(); Say(ask); orb.Refuse();
            Check("Cancelar não manda", sent.Count == 0 && !orb.Attentive && orb.Reply.Title == "Envio cancelado");
            Fresh(); Say(ask);
            string? back = orb.Amend();
            Check("Corrigir devolve o texto e fecha o microfone", back == seen && !orb.Awake && orb.Letter == null && orb.Pending is { Edited: true, Who: "Maria" } && sent.Count == 0, $"{back} {orb.Pending}");
            orb.WriteAsync("manda mensagem pro João quando chegar").GetAwaiter().GetResult();
            Check("e o que a pessoa escrever vai como está, para a mesma pessoa", sent is [("Maria", null, var own)] && own.StartsWith("manda mensagem pro João", StringComparison.OrdinalIgnoreCase), string.Join(",", sent));
            Fresh(); Say(ask); Say("Corrigir.");
            Check("dito, \"corrigir\" pede o texto de novo", sent.Count == 0 && orb.Attentive && orb.Pending is { Who: "Maria", Text: "", Confirm: false } && orb.Reply.Title == "O que escrever para Maria?", $"{orb.Reply} {orb.Pending}");
            Say("Já estou no trabalho.");
            Check("e mostra o novo antes de mandar", sent.Count == 0 && orb.Letter is { Stage: ReplyStage.Confirm } fixedOne && fixedOne.Text.StartsWith("Já estou no trabalho"), orb.Letter?.ToString());
            Fresh(); Say(ask); orb.WriteAsync("pode enviar").GetAwaiter().GetResult();
            Check("o sim também pode ser escrito", sent.Count == 1, orb.Reply.ToString());

            Fresh(); Say("Manda mensagem para Maria dizendo, cheguei em casa.");
            Check("a pausa depois de \"dizendo\" não deixa uma vírgula na mensagem", orb.Letter is { Who: "Maria", Text: "Cheguei em casa." }, orb.Letter?.ToString());

            // A TV.
            Fresh(); Say(ask, unsure: true);
            Check("dita sem o chamado: aparece, mas não ouve a resposta", orb is { Attentive: false, Awake: true } && orb.Letter is { } tv && tv.Note.Contains("sem você me chamar"), $"{orb.Attentive} {orb.Letter}");
            Say("Sim, pode enviar.", unsure: true);
            Check("e o \"sim\" da TV não a manda", sent.Count == 0, string.Join(",", sent));

            // Duas pessoas com o mesmo nome.
            Fresh(); answer = new(WhatsAppPick.Several, ["Caio Lima", "Caio Prado"]);
            Say("Manda mensagem para o Caio dizendo oi."); Say("Sim.");
            Check("com dois Caios, pergunta qual", orb.Pending is { Options.Count: 2 } && sent.Count == 1, $"{orb.Reply} {orb.Pending}");
            sent.Clear(); Say("Caio Prado.");
            Check("o escolhido por voz aparece antes de sair", sent.Count == 0 && orb.Pending is { Confirm: true, Exact: "Caio Prado" }, $"{orb.Pending}");
            Say("Sim.");
            Check("e vai para ele, sem perguntar qual de novo", sent is [(_, "Caio Prado", "Oi")] or [(_, "Caio Prado", "Oi.")] && orb.Pending == null, string.Join(",", sent));

            // Um envio demorado não é cortado pelo prazo de antes.
            Fresh(); hold = new(); Say(ask); ear.Said.Enqueue("Sim.");
            var going = orb.AskAsync(null, new byte[44]);
            var clock = (DispatcherTimer)typeof(OrbService).GetField("_awakeT", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(orb)!;
            Check("enquanto envia, o prazo é o do envio", orb.Sending && clock.Interval > TimeSpan.FromSeconds(100) && orb.Letter is { Stage: ReplyStage.Sending }, $"{orb.Sending} {clock.Interval} {orb.Letter}");
            hold.SetResult(); hold = null;
            for (int i = 0; i < 200 && !going.IsCompleted; i++) { Thread.Sleep(5); Pump(); }
            Check("e a mensagem chega ao fim", going.IsCompleted && orb.Letter is { Stage: ReplyStage.Sent }, orb.Reply.ToString());

            // Longa demais: recusada antes da pergunta.
            Fresh(); Say("Manda mensagem para a Maria dizendo " + new string('a', 1500) + ".");
            Check("mensagem longa demais nem chega à pergunta", orb.Pending == null && orb.Reply.Title == "Mensagem longa demais", orb.Reply.Title);

            // Com a IA: a mensagem e outro pedido juntos.
            Settings.Current.OrbAi = "groq"; ai.SetKey("chave-de-teste");
            Fresh(); web.Calls(("mensagem", JsonSerializer.Serialize(new { para = "Ana", texto = "Já saí" })), ("abrir_programa", "{\"nome\":\"Google Chrome\"}"));
            Say("Conta pra Ana que eu já saí e põe o Chrome na minha frente.");
            Check("com a IA, pergunta antes de mandar, e o resto do pedido é feito", sent.Count == 0 && orb.Attentive && orb.Letter is { Who: "Ana", Stage: ReplyStage.Confirm } && done.Count == 1, $"{orb.Letter} {string.Join(",", done)} {orb.Reply}");
            int asked = web.Asked.Count;
            Say("Pode enviar.");
            Check("e a resposta não vai para a IA", sent is [("Ana", _, "Já saí")] && web.Asked.Count == asked, $"{string.Join(",", sent)} {web.Asked.Count - asked}");
            Fresh(); web.Calls(("mensagem", JsonSerializer.Serialize(new { para = "Ana", texto = "Oi" })), ("mensagem", JsonSerializer.Serialize(new { para = "Bruno", texto = "Oi" })));
            Say("Dá um alô pra Ana e outro pro Bruno por mim.");
            Check("a segunda mensagem do pedido é avisada no balão", sent.Count == 0 && orb.Letter is { Who: "Ana" } two && two.Note.Contains("Outra mensagem deste pedido ficou de fora"), $"{orb.Letter}");
            orb.Refuse();
        }
        finally
        {
            orb.Rest();
            orb.ShutdownAsync().GetAwaiter().GetResult();
            (WhatsApp.Launch, WhatsApp.Search, WhatsApp.Installed, OrbService.Grace) = (launch, search, installed, grace);
            (Settings.Current.OrbAi, Settings.DataDir) = (ia, data);
            Svc.Contacts.Replace(contacts);
            (OrbService.IsOpen, OrbService.Opened) = (isOpen, opened);
            Directory.Delete(temporary, true);
        }
    }
}
