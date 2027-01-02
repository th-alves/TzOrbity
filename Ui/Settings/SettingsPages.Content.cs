using System.Windows.Automation;

namespace TzOrbity;

/// <summary>Grupo CONTEÚDO: seções, foco, mídia, notificações e integrações.</summary>
sealed partial class SettingsPage
{
    // ---------------- Seções ----------------

    /// <summary>A página do quadro; os testes e o --shot mexem nele por aqui.</summary>
    internal SectionsBoard? Board { get; private set; }

    public void ModulesPage()
    {
        string names = string.Join(" ", Modules.All.Select(m => Modules.Title(m.Id)));
        var entry = new SettingEntry(_def.Id, _def.Title, "Barra da ilha", "Seções na barra", "Ligue só as que você usa e arraste para mudar a ordem.",
            "módulos arrastar ordem prévia restaurar padrão ocultar câmera espelho voz brilho tela bluetooth wi-fi wifi bateria microfone volume notas tarefas calendário copiar arquivos chuva sons " + names);
        var row = new SettingsRow(entry, "", "", null, null);
        row.Divider.Visibility = Visibility.Collapsed;
        var board = Board = new SectionsBoard(() => Changed(SettingsChange.Modules), id => IslandWindow.Instance?.TryPage(id));
        row.Children.Add(board);
        Rows.Add(row);
        Root.Children.Add(row);
        HeaderAction = board.Restore;
        _syncs.Add(board.Sync);
        _show.Add(() => board.Live(true));
        _hide.Add(() => { board.Cancel(); board.Live(false); });
    }

    // ---------------- Foco e timers ----------------

    public void FocusPage()
    {
        var pomodoro = Section("Pomodoro");
        var d = new AppSettings();
        Slider(pomodoro, "Foco", "Quanto dura cada período de concentração.", 5, 90, () => S.FocusMinutes, v => S.FocusMinutes = (int)v, d.FocusMinutes, "min",
            SettingsChange.Service, keys: "duração pomodoro");
        Slider(pomodoro, "Pausa curta", "O descanso entre um foco e outro.", 1, 30, () => S.ShortBreakMinutes, v => S.ShortBreakMinutes = (int)v, d.ShortBreakMinutes, "min",
            SettingsChange.Service, keys: "duração pomodoro");
        Slider(pomodoro, "Pausa longa", "O descanso maior, depois de alguns focos.", 5, 60, () => S.LongBreakMinutes, v => S.LongBreakMinutes = (int)v, d.LongBreakMinutes, "min",
            SettingsChange.Service, keys: "duração pomodoro");
        Slider(pomodoro, "Focos até a pausa longa", "Depois de quantos focos vem o descanso maior.", 2, 8, () => S.SessionsBeforeLongBreak, v => S.SessionsBeforeLongBreak = (int)v,
            d.SessionsBeforeLongBreak, "", SettingsChange.Service, keys: "sessões pomodoro");
        Switch(pomodoro, "Continuar sozinho", "A pausa e o próximo foco começam sem você precisar clicar.",
            () => S.AutoStartNextPhase, v => S.AutoStartNextPhase = v, SettingsChange.Service, "pomodoro");

    }

    // ---------------- Mídia ----------------

    public void MediaAndSound()
    {
        var media = Section("Mídia");
        Switch(media, "Capa como fundo", "A capa da música vira o fundo da página Mídia, com as bordas borradas.",
            () => S.MediaBlurBackground, v => S.MediaBlurBackground = v, SettingsChange.Service, "capa desfoque vidro");
        Switch(media, "Capa inteira", "Mostra a imagem sem cortar. Podem sobrar faixas nas bordas.",
            () => S.CoverContain, v => S.CoverContain = v, SettingsChange.Service, "arte thumbnail");
        Switch(media, "Cores da capa nas ondas", "As ondas de som e a barra de progresso usam a cor da capa.",
            () => S.DynamicCoverColor, v => S.DynamicCoverColor = v, SettingsChange.Service, "cor dinâmica espectro");
        Switch(media, "Letras das músicas",
            "A letra acompanha a música. Para buscar, o título, o artista, o álbum e a duração vão para o site LRCLIB.",
            () => S.LyricsOn, v => S.ChooseOnline(s => s.LyricsEnabled = v), SettingsChange.Service, "música lrclib internet");
#if !LOJA
        Switch(media, "Mais letras",
            "Procura também no site LRCMux, que tem mais músicas e acompanha palavra por palavra. Vão o título, o artista e a duração.",
            () => S.LyricsMoreOn, v => S.ChooseOnline(s => { s.LyricsMoreEnabled = v; if (v) s.LyricsEnabled = true; }), SettingsChange.Service, "música lrcmux internet karaokê");
#endif
        Switch(media, "Capas de vídeo",
            "Mostra a imagem do vídeo que toca no navegador. Para isso, o título vai para o YouTube, ou o endereço do vídeo para o site dele.",
            () => S.VideoCoversOn, v => S.ChooseOnline(s => s.VideoCoversEnabled = v), SettingsChange.Service, "miniatura youtube internet");
    }

    // ---------------- Notificações ----------------

