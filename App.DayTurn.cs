using System.Windows.Threading;

namespace TzOrbity;

public partial class App
{
    /// <summary>
    /// --virada agenda|home|focus [--ate HH:mm]: a ilha de verdade, com dados de mentira, atravessa a hora pedida (meia-noite por padrão) e
    /// escreve tudo o que estava na tela antes, logo depois, um minuto depois e ao reabrir. Só o relógio real prova a troca de dia.
    /// </summary>
    static async Task RunDayTurn(string page, TimeSpan at)
    {
        IslandWindow.IdleFor = () => 0;
        var s = Settings.Current;
        foreach (string id in new[] { "productivity", "focus", "home" }) s.Modules[id] = true;
        s.PinIsland = true;
        var start = DateTime.Now;
        var turn = start.Date + at; if (turn <= start) turn = turn.AddDays(1);
        Svc.Calendar.AddLocal(new CalEvent { Title = "Véspera", Start = turn.AddHours(-1), End = turn.AddHours(1) });
        Svc.Calendar.AddLocal(new CalEvent { Title = "Primeiro do dia", Start = turn.AddHours(9), End = turn.AddHours(10) });
        Svc.Water.Set(3);
        s.FocusMinutes = 25; Svc.Focus.PomoToggle();
        Svc.Focus.Pomo.Skip(TimeSpan.FromMinutes(25) - (turn.AddSeconds(20) - start));
        var win = new IslandWindow();
        win.Show();
        await Task.Delay(1500);
        win.OpenPage(page == "agenda" ? "productivity" : page);
        await Task.Delay(1500);
        if (win.LivePage is ProductivityPage work) work.SelectTab("agenda");
        if (win.LivePage is FocusPage focus) focus.SelectTab(3);
        void Say(string when)
        {
            var texts = new List<string>();
            void Walk(DependencyObject o)
            {
                if (o is UIElement { Visibility: not Visibility.Visible }) return;
                if (o is TextBlock { Text.Length: > 0 } t) texts.Add(t.Text);
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) Walk(VisualTreeHelper.GetChild(o, i));
            }
            Walk(win);
            Console.WriteLine($"{DateTime.Now:HH:mm:ss} {when}: {string.Join(" | ", texts)}");
            Console.WriteLine($"    água {Svc.Water.Glasses}, foco hoje {Svc.Focus.History.MinutesOn(DateOnly.FromDateTime(DateTime.Today))} min, ontem {Svc.Focus.History.MinutesOn(DateOnly.FromDateTime(DateTime.Today.AddDays(-1)))} min");
        }
        await Task.Delay(1500); Say("antes");
        await Task.Delay(turn - DateTime.Now + TimeSpan.FromSeconds(3)); Say("virou");
        await Task.Delay(62_000); Say("um minuto depois");
        win.ShotOpen(false); await Task.Delay(2000); Say("recolhida");
        win.ShotOpen(true); await Task.Delay(2000); Say("reaberta");
        win.Close();
    }
}
