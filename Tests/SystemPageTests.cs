using System.IO;
using System.Windows;
using System.Windows.Media;

namespace TzOrbity.Tests;

static partial class Program
{
    /// <summary>Só lê o PC de verdade e pergunta ao Windows o que ele aceitaria. Não troca frequência, brilho nem rede.</summary>
    static void SystemReal()
    {
        if (Application.Current == null) _ = new Application();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Svc.Screens.RefreshAsync().Wait(15000);
        Console.WriteLine($"telas em {clock.ElapsedMilliseconds} ms");
        foreach (var s in Svc.Screens.All)
        {
            Console.WriteLine($"  {s.Name} | {s.Key} | {s.Device} | notebook {s.Laptop} | principal {s.Primary} | {s.Width}x{s.Height} | {s.Hz} Hz de {string.Join(", ", s.Rates)}");
            Console.WriteLine($"  papel de parede: {(s.Picture == null ? "nenhum" : $"{s.Picture.Width:0}x{s.Picture.Height:0}")}; aceita: {string.Join(", ", s.Rates.Where(r => ScreenService.Accepts(s.Device, r)))}; 999 Hz: {ScreenService.Accepts(s.Device, 999)}");
        }
        Svc.Brightness.RefreshAsync().Wait(15000);
        foreach (var d in Svc.Brightness.Devices) Console.WriteLine($"  brilho: {d.Name} | {d.Key} | {d.Cur} de {d.Min} a {d.Max} | par na lista {Svc.Screens.All.Any(s => s.Key.Equals(d.Key, StringComparison.OrdinalIgnoreCase))}");
        Svc.Network.RefreshAsync().Wait(15000);
        var n = Svc.Network;
        static string Show(NetLink? l) => l == null ? "não tem" : $"ligado {l.Up}, {NetMeter.Text(l.Speed)}, IP {(l.Ip.Length > 0 ? "lido" : "vazio")}, em uso {l.Id.Equals(Svc.Network.InUse, StringComparison.OrdinalIgnoreCase)}";
        Console.WriteLine($"rede: {n.Kind} | cabo: {Show(n.Wired)} | sem fio: {Show(n.Wireless)} | nome lido {n.Ssid.Length > 0}");
        if ((n.Wireless is { Up: true } ? n.Wireless : n.Wired) is { } l && NetworkService.Count(l.Id) is { } a)
        {
            var m = new NetMeter();
            m.Add(a.Down, a.Up, Environment.TickCount64);
            for (int i = 0; i < 3; i++) { Thread.Sleep(1000); if (NetworkService.Count(l.Id) is { } b) m.Add(b.Down, b.Up, Environment.TickCount64); }
            Console.WriteLine("  passando: " + string.Join("; ", m.Past.Select(p => $"{NetMeter.Text(p.Down)} / {NetMeter.Text(p.Up)}")));
        }
        Svc.Audio.ReadMicNameAsync().Wait(5000);
        // Fora da thread da interface: o pedido de acesso ao rádio não pode depender dela aqui.
        clock.Restart();
        var access = Task.Run(async () => await Windows.Devices.Radios.Radio.RequestAccessAsync());
        Console.WriteLine($"acesso ao rádio: {(access.Wait(6000) ? access.Result : "sem resposta")} em {clock.ElapsedMilliseconds} ms");
        clock.Restart();
        var radios = Task.Run(async () => await Windows.Devices.Radios.Radio.GetRadiosAsync());
        Console.WriteLine($"rádios: {(radios.Wait(6000) ? string.Join(", ", radios.Result.Select(r => $"{r.Kind} {r.State}")) : "sem resposta")} em {clock.ElapsedMilliseconds} ms");
        Console.WriteLine($"microfone lido: {Svc.Audio.MicName?.Length > 0}; luz noturna: {NightLight.On?.ToString() ?? "formato desconhecido"}");
    }

