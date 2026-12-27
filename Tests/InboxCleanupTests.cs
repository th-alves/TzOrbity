using System.Collections.Specialized;
using System.Text.Json;
using System.Windows.Threading;

namespace TzOrbity.Tests;

static partial class Program
{
    static void InboxCleanupTests()
    {
        Console.WriteLine("notificações: limpeza automática da ilha");
        var s = Settings.Current;
        var before = (Settings.Ephemeral, s.InboxAutoClearMinutes, s.ManualDnd, s.BannerEnabled, s.ListenWindowsNotifications);
        var saved = Hub.Inbox.ToArray();
        int updates = 0;
        void Count(object? sender, NotifyCollectionChangedEventArgs e) => updates++;
        void Set(int minutes)
        {
            s.InboxAutoClearMinutes = minutes;
            Settings.Apply(SettingsChange.Service);
        }
        try
        {
            Settings.Ephemeral = true;
            Hub.ClearInbox();
            s.ManualDnd = s.BannerEnabled = true;
            s.ListenWindowsNotifications = false;
            Check("configuração antiga ou inválida mantém a limpeza desligada",
                JsonSerializer.Deserialize<AppSettings>("{}")!.InboxAutoClearMinutes == 0 &&
                new AppSettings { InboxAutoClearMinutes = -5 }.InboxAutoClearMinutes == 0);
            Check("cada intervalo sobrevive à gravação dos ajustes", AppSettings.InboxClearIntervals.All(minutes =>
                JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(new AppSettings { InboxAutoClearMinutes = minutes }))!.InboxAutoClearMinutes == minutes));

            s.InboxAutoClearMinutes = 0;
            Hub.Notify("WhatsApp", "Marina", "A", reply: "Marina");
            Hub.Inbox[0].Time = DateTime.Now.AddMinutes(-31);
            Hub.Notify("Agenda", "Reunião", "B", important: true);
            Hub.Inbox[0].Time = DateTime.Now.AddMinutes(-30);
            Hub.Notify("WhatsApp", "Marina", "C", reply: "Marina");
            var recent = Hub.Inbox[0];
            InboxCleanup.Start();
            Check("sem prazo, os avisos ficam na ilha e no resumo", Hub.Inbox.Count == 3 && Hub.HeldCount == 3);
            Set(60);
            Check("o intervalo considera a chegada de cada aviso", Hub.Inbox.Count == 3);
            Hub.Inbox.CollectionChanged += Count;
            Set(30);
            Check("reduzir o prazo remove só os vencidos, inclusive no limite, em uma atualização",
                updates == 1 && Hub.Inbox is [var last] && last == recent && Hub.HeldCount == 1);
            Hub.RemoveInboxItem(recent);
            Hub.RemoveInboxItem(recent);
            Check("dispensar o último aviso também limpa o resumo", Hub.Inbox.Count == 0 && Hub.HeldCount == 0);

            // A caixa estava vazia. Inserir o aviso deve armar o timer sem depender de abrir a página.
            var soon = new InboxItem { Time = DateTime.Now.AddMinutes(-30).AddMilliseconds(60) };
            Hub.Inbox.Add(soon);
            Hub.Inbox.Insert(0, recent);
            var frame = new DispatcherFrame();
            var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timeout.Tick += (_, _) => frame.Continue = false;
            void ExitWhenExpired(object? sender, NotifyCollectionChangedEventArgs e) => frame.Continue = false;
            Hub.Inbox.CollectionChanged += ExitWhenExpired;
            timeout.Start();
            try { Dispatcher.PushFrame(frame); }
            finally { timeout.Stop(); Hub.Inbox.CollectionChanged -= ExitWhenExpired; }
            Check("timer expira o mais antigo com a leitura do Windows desligada", Hub.Inbox.Count == 1 && Hub.Inbox[0] == recent);
            Set(0);
            Hub.Inbox.Add(soon);
            InboxCleanup.Stop();
            Set(5);
            Check("depois de parar, mudar o prazo não apaga nada", Hub.Inbox.Contains(soon));
        }
        finally
        {
            InboxCleanup.Stop();
            Hub.Inbox.CollectionChanged -= Count;
            Hub.ClearInbox();
            foreach (var item in saved) Hub.Inbox.Add(item);
            (Settings.Ephemeral, s.InboxAutoClearMinutes, s.ManualDnd, s.BannerEnabled, s.ListenWindowsNotifications) = before;
        }
    }
}
