using System.Globalization;

namespace TzOrbity;

/// <summary>Executa o que o Orb entendeu e devolve a resposta que aparece no balão. Roda na thread da ilha.</summary>
public static class OrbActions
{
    static readonly CultureInfo Pt = new("pt-BR");

    static readonly Dictionary<string, (string Name, string Address)> Sites = new()
    {
        ["youtube"] = ("YouTube", "www.youtube.com"), ["netflix"] = ("Netflix", "www.netflix.com"), ["instagram"] = ("Instagram", "www.instagram.com"), ["facebook"] = ("Facebook", "www.facebook.com"),
        ["gmail"] = ("Gmail", "mail.google.com"), ["google"] = ("Google", "www.google.com"), ["tiktok"] = ("TikTok", "www.tiktok.com"), ["twitch"] = ("Twitch", "www.twitch.tv"), ["twitter"] = ("X", "x.com"),
    };

    /// <summary>Valor final em porcentagem: o pedido ou o atual mais o passo, sempre entre 0 e 100.</summary>
    internal static int Level(OrbCommand c, int current) => Math.Clamp(c.To ?? current + c.By, 0, 100);

    static int Percent(uint value, uint min, uint max) =>
        max <= min ? 0 : (int)Math.Round(100.0 * (Math.Clamp(value, min, max) - min) / (max - min));
    static uint Raw(int percent, uint min, uint max) => min + (uint)Math.Round(percent / 100.0 * (max - min));

    /// <summary>As telas de que o pedido fala, entre as que aceitam o ajuste. <paramref name="chosen"/> = a do widget Monitores.</summary>
    internal static List<DisplayDevice> Targets(IReadOnlyList<DisplayDevice> all, OrbScreen screen, string? chosen)
    {
        var usable = all.Where(d => d.Max > d.Min).ToList();
        if (screen == OrbScreen.All) return usable;
        var one = screen switch
        {
            OrbScreen.Primary => usable.FirstOrDefault(d => d.Primary),
            OrbScreen.Internal => usable.FirstOrDefault(d => d.IsInternal),
            OrbScreen.First => usable.FirstOrDefault(d => d.IsInternal) ?? usable.FirstOrDefault(d => d.Primary),
            // Com três telas, "o segundo monitor" é o que o usuário escolheu no widget, se for um deles.
            OrbScreen.Secondary => DisplayDevice.Seconds(usable) is var others ? others.FirstOrDefault(d => d.Key.Length > 0 && d.Key == chosen) ?? others.FirstOrDefault() : null,
            _ => DisplayDevice.Pick(usable, chosen)
        };
        return one == null ? new() : new() { one };
    }

