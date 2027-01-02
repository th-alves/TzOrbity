using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TzOrbity;

public partial class App
{
    [DllImport("kernel32")] static extern bool QueryProcessCycleTime(IntPtr process, out ulong cycles);
    [DllImport("kernel32")] static extern bool QueryThreadCycleTime(IntPtr thread, out ulong cycles);
    [DllImport("kernel32")] static extern IntPtr GetCurrentThread();
    [DllImport("kernel32")] static extern IntPtr GetCurrentProcess();

    /// <summary>
    /// <c>--shot pasta --costs [8] [--scene agente,tudo] [--rounds 3] [--classic]</c>: quanto custa cada situação da ilha de verdade, na tela, com dados de
    /// mentira. Conta ciclos do processador, e não o relógio do Windows, que perde os trabalhos curtos (ver docs/PERF.md). As cenas se alternam a cada rodada.
    /// </summary>
    static async Task RunCosts(string[] args)
    {
        string? After(string flag) => args.SkipWhile(a => a != flag).Skip(1).FirstOrDefault();
        double secs = double.TryParse(After("--costs"), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : 8;
        int rounds = int.TryParse(After("--rounds"), out var r) ? r : 3;
        var only = After("--scene")?.Split(',');
        // Só os núcleos rápidos: um ciclo num núcleo econômico rende menos, e a conta variava conforme onde o Windows punha o trabalho.
        if (Environment.ProcessorCount >= 12) Process.GetCurrentProcess().ProcessorAffinity = 0xFF;
        var s = Settings.Current;
        SystemMotion.Reduced = false; s.Animations = true;
        s.Modules["discord"] = s.Modules["ai"] = s.Modules["orb"] = s.Modules["media"] = s.Modules["focus"] = true;
        s.DiscordPill = s.EyesEnabled = s.SoundBars = true; s.OrbAlways = false; s.LightMode = false; s.CometIntro = false; s.PinIsland = true;
        s.Style = args.Contains("--classic") ? IslandStyle.Classic : IslandStyle.Floating;
#if !LOJA
        Svc.Voices.Fake = _ => .4 + .3 * Math.Sin(MotionHost.Now * 7);
#endif
        var song = Stopwatch.StartNew();
        Svc.Media.FakeTime = () => (song.Elapsed.TotalSeconds % 40, 212);
        var agent = new AgentStatus { Id = "claude", Name = "Claude Code", Letter = "C", ColorHex = "#D97757", State = AgentState.Idle };
        Svc.Agents.Fixture = new[] { agent };
        Settings.Apply();
        var win = new IslandWindow();
        win.Show();
        await Task.Delay(9000);      // o .NET ainda compila e otimiza nos primeiros segundos

        void Set(bool orb = false, bool media = false, bool work = false, string? call = null, bool away = false, bool timer = false, string? page = null, bool foco = false, bool letra = false, bool dorme = false)
        {
            win.LiveSleep(dorme);
            if (!letra) win.CloseStage();
            if (foco != Svc.Focus.Pomo.Running) Svc.Focus.PomoToggle();
            IslandWindow.IdleFor = () => away ? 9999 : 0;
            if (s.MiniOrbEnabled != orb) { s.MiniOrbEnabled = orb; Settings.Apply(); }
            Svc.Media.Fixture(media ? "Faixa de exemplo" : "", media ? DemoCover() : null);
            agent.State = work ? AgentState.Working : AgentState.Idle; agent.Message = work ? "Editando" : ""; agent.Updated = DateTime.Now;
#if !LOJA
            Svc.Discord.Fixture(call == null ? CallView.Idle with { Phase = DiscordPhase.Ready } : PretendCall(4, call));
#endif
            if (timer) Svc.Focus.TimerBegin(30); else Svc.Focus.Timer.Clear();
            if (page != null) win.OpenPage(page); else win.ShotOpen(false);
            win.RefreshMini();
            if (letra) { Svc.Lyrics.Fixture(LyricsState.Synced, StageVerses); win.OpenStage(false); }
        }
        var scenes = new List<(string Name, Action Do)>
        {
            ("parada", () => Set()), ("orb", () => Set(orb: true)), ("orb-longe", () => Set(orb: true, away: true)), ("agente", () => Set(work: true)),
            ("agente-longe", () => Set(work: true, away: true)), ("chamada", () => Set(call: "")), ("fala", () => Set(call: "0")), ("midia", () => Set(media: true)),
            ("timer", () => Set(timer: true)), ("midia-fala", () => Set(media: true, call: "0")), ("tudo", () => Set(orb: true, media: true, work: true, call: "0")),
            ("fala-longe", () => Set(call: "0", away: true)), ("tudo-longe", () => Set(orb: true, media: true, work: true, call: "0", away: true)),
            ("foco", () => Set(foco: true)), ("foco-aberto", () => Set(foco: true, page: "focus")), ("letra", () => Set(media: true, letra: true)),
            ("bloqueada", () => Set(orb: true, media: true, work: true, call: "0", foco: true, dorme: true))
        };
        foreach (string id in Modules.Order().Where(s.IsOn).Prepend("home").Distinct().Where(id => id is not "mirror")) scenes.Add(("aberta-" + id, () => Set(page: id)));
        if (only != null) scenes = scenes.Where(c => only.Any(o => o == c.Name || o.EndsWith('*') && c.Name.StartsWith(o[..^1], StringComparison.Ordinal))).ToList();
        double mhz = Convert.ToDouble(Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "~MHz", 2500), CultureInfo.InvariantCulture) * 1e4;
        var seen = scenes.ToDictionary(c => c.Name, _ => new List<(double All, double Ui, double Fps, double Alloc, double P95)>());
        for (int k = 0; k < rounds; k++)
            foreach (var (name, act) in scenes)
            {
                act();
                if (name.Contains("longe") && name != "orb-longe") for (int i = 0; i < 64 && !win.MinisRest; i++) await Task.Delay(500);      // a ausência é conferida de 30 em 30 s
                await Task.Delay(name.Contains("longe") ? 9000 : 3000);
                MotionStats.Reset();
                QueryProcessCycleTime(GetCurrentProcess(), out ulong all); QueryThreadCycleTime(GetCurrentThread(), out ulong ui);
                long made = GC.GetTotalAllocatedBytes(false); var w = Stopwatch.StartNew();
                if (args.Contains("--who"))
                {
                    // Quem está no relógio, olhado a cada 30 ms: mostra também quem só acorda de vez em quando. Pesa na conta, então é à parte.
                    var who = new Dictionary<string, int>();
                    while (w.Elapsed.TotalSeconds < secs) { who[MotionHost.Active] = who.GetValueOrDefault(MotionHost.Active) + 1; await Task.Delay(30); }
                    foreach (var (n2, times) in who.OrderByDescending(x => x.Value)) Console.WriteLine($"    {name}: {times * 100 / who.Values.Sum()}% {n2}");
                }
                else await Task.Delay(TimeSpan.FromSeconds(secs));
                double t = w.Elapsed.TotalSeconds;
                QueryProcessCycleTime(GetCurrentProcess(), out ulong all2); QueryThreadCycleTime(GetCurrentThread(), out ulong ui2);
                seen[name].Add(((all2 - all) / mhz / t, (ui2 - ui) / mhz / t, MotionStats.Frames / t, (GC.GetTotalAllocatedBytes(false) - made) / t / 1024, MotionStats.Percentile(.95)));
                if (k == rounds - 1) Console.WriteLine($"  {name}: {MotionStats.Line()}");
            }
        static double Mid(IEnumerable<double> v) { var a = v.Order().ToArray(); return a[a.Length / 2]; }
        Perf.Prime(); Perf.Sample();
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"custo {secs:0} s x {rounds} · memória {Perf.InUseMb:0} em uso, {Perf.RamMb:0} reservados · {Perf.GdiHandles} GDI, {Perf.UserHandles} USER"));
        foreach (var (name, v) in seen)
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"custo;{name};{Mid(v.Select(x => x.All)):0.00};{v.Min(x => x.All):0.00};{v.Max(x => x.All):0.00};{Mid(v.Select(x => x.Ui)):0.00};{Mid(v.Select(x => x.Fps)):0.0};{Mid(v.Select(x => x.Alloc)):0};{Mid(v.Select(x => x.P95)):0.0}"));
        IslandWindow.IdleFor = () => 0;
        win.Close();
    }
}
