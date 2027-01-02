using System.Windows.Automation;
using System.Windows.Controls.Primitives;

namespace TzOrbity;

/// <summary>Grupo APLICATIVO: geral, novidades, atalhos, jogos, privacidade e diagnóstico.</summary>
sealed partial class SettingsPage
{
    readonly List<HotkeyButton> _captures = new();

    public void CancelCapture()
    {
        foreach (var capture in _captures) capture.Cancel();
    }

    // ---------------- Geral ----------------

    public void General()
    {
        var start = Section("Inicialização");
        Switch(start, "Iniciar com o Windows", "O TzOrbity abre sozinho quando você liga o computador.", () => S.StartWithWindows, v => S.StartWithWindows = v,
            SettingsChange.Behavior, "abrir sozinho logon");
        Switch(start, "Ícone perto do relógio", "Mostra o TzOrbity no canto da barra de tarefas.", () => S.ShowTrayIcon, v => S.ShowTrayIcon = v,
            SettingsChange.Behavior, "bandeja tray");

        UpdatesSection();

        var about = Section("Sobre");
        string version = UpdateService.CurrentText;
#if DEBUG
        if (UpdateService.BuildDate is { } built) version += $" · build de {built:dd/MM 'às' HH:mm}";      // só no ambiente de testes
#endif
        Info(about, "Versão", version, K.Fg, "sobre");
        Row(about, "Apresentação da ilha", "Como abrir, escolher as seções e falar com o Orb.",
            SettingsUi.MakeButton("Ver de novo", () => IslandWindow.Instance?.ShowTour()), "tutorial ajuda começar boas-vindas primeira vez");
        Row(about, "Página do projeto", "O site do TzOrbity, com as versões e os problemas conhecidos.",
            SettingsUi.MakeButton("Abrir página", () => OpenShell(UpdateService.RepoUrl)), "github sobre");

        var reset = Section("Redefinir");
        Row(reset, "Redefinir configurações", "Todas as opções voltam como eram quando você instalou.",
            SettingsUi.MakeButton("Redefinir…", () =>
            {
                if (!Confirm("Voltar todas as configurações para como eram quando você instalou?", MessageBoxImage.Question) || Dead) return;
                _win.Dispatcher.BeginInvoke(() => _win.ResetAll());
            }, danger: true), "padrão fábrica restaurar reset");
    }

    // ---------------- Atualizações ----------------