    public void Notifications()
    {
        var alerts = Section("Avisos");
        Switch(alerts, "Mostrar avisos na ilha", "A ilha cresce um pouco quando chega um aviso.",
            () => S.BannerEnabled, v => S.BannerEnabled = v, SettingsChange.Service, "banner notificação");
        Slider(alerts, "Duração do aviso", "Quanto tempo ele fica na tela.", 2, 12, () => S.BannerSeconds, v => S.BannerSeconds = v, new AppSettings().BannerSeconds, "s",
            SettingsChange.Service, keys: "banner tempo", when: () => S.BannerEnabled, decimals: 1);
        Switch(alerts, "Mostrar o conteúdo do aviso", "Desligado, o texto das mensagens não aparece na tela.",
            () => S.NotificationPreview, v => S.NotificationPreview = v, SettingsChange.Service, "privacidade prévia");
        int sample = 0;
        var see = Row(alerts, "Ver um exemplo", "Mostra um aviso de exemplo. Cada clique mostra um tipo diferente.",
            SettingsUi.MakeButton("Mostrar", () => { _win.Flush(); Hub.Preview(Demo.Notice(sample++)); }), "testar notificação banner");
        _syncs.Add(() => see.SetActive(S.BannerEnabled));

        var clearChoices = AppSettings.InboxClearIntervals;
        string[] clearLabels = clearChoices.Select(x => x switch
        {
            0 => "Nunca",
            60 => "1 hora",
            1440 => "1 dia",
            >= 60 => $"{x / 60} horas",
            _ => $"{x} minutos"
        }).ToArray();
        var autoClear = new Dropdown("Limpeza automática") { Width = 200, VerticalAlignment = VerticalAlignment.Center };
        void SyncClear() => autoClear.SetItems(clearLabels, Array.IndexOf(clearChoices, S.InboxAutoClearMinutes), true);
        SyncClear();
        autoClear.Picked += i =>
        {
            S.InboxAutoClearMinutes = clearChoices[i];
            Changed(SettingsChange.Service);
        };
        Row(alerts, "Limpeza automática", "Os avisos somem da ilha depois desse tempo. No Windows eles continuam.",
            autoClear, "notificações inbox limpar apagar expirar antigos tempo minutos horas dia");
        _syncs.Add(SyncClear);

        Action<string> cleared = _ => { };
        Row(alerts, "Limpar avisos agora", "Apaga todos os avisos guardados na ilha.",
            SettingsUi.MakeButton("Limpar", () => { Hub.ClearInbox(); cleared("Avisos apagados."); }), "notificações inbox apagar");
        cleared = alerts.Status();

        var sound = Section("Som dos avisos");
        Switch(sound, "Tocar som nos avisos", "Vale também para o fim dos timers.", () => S.SoundsEnabled, v => S.SoundsEnabled = v, SettingsChange.Service, "som áudio");
        Slider(sound, "Volume", "", 5, 100, () => Math.Round(S.SoundVolume * 100), v => S.SoundVolume = v / 100,
            Math.Round(new AppSettings().SoundVolume * 100), "%", SettingsChange.Service, keys: "som áudio", when: () => S.SoundsEnabled);
        var test = Row(sound, "Testar som", "Toca o som dos avisos no volume escolhido.",
            SettingsUi.MakeButton("Tocar", () => { _win.Flush(); SoundFx.Alarm(); }), "som alarme volume");
        _syncs.Add(() => test.SetActive(S.SoundsEnabled));

        var windows = Section("Windows");
        var listen = Switch(windows, "Receber avisos do Windows", "", () => S.ListenWindowsNotifications, v => S.ListenWindowsNotifications = v,
            SettingsChange.Service, "central de notificações");
#if !LOJA
        Switch(windows, "Só a ilha avisa", "O Windows para de mostrar e tocar os avisos, para você não receber tudo em dobro. Ao fechar o TzOrbity, volta ao normal.",
            () => S.OnlyIslandNotifies, v => S.AnswerAlerts(v), SettingsChange.Service, "duplicado balão windows duas vezes",
            () => S.ListenWindowsNotifications && S.BannerEnabled);
#endif
        void Status() => listen.SetHelp("Situação: " + Svc.WinNotifs.Status + (S.ListenWindowsNotifications && Hub.HoldReason() is { Length: > 0 } why ? $". Agora não aparecem: {why}." : ""));
        void Later() => listen.Dispatcher.BeginInvoke(() => Status());
        _syncs.Add(Status);
        _show.Add(() => { Svc.WinNotifs.StatusChanged += Later; Svc.Audio.MicChanged += Later; Hub.HeldChanged += Later; Status(); });
        _hide.Add(() => { Svc.WinNotifs.StatusChanged -= Later; Svc.Audio.MicChanged -= Later; Hub.HeldChanged -= Later; });
        Row(windows, "Falta o aviso de algum programa?", "Abra o Windows e veja se as notificações desse programa estão ligadas.",
            SettingsUi.MakeButton("Abrir no Windows", () => { if (!Settings.Ephemeral) Process.Start(new ProcessStartInfo("ms-settings:notifications") { UseShellExecute = true })?.Dispose(); }), "permissão permissões central windows");

        var chat = Section("WhatsApp");
        Switch(chat, "Responder pela ilha", "Responda a mensagem direto pela ilha. Depois de enviar, o aviso some.",
            () => S.ReplyWhatsApp, v => S.ReplyWhatsApp = v, SettingsChange.Service, "whatsapp mensagem resposta", () => S.ListenWindowsNotifications && S.BannerEnabled);
        Row(chat, "Ver como fica", "Mostra uma mensagem de exemplo. Nada é enviado.",
            SettingsUi.MakeButton("Mostrar", () => { _win.Flush(); Hub.Preview(Demo.Message); }), "whatsapp testar exemplo");

    }