    public static async Task<(string Title, string Text)> RunAsync(OrbCommand c)
    {
        var s = Settings.Current;
        switch (c.Verb)
        {
            case OrbVerb.Brightness or OrbVerb.Contrast:
                return await ScreensAsync(c);

            case OrbVerb.Volume:
            {
                int now = Level(c, (int)Math.Round(Svc.Audio.Volume * 100));
                // Abaixar não religa o som de quem o tinha desligado.
                if (Svc.Audio.Muted && c.To == null && c.By < 0) { Svc.Audio.Volume = now / 100f; return ($"Volume em {now}%", "O som continua desligado."); }
                Svc.Audio.SetLevel(now / 100d);
                return ($"Volume em {now}%", "");
            }
            case OrbVerb.Mute: Svc.Audio.Muted = true; return ("Som desligado", "Diga \"ativar o som\" para voltar.");
            case OrbVerb.Unmute: Svc.Audio.Muted = false; return ("Som ligado", "");

            case OrbVerb.Play or OrbVerb.Pause or OrbVerb.Next or OrbVerb.Previous or OrbVerb.NowPlaying:
                return Music(c.Verb);

            case OrbVerb.Timer:
                if (c.To > OrbGrammar.LongestTimer) return ("Não consigo um timer tão longo", "O máximo é " + OrbGrammar.TimeText(OrbGrammar.LongestTimer) + ".");
                int time = Math.Clamp(c.To ?? s.TimerMinutes * 60 + s.TimerSeconds, OrbGrammar.ShortestTimer, OrbGrammar.LongestTimer);
                Svc.Focus.TimerBegin(time / 60, time % 60);
                return ("Timer de " + OrbGrammar.TimeText(time), time < 60 ? "" : $"Termina às {DateTime.Now.AddSeconds(time):HH:mm}.");
            case OrbVerb.TimerStop:
                if (!Svc.Focus.Timer.Touched) return ("Nenhum timer ligado", "");
                Svc.Focus.TimerReset();
                return ("Timer cancelado", "");
            case OrbVerb.PomodoroStart:
                if (!Svc.Focus.Pomo.Running) Svc.Focus.PomoToggle();
                return ("Pomodoro ligado", $"{Svc.Focus.Pomo.PhaseLabel}: faltam {Math.Ceiling(Svc.Focus.Pomo.Remaining.TotalMinutes)} min.");
            case OrbVerb.PomodoroStop:
                if (!Svc.Focus.Pomo.Running) return ("O pomodoro já está parado", "");
                Svc.Focus.PomoToggle();
                return ("Pomodoro pausado", "");

            case OrbVerb.DndOn or OrbVerb.DndOff:
                if (c.Verb == OrbVerb.DndOn) Dnd.On(Dnd.UntilOff); else Dnd.Off();
                return c.Verb == OrbVerb.DndOn ? ("Não Perturbe ligado", "Os avisos esperam até você desligar.") : ("Não Perturbe desligado", "");

            case OrbVerb.Open: IslandWindow.Instance?.OpenPage(c.Arg); return (Modules.Title(c.Arg), "");
            case OrbVerb.Close: IslandWindow.Instance?.Collapse(); return ("Ilha fechada", "");
            case OrbVerb.Settings: IslandWindow.Instance?.OpenSettings(); return ("Configurações", "");
            case OrbVerb.Launch:
                if (s.Shortcuts.FirstOrDefault(x => x.Name == c.Arg) is not { } shortcut) return ("Atalho não encontrado", c.Arg);
                return ShortcutBook.Run(shortcut) ? ("Abrindo " + shortcut.Name, "") : ("Não consegui abrir " + shortcut.Name, "");
            case OrbVerb.App:
                if (AppCatalog.Find(await AppCatalog.LoadAsync(), c.Arg) is not { } app) return ("Não encontrei esse programa", c.Arg);
                AppCatalog.Open(app);
                return ("Abrindo " + app.Name, "");
            case OrbVerb.Quit:
                InstalledApp? target = null;
                if (c.Arg == "navegador")
                {
                    var installed = await AppCatalog.LoadAsync();
                    var shown = await Task.Run(AppWindows.All);
                    var open = OrbSense.Browsers.Select(b => installed.FirstOrDefault(i => OrbGrammar.Plain(i.Name) == b)).OfType<InstalledApp>().Where(i => shown.Any(w => AppWindows.Belongs(w, i))).Distinct().ToList();
                    if (open.Count != 1) return open.Count == 0 ? ("Nenhum navegador aberto", "") : ("Qual navegador?", "Estão abertos: " + string.Join(", ", open.Select(i => i.Name)) + ".");
                    target = open[0];
                }
                else if (c.Arg.Length > 0 && (target = AppCatalog.Find(await AppCatalog.LoadAsync(), c.Arg)) == null) return ("Não encontrei esse programa", c.Arg);
                var windows = target != null ? await Task.Run(() => AppWindows.All().Where(w => AppWindows.Belongs(w, target)).ToList()) : (c.Text.Length > 0 ? AppWindows.Again(c.Text) : AppWindows.Front()) is { } front ? [front] : [];
                string called = target?.Name ?? (windows.Count == 0 ? "" : windows[0].Name);
                if (windows.Count == 0) return target != null ? (target.Name + " não está aberto", "") : ("Nenhum aplicativo na frente", "Diga o nome, como \"fecha o Chrome\".");
                return await AppWindows.CloseAsync(windows) switch
                {
                    AppWindows.Ending.Closed => ("Fechei " + called, ""),
                    AppWindows.Ending.Asking => (called + " ainda está aberto", "Veja se ele está perguntando algo antes de fechar."),
                    _ => ("Não consegui fechar " + called, "Ele foi aberto como administrador. Feche pela janela dele.")
                };
            case OrbVerb.Browse when Sites.TryGetValue(c.Arg, out var site):
                Process.Start(new ProcessStartInfo("https://" + site.Address) { UseShellExecute = true })?.Dispose();
                return ("Abrindo " + site.Name, "");
            case OrbVerb.Browse:
                Process.Start(new ProcessStartInfo("https://www.google.com/search?q=" + Uri.EscapeDataString(c.Arg)) { UseShellExecute = true })?.Dispose();
                return ("Abri a pesquisa no navegador", c.Arg);

            case OrbVerb.Water:
                if (Svc.Water.Glasses >= Svc.Water.Goal) return ("Meta de água já batida", $"{Svc.Water.Goal} copos hoje.");
                int cups = Math.Clamp(c.By, 1, Svc.Water.Goal - Svc.Water.Glasses);
                Svc.Water.Set(Svc.Water.Glasses + cups);
                return (cups == 1 ? "Copo de água anotado" : cups + " copos de água anotados", $"{Svc.Water.Glasses} de {Svc.Water.Goal} hoje.");

            case OrbVerb.Time: return (DateTime.Now.ToString("HH:mm", Pt), "");
            case OrbVerb.Date:
                string day = DateTime.Now.ToString("dddd, d 'de' MMMM", Pt);
                return (char.ToUpper(day[0], Pt) + day[1..], "");
            case OrbVerb.Weather:
                if (!s.WeatherOn) return ("O clima está desligado", "Ligue em Configurações, Integrações.");
                return Svc.Weather.Ok ? ($"{Math.Round(Svc.Weather.Temp)}° em {s.City}", WeatherService.Label(Svc.Weather.Code)) : ("O clima ainda não chegou", "Confira a internet.");
            case OrbVerb.Battery:
                return Svc.Battery.HasBattery ? ($"Bateria em {Svc.Battery.Percent}%", Svc.Battery.Charging ? "Carregando." : "") : ("Este PC não tem bateria", "");
        }
        return ("", "");
    }