    void UpdatesSection()
    {
        var updates = Section("Atualizações");
        if (Packaged.Is)
        {
            Row(updates, "Situação", $"Versão {UpdateService.CurrentText}. As atualizações chegam pela Microsoft Store.",
                SettingsUi.MakeButton("Abrir a Store", () => OpenShell("ms-windows-store://downloadsandupdates")), "procurar atualizar versão instalar atualização");
            return;
        }
        Switch(updates, "Procurar automaticamente", "A ilha avisa quando sair uma versão nova.",
            () => S.UpdateCheckEnabled, v => { S.UpdateCheckEnabled = v; Svc.Updates.ApplyInterval(); }, SettingsChange.Service, "atualização versão");
        Slider(updates, "Procurar a cada", "", 1, 24, () => S.UpdateHours,
            v => { S.UpdateHours = (int)v; Svc.Updates.ApplyInterval(); }, new AppSettings().UpdateHours, "h",
            SettingsChange.Service, keys: "atualização", when: () => S.UpdateCheckEnabled);

        SettingsRow state = null!;
        void Describe()
        {
            if (Dead) return;
            string line = UpdatePlan.DescribeLine(UpdateService.CurrentText, UpdateService.BuildDate, Svc.Updates.LastCheck, Svc.Updates.Status);
            if (!Svc.Updates.IsInstalled) line = line.TrimEnd('.') + ". Esta cópia não se atualiza sozinha porque não foi instalada pelo instalador.";
            state.SetHelp(line);
        }
        void Later() => state.Dispatcher.BeginInvoke(() => Sync());
        _show.Add(() => { Svc.Updates.Changed += Later; Describe(); });
        _hide.Add(() => Svc.Updates.Changed -= Later);

        Button check = null!;
        async void CheckNow()
        {
            try
            {
                check.IsEnabled = false;
                await Svc.Updates.CheckAsync(true);
            }
            catch (Exception e) { Log.Write(e); }
            finally
            {
                if (!Dead) { check.IsEnabled = true; Sync(); }
            }
        }
        check = SettingsUi.MakeButton("Procurar agora", CheckNow);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(check);
        if (Svc.Updates.IsInstalled)
            buttons.Children.Add(SettingsUi.MakeButton("Atualizar agora", () => _ = Svc.Updates.InstallAsync()).M(8, 0, 0, 0));
        state = Row(updates, "Situação", " ", buttons, "procurar atualizar versão instalar");
        _syncs.Add(Describe);

        var resume = SettingsUi.MakeButton("Retomar", () => { Svc.Updates.ResumeUpdates(); Sync(); });
        AutomationProperties.SetName(resume, "Retomar atualizações");
        var paused = Row(updates, "Atualizações pausadas", " ", resume, "retomar versão");
        _syncs.Add(() =>
        {
            paused.Visibility = S.UpdateHoldVersion.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            paused.SetHelp($"Pausadas na versão {S.UpdateHoldVersion}. Ao retomar, a ilha volta a procurar versões novas.");
        });

        if (Svc.Updates.RollbackVersion is { } prev)
            Row(updates, "Voltar de versão",
                $"Baixa a versão {prev}, reinicia o app e pausa as atualizações. Use só se a atual estiver com problema.",
                SettingsUi.MakeButton($"Voltar para {prev}…", () =>
                {
                    if (!Confirm($"Voltar para a versão {prev}?\n\nO app baixa o pacote daquela versão, reinicia sozinho e pausa as atualizações até aparecer uma versão mais nova."
                            + (UpdateSeal.Needed(prev, UpdateKeys.OldUntil) ? "" : $"\n\nA {prev} não se atualiza mais sozinha. Para sair dela, baixe o instalador em github.com/th-alves/TzOrbity. Seus dados continuam."),
                            MessageBoxImage.Warning)) return;
                    _ = Svc.Updates.RollbackAsync();
                }, danger: true), "rollback anterior");
    }

    // ---------------- Atalhos ----------------

    public void Shortcuts()
    {
        var global = Section("Em qualquer programa");
        Hotkey(global, "Editar o Início", "Abre a ilha pronta para trocar os widgets do Início. Aperte de novo para concluir.", Hotkeys.Toggle,
            () => S.ToggleHotkey, v => S.ToggleHotkey = v, "abrir a ilha editar widgets adicionar");
        Hotkey(global, "Falar com o Orb", $"Aperte e fale o pedido, sem o \"{OrbText.Call}\". De novo, desiste.", Hotkeys.Orb,
            () => S.OrbHotkey, v => S.OrbHotkey = v, "voz fala microfone comando");
        Hotkey(global, "Anotação rápida", "Abre uma nota nova, pronta para escrever.", Hotkeys.Capture,
            () => S.CaptureHotkey, v => S.CaptureHotkey = v, "captura rápida anotação nota");

        var fixedKeys = Section("Atalhos que não mudam");
        Fixed(fixedKeys, "Trazer a ilha de volta", "Se ela sumir, volta ao topo da tela principal.", Hotkeys.Rescue);
        Fixed(fixedKeys, "Voltar ao Início", "Com o mouse na ilha.", "Esc");
        Fixed(fixedKeys, "Buscar uma ação na ilha", "Com a ilha aberta.", "Ctrl+K");
        Fixed(fixedKeys, "Buscar ajuste", "Nesta janela.", "Ctrl+F");
        Fixed(fixedKeys, "Tela cheia", "Nesta janela.", "F11");
        Fixed(fixedKeys, "Sair da tela cheia", "Nesta janela.", "Esc");
    }

    void Fixed(SettingsSection section, string title, string help, string combo)
        => Row(section, title, help, SettingsUi.KeyCaps(combo), "atalho teclado " + combo);

