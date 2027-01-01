using System.Windows.Media.Imaging;

namespace TzOrbity;

/// <summary>Conferência do Mixer (<c>--mixer-page</c>), sempre com som de mentira: o volume e as saídas do PC não são tocados.</summary>
public partial class App
{
    static MixerApp Pretend(string key, string name, float volume, bool active = true, bool muted = false)
    {
        bool system = key == "#system";
        var icon = system ? null : Demo.MixerIcon(name);
        return new MixerApp { Key = key, Name = name, Volume = volume, Active = active, Muted = muted, IsSystem = system, Icon = icon, Tint = MixerService.TintOf(icon) };
    }

    static readonly MixerDevice[] PretendOuts =
    {
        new("1", "Alto-falantes (Senary Audio)", true), new("2", "Fones (Galaxy Buds2)", false, "headphones"),
        new("3", "AOC 27G2 (NVIDIA High Definition Audio)", false, "monitor")
    };

    static readonly MixerDevice[] ManyOuts = PretendOuts.Concat(Enumerable.Range(1, 9).Select(i =>
        new MixerDevice("m" + i, i % 3 == 0 ? $"Caixa de som da sala de reunião número {i} (USB Audio Device)" : $"Fone {i} (Bluetooth)", false, i % 3 == 0 ? "speaker" : "headphones"))).ToArray();

    static MixerApp[] PretendApps() => new[] { Pretend("spotify", "Spotify", .72f), Pretend("tz", "TzOrbity", .38f), Pretend("#system", "Sons do sistema", .55f, false) };

