using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace TzOrbity.Tests;

static partial class Program
{
    static void InboxReplyTests()
    {
        Console.WriteLine("Notificações: responder pelo WhatsApp");
        const string contact = "Marina Costa", chosen = "Marina Trabalho";
        static InboxItem Message(string text, bool sample = false) => new()
        {
            Source = "WhatsApp", Title = contact, Reply = contact, Text = text, Sample = sample
        };

        var app = Application.Current!;
        var shutdown = app.ShutdownMode;
        var context = SynchronizationContext.Current;
        var ensurePage = CardCatalog.EnsurePage;
        var animations = Settings.Current.Animations;
        var inbox = Hub.Inbox.ToArray();
        var (search, installed, launch, toNumber) = (WhatsApp.Search, WhatsApp.Installed, WhatsApp.Launch, WhatsApp.ToNumber);
        var pending = new TaskCompletionSource<WhatsAppFound>();
        IslandWindow? window = null;

        try
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Settings.Current.Animations = false;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
            int searches = 0, launches = 0;
            string? exact = null;
            Task<WhatsAppFound> outcome = Task.FromResult(new WhatsAppFound(WhatsAppPick.Several, [contact, chosen]));
            WhatsApp.Installed = () => true;
            WhatsApp.Launch = _ => launches++;
            WhatsApp.ToNumber = (_, _, _) => Task.FromResult(false);
            WhatsApp.Search = (_, selected, _, _, _) => { searches++; exact = selected; return outcome; };

            Hub.Inbox.Clear();
            var original = Message("Chegou?");
            var later = Message("Chegou?");
            var other = new InboxItem { Source = "Água", Title = "Hora de beber água" };
            Hub.Inbox.Add(original);
            Hub.Inbox.Add(other);
            var win = window = new IslandWindow
            {
                RenderOnly = true, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000
            };
            win.Show();

            void Press(string name)
            {
                var children = win.Chat.Children;
                var buttons = children.OfType<Button>().Concat(children.OfType<StackPanel>().SelectMany(p => p.Children.OfType<Button>()));
                buttons.Single(b => AutomationProperties.GetName(b) == name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }
            void Submit()
            {
                win.Chat.Box.Text = "Já cheguei";
                Press("Enviar");
            }

            win.Answer(original);
            Submit();
            Check("escolher o contato ainda mantém o aviso", win.Chat.Stage == ReplyStage.Choose && Hub.Inbox.SequenceEqual([original, other]));
            outcome = pending.Task;
            Press(chosen);
            Hub.Inbox.Insert(0, later);
            win.ShowBanner(later);
            Check("enquanto o envio está pendente, os três avisos ficam", exact == chosen && win.Chat.Stage == ReplyStage.Sending
                && Hub.Inbox.SequenceEqual([later, original, other]));
            pending.SetResult(new WhatsAppFound(WhatsAppPick.Sent, [chosen], chosen));
            app.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Check("envio confirmado remove só o aviso original", win.Chat.Stage == ReplyStage.Sent && Hub.Inbox.SequenceEqual([later, other]));
            win.CloseBanner();

            foreach (var pick in new[] { WhatsAppPick.Opened, WhatsAppPick.Unseen, WhatsAppPick.Unsure, WhatsAppPick.None, WhatsAppPick.Cancelled })
            {
                outcome = Task.FromResult(new WhatsAppFound(pick, [], contact));
                win.Answer(later);
                Submit();
                bool expectedStage = pick == WhatsAppPick.Opened ? !win.IsBanner : win.Chat.Stage == ReplyStage.Failed;
                Check($"{pick} mantém o aviso na caixa", expectedStage && Hub.Inbox.SequenceEqual([later, other]));
                win.CloseBanner();
            }

            var preview = Message("Exemplo", sample: true);
            int beforePreview = searches;
            Hub.Preview(preview);
            Press("Sim, responder");
            Submit();
            var frame = new DispatcherFrame();
            long deadline = Environment.TickCount64 + 2000;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
            timer.Tick += (_, _) => { if (win.Chat.Stage == ReplyStage.Sent || Environment.TickCount64 >= deadline) frame.Continue = false; };
            timer.Start();
            try { Dispatcher.PushFrame(frame); }
            finally { timer.Stop(); }
            Check("prévia confirma apenas no balão e mantém a caixa", win.Chat.Stage == ReplyStage.Sent && searches == beforePreview
                && Hub.Inbox.SequenceEqual([later, other]));
            win.CloseBanner();

            win.ShowBanner(later);
            Press("Sim, responder");
            outcome = Task.FromResult(new WhatsAppFound(WhatsAppPick.Several, [contact, chosen]));
            Submit();
            pending = new TaskCompletionSource<WhatsAppFound>();
            outcome = pending.Task;
            Press(chosen);
            win.CloseBanner();
            pending.SetResult(new WhatsAppFound(WhatsAppPick.Sent, [chosen], chosen));
            app.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Check("resposta pelo banner limpa o aviso mesmo se a confirmação chega após fechar", Hub.Inbox.SequenceEqual([other]));
            Check("as respostas simuladas não abrem o WhatsApp", launches == 0);
        }
        finally
        {
            window?.Close();
            pending.TrySetCanceled();
            CardCatalog.EnsurePage = ensurePage;
            Hub.Inbox.Clear();
            foreach (var item in inbox) Hub.Inbox.Add(item);
            (WhatsApp.Search, WhatsApp.Installed, WhatsApp.Launch, WhatsApp.ToNumber) = (search, installed, launch, toNumber);
            Settings.Current.Animations = animations;
            SynchronizationContext.SetSynchronizationContext(context);
            app.ShutdownMode = shutdown;
        }
    }
}