    void Hotkey(SettingsSection section, string title, string help, string id, Func<string> get, Action<string> set, string keys)
    {
        var state = K.T("", 12, K.Label, true);
        state.VerticalAlignment = VerticalAlignment.Center;
        state.Margin = new Thickness(0, 0, 10, 0);
        AutomationProperties.SetLiveSetting(state, AutomationLiveSetting.Polite);
        var button = new HotkeyButton(title) { VerticalAlignment = VerticalAlignment.Center };
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(state);
        panel.Children.Add(button);
        Row(section, title, help, panel, "atalho teclado " + keys);

        // Aplica na hora, sem o timer: o estado só é verdadeiro depois de a ilha registrar.
        button.Captured += value => { set(value); _win.ApplyNow(SettingsChange.Behavior); };
        button.Ended += Sync;
        _captures.Add(button);
        _hide.Add(button.Cancel);
        _syncs.Add(() =>
        {
            button.SetValue(get());
            var (text, tone) = Hotkeys.StateOf(id) switch
            {
                HotkeyState.Active => ("Ativo", (Brush)K.Accent),
                HotkeyState.Busy => ("Em uso por outro app", K.Orange),
                HotkeyState.Repeated => ("Já usado pela ilha", K.Orange),
                HotkeyState.Invalid => ("Inválido", K.Orange),
                HotkeyState.Off => ("Desligado", K.Label),
                HotkeyState.ModuleOff => ("Ligue o Orb primeiro", K.Orange),
                _ => ("", K.Label)
            };
            state.Text = text;
            state.Foreground = tone;
        });
    }

    // ---------------- Desempenho ----------------

    public void Performance()
    {
        var light = Section("Modo leve");
        var mode = Switch(light, "Modo leve", "", () => S.LightMode, v => Changed(LightMode.Switch(S, v)), SettingsChange.Service,
            "desempenho lento travando otimizar economizar pesado leve rápido processador memória");
        _syncs.Add(() => mode.SetHelp(S.LightMode
            ? "Ligado. Ao desligar, só o que ele desligou volta a funcionar."
            : "Desliga de uma vez tudo o que está na lista abaixo. Também dá para usar pelo ícone de velocímetro no topo da ilha aberta."));

        var heavy = Section("O que mais pesa");
        foreach (var item in LightMode.All)
            Switch(heavy, item.Title, item.Help, () => item.Get(S), v => item.Set(S, v), item.Kind, "desempenho pesado lento " + item.Keys,
                item.When == null ? null : () => item.When(S));

        var more = Section("Também ajuda");
        Row(more, "Desligar seções que você não usa", "Uma seção oculta não gasta nada do computador.",
            SettingsUi.MakeButton("Abrir Seções", () => _win.OpenPage("modulos")), "desempenho módulos");
        Row(more, "Jogos e bateria", "A ilha pode fazer menos coisas durante um jogo ou com pouca bateria.",
            SettingsUi.MakeButton("Abrir Jogos e energia", () => _win.OpenPage("jogos")), "desempenho modo jogo economia");
    }

    // ---------------- Jogos e energia ----------------

    public void Games()
    {
        var game = Section("Modo jogo");
        Switch(game, "Modo jogo automático",
            "Com um jogo em tela cheia, a ilha faz o que você marcar abaixo para não atrapalhar. Vídeos não contam.",
            () => S.GameMode, v => S.GameMode = v, SettingsChange.Behavior, "tela cheia desempenho");
        void Reduce(string title, string help, GameActions flag) => Switch(game, title, help,
            () => (S.GameDefaultActions & flag) != 0,
            v => S.GameDefaultActions = v ? S.GameDefaultActions | flag : S.GameDefaultActions & ~flag,
            SettingsChange.Behavior, "jogo", () => S.GameMode);
        Reduce("Parar as animações", "A ilha abre e fecha na hora, sem efeitos.", GameActions.QuietAnimations);
        Reduce("Esconder os olhos", "Enquanto você joga.", GameActions.HideEyes);
        Reduce("Pausar buscas na internet", "Clima, calendários, agentes de IA e versões novas esperam o jogo acabar.", GameActions.PauseServices);

        ProfilesSection();

        var energy = Section("Energia");
        Switch(energy, "Poupar bateria",
            "Com menos de 20% de bateria, a ilha para as ondas de som, o indicador de volume e as buscas de clima e calendário. Ao ligar na tomada, tudo volta.",
            () => S.AutoEco, v => S.AutoEco = v, SettingsChange.Service, "bateria desempenho");
    }

