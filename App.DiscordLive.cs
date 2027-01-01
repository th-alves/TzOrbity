using System.Diagnostics;

namespace TzOrbity;

public partial class App
{
    /// <summary>
    /// <c>--shot pasta --discord --live</c>: a chamada na ilha de verdade, com gente de mentira e sem falar com o Discord. Confere a troca entre a pílula e
    /// a mini ilha, os lados, os cliques e se tudo volta ao repouso.
    /// </summary>
    static async Task<bool> RunDiscordLive(IslandStyle style)
    {
        var s = Settings.Current;
        s.Modules["discord"] = true; s.DiscordPill = true; s.MiniOrbEnabled = true; s.EyesEnabled = true;
        Svc.Voices.Fake = _ => .6;
        var agent = new AgentStatus { Id = "claude", Name = "Claude Code", Letter = "C", ColorHex = "#D97757", State = AgentState.Idle };
        Svc.Agents.Fixture = new[] { agent };
        string folder = Path.Combine(Path.GetTempPath(), "tzorbity-chamada-" + Environment.ProcessId);
        Directory.CreateDirectory(folder);
        s.WatchDownloads = s.ShowDownloadProgress = true; s.DownloadsPath = folder; s.Style = style; Settings.Apply();
        Svc.Files.Start();
        Svc.Downloads.SizeOf = _ => 4_000_000;
        var win = new IslandWindow();
        win.Show();
        await Task.Delay(2200);
        bool ok = true;
        void Check(bool good, string what) { ok &= good; Console.WriteLine((good ? "ok  " : "FALHOU") + " " + what); }
        static Rect Where(MiniDrop dot) => new(dot.PointToScreen(dot.Body.TopLeft), dot.PointToScreen(dot.Body.BottomRight));
        async Task<bool> Until(Func<bool> done, int ms = 4000) { var w = Stopwatch.StartNew(); while (!done()) { if (w.ElapsedMilliseconds > ms) return false; await Task.Delay(20); } return true; }
        bool Inside(Rect r) { var b = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)win.BodyOnScreen().Body.Left, 5)).Bounds; return r.Left >= b.Left && r.Right <= b.Right; }
        bool Hits(FrameworkElement part, double fx) => win.InputHitTest(part.TranslatePoint(new Point(part.ActualWidth * fx, part.ActualHeight / 2), win)) == part;
        void Click(UIElement on, Point? _ = null) => on.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });

        // As peças ao lado: vãos iguais, topos juntos, a pílula no meio da tela e o Mini Orb encaixado sem cobrir o horário.
        double middle = win.BodyOnScreen().Body is var start ? start.Left + start.Width / 2 : 0, dpi = VisualTreeHelper.GetDpi(win).DpiScaleX;
        string Tidy(out bool good)
        {
            Rect pill = win.BodyOnScreen().Body; double ear = style == IslandStyle.Classic ? HitRegion.Ear(s.CollapsedHeight) * dpi : 0;
            Rect call = win.LiveCallDot is { } c ? Where(c) : Rect.Empty, side = win.LiveAgent is { } a ? Where(a) : win.LiveDot is { } d ? Where(d) : Rect.Empty;
            var clock = win.LiveClockBounds; double foot = win.PointToScreen(clock.BottomLeft).Y - clock.Height * .16 * dpi;
            var (orb, shown) = win.LiveOrb; double crown = pill.Top + (orb.At.Y - orb.Radius) * dpi;
            double l = call.IsEmpty ? double.NaN : pill.Left - call.Right, r = side.IsEmpty ? double.NaN : side.Left - pill.Right;
            good = Math.Abs(pill.Left + pill.Width / 2 - middle) <= 1.5 && !(Math.Abs(l - r) > 1.5) && !(win.LiveAgent != null && win.LiveDot != null)
                && !(Math.Abs(call.Top - side.Top) > 1) && (side.IsEmpty || Math.Abs(side.Top - pill.Top - (style == IslandStyle.Classic ? 2 * dpi : 0)) <= 1.5)
                && shown && orb.Home.Docked && win.OrbOnTop && crown >= foot - 1;
            return $"vãos {l:0.0}/{r:0.0}, topos {pill.Top:0}/{call.Top:0}/{side.Top:0}, meio {pill.Left + pill.Width / 2 - middle:0.0}, Orb {(shown ? orb.Home.Docked ? "encaixado" : "solto" : "fora")} {crown - foot:0.0} abaixo do horário, por cima {win.OrbOnTop}";
        }
        int sinks = MotionHost.SinksCount;
        double plain = win.BodyOnScreen().Body.Width;
        Svc.Discord.Fixture(PretendCall(4));
        Check(await Until(() => win.LiveMode == IslandWindow.Live.Call), "a chamada sozinha ocupa a pílula");
        await Task.Delay(900);
        Check(win.LiveCallDot == null, "sem mini ilha enquanto está na pílula");
        Svc.Discord.Fixture(PretendCall(4, "02"));
        await Task.Delay(1100);
        double two = win.BodyOnScreen().Body.Width;
        var clock = win.LiveClockBounds; var who = win.LiveCall.Who;
        Check(two > plain && who.TranslatePoint(new Point(who.ActualWidth, 0), win).X <= clock.Left, $"dois falando: a pílula cresce ({plain:0} → {two:0}) e o nome não encosta no horário");
        Check(win.LiveCall.Actor.AnySpeaking && Svc.Voices.Fake != null, "o anel acompanha quem fala");
        Check(Hits(win.LiveCall.Who, .12), "a foto recebe o clique");
        Check(Hits(win.LiveCall.Mic, .9), "o microfone recebe o clique");
        Check(!Hits(win.LiveCall.Who, .8), "o nome deixa passar para a ilha");
        for (int i = 0; i < 40; i++) { Svc.Discord.Fixture(PretendCall(4, i % 2 == 0 ? "0" : "")); await Task.Delay(25); }
        Check(win.LiveMode == IslandWindow.Live.Call && win.BodyOnScreen().Body.Width > plain, "falas picadas não fazem a pílula pulsar");
        Click(win.LiveCall.Who);
        await Task.Delay(1200);
        Check(win.LivePage is DiscordPage { ShowsCall: true }, "clicar na foto abre a seção");
        win.ShotOpen(false); await Task.Delay(1500);

        Svc.Discord.Fixture(PretendCall(4, "0"));
        Svc.Media.Fixture("Faixa de exemplo", DemoCover()); win.RefreshMini();
        Check(await Until(() => win.LiveCallDot is { Leaving: false }), "com música, ela vira mini ilha");
        await Task.Delay(1200);
        Rect body = win.BodyOnScreen().Body, call = win.LiveCallDot is { } first ? Where(first) : Rect.Empty;
        Check(win.LiveMode == IslandWindow.Live.Media && !call.IsEmpty && !call.IntersectsWith(body) && Inside(call), $"ao lado da ilha, sem cobrir ({win.LiveMode}; ilha {body}; chamada {call})");
        agent.State = AgentState.Working; agent.Message = "Editando"; agent.Updated = DateTime.Now; win.RefreshMini();
        await Until(() => win.LiveAgent is { Leaving: false }); await Task.Delay(1300);
        Rect ai = win.LiveAgent is { } a ? Where(a) : Rect.Empty; call = win.LiveCallDot is { } c2 ? Where(c2) : Rect.Empty; body = win.BodyOnScreen().Body;
        Check(!ai.IsEmpty && !call.IsEmpty && !ai.IntersectsWith(call) && !call.IntersectsWith(body) && !ai.IntersectsWith(body) && call.Right < body.Left && ai.Left > body.Right, $"com os agentes, as três não se cobrem, a chamada à esquerda (ilha {body}; agente {ai}; chamada {call})");
        // Ninguém no PC: param a chamada e o agente, mas não a informação. Tudo isso antes de a pessoa voltar.
        bool Still() => win.LiveCallDot is { Moving: false } && win.LiveAgent is { Moving: false };
        IslandWindow.IdleFor = () => 9999;
        Check(await Until(() => win.MinisRest && Still(), 33000) && Svc.Voices.Watchers == 0, $"sem ninguém no PC, a chamada e o agente param ({MotionHost.Active})");
        Svc.Discord.Fixture(PretendCall(4)); await Task.Delay(300);
        bool quiet = !win.LiveCallDot!.Actor.Talking;
        Svc.Discord.Fixture(PretendCall(4, "0")); await Task.Delay(300);
        Check(quiet && win.LiveCallDot.Actor.AnySpeaking && Still(), "parada, ela ainda mostra quem começou e quem parou de falar");
        agent.State = AgentState.NeedsInput; agent.Message = "Posso?"; agent.Updated = DateTime.Now; win.RefreshMini(); await Task.Delay(150);
        Check(win.LiveAgent is { Said: "Aguardando você", Moving: true }, "um pedido novo chama a atenção mesmo assim");
        agent.State = AgentState.Working; agent.Message = "Editando"; agent.Updated = DateTime.Now; win.RefreshMini(); await Task.Delay(3000);
        Check(Still(), "respondido, o agente volta a parar");
        double restWide = Where(win.LiveCallDot).Width; var back = Stopwatch.StartNew(); IslandWindow.IdleFor = () => 0;
        bool awake = await Until(() => win.LiveCallDot is { Moving: true } && win.LiveAgent is { Moving: true }, 1500);
        long took = back.ElapsedMilliseconds; await Task.Delay(300);
        Check(awake && took < 400 && Math.Abs(Where(win.LiveCallDot).Width - restWide) < 1 && Svc.Voices.Watchers == 1, $"alguém voltou: tudo se mexe de novo em {took} ms, na mesma largura");
        string neat = Tidy(out bool fine); Check(fine, "tudo junto, no lugar: " + neat);
        double wide = call.Width;
        Svc.Discord.Fixture(PretendCall(4)); await Task.Delay(1500);
        Check(win.LiveCallDot is { } calm && Math.Abs(Where(calm).Width - wide) < 1, "calou, e a cápsula da chamada não mudou de largura");
        // Sem o tique de um segundo da duração para dar uma segunda chance.
        Svc.Discord.Fixture(PretendCall(4, "0", seconds: null));
        string temp = Path.Combine(folder, "video.mp4.crdownload");
        using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
            var piece = new byte[200_000];
            async Task Grow(int times) { for (int i = 0; i < times; i++) { file.Write(piece); file.Flush(); await Task.Delay(250); } }
            for (int i = 0; i < 24 && win.LiveDot == null; i++) await Grow(1);
            await Grow(5);
            string Apart(out bool good)
            {
                var all = new (string Name, Rect Box)[] { ("ilha", win.BodyOnScreen().Body), ("agente", win.LiveAgent is { } x ? Where(x) : Rect.Empty), ("download", win.LiveDot is { } y ? Where(y) : Rect.Empty), ("chamada", win.LiveCallDot is { } z ? Where(z) : Rect.Empty) };
                all = all.Where(p => !p.Box.IsEmpty).ToArray();
                good = all.Length == 3 && all.All(p => Inside(p.Box)) && !all.Any(p => all.Any(q => p != q && p.Box.IntersectsWith(q.Box)));
                return string.Join(" · ", all.Select(p => p.Name + $" {p.Box.Left:0}–{p.Box.Right:0}"));
            }
            string where = Apart(out bool good); Check(good && win.LiveAgent == null, "com download, ele fica no lugar do agente: " + where);
            neat = Tidy(out fine); Check(fine, "e tudo continua no lugar: " + neat);
            agent.State = AgentState.NeedsInput; agent.Message = "Posso rodar o comando?"; agent.Updated = DateTime.Now; win.RefreshMini();
            for (int i = 0; i < 12 && win.LiveAgent == null; i++) await Grow(1);
            await Grow(5);
            where = Apart(out good); Check(good && win.LiveDot == null && win.LiveAgent is { Said: "Aguardando você" }, "o agente pede algo e toma o lugar do download: " + where);
            neat = Tidy(out fine); Check(fine, "ainda no lugar: " + neat);
            agent.State = AgentState.Idle; agent.Updated = DateTime.Now; win.RefreshMini();
            for (int i = 0; i < 40 && win.LiveDot == null; i++) await Grow(1);
            await Grow(5);
            where = Apart(out good); Check(good && win.LiveAgent == null, "respondido, o download volta: " + where);
        }
        win.StressAsleep(true); await Task.Delay(400);
        Check(Svc.Voices.Watchers == 0 && MotionHost.Paused, "tela bloqueada no meio da fala: sem quadros e sem medidor");
        win.StressAsleep(false); await Task.Delay(700);
        Check(win.LiveCallDot is { Moving: true } && Svc.Voices.Watchers == 1, "desbloqueou: o anel volta");
        File.Delete(temp); Directory.Delete(folder); s.WatchDownloads = false; Settings.Apply(); await Task.Delay(600);
        win.ShotOpen(true);
        Check(await Until(() => win.LiveCallDot == null, 1500), "some com a ilha aberta");
        win.ShotOpen(false);
        Check(await Until(() => win.LiveCallDot is { Leaving: false }), "volta ao recolher");
        await Task.Delay(900);
        if (win.LiveCallDot is { } dot) Click(dot);
        await Task.Delay(1200);
        Check(win.LivePage is DiscordPage, "clicar nela abre a seção");
        win.ShotOpen(false); await Task.Delay(1300);
        Svc.Media.Fixture("", null); win.RefreshMini();
        Check(await Until(() => win.LiveMode == IslandWindow.Live.Call && win.LiveCallDot == null), "sem música, ela volta para a pílula");
        s.DiscordPill = false; Settings.Apply(); await Task.Delay(700);
        Check(win.LiveMode != IslandWindow.Live.Call && win.LiveCallDot == null, "desligada nos Ajustes, some dos dois lugares");
        s.DiscordPill = true; Settings.Apply();
        agent.State = AgentState.Idle; win.RefreshMini();
        Svc.Discord.Fixture(CallView.Idle with { Phase = DiscordPhase.Ready });
        await Task.Delay(1800);
        Check(win.LiveMode == IslandWindow.Live.None && Math.Abs(win.BodyOnScreen().Body.Width - plain) < 3, "a chamada acabou: a pílula volta ao tamanho");
        Check(Svc.Voices.Watchers == 0, "sem chamada, ninguém pede o medidor");
        // O medidor de verdade: só lê o número de volume do Windows, sem ouvir nem guardar som.
        // Com o Discord fechado não há sessão dele: a conferência toca silêncio e mede a si mesma.
        Svc.Voices.Fake = null; Svc.Voices.From = pid => pid == Environment.ProcessId;
        using var mute = new NAudio.Wave.WaveOutEvent(); mute.Init(new NAudio.Wave.SilenceProvider(new NAudio.Wave.WaveFormat(48000, 2))); mute.Play();
        await Task.Delay(400); Svc.Voices.Watch(s, true);
        bool reads = await Until(() => Svc.Voices.Others != null, 5000);
        Console.WriteLine($"medidor do Windows: saída {Svc.Voices.Others:0.00}, microfone {Svc.Voices.Me:0.00}");
        Check(reads, "o medidor do Windows acha a sessão certa e responde");
        Svc.Voices.Watch(s, false);
        await Until(() => MotionHost.SinksCount <= sinks, 6000);
        Check(MotionHost.SinksCount <= sinks, $"voltou ao repouso ({sinks} → {MotionHost.SinksCount}: {MotionHost.Active})");
        win.Close();
        return ok;
    }
}