    static async Task RunMixerPage(string dir, double scale)
    {
        Directory.CreateDirectory(dir);
        var s = Settings.Current;
        s.Style = IslandStyle.Classic; s.Animations = false; s.PinIsland = true; s.Modules["mixer"] = true;
        Settings.Apply();
        Svc.Mixer.Fixture(PretendApps(), PretendOuts);
        Svc.Mixer.MasterVolume = .84f;
        var win = new IslandWindow { RenderOnly = true, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000 };
        win.Show();
        win.ShotPage("mixer");
        win.ApplyShotState("expanded");
        await Task.Delay(300);
        var three = PretendApps();
        var muted = new[] { Pretend("spotify", "Spotify", .72f, muted: true), three[1], three[2] };
        var many = new[] { "Spotify", "Google Chrome", "Discord", "Steam Client WebHelper", "Um aplicativo com nome bem comprido", "TzOrbity", "Zoom", "Teams" }
            .Select((n, i) => Pretend("a" + i, n, .15f + i * .11f, i % 2 == 0)).Append(three[2]).ToArray();

        foreach (var (w, h) in new[] { (660d, 240d), (Placement.ManualMinWidth, Placement.ManualMinHeight), (520, 200), (900, 420) })
        {
            s.ExpandedWidth = w; s.ExpandedHeight = h; s.ManualSize = (w, h) != (660d, 240d);
            Settings.Apply();
            win.ApplyShotState("expanded");
            await Task.Delay(150);
            var page = win.LivePage as MixerPage ?? throw new InvalidOperationException("a seção não abriu");
            async Task Take(string name, MixerApp[] apps, MixerDevice[] outs, Action? then = null, bool masterMute = false)
            {
                Svc.Mixer.Fixture(apps, outs);
                Svc.Mixer.MasterVolume = .84f; Svc.Mixer.MasterMuted = masterMute;
                page.Hidden(); page.Shown();
                win.ApplyShotState("expanded");
                win.UpdateLayout();
                await Task.Delay(250);
                win.ApplyShotState("expanded");      // a prévia de tamanho dos Ajustes recolhe a ilha uns segundos depois de mudar a medida
                page.ShotMenu(false);
                then?.Invoke();
                win.UpdateLayout();
                Shot.Save((FrameworkElement)win.Content, win.Width, win.Height, dir, $"mixer-{w:0}x{h:0}-{name}", scale);
            }
            void Sound(bool over) { foreach (var row in page.Rows.Take(2)) row.Bar.ShotPose(.8, over && ReferenceEquals(row, page.Rows[0])); page.Dial.ShotPose(.6); }
            await Take("tres", three, PretendOuts);
            await Take("som", three, PretendOuts, () => Sound(true));
            await Take("mudo", muted, PretendOuts, masterMute: true);
            await Take("um-aparelho", three.Take(1).ToArray(), PretendOuts.Take(1).ToArray());
            await Take("muitos", many, PretendOuts);
            await Take("saidas", three, PretendOuts, () => page.ShotMenu(true));
            Svc.Mixer.FailSwitch = true;
            await Take("falhou", three, PretendOuts, () => { page.ShotMenu(true); page.Menu.Items.Last().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); page.ShotMenu(false); });
            Svc.Mixer.FailSwitch = false;
            await Take("um-aparelho-aberto", three.Take(1).ToArray(), PretendOuts.Take(1).ToArray(), () => page.ShotMenu(true));
            await Take("muitas-saidas", three, ManyOuts, () => page.ShotMenu(true));
            await Take("vazio", Array.Empty<MixerApp>(), PretendOuts);
            await Take("trocando", three, PretendOuts, () => page.Dial.ShotSwap(LevelDial.Swap * .3));
        }
        win.Close();
        Console.WriteLine("mixer: folhas prontas");
    }

    /// <summary>Na tela, com mouse e som de mentira.</summary>
    async void RunMixerPageLive(string dir, string[] args)
    {
        int code = 1;
        try
        {
            Directory.CreateDirectory(dir);
            if (args.Contains("--colors"))
            {
                // Só leitura: que cor sai do ícone de cada app que está usando o som agora.
                Svc.Mixer.Refresh(devices: true);
                foreach (var a in Svc.Mixer.Apps) Console.WriteLine($"{a.Name}: {a.Tint} · {a.Volume:P0}{(a.Muted ? " mudo" : "")} · ícone {(a.Icon == null ? "não" : "sim")}");
                code = 0;
                return;
            }
            var s = Settings.Current;
            s.Style = IslandStyle.Classic; s.Animations = true; s.PinIsland = true; s.Modules["mixer"] = true;
            var apps = PretendApps();
            Svc.Mixer.Fixture(apps, PretendOuts);
            Svc.Mixer.MasterVolume = .84f;
            bool ok = Svc.Mixer.Pretend;
            void Say(bool good, string what) { ok &= good; Console.WriteLine((good ? "ok     " : "FALHOU ") + what); }
            var win = new IslandWindow();
            win.Show();
            await Task.Delay(900);
            win.OpenPage("mixer");
            await Task.Delay(2500);
            var page = win.LivePage as MixerPage ?? throw new InvalidOperationException("a seção não abriu");
            var body = win.BodyOnScreen().Body;
            var area = new System.Drawing.Rectangle((int)body.Left, (int)body.Top, (int)body.Width, (int)body.Height);
            Task Photo(string name) => Task.Run(() => Shot.CaptureRect(area, dir, name));
            async Task<double> Cost(double seconds)
            {
                var me = Process.GetCurrentProcess();
                var cpu = me.TotalProcessorTime; var wall = Stopwatch.StartNew();
                await Task.Delay((int)(seconds * 1000)); me.Refresh();
                return (me.TotalProcessorTime - cpu).TotalSeconds / wall.Elapsed.TotalSeconds * 100;
            }
            Point On(FrameworkElement e, double x = .5, double y = .5) => e.PointToScreen(new Point(e.ActualWidth * x, e.ActualHeight * y));
            var hand = new FakeMouse(page.View);
            void Move(Point p) => hand.Move(p);
            Task Click(Point p, int hold = 50) => hand.Click(p, hold);
            // O Button do WPF confere o botão do mouse de verdade: aqui vale o clique dele, sem o ponteiro.
            async Task Push(Button b) { b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); await Task.Delay(60); }
            var away = page.View.PointToScreen(new Point(page.View.ActualWidth / 2, 12));

            Move(away); await Task.Delay(500);
            Say(MotionHost.Active.Contains("Beat"), "com som, as ondas correm");
            await Task.Delay(3000);      // a ilha acabou de abrir: medir antes disso conta a partida, não a seção
            Console.WriteLine($"       com som: {await Cost(3):0.0}% e {await Cost(3):0.0}% de um núcleo · {MotionHost.Active}");
            await Photo("mixer-live-som");
            foreach (var a in apps) a.Active = false;
            Svc.Mixer.MasterMuted = true; await Task.Delay(1700);
            Svc.Mixer.MasterMuted = false;
            foreach (var row in page.Rows) row.Bar.PushLevel(0);
            // O volume geral de mentira sempre zumbe: calado, tudo para.
            Svc.Mixer.MasterMuted = true; page.Rebuild(); await Task.Delay(1800);
            Say(!MotionHost.Active.Contains("Beat"), "sem som, ninguém pede quadros: " + MotionHost.Active);
            Console.WriteLine($"       custo em silêncio: {await Cost(3):0.0}% e {await Cost(3):0.0}% de um núcleo");
            Svc.Mixer.MasterMuted = false;

            var bar = page.Rows[0].Bar;
            Move(On(bar, .3)); await Task.Delay(500);
            Say(bar.Live.Over > .95, "mouse em cima engrossa a barra");
            await Click(On(bar, .2), 90);
            double mid = bar.Live.Shown;
            await Task.Delay(700);
            Say(apps[0].Volume < .4 && mid > apps[0].Volume + .02 && Math.Abs(bar.Live.Shown - apps[0].Volume) < .01, $"clicar longe corre até lá, sem saltar ({mid:0.00} a caminho de {apps[0].Volume:0.00})");
            Move(away); await Task.Delay(500);
            Say(bar.Live.Over < .05, "e afina quando ele sai");
            // O que está por cima no meio de cada botão é ele mesmo?
            bool Hits(Button b)
            {
                var root = (FrameworkElement)win.Content;
                var hit = root.InputHitTest(root.PointFromScreen(On(b))) as DependencyObject;
                while (hit != null && hit != b) hit = hit is Visual ? VisualTreeHelper.GetParent(hit) : LogicalTreeHelper.GetParent(hit);
                return hit == b;
            }
            Say(page.Rows.All(r => Hits(r.Mute)) && Hits(page.DeviceButton) && Hits(page.MasterMute), "nada cobre os botões de silenciar nem o seletor");
            Move(On(page.Dial, .5, .04)); hand.Press(); await Task.Delay(60);
            float top = Svc.Mixer.MasterVolume;
            var side = On(page.Dial, .06, .5); Move(side); await Task.Delay(60); hand.Release(); await Task.Delay(500);
            Say(Math.Abs(top - .5f) < .06 && Svc.Mixer.MasterVolume < .3f, $"arrastar no dial muda o volume geral ({top:0.00} e {Svc.Mixer.MasterVolume:0.00})");
            Move(away); await Task.Delay(100);
            // Uma leitura só, com hora marcada, às vezes pegava o fim do balanço da mola: vale ter visto o meio do caminho.
            var push = Push(page.Rows[0].Mute);
            double half = 0;
            for (int i = 0; i < 25 && half is not (> .05 and < .95); i++) { half = page.Rows[0].Sign.Off; await Task.Delay(5); }
            await push;
            await Task.Delay(900);
            Say(apps[0].Muted && half is > .05 and < .95 && bar.Live.Gray > .99, $"silenciar: o ícone se transforma ({half:0.00}) e a barra perde a cor");
            await Photo("mixer-live-mudo");
            await Push(page.Rows[0].Mute); await Task.Delay(700);
            Say(!apps[0].Muted && bar.Live.Gray < .01, "e volta");

            var discord = Pretend("discord", "Discord", .6f);
            Svc.Mixer.Fixture(new[] { apps[0], apps[1], discord, apps[2] }, PretendOuts); page.Rebuild();
            await Task.Delay(120);
            Say(page.Rows.Count == 4 && page.Rows[2].Openness is > 0 and < 1, "app novo: a linha se abre no lugar dela");
            await Photo("mixer-live-linha-nova");
            await Task.Delay(800);
            Svc.Mixer.Fixture(apps, PretendOuts); page.Rebuild(); await Task.Delay(100);
            Say(page.Rows.Count == 4 && page.Rows[2].Leaving, "app fechado: a linha encolhe");
            Svc.Mixer.Fixture(new[] { apps[0], apps[1], discord, apps[2] }, PretendOuts); page.Rebuild(); await Task.Delay(700);
            Say(page.Rows.Count == 4 && page.Rows[2] is { Leaving: false, Openness: > .99 }, "se ele volta no meio, a linha reabre");
            Svc.Mixer.Fixture(apps, PretendOuts); page.Rebuild(); await Task.Delay(1000);
            Say(page.Rows.Count == 3, "e some no fim");

            await Push(page.DeviceButton); await Task.Delay(500);
            Say(page.Menu.IsOpen && page.Menu.Items.Count() == 3, "o seletor abre com as saídas");
            Say(page.Menu.Items.All(Hits), "e dá para clicar em cada uma");
            await Photo("mixer-live-saidas");
            await Click(On(bar, .1)); await Task.Delay(400);
            Say(!page.Menu.IsOpen, "clicar fora fecha");
            await Push(page.DeviceButton); await Task.Delay(500);
            await Push(page.Menu.Items.First(b => b.ToolTip is string t && t.Contains("Buds")));
            Say(page.Dial.Renewing && Svc.Mixer.DeviceName.Contains("Buds"), "trocar a saída anima o dial: " + Svc.Mixer.DeviceName);
            await Task.Delay(150); await Photo("mixer-live-trocando");
            await Task.Delay(1500);
            Say(!page.Dial.Renewing && Math.Abs(page.Dial.Live.Shown - Svc.Mixer.MasterVolume) < .01 && !page.Menu.IsOpen, $"e ele assenta no volume do aparelho novo ({page.Dial.Live.Shown:0.00})");
            win.CycleToggle(); await Task.Delay(1500);
            Say(!MotionHost.Active.Contains("Beat"), "ilha fechada: " + MotionHost.Active);
            code = ok ? 0 : 1;
        }
        catch (Exception ex) { Log.Write(ex); Console.WriteLine(ex); }
        ExitHarness(code);
    }
}