    // ---------------- Integrações ----------------

    public void Integrations()
    {
        CitySection();

        var calendars = Section("Calendários");
        var ics = Field("Seus calendários, um endereço por linha", () => string.Join("\n", S.IcsUrls.Where(u => !SealedList.Locked(u))),
            v => S.IcsUrls = v.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Concat(S.IcsUrls.Where(SealedList.Locked)).ToList(), multiline: true);
        Row(calendars, "Seus calendários", "Cole abaixo o endereço do calendário, um por linha. Ele começa com https e costuma terminar em .ics. Para achar:\n"
            + "Google Agenda, no computador: Configurações, clique na sua agenda, \"Integrar agenda\" e copie o \"Endereço secreto no formato iCal\".\n"
            + "Outlook na internet: Configurações, Calendário, \"Calendários compartilhados\", \"Publicar um calendário\" e copie o link ICS.\n"
            + "Quem tem esse endereço vê sua agenda: não passe para ninguém."
            + (S.IcsUrls.Any(SealedList.Locked) ? "\nUm endereço guardado não abriu nesta conta do Windows: cole-o de novo." : ""), keys: "agenda ical icalendar ics google outlook").Below(ics);

#if !LOJA
        var discord = Section("Discord");
        var join = SettingsUi.MakeButton("", () => { if (Svc.Discord.Linked) Svc.Discord.Disconnect(); else if (Svc.Discord.View.Phase is DiscordPhase.Asking or DiscordPhase.Connecting) Svc.Discord.Cancel(); else Svc.Discord.Connect(); });
        var joined = Row(discord, "Conectar o Discord", "", join, "discord chamada call voz microfone streamkit desconectar conta");
        void SyncDiscord()
        {
            if (Dead) { Svc.Discord.Changed -= SyncDiscord; return; }
            var phase = Svc.Discord.View.Phase;
            bool busy = phase is DiscordPhase.Asking or DiscordPhase.Connecting && !Svc.Discord.Linked;
            SettingsUi.SetLabel(join, Svc.Discord.Linked ? "Desconectar" : busy ? "Cancelar" : phase == DiscordPhase.Expired ? "Conectar de novo" : "Conectar");
            var (title, text, _, _) = DiscordPage.Say(phase, Svc.Discord.Linked);
            joined.SetHelp(phase == DiscordPhase.Ready ? "Conectado. A ilha mostra quem está na chamada e quem está falando. Ela não ouve nem grava."
                : phase == DiscordPhase.Off ? "Mostra quem está na sua chamada de voz e deixa silenciar o microfone pela ilha. O Discord pede a sua autorização em nome do StreamKit, uma ferramenta dele. A ilha não ouve nem grava. Não é uma integração oficial do Discord e pode parar de funcionar se ele mudar." : title + ". " + text,
                phase is DiscordPhase.Blocked or DiscordPhase.Expired or DiscordPhase.Refused or DiscordPhase.Broken ? K.Orange : null);
        }
        Svc.Discord.Changed += SyncDiscord;
        SyncDiscord();
        Switch(discord, "Mostrar a chamada com a ilha fechada", "Sozinha, ela ocupa a ilha. Com música ou timer, aparece numa mini ilha ao lado.",
            () => S.DiscordPill, v => S.DiscordPill = v, SettingsChange.Behavior, "discord chamada call pílula mini ilha recolhida");
#endif

        var agents = Section("Agentes de IA");
        var pick = new Dropdown("Agente para conectar") { Width = 200, VerticalAlignment = VerticalAlignment.Center };
        // Abre no que já está conectado; sem nenhum, no primeiro instalado.
        var agent = AgentHooks.All.FirstOrDefault(a => a.Id == ShotAgent) ?? AgentHooks.All.FirstOrDefault(a => a.Connected()) ?? AgentHooks.All.FirstOrDefault(a => a.Installed) ?? AgentHooks.Claude;
        Button link = null!;
        SettingsRow linked = null!;
        link = SettingsUi.MakeButton("Conectar", () =>
        {
            var problem = agent.Set(!agent.Connected());
            SyncAgents();
            if (problem != null) linked.SetHelp(problem, K.Orange);
        });
        link.Margin = new Thickness(8, 0, 0, 0);
        var choice = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        choice.Children.Add(pick);
        choice.Children.Add(link);
        linked = Row(agents, "Conectar um agente", "Claude Code, Codex ou Cursor: a ilha mostra quando estão trabalhando e avisa quando terminam.", choice, "claude code codex openai cursor grok hooks permissão ia desconectar");
        pick.Picked += i => { agent = AgentHooks.All[i]; SyncAgents(); };
        void SyncAgents()
        {
            var on = AgentHooks.All.Select(a => a.Connected()).ToArray();
            int at = Array.IndexOf(AgentHooks.All, agent);
            pick.SetItems(AgentHooks.All.Select((a, i) => on[i] ? a.Name + " (conectado)" : a.Name).ToArray(), at, true);
            bool approve = on[at] && agent.NeedsApproval();
            linked.SetHelp(AgentHelp(agent, on[at], approve), approve ? K.Orange : null);
            SettingsUi.SetLabel(link, on[at] ? "Desconectar" : "Conectar");
        }
        _syncs.Add(SyncAgents);   // também ao voltar para a janela, depois de aprovar no Codex
        SyncAgents();
        const string approveWords = "aprovar recusar permitir permissão comando ilha claude codex opencode";
        void Link(string title, string help, Func<bool> on, Func<bool, string?> set)
        {
            SettingsRow row = null!;
            row = Switch(agents, title, help, on, v => { if (set(v) is { } problem) row.SetHelp(problem, K.Orange); }, SettingsChange.Behavior, approveWords);
        }
        Link("Aprovar pela ilha: Claude Code", "Quando ele pedir permissão, a ilha mostra o que ele quer fazer, com Permitir e Recusar. Sem resposta em 1 minuto, o pedido fica no próprio Claude Code.",
            () => AgentHooks.ClaudeApproval.Connected(), v => AgentHooks.ClaudeApproval.Set(v));
#if DEBUG
        // Ainda não testado no Codex de verdade: só no ambiente de testes.
        Link("Aprovar pela ilha: Codex", "Depois de ligar, abra o Codex, vá em Configurações, Hooks, e confie no TzOrbity.",
            () => AgentHooks.CodexApproval.Connected(), v => AgentHooks.CodexApproval.Set(v));
#endif
        Link("Conectar o OpenCode", "A ilha mostra quando ele trabalha e deixa você permitir ou recusar. Feche e abra o OpenCode depois de ligar.",
            OpenCodePlugin.Connected, OpenCodePlugin.Set);
        var endpoints = Field("Agentes de IA, um por linha no formato Nome|URL", () => string.Join("\n", S.Endpoints.Select(e => e.Name + "|" + e.Url)),
            v => S.Endpoints = v.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Split('|', 2))
                .Select(a => new EndpointItem { Name = a[0], Url = a.Length > 1 ? a[1] : a[0] }).ToList(), multiline: true);
        Row(agents, "IA em outro computador (avançado)", "Só para quem roda uma IA em outra máquina. O Ollama e o LM Studio deste computador já aparecem sozinhos. Escreva um por linha: o nome, uma barra em pé e o endereço.\nExemplo: Sala|http://192.168.0.20:11434/v1/models",
            keys: "endereços de agentes ollama lm studio endpoint servidor ia endereço").Below(endpoints);