    /// <summary>A página viva, com o PC de verdade: abre, lê, mede a rede e fecha. Também só lê.</summary>
    static void SystemLive(string folder)
    {
        if (Application.Current == null) _ = new Application();
        // Na ilha tudo parte do Dispatcher; aqui a volta dos awaits precisa ser posta nele à mão.
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        bool Wait(Func<bool> done, int ms) { var end = DateTime.UtcNow.AddMilliseconds(ms); while (!done() && DateTime.UtcNow < end) Pump(50); return done(); }
        var page = new SystemPage();
        var w = new Window { Content = page.View, Width = 640, Height = 260, Left = -4000, Top = -4000, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false, Background = K.Bg };
        w.Show();
        page.Shown();
        Check("telas do PC com brilho", Wait(() => page.Cards.Count > 0 && page.Cards.All(c => c.Light != null), 15000), $"{page.Cards.Count} telas");
        Check("papel de parede real em todas", page.Cards.All(c => c.Screen.Picture != null));
        Check("rede lida", Wait(() => page.Rows.NetSub is not ("Indisponível" or ""), 8000), page.Rows.Net);
        var asking = System.Diagnostics.Stopwatch.StartNew();
        Check("Bluetooth responde logo", Wait(() => page.Rows.SecondSub != "Verificando…", 4000), $"{asking.ElapsedMilliseconds} ms");
        Console.WriteLine($"  Bluetooth em {asking.ElapsedMilliseconds} ms");
        Console.WriteLine($"  {page.Rows.Net}, {page.Rows.Second}: {page.Rows.SecondSub}, {page.Rows.Third}");
        Pump(300); Save("vivo telas");
        page.OpenNet(Svc.Network.Kind == NetKind.Wifi);
        Check("medidor recebe leituras", Wait(() => page.Samples >= 3, 8000), $"{page.Samples}");
        Save("vivo rede");
        var stale = Svc.Brightness.Devices.FirstOrDefault();
        page.Hidden();
        Check("fechada, para de medir", page.Samples is var n && !Wait(() => page.Samples != n, 2500) && !page.Polling);
        page.Shown();
        Check("reaberta, lê o brilho outra vez", Wait(() => Svc.Brightness.Devices.FirstOrDefault() is { } d && !ReferenceEquals(d, stale), 15000));
        page.Hidden();
        w.Close();

        void Save(string name)
        {
            var png = new System.Windows.Media.Imaging.RenderTargetBitmap(1280, 520, 192, 192, PixelFormats.Pbgra32);
            png.Render(w);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(png));
            Directory.CreateDirectory(folder);
            using var stream = File.Create(Path.Combine(folder, name + ".png"));
            encoder.Save(stream);
        }
    }

    static void SystemPageTests()
    {
        Console.WriteLine("Sistema: frequências, nomes e rede");
        static string Join(IEnumerable<int> x) => string.Join(",", x);
        Check("59 e 60 são a mesma: fica a cheia", Join(ScreenService.Rates(new[] { 60, 59, 75, 60, 144 }, 60)) == "144,75,60", Join(ScreenService.Rates(new[] { 60, 59, 75, 60, 144 }, 60)));
        Check("a quebrada em uso continua marcada", Join(ScreenService.Rates(new[] { 60, 59, 75 }, 59)) == "75,59", Join(ScreenService.Rates(new[] { 60, 59, 75 }, 59)));
        Check("a de agora aparece mesmo fora da lista", Join(ScreenService.Rates(new[] { 0, 1 }, 50)) == "50");
        Check("100 e 101 são duas", Join(ScreenService.Rates(new[] { 100, 101 }, 60)) == "101,100,60");

        Check("notebook: tela embutida", ScreenService.NameOf("", true, true, 1) == "Tela do notebook");
        Check("desktop: modelo do monitor", ScreenService.NameOf("27G2WG3-", false, false, 1) == "27G2WG3");
        Check("desktop: sem modelo, o número", ScreenService.NameOf(" ", false, false, 2) == "Monitor 2");
        Check("tudo em um: não é notebook", ScreenService.NameOf("", true, false, 1) == "Tela integrada");
        var twins = new[] { new ScreenInfo { Name = "AOC" }, new ScreenInfo { Name = "LG" }, new ScreenInfo { Name = "AOC" } };
        ScreenService.Number(twins);
        Check("dois iguais ganham número", string.Join("/", twins.Select(t => t.Name)) == "AOC (1)/LG/AOC (2)");

        NetLink cable = new("c", false, true, 1_000_000_000, "10.0.0.2"), air = new("w", true, true, 866_700_000, "10.0.0.3");
        var loose = cable with { Up = false };
        Check("só o cabo ligado: Ethernet", NetworkService.KindOf(true, cable, air with { Up = false }) == NetKind.Ethernet);
        Check("os dois ligados: Rede", NetworkService.KindOf(true, cable, air) == NetKind.Both);
        Check("cabo solto com Wi-Fi no PC: Wi-Fi", NetworkService.KindOf(true, loose, air) == NetKind.Wifi && NetworkService.KindOf(false, loose, null) == NetKind.Wifi);
        Check("PC sem Wi-Fi: Ethernet, mesmo com o cabo solto", NetworkService.KindOf(null, loose, null) == NetKind.Ethernet);
        Check("adaptador de máquina virtual e VPN não contam", NetworkService.Real(@"PCI\VEN_10EC&DEV_8125") && NetworkService.Real(@"USB\VID_0BDA") && !NetworkService.Real(@"ROOT\VMS_MP\0000") && !NetworkService.Real(@"SWD\WINTUN\X") && !NetworkService.Real(""));

        var meter = new NetMeter();
        meter.Add(0, 0, 1000); meter.Add(1_250_000, 125_000, 2000);
        Check("bytes viram bits por segundo", meter.Now == (10_000_000, 1_000_000), $"{meter.Now}");
        meter.Add(1_250_000, 125_000, 2050);
        Check("leitura colada na outra não conta", meter.Past.Count == 1);
        meter.Add(500, 0, 3000);
        Check("contador que zerou não vira pico", meter.Now == (0, 0));
        for (int i = 0; i < 100; i++) meter.Add(1000 * i + 1000, 0, 4000 + i * 1000);
        Check("guarda só o último minuto", meter.Past.Count == NetMeter.Room);
        Check("velocidades por extenso", NetMeter.Text(0) == "0 kb/s" && NetMeter.Text(12_400_000) == "12,4 Mb/s" && NetMeter.Text(1_000_000_000) == "1 Gb/s" && NetMeter.Text(866_700_000) == "867 Mb/s", NetMeter.Text(866_700_000));
        Check("o topo do gráfico é redondo e cobre o pico", NetGraph.Top(0) == 1e6 && NetGraph.Top(1.2e6) == 2e6 && NetGraph.Top(3e6) == 5e6 && NetGraph.Top(8e6) == 1e7 && NetGraph.Top(4.3e8) == 5e8, $"{NetGraph.Top(4.3e8)}");

        Console.WriteLine("Sistema: luz noturna");
        byte[] off = new byte[] { 0x43, 0x42, 1, 0, 0x0A, 2, 1, 0, 0x2A, 6, 0xF1, 0xFF, 3, 4, 5, 0x2A, 0x2B, 0x0E, 0x13, 0x43, 0x42, 1, 0 }.Concat(Enumerable.Range(1, 18).Select(i => (byte)i)).ToArray();
        var on = NightLight.Flip(off);
        Check("desligada vira ligada", NightLight.State(off) == false && on is { Length: 43 } && NightLight.State(on) == true && on[10] == 0xF2);
        var back = NightLight.Flip(on!);
        Check("e volta, só com a hora mais nova", NightLight.State(back) == false && back!.Length == off.Length && back[10] == 0xF3 && back.Where((b, i) => i != 10).SequenceEqual(off.Where((b, i) => i != 10)));
        Check("formato estranho não é tocado", NightLight.State(new byte[] { 0x43, 0x42, 1, 0, 0x0A, 2, 1, 0, 0x2A, 0x2A, 0, 0, 0 }) == null && NightLight.Flip(new byte[43]) == null && NightLight.State(null) == null);

        RateTrial();
    }

    /// <summary>A prova de 15 segundos, com um Windows de mentira no lugar do verdadeiro.</summary>
    static void RateTrial()
    {
        Console.WriteLine("Sistema: troca de frequência com volta automática");
        long now = 1000;
        var asked = new List<string>();
        bool accept = true;
        ScreenService Fresh(out ScreenInfo s)
        {
            asked.Clear(); accept = true;
            var v = new ScreenService { Clock = () => now, Apply = (d, hz, save) => { lock (asked) asked.Add($"{hz}{(save ? " gravada" : "")}"); return accept; } };
            v.Fixture(s = new ScreenInfo { Name = "AOC", Device = "x", Hz = 60, Rates = new[] { 144, 60 } });
            return v;
        }
        // Sem a volta à interface, a releitura do PC de verdade no fim trocaria a lista: a demonstração a desliga.
        void Run(Task t) { var end = DateTime.UtcNow.AddSeconds(10); while (!t.IsCompleted && DateTime.UtcNow < end) Pump(20); t.GetAwaiter().GetResult(); }

        var one = Fresh(out var s1);
        Run(one.TryAsync(s1, 144));
        Check("a prova não é gravada no Windows", string.Join("/", asked) == "144" && one.Trial is { From: 60, To: 144 } && s1.Hz == 144 && one.SecondsLeft == 15, string.Join("/", asked));
        now += 14_900; one.Tick(); Pump(60);
        Check("aos 14,9 s ainda espera", one.Trial != null && one.SecondsLeft == 1);
        now += 200; one.Tick(); for (int i = 0; i < 50 && asked.Count < 2; i++) Pump(20);
        Check("aos 15 s volta sozinha", one.Trial == null && string.Join("/", asked) == "144/60 gravada", string.Join("/", asked));

        var two = Fresh(out var s2);
        Run(two.TryAsync(s2, 144));
        Run(two.KeepAsync());
        now += 60_000; two.Tick(); Pump(60);
        Check("confirmada fica gravada e não volta", string.Join("/", asked) == "144/144 gravada", string.Join("/", asked));

        var three = Fresh(out var s3);
        accept = false;
        var no = three.TryAsync(s3, 144); Run(no);
        Check("recusada: nada muda e não há contagem", !no.Result && three.Trial == null && s3.Hz == 60);
        var odd = three.TryAsync(s3, 75); Run(odd);
        Check("frequência fora da lista nem é pedida", !odd.Result && asked.Count == 1);

        var four = Fresh(out var s4);
        Run(four.TryAsync(s4, 144));
        four.Stop();
        Check("fechar o app no meio desfaz", string.Join("/", asked) == "144/60 gravada" && four.Trial == null);
    }

    static void Pump(int ms)
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) => { t.Stop(); frame.Continue = false; };
        t.Start();
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }

    /// <summary>A seção Sistema cabe na menor altura da ilha, com qualquer número de monitores, e cada peça no seu lugar.</summary>
    static void SystemPageFits(string? shots = null)
    {
        Console.WriteLine("Sistema cabe na ilha sem cortar");
        if (Application.Current == null) _ = new Application();
        var screens = Svc.Screens.All.ToList(); var lights = Svc.Brightness.Devices.ToList(); var linked = Svc.Bluetooth.Devices.ToList();
        var net = (Svc.Network.WifiOn, Svc.Network.Connected, Svc.Network.Ssid, Svc.Network.Wired, Svc.Network.Wireless, Svc.Network.InUse);
        var (radio, link) = (Svc.Bluetooth.RadioOn, Settings.Current.LinkScreens);
        ScreenInfo Tela(int i, bool laptop) => new() { Name = laptop ? "Tela do notebook" : "27G2WG" + i, Key = "m" + i, Device = "d" + i, Laptop = laptop, Primary = i == 0, Width = i == 2 ? 1080 : 1920, Height = i == 2 ? 1920 : 1080, Hz = 144, Rates = new[] { 144, 60 }, Picture = Demo.Dunes("#FF16306E", "#FFFF9AA8", "#FF101A3C") };
        try
        {
            Svc.Bluetooth.RadioOn = true;
            Svc.Network.WifiOn = true; Svc.Network.Connected = true; Svc.Network.Ssid = "Uma rede com o nome bem comprido 5G";
            Svc.Network.Wireless = new NetLink("w", true, true, 866_700_000, "192.168.0.24"); Svc.Network.Wired = null; Svc.Network.InUse = "w";
            // Cada letra é uma tela: N a do notebook, B com brilho, C também com contraste, x sem ajuste.
            foreach (string kinds in new[] { "", "N", "B", "NC", "Bx", "CCC", "NBCx" })
                foreach (var size in new[] { new Size(618, 208), new Size(860, 370) })
                {
                    Svc.Brightness.Devices.Clear();
                    for (int i = 0; i < kinds.Length; i++)
                        if (kinds[i] != 'x') Svc.Brightness.Devices.Add(new DisplayDevice { Name = "t" + i, Key = "M" + i, IsInternal = kinds[i] == 'N', Max = 100, Cur = (uint)(70 - i * 10), HasContrast = kinds[i] == 'C', CMax = 100, CCur = 60 });
                    Svc.Screens.Fixture(kinds.Select((k, i) => Tela(i, k == 'N')).ToArray());
                    if (kinds.Length == 0) Svc.Brightness.Devices.Clear();
                    var page = new SystemPage();
                    page.Rebuild();
                    foreach (string tab in new[] { "", "net", "bt", "mic" })
                    {
                        if (tab.Length > 0 && kinds != "NC") continue;
                        page.Pose(tab);
                        for (int pass = 0; pass < 3; pass++) { page.View.Measure(size); page.View.Arrange(new Rect(size)); page.View.UpdateLayout(); }
                        string name = $"{(kinds.Length == 0 ? "sem telas" : kinds)} {tab} {size.Width:0}x{size.Height:0}";
                        var cut = Overflow((FrameworkElement)page.View, size);
                        Check(name, cut.Count == 0, string.Join("; ", cut.Take(3)));
                        if (shots != null) Photo(name.Replace("  ", " "), page, size);
                    }
                    if (size.Width > 700) continue;
                    page.Pose("");
                    Check("  uma peça por tela, e a sem ajuste não oferece barra", page.Cards.Count == kinds.Length && page.Cards.Select((c, i) => (c.Light != null) == (kinds[i] != 'x')).All(x => x));
                }

            Svc.Screens.Fixture(Tela(0, true), Tela(1, false));
            Svc.Brightness.Devices.Clear();
            Svc.Brightness.Devices.Add(new DisplayDevice { Name = "a", Key = "nada-0", Max = 100, Cur = 80 });
            Svc.Brightness.Devices.Add(new DisplayDevice { Name = "b", Key = "M1", Min = 20, Max = 60, Cur = 20 });
            var p2 = new SystemPage(); p2.Rebuild();
            Check("brilho vai para a tela certa pela identidade, não pela ordem", p2.Cards[0].Light == null && p2.Cards[1].Light?.Name == "b" && p2.Cards[1].Level == 0);
            Check("cada unidade do monitor vira porcentagem", ScreenCard.Raw(.5, 20, 60) == 40 && ScreenCard.Part(40, 20, 60) == .5 && ScreenCard.Part(5, 5, 5) == 0);
            Check("o menu marca a frequência de agora", p2.Cards[0].Menu.SequenceEqual(new[] { ("144 Hz", true), ("60 Hz", false) }));

            // A pergunta dos 15 segundos, com um Windows de mentira: nenhuma tela é tocada.
            var real = Svc.Screens.Apply;
            try
            {
                Svc.Screens.Apply = (_, _, _) => true;
                p2.Pose("net");
                var trial = Svc.Screens.TryAsync(Svc.Screens.All[1], 60);
                for (int i = 0; i < 100 && !trial.IsCompleted; i++) Pump(20);
                p2.Rebuild();
                var z = new Size(618, 208); p2.View.Measure(z); p2.View.Arrange(new Rect(z)); p2.View.UpdateLayout();
                Check("a pergunta toma o lugar das telas e segura a ilha aberta", p2.Asking == "Manter 60 Hz em 27G2WG1?" && p2.KeepOpen && Overflow((FrameworkElement)p2.View, z).Count == 0, p2.Asking ?? "");
                if (shots != null) Photo("pergunta", p2, z);
                Svc.Screens.Stop();
                p2.Rebuild();
                Check("encerrada, as telas voltam", p2.Asking == null && !p2.KeepOpen);
            }
            finally { Svc.Screens.Apply = real; }

            // Telas inventadas, sem cabo por trás: o pedido de brilho não chega a monitor nenhum.
            Svc.Brightness.Devices[0].Key = "m0";
            Settings.Current.LinkScreens = false; p2.Rebuild(); p2.MoveFirst(.25);
            Check("separadas, cada uma tem o seu brilho", (Svc.Brightness.Devices[0].Cur, Svc.Brightness.Devices[1].Cur) == (25u, 20u));
            Settings.Current.LinkScreens = true; p2.MoveFirst(.5);
            Check("sincronizadas, as duas vão para a mesma porcentagem", (Svc.Brightness.Devices[0].Cur, Svc.Brightness.Devices[1].Cur) == (50u, 40u));

            Svc.Network.Wired = new NetLink("c", false, true, 1_000_000_000, "192.168.0.9"); Svc.Network.InUse = "c";
            p2.Rebuild(); Check("os dois ligados: Rede, com o cabo em uso", (p2.Rows.Net, p2.Rows.NetSub) == ("Rede", "Cabo em uso"), $"{p2.Rows}");
            Panel("rede com os dois");
            p2.OpenNet(true); Shoot("rede com os dois, no wifi"); p2.Pose("");
            Svc.Network.Wireless = null; Svc.Network.WifiOn = null;
            p2.Rebuild(); Check("PC de mesa no cabo: Ethernet", (p2.Rows.Net, p2.Rows.NetSub) == ("Ethernet", "Conectado"), $"{p2.Rows}");
            Panel("rede so com cabo");
            Svc.Network.WifiOn = false; Svc.Network.Wired = null; p2.Rebuild();
            Panel("wifi desligado");
            void Panel(string name)
            {
                p2.Pose("net"); Shoot(name); p2.Pose("");
            }
            void Shoot(string name)
            {
                var z = new Size(618, 208);
                p2.View.Measure(z); p2.View.Arrange(new Rect(z)); p2.View.UpdateLayout();
                var cut = Overflow((FrameworkElement)p2.View, z);
                Check("  " + name + " cabe", cut.Count == 0, string.Join("; ", cut.Take(3)));
                if (shots != null) Photo(name, p2, z);
            }
            var asked = typeof(BluetoothService).GetProperty("Missing")!; var tried = typeof(BluetoothService).GetProperty("Asked")!; object? wasTried = tried.GetValue(Svc.Bluetooth); var mic = typeof(AudioService).GetProperty("MicName")!;
            var (wasAsked, wasMic) = (asked.GetValue(Svc.Bluetooth), mic.GetValue(Svc.Audio));
            try
            {
                Svc.Bluetooth.RadioOn = null; asked.SetValue(Svc.Bluetooth, false); tried.SetValue(Svc.Bluetooth, false);
                p2.Rebuild(); Check("antes da resposta do Windows, continua Bluetooth", p2.Rows.Second == "Bluetooth");
                tried.SetValue(Svc.Bluetooth, true);
                p2.Rebuild(); Check("acesso negado não vira luz noturna", (p2.Rows.Second, p2.Rows.SecondSub) == ("Bluetooth", "Indisponível"));
                asked.SetValue(Svc.Bluetooth, true); mic.SetValue(Svc.Audio, "");
                p2.Rebuild(); Check("sem Bluetooth e sem microfone: luz noturna e Não Perturbe", (p2.Rows.Second, p2.Rows.Third) == ("Luz noturna", "Não Perturbe"), $"{p2.Rows}");
                if (shots != null) { var z = new Size(618, 208); p2.View.Measure(z); p2.View.Arrange(new Rect(z)); p2.View.UpdateLayout(); Photo("desktop sem bluetooth", p2, z); }
            }
            finally { asked.SetValue(Svc.Bluetooth, wasAsked); tried.SetValue(Svc.Bluetooth, wasTried); mic.SetValue(Svc.Audio, wasMic); }
        }
        finally
        {
            Svc.Screens.Fixture(screens.ToArray());
            Svc.Brightness.Devices.Clear(); Svc.Brightness.Devices.AddRange(lights);
            Svc.Bluetooth.Devices.Clear(); Svc.Bluetooth.Devices.AddRange(linked);
            (Svc.Network.WifiOn, Svc.Network.Connected, Svc.Network.Ssid, Svc.Network.Wired, Svc.Network.Wireless, Svc.Network.InUse) = net;
            (Svc.Bluetooth.RadioOn, Settings.Current.LinkScreens) = (radio, link);
        }

        // Textos e botões visíveis que passam da página, ou que receberam menos altura do que pediram.
        static List<string> Overflow(FrameworkElement root, Size size)
        {
            var bad = new List<string>();
            void Walk(DependencyObject o, bool rolls)
            {
                if (o is FrameworkElement { Visibility: not Visibility.Visible }) return;
                if (o is System.Windows.Controls.TextBlock or System.Windows.Controls.Button && o is FrameworkElement { ActualHeight: > 0 } e)
                {
                    var box = e.TransformToAncestor(root).TransformBounds(new Rect(e.RenderSize));
                    string what = e is System.Windows.Controls.TextBlock t ? t.Text : System.Windows.Automation.AutomationProperties.GetName(e);
                    if (box.Bottom > size.Height + .6 || box.Top < -.6 || !rolls && (box.Right > size.Width + .6 || box.Left < -3.6)) bad.Add($"\"{what}\" em {box}");
                    else if (e.DesiredSize.Height - e.Margin.Top - e.Margin.Bottom > e.ActualHeight + 1) bad.Add($"\"{what}\" espremido");
                }
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) Walk(VisualTreeHelper.GetChild(o, i), rolls || o is System.Windows.Controls.ScrollViewer);
            }
            Walk(root, false);
            // O corte vertical dentro das telas: a pilha de textos não pode passar da base.
            return bad;
        }

        void Photo(string file, SystemPage page, Size size)
        {
            var back = new DrawingVisual();
            using (var dc = back.RenderOpen()) dc.DrawRectangle(K.Bg, null, new Rect(size));
            var png = new System.Windows.Media.Imaging.RenderTargetBitmap((int)size.Width * 2, (int)size.Height * 2, 192, 192, PixelFormats.Pbgra32);
            png.Render(back); png.Render(page.View);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(png));
            Directory.CreateDirectory(shots!);
            using var stream = File.Create(Path.Combine(shots!, file + ".png"));
            encoder.Save(stream);
        }
    }
}