    void ProfilesSection()
    {
        var profiles = Section("Regras por programa");
        var app = K.Box("Programa (ex.: cs2)");
        app.Width = 200;
        app.Height = 34;
        app.Padding = new Thickness(12, 0, 12, 0);
        app.FontSize = K.Snap(13);
        AutomationProperties.SetName(app, "Nome do programa");
        void Add()
        {
            string raw = GameProfile.NameIn(app.Text);
            if (raw.Length == 0) return;
            if (!S.GameProfiles.Any(x => string.Equals(x.App, raw, StringComparison.OrdinalIgnoreCase)))
                S.GameProfiles.Add(new GameProfile { App = raw });
            app.Text = "";
            Changed(SettingsChange.Behavior);
        }
        app.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Add(); } };
        var add = SettingsUi.MakeButton("Adicionar", Add);
        add.Margin = new Thickness(8, 0, 0, 0);
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(app);
        panel.Children.Add(add);
        Row(profiles, "Escolher por programa", "Para um jogo que a ilha não reconheceu, ou um programa que não é jogo.",
            panel, "jogo perfil processo aplicativo exceção exceções").Below(SettingsUi.Wrapped(
            "Para achar o nome: com o programa aberto, aperte Ctrl+Shift+Esc, clique nele com o botão direito e escolha \"Ir para detalhes\". Escreva aqui o nome que aparecer, sem o .exe. Depois marque o que a ilha deve fazer; sem nada marcado, ela não muda nada.", 12, K.Label));

        var list = new StackPanel();
        Row(profiles, "", index: false).Below(list);
        string? drawn = null;
        _syncs.Add(() =>
        {
            string now = string.Join("|", S.GameProfiles.Select(p => p.App + ":" + (int)p.Actions));
            if (now == drawn) return;
            // Só remonta quando entra ou sai um perfil; marcar uma ação repinta a própria pílula (e mantém o foco).
            if (drawn != null && Apps(drawn) == Apps(now)) { drawn = now; return; }
            drawn = now;
            list.Children.Clear();
            if (S.GameProfiles.Count == 0)
            {
                list.Children.Add(SettingsUi.Wrapped("Nenhuma regra ainda: tudo em tela cheia segue o que está marcado acima.", 12, K.Label));
                return;
            }
            foreach (var profile in S.GameProfiles.ToList()) list.Children.Add(ProfileRow(profile));
        });
        static string Apps(string signature) => string.Join("|", signature.Split('|').Select(p => p.Split(':')[0]));
    }

    FrameworkElement ProfileRow(GameProfile profile)
    {
        var name = K.T(profile.App, 13.6, K.Fg, true);
        name.VerticalAlignment = VerticalAlignment.Center;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.ToolTip = profile.App;
        name.Margin = new Thickness(0, 0, 12, 0);
        var chips = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        chips.Children.Add(FlagChip(profile, GameActions.HideEyes, "Olhos", "esconder os olhos"));
        chips.Children.Add(FlagChip(profile, GameActions.QuietAnimations, "Animações", "parar as animações"));
        chips.Children.Add(FlagChip(profile, GameActions.HoldBanners, "Avisos", "segurar avisos"));
        chips.Children.Add(FlagChip(profile, GameActions.PauseServices, "Buscas", "pausar buscas na internet"));
        var remove = SettingsUi.MakeButton("Remover", () =>
        {
            S.GameProfiles.Remove(profile);
            Changed(SettingsChange.Behavior);
        });
        AutomationProperties.SetName(remove, "Remover a regra de " + profile.App);
        remove.Margin = new Thickness(8, 0, 0, 0);
        chips.Children.Add(remove);
        var row = K.Cols("*", "auto");
        row.Margin = new Thickness(0, 4, 0, 4);
        row.Children.Add(name);
        row.Children.Add(chips.At(col: 1));
        return row;
    }

    FrameworkElement FlagChip(GameProfile profile, GameActions flag, string label, string what)
    {
        var text = K.Lbl(label, 12, K.Dim, true);
        var face = new Border
        {
            Height = 30, CornerRadius = new CornerRadius(15), Padding = new Thickness(11, 0, 11, 0),
            BorderThickness = new Thickness(1), Child = text
        };
        var chip = new ToggleButton
        {
            Template = SettingsUi.ToggleTemplate, Content = face, FocusVisualStyle = K.Ring, Cursor = Cursors.Hand,
            Margin = new Thickness(4, 0, 0, 0), ToolTip = $"{char.ToUpper(what[0])}{what[1..]} neste app",
            IsChecked = (profile.Actions & flag) != 0
        };
        AutomationProperties.SetName(chip, $"{profile.App}: {what}");
        void Paint()
        {
            bool on = chip.IsChecked == true;
            face.Background = on ? K.AccentTint(0x1F) : chip.IsMouseOver ? K.RowHover : K.Bg;
            face.BorderBrush = on ? K.AccentTint(0x8C) : K.Stroke;
            text.Foreground = on ? K.Accent : K.Dim;
        }
        void Set(bool on)
        {
            profile.Actions = on ? profile.Actions | flag : profile.Actions & ~flag;
            Paint();
            Changed(SettingsChange.Behavior);
        }
        chip.Checked += (_, _) => Set(true);
        chip.Unchecked += (_, _) => Set(false);
        chip.MouseEnter += (_, _) => Paint();
        chip.MouseLeave += (_, _) => Paint();
        Interaction.Press(chip, 0.96);
        Paint();
        return chip;
    }

    // ---------------- Privacidade e dados ----------------

    public void Privacy()
    {
        var mic = Section("Microfone");
        Switch(mic, "Mostrar quem usa o microfone", "A ilha diz qual programa está usando o microfone. Nada é gravado.",
            () => S.MonitorMicrophone, v => S.MonitorMicrophone = v, SettingsChange.Service, "monitorar uso sensor privacidade");

        var screen = Section("Tela compartilhada");
        Switch(screen, "Esconder a ilha em gravações",
            "A ilha e esta janela não aparecem em prints, gravações, chamadas nem acesso remoto. Você continua vendo tudo.",
            () => S.HideFromCapture, v => { S.HideFromCapture = v; ScreenCapture.ApplyAll(); }, SettingsChange.Service, "print captura reunião transmissão privacidade obs");

        var clipboard = Section("O que você copia");
        Switch(clipboard, "Guardar o que foi copiado",
            "A lista some ao fechar o TzOrbity; só os itens fixados ficam. Senhas que o programa marca como privadas não entram.",
            () => S.ClipboardHistoryEnabled, v => S.ClipboardHistoryEnabled = v, SettingsChange.Service, "histórico área de transferência copiar prateleira");
        Slider(clipboard, "Quantos itens guardar", "Sem contar os fixados.", 10, 100, () => S.ClipboardMax, v => S.ClipboardMax = (int)v,
            new AppSettings().ClipboardMax, "", SettingsChange.Service, keys: "copiar", when: () => S.ClipboardHistoryEnabled);
        Action<string> clipStatus = _ => { };
        Row(clipboard, "Limpar a lista", "Apaga o que foi copiado. Os itens fixados ficam.", SettingsUi.MakeButton("Limpar", () =>
        {
            Svc.Clipboard.ClearUnpinned();
            clipStatus("Lista limpa. Os itens fixados ficaram.");
        }), "histórico área de transferência apagar copiar");
        clipStatus = clipboard.Status();

        var net = Section("O que usa a internet");
        Switch(net, "Clima", "Vai para o site Open-Meteo: o nome e o local da cidade.",
            () => S.WeatherOn, v => S.ChooseOnline(s => s.WeatherEnabled = v), SettingsChange.Service, "internet rede envio privacidade");
        Switch(net, "Letras", "Vai para o site LRCLIB: título, artista, álbum e duração da música.",
            () => S.LyricsOn, v => S.ChooseOnline(s => s.LyricsEnabled = v), SettingsChange.Service, "internet rede envio privacidade");
#if !LOJA
        Switch(net, "Mais letras", "Procura também no site LRCMux, que tem mais músicas. Vão: título, artista e duração.",
            () => S.LyricsMoreOn, v => S.ChooseOnline(s => { s.LyricsMoreEnabled = v; if (v) s.LyricsEnabled = true; }), SettingsChange.Service, "internet rede envio privacidade lrcmux");
#endif
        Switch(net, "Capas de vídeo", "O título do que toca no navegador vai para o YouTube, ou o endereço do vídeo para o site dele.",
            () => S.VideoCoversOn, v => S.ChooseOnline(s => s.VideoCoversEnabled = v), SettingsChange.Service, "internet rede envio privacidade miniatura");
#if !LOJA
        Online(net, "Discord", "Só se você conectar: o StreamKit, do Discord, recebe o código da sua autorização, e as fotos de quem está na chamada vêm do Discord. O som não passa pela ilha.");
#endif
        Online(net, "Calendários e agentes de IA", "Só acessam os endereços que você cadastrou.");
        Online(net, "IA do Orb", "Só se você ligar uma: vão os pedidos que o Orb não entende sozinho, em texto ou em áudio, e o que for pesquisar.");
        Online(net, "Fala livre do Orb", "Só se você ligar: o áudio do que você fala para o Orb pode ir para a Microsoft, que devolve o texto. Os detalhes estão na página Orb.");
        Online(net, "Atualizações", Packaged.Is ? "Pela Microsoft Store." : "Verifica e baixa pelo site GitHub.");

        BackupSection();
        LocalDataSection();
    }

    void Online(SettingsSection section, string title, string help)
        => Row(section, title, help, keys: "internet rede envio privacidade");

    void BackupSection()
    {
        var backup = Section("Cópia de segurança (backup)");
        Switch(backup, "Fazer uma cópia por dia", "Guarda as 7 últimas. Elas só abrem neste computador, no seu usuário do Windows.",
            () => S.AutoBackup, v => S.AutoBackup = v, SettingsChange.Service, "backup automático diário cópia");

        var buttons = new List<Button>();
        Action<string> status = _ => { };
        async void Export(Func<Task<string>> export)
        {
            try
            {
                foreach (var b in buttons) b.IsEnabled = false;
                string file = await export();
                if (Dead) return;
                status(Backup.LastMessage ?? (file.Length > 0 ? $"Backup salvo ({Path.GetFileName(file)})." : "Exportação cancelada."));
            }
            catch (Exception e)
            {
                Log.Write(e);
                if (!Dead) status("Não foi possível exportar.");
            }
            finally
            {
                if (!Dead) foreach (var b in buttons) b.IsEnabled = true;
            }
        }
        void ExportPlain(bool portable)
        {
            _win.Flush();
            Export(() => Backup.ExportAsync(portable));
        }
        void ExportProtected()
        {
            _win.Flush();
            var password = PasswordDialog.Create(_win);
            if (Dead) return;
            if (password == null) status("Exportação cancelada.");
            else Export(() => Backup.ExportProtectedAsync(password));
        }
        void Import(bool withoutClipboard)
        {
            int count = Backup.Import(withoutClipboard, wrong => PasswordDialog.Ask(_win, wrong));
            status(Backup.LastMessage ?? (count > 0 ? $"Restauração agendada ({count} arquivos). Feche e abra o TzOrbity para aplicar." : "Importação cancelada."));
        }

        var export = Row(backup, "Exportar",
            "Salva seus dados em um arquivo.\n"
            + "Com senha (recomendado): abre em outro computador, e sem a senha ninguém lê. Não dá para recuperar a senha: anote.\n"
            + "Sem senha: abre em outro computador, mas quem pegar o arquivo consegue ler.\n"
            + "Só para este PC: abre apenas no seu usuário do Windows, e é o único que leva os itens fixados.",
            keys: "backup salvar cópia portátil local senha criptografado cifrado");
        var import = Row(backup, "Importar",
            "Traz de volta os dados de um arquivo exportado. Se ele tiver senha, ela é pedida. Você confirma antes se houver atalhos, endereços, contatos ou permissões diferentes. No final, feche e abra o TzOrbity.\n\"Manter fixados\" deixa os itens fixados como estão agora. Arquivos de outras pastas não vão no backup.",
            keys: "backup restaurar senha criptografado cifrado");
        Button Make(string text, Action click)
        {
            var b = SettingsUi.MakeButton(text, click);
            b.Margin = new Thickness(0, 2, 8, 2);
            buttons.Add(b);
            return b;
        }
        var exports = new WrapPanel();
        exports.Children.Add(Make("Exportar com senha…", ExportProtected));
        exports.Children.Add(Make("Exportar sem senha…", () => ExportPlain(true)));
        exports.Children.Add(Make("Exportar só para este PC…", () => ExportPlain(false)));
        export.Below(exports);
        var imports = new WrapPanel();
        imports.Children.Add(Make("Importar dados…", () => Import(false)));
        imports.Children.Add(Make("Importar e manter fixados…", () => Import(true)));
        import.Below(imports);
        status = backup.Status();
    }

    void LocalDataSection()
    {
        var data = Section("Dados neste computador");
        Row(data, "Pasta de dados",
            "Notas, tarefas, agenda, contatos e arquivos só abrem no seu usuário do Windows. Se a senha dele for trocada à força, podem não abrir mais: guarde uma cópia com senha.",
            SettingsUi.MakeButton("Abrir pasta", () =>
            {
                try { Process.Start(new ProcessStartInfo(Native.Explorer, $"\"{Settings.DataDir}\"") { UseShellExecute = true }); }
                catch (Exception e) { Log.Write(e); }
            }), "arquivos explorador");
        Row(data, "Excluir dados e backups", "Apaga tudo o que você guardou no app e fecha. Suas configurações continuam.",
            SettingsUi.MakeButton("Excluir dados e backups…", () =>
            {
                if (Confirm("Apagar permanentemente notas, tarefas, agenda local, histórico de foco e água, bandeja, itens fixados, contatos do WhatsApp, letras salvas, registros e backups automáticos? Não dá para desfazer. Os ajustes serão mantidos. O aplicativo será fechado.",
                        MessageBoxImage.Warning) && IslandWindow.MayLeave() && Application.Current is App app)
                {
                    app.DeleteDataOnExit = true;
                    app.Shutdown();
                }
            }, danger: true), "apagar remover backup");
    }

    // ---------------- Diagnóstico ----------------

    public void DiagnosticsPage()
    {
        HealthSection();
        IslandSection();
    }

    void HealthSection()
    {
        var health = Section("Funcionamento");
        var box = new StackPanel();
        void Refresh()
        {
            box.Children.Clear();
            void Line(string label, string value, Brush tone)
            {
                if (box.Children.Count > 0) box.Children.Add(new Border { Height = 1, Background = K.Stroke });
                var g = K.Cols("*", "auto");
                g.Margin = new Thickness(0, 8, 0, 8);
                var l = K.T(label, 12.8, K.Label);
                l.VerticalAlignment = VerticalAlignment.Center;
                l.ToolTip = label;
                l.Margin = new Thickness(0, 0, 16, 0);
                g.Children.Add(l);
                var v = K.T(value, 12, tone);
                v.VerticalAlignment = VerticalAlignment.Center;
                v.TextAlignment = TextAlignment.Right;
                v.MaxWidth = 440;
                v.ToolTip = value;
                g.Children.Add(v.At(col: 1));
                box.Children.Add(g);
            }

#if DEBUG
            // Números de desenvolvimento: só no ambiente de testes. No relatório que a pessoa copia eles continuam.
            Line("Sessão", $"{Diagnostics.Uptime:h\\:mm\\:ss} · {Diagnostics.Errors} erro(s) · {MotionStats.LongFrames}/{MotionStats.Frames} quadros longos", K.Fg);
            Line("Desempenho", Perf.Line(false) + (Eco.Active ? $" · economia: {Eco.Reason}" : ""), K.Fg);
            Line("Modo jogo", Game.Line(), K.Fg);
#else
            Line("Aberto há", $"{(int)Diagnostics.Uptime.TotalHours} h {Diagnostics.Uptime.Minutes} min", K.Fg);
            if (Eco.Active) Line("Poupando bateria", Eco.Reason, K.Fg);
#endif
            Perf.Sample();
            if (Perf.InUseMb > 0) Line("Memória em uso", $"{Perf.InUseMb:0} MB (a do Gerenciador de Tarefas)", K.Fg);
            Line("Memória reservada", $"{Perf.RamMb:0} MB (inclui o que está parado)", K.Dim);
            // Um serviço pode parar sem lançar exceção: aqui aparece o último sinal de vida.
            foreach (var w in Health.All)
            {
#if !DEBUG
                Line(w.Title, !w.Enabled ? "Desligado" : w.Broken ? "Com problema" : "Funcionando", w.Broken ? K.Red : K.Dim);
                continue;
#else
                var summary = w.Summary(DateTime.Now);
                var detail = summary.StartsWith(w.Title, StringComparison.Ordinal) ? summary[w.Title.Length..].TrimStart(' ', '·') : summary;
                Line(w.Title, detail, w.Broken ? K.Red : K.Dim);
#endif
            }
#if DEBUG
            var top = Diagnostics.Top(6);
            if (top.Count == 0) Line("Erros", "nenhum nesta sessão", K.Dim);
            foreach (var (sig, n) in top) Line(sig, $"{n}×", K.Dim);
            var last = Diagnostics.Recent(1).FirstOrDefault();
            if (last != null) Line("Último erro", last.At.ToString("HH:mm:ss"), K.Label);
#else
            Line("Erros", Diagnostics.Errors == 0 ? "Nenhum desde que o app abriu" : "Houve falhas. Envie o relatório abaixo.", K.Dim);
#endif
        }
        Refresh();
        Row(health, "", keys: "erros desempenho memória serviços", searchTitle: "Funcionamento").Below(box);

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) => Refresh();
        _show.Add(() => { Refresh(); timer.Start(); });
        _hide.Add(timer.Stop);

        Action<string> status = _ => { };
        Actions(health, "Relatório de problemas", "copiar issue erro registro log suporte",
            SettingsUi.MakeButton("Copiar relatório", () =>
            {
                try { Clipboard.SetText(Diagnostics.Report()); status("Relatório copiado. Cole na mensagem para quem vai te ajudar."); }
                catch (Exception e) { Log.Write(e); status("Não foi possível copiar o relatório."); }
            }),
            SettingsUi.MakeButton("Contar o problema no GitHub", () =>
            {
                try
                {
                    // Nada é enviado sozinho: o navegador abre a issue escrita e o usuário decide.
                    Process.Start(new ProcessStartInfo(Diagnostics.OpenIssueUrl(Diagnostics.Report())) { UseShellExecute = true });
                    status("O relatório não leva os nomes das suas pastas. Confira e envie na página que abriu.");
                }
                catch (Exception e) { Log.Write(e); status("Não foi possível abrir o navegador."); }
            }),
            SettingsUi.MakeButton("Limpar erros", () => { Diagnostics.Clear(); Refresh(); status("Erros apagados."); }));
        status = health.Status();
    }

    void IslandSection()
    {
        var section = Section("A ilha não aparece?");
        var island = IslandWindow.Instance;
        if (island == null)
        {
            Row(section, "A ilha não está aberta agora", keys: "sumiu invisível");
            return;
        }
        var seen = island.Health();
        bool broken = seen is { Visible: false };
        Info(section, "Estado", broken ? seen.Text : "Visível, nada a corrigir", broken ? K.Red : K.Fg, "sumiu invisível");
        Info(section, "Posição", island.Describe(), K.Dim, "monitor");
        Action<string> status = _ => { };
        Row(section, "Trazer a ilha de volta", $"Leva a ilha ao topo da tela principal. Em qualquer programa, {Hotkeys.Rescue} faz o mesmo.", SettingsUi.MakeButton("Trazer", () =>
        {
            // Defeito detectado: conserta só ele. Visível mas não achada: o mesmo resgate do Ctrl+Alt+Home.
            var now = island.Health();
            if (now.Visible) island.Recenter(); else island.Fix(now);
            status("A ilha está no topo da tela principal.");
        }), "sumiu recuperar");
        status = section.Status();
    }
}