        var folders = Section("Pastas que a ilha acompanha");
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        Folder(folders, "Downloads", "Acompanhar a pasta Downloads", () => S.WatchDownloads, v => S.WatchDownloads = v,
            () => S.DownloadsPath, v => S.DownloadsPath = v, Path.Combine(profile, "Downloads"));
        Folder(folders, "Capturas", "Acompanhar as capturas de tela", () => S.WatchScreenshots, v => S.WatchScreenshots = v,
            () => S.ScreenshotsPath, v => S.ScreenshotsPath = v, Path.Combine(pictures, "Screenshots"));
    }

    internal static string? ShotAgent;   // harness (--pick-agent)

    internal static string AgentHelp(AgentHooks agent, bool on, bool approve)
    {
        if (approve) return "Falta aprovar no Codex: abra Configurações, Hooks (ou digite /hooks no terminal dele) e confie nos avisos do TzOrbity.";
        if (!on && !agent.Installed) return $"Não achei o {agent.Name} neste PC. Se for instalar, já dá para deixar conectado.";
        if (agent == AgentHooks.Cursor) return on ? "Conectado. A ilha avisa quando ele termina. O Cursor não informa pedidos de permissão."
            : "Conecte para a ilha mostrar quando ele está trabalhando e avisar quando termina.";
        if (on) return "Conectado. A ilha avisa quando ele pede permissão e quando termina.";
        return agent == AgentHooks.Claude ? "A ilha já mostra o andamento. Conecte para ela avisar também quando ele pede permissão."
            : "Conecte para a ilha mostrar quando ele está trabalhando e avisar quando pede permissão e quando termina.";
    }

    // ---------------- E aí, Orb ----------------

    void SpokenAnswers()
    {
        var aloud = Section("Voz do Orb");
        const string keys = "voz falar responder alto som fala narrar orb feminina masculina volume";
        bool On() => S.IsOn("orb") && S.OrbAloud;
        Switch(aloud, "Responder com voz", "Quando você pede falando, o Orb responde falando. A voz é feita no seu computador, sem internet.",
            () => S.OrbAloud, v => S.OrbAloud = v, SettingsChange.Behavior, keys, () => S.IsOn("orb"));
        var pick = new Dropdown("Voz do Orb") { Width = 160, VerticalAlignment = VerticalAlignment.Center };
        void Show() => pick.SetItems(OrbVoice.Names, Math.Clamp(S.OrbVoiceKind, 0, OrbVoice.Names.Length - 1), true);
        Show();
        void Hear() { _win.Flush(); _ = Svc.Orb.TryVoiceAsync(); }
        pick.Picked += i => { S.OrbVoiceKind = i; Changed(SettingsChange.Behavior); Hear(); };
        var hear = SettingsUi.MakeButton("Ouvir", Hear);
        hear.Margin = new Thickness(8, 0, 0, 0);
        var both = new StackPanel { Orientation = Orientation.Horizontal };
        both.Children.Add(pick);
        both.Children.Add(hear);
        var row = Row(aloud, "Qual voz", "Escolha e ouça na hora.", both, keys);
        _syncs.Add(() => { Show(); row.SetActive(On()); });
        Slider(aloud, "Volume da voz", "", 10, 100, () => Math.Round(S.OrbVoiceVolume * 100), v => S.OrbVoiceVolume = v / 100, 80, "%", SettingsChange.Behavior, keys: keys, when: On);
    }

    void OrbSettings()
    {
        var voice = Section("Ligar e ouvir");
        Switch(voice, "Orb ligado", "Desligado, ele some da ilha e não ouve nada.", () => S.IsOn("orb"), v => S.Modules["orb"] = v,
            SettingsChange.Modules, "orb assistente voz desligar desativar módulo");
        Switch(voice, "Escutar sempre",
            $"O microfone fica ligado esperando você dizer \"{OrbText.Call}\" (\"{OrbText.Lesson}\" também vale). Quem reconhece o chamado é o seu computador. Desligado, o Orb só ouve quando você aperta o atalho.",
            () => S.OrbAlways, v => S.OrbAlways = v, SettingsChange.Behavior, "voz fala microfone comando assistente", () => S.IsOn("orb"));
        const string teachKeys = "voz ensinar treinar chamado reconhecer microfone sozinho orb";
        var forget = SettingsUi.MakeButton("Esquecer", () => Svc.Orb.Unteach());
        var teach = SettingsUi.MakeButton("Ensinar minha voz", () => Svc.Orb.Teach());
        teach.Margin = new Thickness(8, 0, 0, 0);
        var lesson = new StackPanel { Orientation = Orientation.Horizontal };
        lesson.Children.Add(forget);
        lesson.Children.Add(teach);
        var own = Row(voice, "Sua voz", "", lesson, teachKeys);
        void Voice()
        {
            bool on = S.IsOn("orb"), knows = Svc.Orb.Knows, muddled = Svc.Orb.Muddled, busy = Svc.Orb.Teaching, alone = Svc.Orb.Alone;
            own.SetHelp(alone ? "Não precisa ensinar nada: o Orb entende qualquer voz, sem internet. " + (S.OrbOnline ? "O áudio do que ele não entender, e das mensagens ditadas, vai para a Microsoft: é a fala livre, logo abaixo."
                    : S.OrbAiListens && S.OrbAi.Length > 0 ? "O áudio do que ele não entender, e das mensagens ditadas, vai para a sua IA, como você deixou." : "O som não sai deste PC.")
                : busy ? "Siga o que a ilha pede. Fale com a sala quieta."
                : muddled ? $"A lição não ajudou neste microfone, e tudo bem: o Orb continua atendendo ao \"{OrbText.Call}\", de qualquer voz. Só ensine de novo se trocar de microfone."
                : knows ? $"O Orb conhece o seu \"{OrbText.Lesson}\". Se ouvir essa frase e não tiver certeza de que é você, pergunta \"Me chamou?\" antes de fazer qualquer coisa. Trocou de microfone? Ensine de novo."
                : $"Diga \"{OrbText.Lesson}\" seis vezes, e ele passa a ouvir melhor essa frase na sua voz. Leva um minuto e nada sai deste PC. A lição é só do chamado: os pedidos não precisam dela.");
            string act = busy ? "Parar" : knows || muddled ? "Ensinar de novo" : "Ensinar minha voz";
            ((TextBlock)teach.Content).Text = act;
            FK.Accessible(teach, act);
            own.SetActive(on);
            teach.Visibility = alone ? Visibility.Collapsed : Visibility.Visible;
            forget.Visibility = (knows || muddled) && !busy ? Visibility.Visible : Visibility.Collapsed;
        }
        _show.Add(() => { Svc.Orb.Changed += Voice; Voice(); });
        _hide.Add(() => Svc.Orb.Changed -= Voice);
        _syncs.Add(Voice);
        Switch(voice, "Continuar ouvindo depois de responder",
            "Você tem uns 8 segundos para fazer outro pedido sem chamar de novo. Enquanto isso, a ilha mostra \"Ouvindo…\".",
            () => S.OrbFollow, v => S.OrbFollow = v, SettingsChange.Behavior, "voz fala microfone conversa seguida", () => S.IsOn("orb"));
        FreeSpeech(voice);
        if (OrbVoice.Here) SpokenAnswers();
        OrbAiRows(Section("Inteligência artificial"));

        var style = Section("Como o Orb escreve");
        const string styleKeys = "mensagem whatsapp texto estilo jeito digitar letra ponto orb";
        SettingsRow lower = null!, stop = null!;
        void Sample()
        {
            string shown = OrbText.Style("Oi, tudo bem? Já fiz o PIX. Chego às 8.");
            lower.SetHelp("As frases começam com letra minúscula, como quem digita no celular. Siglas ficam como estão.");
            stop.SetHelp($"Vírgulas, interrogações e exclamações ficam; no meio do texto, o ponto vira vírgula. Exemplo: \"{shown}\"");
        }
        lower = Switch(style, "Começar com letra minúscula", "", () => S.OrbLower, v => { S.OrbLower = v; Sample(); }, SettingsChange.Behavior, styleKeys, () => S.IsOn("orb"));
        stop = Switch(style, "Sem ponto final", "", () => S.OrbNoStop, v => { S.OrbNoStop = v; Sample(); }, SettingsChange.Behavior, styleKeys, () => S.IsOn("orb"));
        Sample();

        var ways = Section("Jeito do Orb");
        Switch(ways, "Mini Orb", "O Orb fica encaixado embaixo da ilha quando ela está fechada. Precisa dos \"Olhos na ilha\", em Aparência.",
            () => S.MiniOrbEnabled, v => S.MiniOrbEnabled = v, SettingsChange.Behavior, "orb esfera ilha recolhida fechada", () => S.IsOn("orb") && S.EyesEnabled);
        Switch(ways, "Orb curioso", "Quando você responde ao WhatsApp pela ilha, o Orb olha e reage. Ele não guarda nem envia o texto.",
            () => S.OrbSnoops, v => S.OrbSnoops = v, SettingsChange.Behavior, "orb bisbilhotar espiar animação resposta", () => S.ReplyWhatsApp && S.EyesEnabled);

        var people = Section("WhatsApp");
        const string how = "Pessoas para quem você já escreveu pela ilha, uma por linha. O número é opcional e ajuda quando o WhatsApp não acha a pessoa pelo nome. Para incluir, use uma barra em pé: Maria|11 91234-5678. A lista fica só neste PC.";
        SettingsRow list = null!;
        void Check()
        {
            var wrong = Svc.Contacts.Items.FirstOrDefault(c => c.Phone.Length > 0 && WhatsApp.Phone(c.Phone) == null);
            list.SetHelp(wrong == null ? how : $"Confira o número de {wrong.Name}: DDD e celular, ou + e o código do país.", wrong == null ? null : K.Orange);
        }
        var names = Field("Contatos do WhatsApp, um por linha, com número opcional no formato Nome|número", () => WhatsApp.Lines(Svc.Contacts.Items),
            v => { Svc.Contacts.Replace(WhatsApp.Parse(v)); Check(); }, multiline: true);
        list = Row(people, "Contatos", how, keys: "whatsapp mensagem telefone celular orb");
        list.Below(names);
        Check();
    }

    /// <summary>A transcrição pela Microsoft: só liga depois de a pessoa ler para onde o áudio vai.</summary>
    void FreeSpeech(SettingsSection voice)
    {
        SettingsRow row = null!;
        Button act = null!;
        act = SettingsUi.MakeButton("Ligar…", () =>
        {
            if (!S.OrbOnline && (!Confirm(OnlineTerms, MessageBoxImage.Question) || Dead)) return;
            S.OrbOnline = !S.OrbOnline;
            Changed(SettingsChange.Behavior);
            Show();
        });
        row = Row(voice, "Fala livre", "", act, "voz fala transcrever microsoft internet português entender microfone orb online privacidade");
        void Show()
        {
            string label = S.OrbOnline ? "Desligar" : "Ligar…";
            ((TextBlock)act.Content).Text = label;
            FK.Accessible(act, label.TrimEnd('…') + " a fala livre");
            bool can = OnlineEar.Available;
            act.IsEnabled = can || S.OrbOnline;
            row.SetActive(S.IsOn("orb"));
            row.SetHelp(Svc.Orb.Alone && can ? S.OrbOnline ? "Ligada. O que o Orb não entende neste PC, e as mensagens que você dita, a Microsoft ouve de novo e devolve em texto."
                : "Opcional. O Orb já entende os pedidos comuns neste PC. Ligada, o áudio do que ele não entender, e das mensagens ditadas, vai para a Microsoft, que costuma acertar mais."
                : !can ? "Falta um componente da Microsoft neste PC. Procure por \"WebView2 Runtime\" no site da Microsoft, instale e abra o TzOrbity de novo."
                : S.OrbOnline ? "Ligada. O Orb entende o que você fala do seu jeito. O áudio dos pedidos vai para a Microsoft, que devolve o texto. Sem internet, valem as frases prontas."
                : "Para pedir do seu jeito, sem uma lista de frases. É leve e não baixa nada. Precisa de internet: o áudio dos pedidos vai para a Microsoft, que devolve o texto.");
        }
        _show.Add(Show);
        _syncs.Add(Show);
    }

    internal const string OnlineTerms = "Ligar a fala livre?\n\nO áudio dos seus pedidos ao Orb vai para a Microsoft, que devolve o texto. O TzOrbity não grava esse áudio em disco."
        + "\n\nIsso só acontece depois do chamado (ou de algo parecido), do atalho ou do microfone da ilha, e nos segundos em que ele mostra \"Ouvindo…\" depois de responder. Esperar o chamado não envia nada."
        + "\n\nDá para desligar quando quiser, aqui mesmo.";

    /// <summary>A IA opcional do Orb: qual usar, a chave do usuário e um teste.</summary>
    void OrbAiRows(SettingsSection voice)
    {
        const string keys = "ia inteligência artificial groq gemini openai chatgpt chave api assistente orb";
        var pick = Segmented(voice, "IA do Orb", "Entende pedidos do seu jeito e responde perguntas. Há opções grátis.", new[] { ("Nenhuma", ""), ("Groq", "groq"), ("Gemini", "gemini"), ("Outra", "custom") },
            () => S.OrbAi, v => { if (v != S.OrbAi) S.OrbAiListens = false; S.OrbAi = v; }, SettingsChange.Behavior, keys, () => S.IsOn("orb"));      // quem deixou uma ouvir não deixou a outra

        Action<string> status = _ => { };
        SettingsRow Text(string title, string help, Func<string> get, Action<string> set)
        {
            var field = Field(title, get, v => set(v.Trim()));
            field.Width = 260;
            return Row(voice, title, help, field, keys);
        }
        var custom = new[]
        {
            Text("Endereço da IA", "Está na página de ajuda da IA que você usa, como \"URL da API\". Ela precisa ser compatível com a da OpenAI.", () => S.OrbAiUrl, v => { if (v != S.OrbAiUrl) S.OrbAiListens = false; S.OrbAiUrl = v; }),
            Text("Nome do modelo", "Copie como aparece no site da IA. Escolha um que aceite \"ferramentas\" (tools), senão ele não consegue agir na ilha.", () => S.OrbAiModel, v => S.OrbAiModel = v),
            Text("Modelo para ouvir sua voz", "Pode deixar vazio: vale o modelo acima.", () => S.OrbAiVoice, v => S.OrbAiVoice = v)
        };

        var secret = new PasswordBox
        {
            Background = K.Clear, BorderThickness = new Thickness(0), Foreground = K.Fg, CaretBrush = K.Fg, FontSize = K.Snap(13),
            VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(10, 0, 10, 0)
        };
        AutomationProperties.SetName(secret, "Chave da IA");
        void Save()
        {
            string typed = secret.Password;
            secret.Clear();
            if (typed.Trim().Length == 0) { status("Cole a chave antes de salvar."); return; }
            try
            {
                if (OrbAi.Provider == null) { status("Preencha antes um endereço https e o modelo."); return; }
                Svc.OrbAi.SetKey(typed);
                Test();
            }
            catch (Exception e) { Log.Write("orb: chave não salva: " + e.GetType().Name); status("Não foi possível salvar a chave."); }
            Changed(SettingsChange.Behavior);
        }
        async void Test()
        {
            status("Testando…");
            string result = await Svc.OrbAi.TestAsync();
            if (!Dead) status(result);
        }
        secret.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Save(); } };
        var save = SettingsUi.MakeButton("Salvar", Save);
        save.Margin = new Thickness(8, 0, 0, 0);
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(SettingsUi.Pill(secret, 210));
        panel.Children.Add(save);
        var key = Row(voice, "Sua chave", " ", panel, keys);

        var create = SettingsUi.MakeButton("Criar chave grátis", () => { if (OrbAi.Provider is { KeyPage.Length: > 0 } p) OpenShell(p.KeyPage, status); });
        var test = SettingsUi.MakeButton("Testar", Test);
        var remove = SettingsUi.MakeButton("Remover chave", () => { Svc.OrbAi.SetKey(""); status("Chave removida."); Changed(SettingsChange.Behavior); });
        var buttons = Actions(voice, "Testar a IA do Orb", keys, create, test, remove);
        var report = Row(voice, "Resposta ofensiva ou imprópria", "Abre uma página pública (GitHub) para você contar o que houve. Nada é enviado sozinho.",
            SettingsUi.MakeButton("Avisar", OrbPage.ReportAnswer), keys + " denunciar avisar resposta ofensiva");
        var listens = LocalEar.Here ? Switch(voice, "Deixar a IA ouvir o que o Orb não entender",
            "O áudio desse pedido, e o das mensagens que você dita, vai para a sua IA, que costuma acertar mais. O chamado e os pedidos comuns continuam só neste PC.",
            () => S.OrbAiListens, v => S.OrbAiListens = v, SettingsChange.Behavior, keys + " ouvir áudio voz transcrever privacidade", () => S.IsOn("orb") && !S.OrbOnline) : null;
        status = voice.Status();

        string shown = S.OrbAi;
        _syncs.Add(() =>
        {
            static Visibility If(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
            if (shown != S.OrbAi) { shown = S.OrbAi; status(""); }
            bool any = S.OrbAi.Length > 0, own = S.OrbAi == "custom", saved = any && Svc.OrbAi.HasKey;
            pick.SetHelp(S.OrbAi switch
            {
                "groq" => "Grátis, com limite diário. Entende o que o Orb não entende sozinho, responde perguntas e pesquisa na internet.",
                "gemini" => "Grátis, com limite diário. No plano grátis o Google usa o que você fala para melhorar os produtos dele. A pesquisa abre no navegador.",
                "custom" => "Use a sua própria IA. O custo, se houver, é com ela.",
                _ => "Entende pedidos do seu jeito e responde perguntas. Há opções grátis."
            } + (any ? " Só vai para a IA o que você escreve para o Orb ou fala depois do chamado ou de uma resposta dele, quando ele não entende sozinho" + (LocalEar.Here ? "." : ", em texto ou em áudio.") : ""));
            foreach (var row in custom) row.Visibility = If(own);
            if (listens != null)
            {
                listens.Visibility = If(any && Svc.OrbAi.Hears);
                listens.SetHelp((S.OrbOnline ? "Para usar, desligue a \"Fala livre\", em Ligar e ouvir. " : "")
                    + "O áudio desse pedido, e o das mensagens que você dita, vai para a sua IA, que costuma acertar mais. O chamado e os pedidos comuns continuam só neste PC.");
            }
            key.Visibility = buttons.Visibility = report.Visibility = If(any);
            key.SetHelp(saved ? "A chave está salva e protegida neste PC. Para trocar, cole outra." : own ? "Só se a sua IA pedir uma. Ela fica protegida neste PC." : "É uma senha que libera a IA para você. Clique em \"Criar chave grátis\", entre com sua conta, copie a chave e cole aqui. Ela fica protegida neste PC.");
            create.Visibility = If(any && !own && !saved);
            remove.Visibility = If(saved);
        });
    }

    void CitySection()
    {
        var weather = Section("Clima");
        Switch(weather, "Buscar o clima", "Para buscar, o nome e o local da cidade vão para o site Open-Meteo. Sua localização não é usada.",
            () => S.WeatherOn, v => S.ChooseOnline(s => s.WeatherEnabled = v), SettingsChange.Service, "tempo previsão internet");
        var city = K.Box("Nome da cidade");
        city.Width = 220;
        city.Height = 34;
        city.Padding = new Thickness(12, 0, 12, 0);
        city.FontSize = K.Snap(13);
        AutomationProperties.SetName(city, "Cidade");
        Button save = null!;
        Action<string> status = _ => { };
        async void Save()
        {
            string name = city.Text.Trim();
            if (name.Length == 0 || !save.IsEnabled || !S.WeatherOn) return;
            try
            {
                save.IsEnabled = false;
                status("Procurando…");
                var result = await WeatherService.SetCityAsync(name);
                if (Dead) return;
                if (result == CityResult.Ok) city.Text = S.City;
                status(result switch
                {
                    CityResult.Ok => $"Cidade salva: {S.City}.",
                    CityResult.NotFound => "Cidade não encontrada. Confira a grafia.",
                    _ => "Sem conexão agora. Tente de novo."
                });
            }
            catch (Exception e)
            {
                Log.Write(e);
                if (!Dead) status("Não foi possível salvar a cidade.");
            }
            finally
            {
                if (!Dead) save.IsEnabled = true;
            }
        }
        save = SettingsUi.MakeButton("Salvar", Save);
        save.Margin = new Thickness(8, 0, 0, 0);
        city.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Save(); } };
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(city);
        panel.Children.Add(save);
        var cityRow = Row(weather, "Cidade", "Escreva o nome e clique em Salvar.", panel, "clima tempo localidade");
        _syncs.Add(() => cityRow.SetActive(S.WeatherOn));
        status = weather.Status();
        _syncs.Add(() => { if (!city.IsKeyboardFocused && city.Text.Length == 0) city.Text = S.City; });
    }

    void Folder(SettingsSection section, string name, string title, Func<bool> watching, Action<bool> setWatching,
        Func<string> get, Action<string> set, string standard)
    {
        Switch(section, title, "Os arquivos novos dessa pasta aparecem na ilha.", watching, setWatching, SettingsChange.Service, "pasta arquivos monitorar");

        var warn = SettingsUi.Wrapped("Essa pasta não existe neste computador.", 12, K.Orange);
        warn.Margin = new Thickness(0, 6, 0, 0);
        warn.Visibility = Visibility.Collapsed;
        // Vazio volta ao padrão: gravar vazio desligaria a vigilância.
        var path = Field("Caminho da pasta de " + name, get, v => set(string.IsNullOrWhiteSpace(v) ? standard : v.Trim()));
        var choose = SettingsUi.MakeButton("Escolher…", () =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Pasta de " + name };
            if (warn.Visibility != Visibility.Visible) dialog.InitialDirectory = get();
            if (dialog.ShowDialog(_win) != true || Dead) return;
            set(dialog.FolderName);
            Changed(SettingsChange.Service);
        });
        AutomationProperties.SetName(choose, "Escolher a pasta de " + name);
        choose.Margin = new Thickness(8, 0, 0, 0);
        var line = K.Cols("*", "auto");
        line.Children.Add(path);
        line.Children.Add(choose.At(col: 1));
        var box = new StackPanel();
        box.Children.Add(line);
        box.Children.Add(warn);
        var row = Row(section, "Pasta de " + name, "", null, "caminho pasta");
        row.Below(box);
        // Fora da UI e só quando o caminho muda: uma pasta de rede fora do ar demora a responder.
        string? asked = null;
        async void Verify()
        {
            string now = get();
            if (now == asked) return;
            asked = now;
            try
            {
                bool exists = await Task.Run(() => Directory.Exists(now));
                if (!Dead && now == asked) warn.Visibility = exists ? Visibility.Collapsed : Visibility.Visible;
            }
            catch (Exception e) { Log.Write(e); }
        }
        _syncs.Add(Verify);
    }
}