    static async Task<(string, string)> ScreensAsync(OrbCommand c)
    {
        await Svc.Brightness.EnsureAsync();
        bool contrast = c.Verb == OrbVerb.Contrast;
        var found = Targets(Svc.Brightness.Devices, c.Screen, Settings.Current.HomeMonitor);
        var screens = contrast ? found.Where(d => d.HasContrast).ToList() : found;
        if (screens.Count == 0)
            return found.Count > 0 ? ("Essa tela não deixa mudar o contraste", Where(found[0]))
                : ("Não encontrei essa tela", "Ela precisa estar ligada e aceitar controle de brilho pelo cabo (DDC/CI, no menu do monitor).");
        var values = new List<int>();
        foreach (var d in screens)
        {
            if (contrast)
            {
                int value = Level(c, Percent(d.CCur, d.CMin, d.CMax));
                Svc.Brightness.SetContrast(d, Raw(value, d.CMin, d.CMax));
                values.Add(value);
            }
            else
            {
                int value = Level(c, Percent(d.Cur, d.Min, d.Max));
                Svc.Brightness.SetBrightness(d, Raw(value, d.Min, d.Max));
                values.Add(value);
            }
        }
        string noun = contrast ? "Contraste" : "Brilho";
        // Um passo em várias telas pode dar um valor para cada uma.
        return ($"{noun} em {string.Join(" e ", values.Distinct().Select(v => v + "%"))}", screens.Count > 1 ? "Todas as telas" : Where(screens[0]));
    }

    /// <summary>Qual tela mudou, do jeito que se fala dela, com o modelo ao lado.</summary>
    static string Where(DisplayDevice d) =>
        d.IsInternal ? "Tela do notebook" : d.Name == "Monitor externo" ? d.Name : $"Monitor externo ({d.Name})";

    static (string, string) Music(OrbVerb verb)
    {
        var m = Svc.Media;
        if (!m.HasSession) return ("Nada tocando agora", "Abra um player primeiro.");
        if (verb == OrbVerb.Next && !m.CanNext || verb == OrbVerb.Previous && !m.CanPrev)
            return (m.Watching ? "Não dá para trocar este vídeo" : "Não dá para trocar esta música", "O player não oferece essa opção.");
        if (verb == OrbVerb.Pause && m.Playing && !m.CanPause)
        {
            m.PlayPause();      // leva à janela dele
            return ("Pause no navegador", "A ilha não alcança este vídeo. A janela dele está na frente.");
        }
        switch (verb)
        {
            case OrbVerb.Play: if (!m.Playing) m.PlayPause(); break;
            case OrbVerb.Pause: if (m.Playing) m.PlayPause(); break;
            case OrbVerb.Next: m.Next(); break;
            case OrbVerb.Previous: m.Prev(); break;
        }
        return Playing(verb, m.Watching, m.Title, m.Artist);
    }

    /// <summary>A resposta, com o nome certo: vídeo não é música.</summary>
    internal static (string Title, string Text) Playing(OrbVerb verb, bool video, string title, string artist) => verb switch
    {
        OrbVerb.Play => (video ? "Vídeo rodando" : "Tocando", title),
        OrbVerb.Pause => (video ? "Vídeo pausado" : "Música pausada", title),
        OrbVerb.Next => (video ? "Próximo vídeo" : "Próxima música", ""),
        OrbVerb.Previous => (video ? "Vídeo anterior" : "Música anterior", ""),
        _ => (title, artist)
    };
}
