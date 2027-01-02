using System.Text.Json.Serialization;

namespace TzOrbity;

public enum IslandStyle { Classic, Floating }
public enum IslandLook { LiquidGlass, DarkGlass, SolidBlack }
public enum IslandAnchor { TopCenter, TopLeft, TopRight, Custom }
public enum FullscreenMode { Hide, NoExpand, Keep }
public enum CollapseMode { Instant, Fast, Smooth }

/// <summary>Intensidade global do movimento (Etapa 7): os estilos viram presets sobre a mesma física.</summary>
public enum MotionIntensity { Discreet, Natural, Expressive }

/// <summary>Frequência das expressões dos olhos da pílula recolhida.</summary>
public enum EyesFrequency { Low, Normal, High }

public static class EyeModes
{
    public static readonly (string, EyesFrequency)[] All =
    {
        ("Rara", EyesFrequency.Low), ("Normal", EyesFrequency.Normal), ("Frequente", EyesFrequency.High)
    };
}

/// <summary>Reduções do modo jogo. O padrão e cada perfil de app escolhem quais valem.</summary>
[Flags]
public enum GameActions
{
    None = 0,
    QuietAnimations = 1,   // transições viram corte seco (sem física decorativa)
    HideEyes = 2,          // olhos e expressões desligados
    HoldBanners = 4,       // banners segurados no Inbox; resumo ao sair
    PauseServices = 8,     // clima, calendário, agentes e atualizações sem consultas periódicas
    All = QuietAnimations | HideEyes | HoldBanners | PauseServices
}

/// <summary>Perfil de um app: quando ele está em tela cheia ou janela sem bordas, estas ações valem no lugar do padrão.</summary>
public class GameProfile
{
    /// <summary>Nome do processo sem .exe (ex.: cs2).</summary>
    public string App { get; set; } = "";
    public GameActions Actions { get; set; } = GameActions.All;

    /// <summary>O nome no que a pessoa escreveu ou colou: "C:\Jogos\cs2.exe" vale como cs2. Com a pasta junto, a regra nunca valeria. Vazio: não há nome.</summary>
    internal static string NameIn(string text)
    {
        string name = text.Trim().Trim('"').Split('\\', '/')[^1].Trim();
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 ? name : "";
    }
}

public class ShortcutItem
{
    public string Name { get; set; } = "";
    public string Command { get; set; } = "";
    public string Args { get; set; } = "";
}

public class EndpointItem
{
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
}

/// <summary>Todas as preferências do usuário. Persistidas em %AppData%\TzOrbity\settings.json.</summary>
public class AppSettings
{
    // Aparência
    public IslandStyle Style { get; set; } = IslandStyle.Classic;
    public IslandLook Look { get; set; } = IslandLook.SolidBlack;
    public string AccentId { get; set; } = "lime";
    // 660×240 ocupa a mesma área do Início (800×196): trocar de seção não faz a ilha crescer na tela.
    public const double DefaultExpandedWidth = 660;
    public const double DefaultExpandedHeight = 240;
    /// <summary>Faixa do controle proporcional, sobre o tamanho padrão.</summary>
    public const double MinScale = 0.86, MaxScale = 1.18;
    public double ExpandedWidth { get; set; } = DefaultExpandedWidth;
    public double ExpandedHeight { get; set; } = DefaultExpandedHeight;
    public double CollapsedWidth { get; set; } = 150;
    public double CollapsedHeight { get; set; } = 36;
    /// <summary>Configurações &gt; Aparência: largura e altura editadas separadamente (em vez do controle proporcional).</summary>
    public bool ManualSize { get; set; }

    /// <summary>Escala da ilha aberta no controle proporcional. Quem manda é a largura.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double ExpandedScale => Math.Clamp(ExpandedWidth / DefaultExpandedWidth, MinScale, MaxScale);

    /// <summary>
    /// Largura e altura voltam a andar juntas. Sem isto a altura de um ajuste antigo (ou das medidas separadas, já
    /// desligadas) continuava valendo, com um controle que mostrava só a largura.
    /// </summary>
    public void ScaleExpanded(double scale)
    {
        scale = double.IsFinite(scale) ? Math.Clamp(scale, MinScale, MaxScale) : 1;
        ExpandedWidth = DefaultExpandedWidth * scale;
        ExpandedHeight = Math.Max(Placement.ManualMinHeight, DefaultExpandedHeight * scale);
    }
    public double Opacity { get; set; } = 0.85;     // transparência do vidro (0.01 a 1)
    public double BlurAmount { get; set; } = 36;    // desfoque do vidro (0 desliga)
    public bool Animations { get; set; } = true;
    /// <summary>Com a ilha aberta, o vidro acompanha o que se mexe atrás dela; desligado, fica a foto da abertura.</summary>
    public bool LiveGlass { get; set; } = true;
    /// <summary>As barrinhas e o pulso que seguem o som. Desligadas, o áudio nem é lido.</summary>
    public bool SoundBars { get; set; } = true;
    /// <summary>A chamada do Discord aparece com a ilha fechada, na pílula ou na mini ilha.</summary>
    public bool DiscordPill { get; set; } = true;
    /// <summary>Modo leve (<see cref="TzOrbity.LightMode"/>) e o que ele desligou, para devolver ao sair.</summary>
    public bool LightMode { get; set; }
    public List<string> LightOff { get; set; } = new();
    /// <summary>Cometa na abertura do app antes de a ilha aparecer (opção "Cometa ao abrir").</summary>
    public bool CometIntro { get; set; } = true;
    /// <summary>Olhos no topo da ilha expandida e expressões do mascote.</summary>
    public bool EyesEnabled { get; set; } = true;
    public bool MiniOrbEnabled { get; set; } = true;
    public EyesFrequency EyesFrequency { get; set; } = EyesFrequency.Normal;
    /// <summary>Animações valem quando o usuário quer E o Windows não pediu movimento reduzido.</summary>
    [JsonIgnore] public bool Animate => Animations && !SystemMotion.Snap;
    public IslandAnim IslandAnim { get; set; } = IslandAnim.Fluid;
    /// <summary>Halo de sombra em volta da ilha (a região da janela cresce e o halo é click-through).</summary>
    public bool WindowShadow { get; set; } = true;
    /// <summary>Discreto / Natural / Expressivo — escala amplitude, defasagem e firmeza das molas.</summary>
    public MotionIntensity MotionIntensity { get; set; } = MotionIntensity.Natural;
    /// <summary>Anel com o nível da bateria ao lado da data, na ilha aberta. Num PC sem bateria ele nunca aparece.</summary>
    public bool ShowBattery { get; set; } = true;
    public bool MediaBlurBackground { get; set; } = true;
    /// <summary>Mídia: mostra a capa inteira (Uniform) em vez de preencher a coluna cortando retrato/ultrawide.</summary>
    public bool CoverContain { get; set; }
    /// <summary>Espelho: inverte a imagem na horizontal (padrão, como um espelho de verdade).</summary>
    public bool MirrorFlip { get; set; } = true;

    // Posição
    public IslandAnchor Anchor { get; set; } = IslandAnchor.TopCenter;
    public double CustomX { get; set; }             // centro X absoluto, em pixels
    public double CustomY { get; set; }             // topo, em pixels
    public int Monitor { get; set; } = PrimaryScreenIndex();   // padrão: monitor principal (só vale para quem ainda não tem settings.json)
    static int PrimaryScreenIndex()
    {
        try { return Math.Max(0, Array.FindIndex(System.Windows.Forms.Screen.AllScreens, s => s.Primary)); }
        catch { return 0; }
    }

    // Comportamento
    // Padrão novo: só clique. O hover estava abrindo a ilha mesmo com "clicar" ligado e atrapalhava os gestos da ilha recolhida.
    public bool ExpandOnHover { get; set; } = false;
    public bool ExpandOnClick { get; set; } = true;
    /// <summary>Ilha fixa: fica aberta e não recolhe sozinha (clique fora, Esc, mouse fora e inatividade não a fecham).</summary>
    public bool PinIsland { get; set; }
    /// <summary>A pessoa já respondeu, no Início, se a ilha pode buscar clima, letras e capas na internet.</summary>
    public bool OnlineAsked { get; set; }
    public bool WeatherEnabled { get; set; } = true;
    public bool VideoCoversEnabled { get; set; } = true;
    // Só isto libera a rede. Sem resposta nada sai do PC, mesmo com o ajuste ligado de uma versão antiga.
    [JsonIgnore] public bool WeatherOn => OnlineAsked && WeatherEnabled;
    [JsonIgnore] public bool VideoCoversOn => OnlineAsked && VideoCoversEnabled;
    [JsonIgnore] public bool LyricsOn => OnlineAsked && LyricsEnabled;
    /// <summary>Quem aceitou as letras antes do LRCMux só disse sim ao LRCLIB: o serviço novo espera um sim próprio.</summary>
#if !LOJA
    [JsonIgnore] public bool LyricsMoreOn => LyricsOn && LyricsMoreEnabled;
#else
    /// <summary>A versão da Store não tem o LRCMux; a escolha feita na do GitHub fica guardada.</summary>
    [JsonIgnore] public bool LyricsMoreOn => false;
#endif
    /// <summary>Permitir mantém desligado o que a pessoa já tinha desligado; negar desliga os três.</summary>
    public void AnswerOnline(bool allow)
    {
        if (!allow) WeatherEnabled = VideoCoversEnabled = LyricsEnabled = false;
#if !LOJA
        LyricsMoreEnabled = allow && LyricsEnabled;                 // a pergunta cita os dois serviços
#endif
        OnlineAsked = true;
    }
    /// <summary>Mexer num botão antes de responder vale como resposta só para ele: os outros ficam desligados.</summary>
    public void ChooseOnline(Action<AppSettings> set)
    {
        if (!OnlineAsked) AnswerOnline(false);
        set(this);
    }
    /// <summary>Versão do arquivo de configurações (usada para migrar valores antigos uma única vez).</summary>
    public int SettingsVersion { get; set; }

    // Ilha recolhida: gestos, downloads e agenda
    public bool CollapsedGestures { get; set; } = true;      // rolar = volume · botão do meio = play/pause · arrastar de lado = trocar faixa
    public bool ShowDownloadProgress { get; set; } = true;
    public int AgendaAlertMinutes { get; set; } = 10;        // 0 = não avisar

    // Mídia
    public bool LyricsEnabled { get; set; } = true;          // busca letras na internet quando a página de Mídia está aberta
    public bool LyricsMoreEnabled { get; set; }              // também no LRCMux
    public bool DynamicCoverColor { get; set; } = true;

    // Área de transferência
    public bool ClipboardHistoryEnabled { get; set; } = true;
    public int ClipboardMax { get; set; } = 40;

    // Não perturbar
    public bool FocusDnd { get; set; } = true;
    /// <summary>Não perturbar ligado à mão (pela paleta ou por `--dnd on`), fora do Pomodoro.</summary>
    public bool ManualDnd { get; set; }
    /// <summary>Fim do silêncio ligado à mão (UTC). Nulo = até desligar.</summary>
    public DateTime? DndUntil { get; set; }
    /// <summary>Última duração escolhida, usada pela lua do topo (minutos; ver <see cref="Dnd.On"/>).</summary>
    public int DndMinutes { get; set; }
    public int DndCustom { get; set; } = 45;
    public bool DndSchedule { get; set; }
    public int DndFrom { get; set { field = Math.Clamp(value, 0, 1439); } } = 22 * 60;
    public int DndTo { get; set { field = Math.Clamp(value, 0, 1439); } } = 7 * 60;
    /// <summary>Dias do horário: bit 0 = domingo.</summary>
    public int DndDays { get; set; } = 127;
    /// <summary>O horário de hoje foi desligado à mão: só volta depois disto (UTC).</summary>
    public DateTime? DndSkipUntil { get; set; }
    public bool DndSoundOnly { get; set; }
    public bool DndSummary { get; set; } = true;
    public bool DndMutePc { get; set; }
    /// <summary>O som do PC foi cortado pelo Não Perturbe e precisa voltar.</summary>
    public bool DndMutedPc { get; set; }
    // Ligado, tudo se silencia: cada exceção é a pessoa que abre.
    public bool DndAlarms { get; set; }
    public bool DndBattery { get; set; }
    public bool DndRepeat { get; set; }
    public string DndAllow { get; set; } = "";

    // Energia e dados
    /// <summary>Em bateria fraca (menos de 20%) ou com a economia do Windows, espaça o tique e suspende clima/calendário.</summary>
    public bool AutoEco { get; set; } = true;
    /// <summary>Um backup automático por dia em %AppData%\TzOrbity\backups (mantém os 7 últimos).</summary>
    public bool AutoBackup { get; set; } = true;

    // Atualizações (GitHub Releases)
    public bool UpdateCheckEnabled { get; set; } = true;
    public int UpdateHours { get; set; } = 6;
    public string UpdateNotifiedTag { get; set; } = "";
    /// <summary>Versão que abriu o app por último (gravada a cada abertura): revela que acabou de atualizar ou de voltar.</summary>
    public string LastRunVersion { get; set; } = "";
    /// <summary>Versão que abriu o app antes da atual (destino do botão "Voltar").</summary>
    public string PreviousVersion { get; set; } = "";
    /// <summary>Última versão com as novidades vistas (ver <see cref="News"/>).</summary>
    public string NewsSeen { get; set; } = "";
    /// <summary>Última versão anunciada na ilha.</summary>
    public string NewsTold { get; set; } = "";
    /// <summary>Versão da qual o usuário voltou: não é oferecida de novo (senão a volta seria desfeita na próxima verificação).</summary>
    public string UpdateHoldVersion { get; set; } = "";

    // Sons
    public bool SoundsEnabled { get; set; } = true;
    public double SoundVolume { get; set; } = 0.35;
    public bool AllowDrag { get; set; }   // padrão: ilha travada; o usuário libera em Configurações > Posicionamento
    public int HoverDelayMs { get; set; } = 140;
    public int CollapseDelayMs { get; set; } = 250;          // espera depois que o mouse sai da ilha
    public double IdleCollapseSeconds { get; set; } = 8;     // recolhe se o mouse ficar parado em cima (0 = nunca)
    public CollapseMode CollapseSpeed { get; set; } = CollapseMode.Fast;
    public FullscreenMode Fullscreen { get; set; } = FullscreenMode.Hide;

    // Modo jogo
    /// <summary>Detecta app em tela cheia ou janela sem bordas em primeiro plano e aplica as ações padrão ou o perfil do app.</summary>
    public bool GameMode { get; set; } = true;
    public GameActions GameDefaultActions { get; set; } = GameActions.All;
    /// <summary>Perfis por processo: substituem as ações padrão quando aquele app está em tela cheia. Sem ações = fora do modo jogo.</summary>
    public List<GameProfile> GameProfiles { get; set; } = new();
    public bool StartWithWindows { get; set; }
    public bool ShowTrayIcon { get; set; } = true;
    public Dictionary<string, bool> Modules { get; set; } = new();
    /// <summary>Ordem dos itens na barra lateral da ilha (ids de Modules). Vazio = ordem padrão.</summary>
    public List<string> NavOrder { get; set; } = new();
    /// <summary>Ordem dos cartões da página Início (ids de HomeWidgets). Vazio = ordem padrão.</summary>
    public List<string> HomeOrder { get; set; } = new();
    /// <summary>Cartões do Início que o usuário escondeu (id =&gt; true). Ausente = aparece.</summary>
    public Dictionary<string, bool> HomeHidden { get; set; } = new();
    /// <summary>Posição dos cartões arrastáveis: seção ("home", "system") =&gt; ids em ordem ("home.clock"). Cartão fora de toda lista fica na seção de origem.</summary>
    public Dictionary<string, List<string>> CardOrder { get; set; } = new();
    /// <summary>Widgets do Início por aba (ids de HomeBoard). null = padrão; vazio = nenhum.</summary>
    public List<string>? HomeDaily { get; set; }
    public List<string>? HomeWork { get; set; }

    // Ambientação
    public double AmbienceVolume { get; set; } = 0.7;
    public int AmbienceFadeMinutes { get; set; }                       // 0 = sem fade-out automático
    public Dictionary<string, double> AmbienceLevels { get; set; } = new();

    // Notificações
    public bool BannerEnabled { get; set; } = true;
    public double BannerSeconds { get; set; } = 4;
    public bool ListenWindowsNotifications { get; set; } = true;
    /// <summary>O balão do Windows fica desligado enquanto a ilha mostra o aviso (ver <see cref="WindowsBanners"/>).</summary>
    public bool OnlyIslandNotifies { get; set; }
    /// <summary>A pessoa já escolheu quem avisa. Sem resposta, a ilha não mexe nos avisos do Windows.</summary>
    public bool OnlyIslandAsked { get; set; }
    public void AnswerAlerts(bool only) => (OnlyIslandNotifies, OnlyIslandAsked) = (only, true);
    public Dictionary<string, BannerState> WindowsBannersBefore { get; set; } = new();
    internal static readonly int[] InboxClearIntervals = [0, 5, 15, 30, 60, 180, 360, 720, 1440];
    /// <summary>Tempo de cada aviso na ilha. Zero mantém os avisos até a limpeza manual.</summary>
    public int InboxAutoClearMinutes
    {
        get;
        set => field = InboxClearIntervals.Contains(value) ? value : 0;
    }
    /// <summary>Uma mensagem do WhatsApp chega perguntando se você quer responder ali mesmo.</summary>
    public bool ReplyWhatsApp { get; set; } = true;
    /// <summary>O Orb espia enquanto você escreve a resposta. Só na tela.</summary>
    public bool OrbSnoops { get; set; } = true;
    public bool NotificationPreview { get; set; } = true;
    /// <summary>A ilha não sai em prints, gravações nem na tela compartilhada.</summary>
    public bool HideFromCapture { get; set; }

    // Foco
    public int FocusMinutes { get; set; } = 25;
    public int ShortBreakMinutes { get; set; } = 5;
    public int LongBreakMinutes { get; set; } = 15;
    public int SessionsBeforeLongBreak { get; set; } = 4;
    public int TimerMinutes { get; set; } = 10;
    public int TimerSeconds { get; set; }                // segundos extras do timer (0–59): 1m30s, 0m45s…
    public bool AutoStartNextPhase { get; set; }

    // Clima / agenda / integrações
    public string City { get; set; } = "São Paulo";
    public double Latitude { get; set; } = -23.55;
    public double Longitude { get; set; } = -46.63;
    [JsonConverter(typeof(SealedList))] public List<string> IcsUrls { get; set; } = new();
    public List<EndpointItem> Endpoints { get; set; } = new();
    public List<ShortcutItem> Shortcuts { get; set; } = new()
    {
        new() { Name = "Configurações", Command = "ms-settings:" },
        new() { Name = "Gerenciador de Tarefas", Command = "taskmgr" },
        new() { Name = "Calculadora", Command = "calc" },
        new() { Name = "Recorte de Tela", Command = "ms-screenclip:" },
        new() { Name = "Bloquear PC", Command = "rundll32.exe", Args = "user32.dll,LockWorkStation" },
        new() { Name = "Explorador", Command = "explorer.exe" },
    };

    // Arquivos
    public bool WatchDownloads { get; set; } = true;
    public bool WatchScreenshots { get; set; } = true;
    public string DownloadsPath { get; set; } = "";
    public string ScreenshotsPath { get; set; } = "";

    // Privacidade / voz / atalhos
    public bool MonitorMicrophone { get; set; } = true;
    /// <summary>Microfone em uso (chamada, reunião) liga o Não perturbar e segura os banners até o app soltar o microfone.</summary>
    public bool MicDnd { get; set; } = true;
    /// <summary>O Orb fica ouvindo o chamado "Orb". Desligado, só ouve quando o usuário aperta o atalho ou o microfone.</summary>
    public bool OrbAlways { get; set; }
    /// <summary>Depois de responder a um pedido falado, ouve mais um pouco sem precisar do chamado.</summary>
    public bool OrbFollow { get; set; } = true;
    /// <summary>O Orb responde em voz alta aos pedidos falados.</summary>
    public bool OrbAloud { get; set; }
    /// <summary>Qual das vozes de <see cref="OrbVoice.Names"/>, e o volume dela, de 0 a 1.</summary>
    public int OrbVoiceKind { get; set; }
    public double OrbVoiceVolume { get; set; } = .8;
    /// <summary>A pessoa aceitou que o áudio dos pedidos vá para a Microsoft virar texto (ver OnlineEar).</summary>
    public bool OrbOnline { get; set; }
    /// <summary>A pessoa aceitou que a IA dela ouça de novo o pedido que o ouvido do PC não entendeu (ver OrbService.BetterAsync).</summary>
    public bool OrbAiListens { get; set; }
    /// <summary>As mensagens que o Orb escreve começam com minúscula, e sem ponto final (ver OrbText).</summary>
    public bool OrbLower { get; set; }
    public bool OrbNoStop { get; set; }
    /// <summary>IA que atende o que a lista do Orb não entende: "" (nenhuma), "groq", "gemini" ou "custom". A chave não fica aqui (ver OrbAi).</summary>
    public string OrbAi { get; set; } = "";
    public string OrbAiUrl { get; set; } = "";
    public string OrbAiModel { get; set; } = "";
    /// <summary>Modelo de transcrição da IA do usuário; vazio = o modelo principal ouve o áudio.</summary>
    public string OrbAiVoice { get; set; } = "";
    /// <summary>Tela escolhida no widget Monitores (<see cref="DisplayDevice.Key"/>); null = o primeiro secundário.</summary>
    public string? HomeMonitor { get; set; }
    /// <summary>Na seção Sistema, mexer no brilho de uma tela muda o das outras junto.</summary>
    public bool LinkScreens { get; set; }
    /// <summary>No arquivo continua com o nome do Ditado, que o Orb substituiu: quem trocou a combinação fica com a dele.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("DictationHotkey")]
    public string OrbHotkey { get; set; } = "Ctrl+Alt+D";
    public string ToggleHotkey { get; set; } = "Ctrl+Alt+E";
    /// <summary>Atalho global da captura rápida (nova nota sem abrir a ilha por inteiro). Vazio desliga.</summary>
    public string CaptureHotkey { get; set; } = "Ctrl+Alt+N";
    /// <summary>As rotinas saíram do app. O texto de quem escreveu alguma fica guardado, sem uso, para não se perder.</summary>
    public string Routines { get; set; } = "";
    public string LastCameraId { get; set; } = "";

    public bool IsOn(string module) => !Modules.TryGetValue(module == "files" ? "clipboard" : module, out var v) || v;
}

/// <summary>
/// O que mudou nas configurações. Serve para não reconstruir a interface inteira (nem matar animações)
/// quando o usuário só arrasta um slider.
/// </summary>
[Flags]
public enum SettingsChange
{
    None = 0,
    Look = 1,        // vidro, opacidade, desfoque
    Layout = 2,      // tamanhos, posição, monitor, estilo da ilha
    Motion = 4,      // animações, estilo de animação, velocidade de recolher
    Modules = 8,     // módulos, ordem da barra, cartões do Início
    Behavior = 16,   // abrir ao clicar/passar, atalhos, tela cheia, bandeja
    Service = 32,    // só os serviços leem (sons, foco, avisos, pastas): a ilha não se refaz
    All = ~0
}

public static class Settings
{
    /// <summary>A permissão do Discord. A versão da Store não a usa, mas apaga a que a do GitHub deixou.</summary>
    internal const string CallKey = "discord.bin";
    /// <summary>Falta a resposta sobre a internet. Nas ferramentas só aparece com --welcome (ShowOnline).</summary>
    public static bool OnlinePending => !Current.OnlineAsked && (!Ephemeral || ShowOnline);
    /// <summary>Falta escolher se só a ilha avisa. Sem os avisos do Windows na ilha, não há o que perguntar.</summary>
#if LOJA
    public static bool AlertsPending => false;
#else
    public static bool AlertsPending => Current is { OnlyIslandAsked: false, OnlyIslandNotifies: false, ListenWindowsNotifications: true, BannerEnabled: true }
        && Current.IsOn("inbox") && (!Ephemeral || ShowOnline);
#endif
    internal static bool ShowOnline;

    // A medição antiga podia gravar media=false. Após a migração vale a escolha do usuário.
    public static bool RepairMedia(AppSettings settings)
    {
        if (settings.SettingsVersion >= 5) return false;
        if (!settings.IsOn("media")) settings.Modules["media"] = true;
        settings.SettingsVersion = 5;
        return true;
    }

    public static AppSettings Current { get; private set; } = new();
    public static event Action? Changed;
    /// <summary>Versão tipada de <see cref="Changed"/>: quem precisa de precisão assina esta.</summary>
    public static event Action<SettingsChange>? ChangedKind;
    /// <summary>Pede à ilha para abrir e fechar sozinha, para o usuário ver o estilo de animação escolhido.</summary>
    public static event Action? PreviewAnimation;
    public static void RequestPreview() => PreviewAnimation?.Invoke();
    /// <summary>Pede à ilha para tocar o cometa de abertura na hora (botão "Pré-visualizar cometa").</summary>
    public static event Action? PreviewComet;
    public static void RequestCometPreview() => PreviewComet?.Invoke();
    // Enquanto a migração do nome antigo não acontece (ou se ela falhar), os dados continuam na pasta antiga.
    static string _dataDir = Rebrand.Resolve(Rebrand.OldDir, Rebrand.NewDir);
    public static string DataDir
    {
        get => _dataDir;
        internal set
        {
            lock (WriteGate)
            {
                SettingsWrite.Cancel();
                _dataDir = value;
                SettingsWrite = new(FilePath);
            }
        }
    }

    public static readonly JsonSerializerOptions JsonOpt = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    static string FilePath => Path.Combine(DataDir, "settings.json");
    // A mesma barreira protege snapshots, timers, registro de stores e exclusões.
    internal static readonly object WriteGate = new();
    static PendingJsonWrite SettingsWrite = new(FilePath);
    static readonly List<WeakReference<PendingJsonWrite>> Stores = new();
    static volatile bool _ephemeral;

    internal static void Register(PendingJsonWrite store)
    {
        lock (WriteGate)
        {
            Stores.RemoveAll(r => !r.TryGetTarget(out _));
            Stores.Add(new(store));
        }
    }

    static List<PendingJsonWrite> LiveStores()
    {
        var live = new List<PendingJsonWrite>();
        Stores.RemoveAll(r =>
        {
            if (!r.TryGetTarget(out var store)) return true;
            live.Add(store);
            return false;
        });
        return live;
    }

    /// <param name="safe">
    /// Modo seguro: ignora o arquivo e começa dos padrões, guardando o original como `settings.bad.json`.
    /// É o que evita que um ajuste quebrado tranque o app fora das Configurações (ver <see cref="BootGuard"/>).
    /// </param>
    public static void Load(bool safe = false)
    {
        lock (WriteGate) LoadCore(safe);
    }

    internal static void LoadToolSession(string isolatedDir, bool defaults = false)
    {
        lock (WriteGate)
        {
            AtomicFile.Reset();
            Ephemeral = true;
            string source = FilePath;
            DataDir = isolatedDir;
            Directory.CreateDirectory(DataDir);
            // --defaults: parte dos padrões (como uma primeira execução), sem ler os ajustes do usuário.
            Current = defaults ? new AppSettings() : AtomicFile.ReadJson<AppSettings>(source);
            LoadCore(false, preserveCurrent: true);
        }
    }

    /// <summary>
    /// O que a ilha mudou no Windows e ainda tem de devolver: os balões dos outros aplicativos e o mudo do PC. Não é preferência:
    /// trocar os ajustes (modo seguro, padrões, backup) sem levar isto deixaria os aplicativos calados para sempre.
    /// </summary>
    /// <param name="Last">As versões que rodaram neste PC: as de outro fariam o "Voltar" oferecer uma que nunca esteve aqui, até uma sem correções.</param>
    internal sealed record Owed(Dictionary<string, BannerState> Banners, bool MutedPc, string Last = "", string Previous = "")
    {
        internal void Give(AppSettings s) => (s.WindowsBannersBefore, s.DndMutedPc, s.LastRunVersion, s.PreviousVersion) = (Banners, MutedPc, Last, Previous);

        /// <summary>Lê só isto, sem depender do resto do arquivo; com ele ilegível, vale a cópia. Sem nenhum dos dois, não deve nada.</summary>
        internal static Owed Read(string path) => One(path) ?? One(path + ".bak") ?? new(new(), false);

        static Owed? One(string path)
        {
            try
            {
                using var doc = JsonDocument.Parse(AtRest.Text(File.ReadAllBytes(path)));
                return new(doc.RootElement.TryGetProperty(nameof(AppSettings.WindowsBannersBefore), out var b) ? b.Deserialize<Dictionary<string, BannerState>>(JsonOpt) ?? new() : new(),
                    doc.RootElement.TryGetProperty(nameof(AppSettings.DndMutedPc), out var m) && m.ValueKind == JsonValueKind.True,
                    Text(nameof(AppSettings.LastRunVersion)), Text(nameof(AppSettings.PreviousVersion)));
                string Text(string name) => doc.RootElement.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or System.Security.Cryptography.CryptographicException) { return null; }
        }
    }

    /// <summary>A dívida deste PC enquanto um backup troca o arquivo; a próxima leitura a devolve aos ajustes.</summary>
    internal static Owed? Carried;

    static void LoadCore(bool safe, bool preserveCurrent = false)
    {
        SettingsWrite.Cancel();
        bool dirty = false;
        if (!Ephemeral) Directory.CreateDirectory(DataDir);
        try
        {
            if (safe)
            {
                if (!Ephemeral && File.Exists(FilePath))
                {
                    try { File.Copy(FilePath, Path.Combine(DataDir, "settings.bad.json"), true); }
                    catch (Exception e) { Log.Write("settings backup: " + e.Message); }
                }
                Current = new();
                if (!Ephemeral) Carried ??= Owed.Read(FilePath);
            }
            else if (!preserveCurrent) Current = AtomicFile.ReadJson<AppSettings>(FilePath);
        }
        catch (Exception e) { Log.Write(e); }
        if (Carried is { } owed && !Ephemeral) { Carried = null; owed.Give(Current); dirty = true; }
        if (Current.SettingsVersion < 1)
        {
            // v2.4: quem já usava "Expandir ao clicar" não quer que o hover continue abrindo a ilha.
            if (Current.ExpandOnClick) Current.ExpandOnHover = false;
            if (!Current.ExpandOnClick && !Current.ExpandOnHover) Current.ExpandOnClick = true;
            Current.SettingsVersion = 1;
            dirty = true;
        }
        if (Current.SettingsVersion < 3)
        {
            // Redesign "Dark Luxury": o painel passou a seguir a composição da referência
            // (relógio + clima | sistema na linha 1; player | controles na linha 2). A nova grade depende dessa
            // ordem, então ela é aplicada uma única vez; depois disso arrastar cartões continua mandando.
            Current.HomeOrder = new List<string> { "clock", "weather", "system", "nowplaying", "sound", "battery", "agenda" };
            Current.SettingsVersion = 3;
            dirty = true;
        }
        if (Current.SettingsVersion < 4)
        {
            // A composição da referência usa duas linhas de cartões altos e a barra como cápsula flutuante: com
            // 356 DIP de altura a grade do Início ficava cortada. Também é o formato flutuante (com respiro acima
            // da ilha), que é o da imagem. Uma vez só: depois disso quem manda é Aparência (tamanho e formato).
            if (!Current.ManualSize)
            {
                Current.ExpandedHeight = Math.Max(Current.ExpandedHeight, 430);
                Current.Style = IslandStyle.Floating;
            }
            Current.SettingsVersion = 4;
            dirty = true;
        }
        if (RepairMedia(Current)) dirty = true;
        if (Current.SettingsVersion < 7)
        {
            // Layout Aya: o padrão expandido ficou menor para as páginas novas respirarem melhor.
            // Uma vez só, e só para quem usa o tamanho proporcional; quem escolheu pixels livres mantém os dele.
            if (!Current.ManualSize)
            {
                Current.ExpandedWidth = AppSettings.DefaultExpandedWidth;
                Current.ExpandedHeight = AppSettings.DefaultExpandedHeight;
            }
            Current.SettingsVersion = 7;
            dirty = true;
        }
        if (Current.SettingsVersion < 8)
        {
            // Ctrl+Alt+Espaço é de outros programas em muitos PCs. Só quem ainda está no padrão antigo muda, e só
            // se não deu Ctrl+Alt+E ao Orb ou à captura rápida.
            const string now = "Ctrl+Alt+E";
            if (Current.ToggleHotkey == "Ctrl+Alt+Space" && Current.OrbHotkey != now && Current.CaptureHotkey != now)
                Current.ToggleHotkey = now;
            Current.SettingsVersion = 8;
            dirty = true;
        }
        if (Current.SettingsVersion < 9)
        {
            // As seções ficaram do tamanho do Início. Uma vez só; quem usa largura e altura separadas mantém as dele.
            if (!Current.ManualSize) Current.ScaleExpanded(1);
            Current.SettingsVersion = 9;
            dirty = true;
        }
        // Proporcional: altura e largura saem da mesma escala, dentro da faixa do controle.
        if (!Current.ManualSize) Current.ScaleExpanded(Current.ExpandedScale);
        // Posição livre fora de todas as telas (monitor desconectado, coordenada antiga): a âncora NÃO é desfeita.
        // O Place já encaixa a ilha na área do monitor (FitIsland), então ela aparece na borda da tela mais próxima e
        // a coordenada original fica guardada. Desfazer a âncora aqui e gravar no próximo Save era o que apagava a
        // escolha do usuário — e é o que acontece quando a lista de monitores chega incompleta, o que é comum logo
        // depois de uma atualização (o app reinicia em segundos).
        try { Current.Monitor = Math.Clamp(Current.Monitor, 0, Math.Max(0, System.Windows.Forms.Screen.AllScreens.Length - 1)); }
        catch (Exception e) { Log.Write(e); }
        // Itens que ainda não existem na ordem salva entram no fim, na ordem padrão (módulos novos aparecem para todo mundo).
        Modules.MigrateShelf(Current);
        Modules.MigrateOrb(Current);
        var known = Current.NavOrder.Where(id => Modules.All.Any(m => m.Id == id)).Distinct().ToList();
        known.AddRange(Modules.All.Select(m => m.Id).Where(id => !known.Contains(id)));
        Current.NavOrder = known;
        var home = Current.HomeOrder.Where(id => HomeWidgets.All.Any(w => w.Id == id)).Distinct().ToList();
        home.AddRange(HomeWidgets.All.Select(w => w.Id).Where(id => !home.Contains(id)));
        Current.HomeOrder = home;
        Current.CardOrder ??= new();
        Current.LightOff ??= new();
        LightMode.Reconcile(Current);
        Current.GameProfiles ??= new();
        Current.GameProfiles.RemoveAll(p => string.IsNullOrWhiteSpace(p?.App));
        // A ordem do Início está no arquivo duas vezes (HomeOrder e CardOrder["home"]) e só a primeira era
        // normalizada aqui. Um arquivo gravado com as duas metades diferentes — por outra versão, por um reset, ou
        // por outro processo salvando entre duas aberturas — deixava a lista de Configurações e a grade contando
        // coisas diferentes. Reconciliar antes de qualquer tela existir faz as duas nascerem iguais.
        CardCatalog.SyncHomeNatives();
        if (Application.Current?.Dispatcher.CheckAccess() == true)
            Current.AccentId = K.SetAccent(Current.AccentId);
        if (string.IsNullOrWhiteSpace(Current.DownloadsPath))
            Current.DownloadsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (string.IsNullOrWhiteSpace(Current.ScreenshotsPath))
            Current.ScreenshotsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
        if (dirty) Save();
    }

    /// <summary>Chame depois de alterar qualquer valor: salva (com debounce) e avisa a interface.</summary>
    public static void Apply(SettingsChange kind = SettingsChange.All)
    {
        LightMode.Reconcile(Current);
        if (ChangedKind is { } kindHandlers)
            foreach (Action<SettingsChange> handler in kindHandlers.GetInvocationList())
                try { handler(kind); }
                catch (Exception e) { Log.Write(e); }
        if (Changed is { } handlers)
            foreach (Action handler in handlers.GetInvocationList())
                try { handler(); }
                catch (Exception e) { Log.Write(e); }
        Save();
    }

    /// <summary>
    /// Sessão de ferramenta (--bench, --doctor, --shot): os ajustes valem só em memória e nunca vão para o disco.
    /// Sem isso, um --no-media ou --size de medição ficava gravado e desligava a mídia do usuário.
    /// </summary>
    public static bool Ephemeral
    {
        get => _ephemeral;
        set
        {
            lock (WriteGate)
            {
                _ephemeral = value;
                if (!value) return;
                SettingsWrite.Cancel();
                foreach (var store in LiveStores()) store.Cancel();
            }
        }
    }

    /// <summary>Só grava em disco (com debounce), sem avisar a interface — para ajustes que não mudam o layout.</summary>
    public static void Save()
    {
        lock (WriteGate)
        {
            if (Ephemeral) return;
            try { SettingsWrite.Schedule(Current, 400); }
            catch (Exception e) { Log.Write(e); }
        }
    }

    /// <summary>
    /// Grava agora, sem esperar o adiamento de <see cref="Save"/>. A posição da ilha e a saída do app não podem
    /// depender de o processo continuar vivo mais 400 ms: mover a ilha e fechar em seguida (uma atualização
    /// reinicia o app na hora) deixava o arquivo com a posição antiga e a ilha voltava para o lugar anterior.
    /// </summary>
    public static void Flush()
    {
        try { FlushSettingsOrThrow(); }
        catch (Exception e) { Log.Write(e); }
    }

    internal static void FlushSettingsOrThrow()
    {
        lock (WriteGate)
        {
            if (Ephemeral) return;
            FlushSettings();
        }
    }

    static void FlushSettings()
    {
        SettingsWrite.Capture(Current);
        SettingsWrite.Flush();
    }

    /// <summary>Conclui todas as gravações pendentes, propagando falhas ao chamador.</summary>
    public static void FlushAll()
    {
        lock (WriteGate)
        {
            if (Ephemeral) return;
            var errors = new List<Exception>();
            try { FlushSettings(); }
            catch (Exception e) { errors.Add(e); }
            foreach (var store in LiveStores())
            {
                try { store.Flush(); }
                catch (Exception e) { errors.Add(e); }
            }
            if (errors.Count > 0)
                throw new AggregateException("Falha ao concluir as gravações de dados.", errors);
        }
    }

    public static void Reset()
    {
        // Antes: Current = new(); Load(); — o Load() relia o settings.json do disco e desfazia o reset.
        lock (WriteGate)
        {
            SettingsWrite.Cancel();
            if (!Ephemeral) DeleteWithBackup(FilePath);
            var old = Current;
            Current = new();
            LoadCore(Ephemeral);
            // Histórico de versões não é preferência: sem ele, quem voltou de uma versão ruim a recebia de novo.
            new Owed(old.WindowsBannersBefore, old.DndMutedPc, old.LastRunVersion, old.PreviousVersion).Give(Current);
            (Current.NewsSeen, Current.NewsTold) = (old.NewsSeen, old.NewsTold);
            Current.UpdateHoldVersion = old.UpdateHoldVersion;
            Current.UpdateNotifiedTag = old.UpdateNotifiedTag;
        }
        Apply();
    }

    /// <summary>
    /// Onde cifrar o que ficou legível: a pasta em uso e as dos nomes antigos, que guardam uma cópia das notas.
    /// <paramref name="standard"/> começa pela atual. Com a versão do nome antigo ainda instalada, a pasta dela fica
    /// como está: ela não lê a cifra.
    /// </summary>
    internal static string[] SealDirs(string dataDir, string[] standard, bool oldInstall)
    {
        if (!standard.Contains(dataDir, StringComparer.OrdinalIgnoreCase)) return [dataDir];
        if (oldInstall) return dataDir.Equals(standard[0], StringComparison.OrdinalIgnoreCase) ? [dataDir] : [];
        return [dataDir, .. standard];
    }

    public static void WipeData()
    {
        if (Ephemeral) return;
        lock (WriteGate)
        {
            // Executado no encerramento, após parar os serviços e o backup automático.
            Ephemeral = true;
            Log.SuppressFileWrites(true);
            DeleteAllUserData(DataDir, Rebrand.AllDirs);
        }
    }

    /// <summary>
    /// A migração dos nomes antigos deixa uma cópia nas outras pastas padrão: excluir os dados alcança todas.
    /// settings.json e o marcador ficam, então nada é migrado de volta.
    /// </summary>
    internal static void DeleteAllUserData(string dataDir, params string[] standard)
    {
        // Uma pasta fora do padrão (portátil, teste) é só dela.
        var dirs = standard.Contains(dataDir, StringComparer.OrdinalIgnoreCase)
            ? standard.Distinct(StringComparer.OrdinalIgnoreCase).ToArray() : new[] { dataDir };
        var errors = new List<Exception>();
        foreach (string dir in dirs)
        {
            try { DeleteUserData(dir); }
            catch (Exception e) { errors.Add(e); }
        }
        if (errors.Count > 0) throw new AggregateException("Não foi possível excluir todos os dados.", errors);
    }

    internal static void DeleteUserData(string dir)
    {
        try { if (!File.GetAttributes(dir).HasFlag(FileAttributes.Directory)) throw new IOException("Pasta de dados inválida."); }
        catch (FileNotFoundException) { return; }
        catch (DirectoryNotFoundException) { return; }
        var stores = new[] { "notes.json", "tasks.json", "events.json", "tray.json", "water.json",
            "focus-history.json", "clipboard.json", "clipboard.bin", ContactsStore.FileName, TzOrbity.OrbAi.FileName, CallEar.FileName, CallKey };
        var names = stores.Concat(new[] { "restore.pending.zip", "restore.journal", "restore.journal.tmp",
            "log.txt", "log.txt.1", "log.txt.2", "log.1.txt", "log.2.txt", "doctor.txt" }).ToArray();
        var errors = new List<Exception>();
        void Attempt(Action action) { try { action(); } catch (Exception e) { errors.Add(e); } }
        foreach (var name in names)
        {
            Attempt(() => File.Delete(Path.Combine(dir, name + ".bak")));
            Attempt(() => File.Delete(Path.Combine(dir, name)));
        }
        Attempt(() =>
        {
            foreach (string path in Directory.EnumerateFiles(dir))
            {
                string name = Path.GetFileNameWithoutExtension(path);
                bool atomicTemp = Path.GetExtension(path).Equals(".tmp", StringComparison.OrdinalIgnoreCase) && stores.Any(store =>
                    name.StartsWith(store + ".", StringComparison.OrdinalIgnoreCase) && Guid.TryParseExact(name[(store.Length + 1)..], "N", out _));
                if (atomicTemp || path.EndsWith(Rebrand.TempSuffix, StringComparison.OrdinalIgnoreCase)
                    || Path.GetFileName(path).StartsWith("restore.pending.zip.", StringComparison.OrdinalIgnoreCase)
                    // As cópias guardadas do que não abria são dados da pessoa do mesmo jeito.
                    || stores.Any(store => Path.GetFileName(path).StartsWith(store + ".locked-", StringComparison.OrdinalIgnoreCase)
                        || Path.GetFileName(path).StartsWith(store + ".bak.locked-", StringComparison.OrdinalIgnoreCase)))
                    Attempt(() => File.Delete(path));
                else Attempt(() => { if (Backup.IsLegacyRestoreTemp(path)) File.Delete(path); });
            }
        });
        foreach (var name in names.Concat(new[] { "settings.json" }))
            foreach (var suffix in new[] { ".restore-old", ".restore-new", ".bak.restore-old", ".bak.restore-new" })
                Attempt(() => File.Delete(Path.Combine(dir, name + suffix)));
        foreach (var name in new[] { "clips", "backups", "lyrics" })
        {
            string path = Path.Combine(dir, name);
            Attempt(() =>
            {
                FileAttributes attributes;
                try { attributes = File.GetAttributes(path); }
                catch (FileNotFoundException) { return; }
                catch (DirectoryNotFoundException) { return; }
                if (attributes.HasFlag(FileAttributes.Directory))
                    Directory.Delete(path, !attributes.HasFlag(FileAttributes.ReparsePoint));
                else
                    File.Delete(path);
            });
        }
        if (errors.Count > 0) throw new AggregateException("Não foi possível excluir todos os dados.", errors);
    }

    static void DeleteWithBackup(string path)
    {
        File.Delete(path + ".bak");
        File.Delete(path);
    }
}

/// <summary>Persistência simples em JSON, com gravação adiada.</summary>
public sealed class JsonStore<T> where T : new()
{
    readonly PendingJsonWrite _write;
    public T Data { get; private set; }

    public JsonStore(string name)
    {
        lock (Settings.WriteGate)
        {
            string path = Path.Combine(Settings.DataDir, name + ".json");
            Data = AtomicFile.ReadJson<T>(path);
            _write = new(path, () =>
            {
                if (Data is System.Collections.IList list && !list.IsReadOnly && !list.IsFixedSize)
                    list.Clear();
                else Data = new T();
            });
            Settings.Register(_write);
        }
    }

    public void Save()
    {
        lock (Settings.WriteGate)
        {
            if (Settings.Ephemeral) return;
            _write.Schedule(Data, 500);
        }
    }

    public void Flush()
    {
        lock (Settings.WriteGate)
        {
            if (Settings.Ephemeral) return;
            try { _write.Flush(); }
            catch (Exception e) { Log.Write(e); }
        }
    }
}

/// <summary>Snapshot e debounce compartilhados. Todos os métodos são chamados sob Settings.WriteGate.</summary>
internal sealed class PendingJsonWrite(string path, Action? clearData = null)
{
    public string Path { get; } = path;
    System.Threading.Timer? _timer;
    byte[]? _pending;
    Exception? _snapshotError;
    long _generation;

    public void Capture<T>(T data)
    {
        Cancel();
        try { _pending = JsonSerializer.SerializeToUtf8Bytes(data, Settings.JsonOpt); }
        catch (Exception e) { _snapshotError = e; throw; }
    }

    public void Schedule<T>(T data, int delay)
    {
        Capture(data);
        Arm(delay, 5);
    }

    /// <summary>Nos testes, menos espera entre uma tentativa e outra.</summary>
    internal static int RetryMs = 5000;

    // Um antivírus ou um backup pode segurar o arquivo por um instante: sem tentar de novo, a mudança só iria ao disco na próxima ou na saída.
    void Arm(int delay, int tries)
    {
        long generation = _generation;
        _timer = new System.Threading.Timer(_ =>
        {
            lock (Settings.WriteGate)
            {
                if (generation != _generation || Settings.Ephemeral) return;
                try { Flush(); }
                catch (Exception e)
                {
                    Log.Write(e);
                    if (tries > 1 && _pending != null) Arm(RetryMs, tries - 1);
                }
            }
        }, null, delay, System.Threading.Timeout.Infinite);
    }

    void StopTimer()
    {
        _generation++;
        _timer?.Dispose();
        _timer = null;
    }

    public void Flush()
    {
        StopTimer();
        if (_snapshotError != null)
            throw new InvalidOperationException("Falha ao serializar " + Path, _snapshotError);
        if (_pending == null) return;
        AtomicFile.Write(Path, AtRest.Close(Path, _pending));
        _pending = null;
    }

    public void Cancel()
    {
        StopTimer();
        _pending = null;
        _snapshotError = null;
    }

    public void Clear()
    {
        Cancel();
        clearData?.Invoke();
    }
}

public static class Log
{
    // Rotação: um app sempre-ligado enchia o log.txt por semanas, e cada evento pagava uma escrita
    // crescente. ~1 MB, mantendo log.txt + log.1.txt + log.2.txt (3 arquivos).
    const long MaxBytes = 1_000_000;
    static readonly object Gate = new();
    static long _size = -1;
    static bool _fileWritesSuppressed;
    // A mesma linha sem parar (um laço) apagaria, pela rotação, justamente o que explica o defeito.
    const int MaxSame = 50;
    static string _lastText = "";
    static int _same;

    // Excluir os dados encerra a gravação de logs, inclusive de serviços ainda finalizando tarefas.
    internal static void SuppressFileWrites(bool suppress)
    {
        lock (Gate) _fileWritesSuppressed = suppress;
    }

    public static void Write(object? o)
    {
        try
        {
            string path = Path.Combine(Settings.DataDir, "log.txt");
            string text = Diagnostics.Sanitize(o?.ToString() ?? "");
            string line = $"[{DateTime.Now:s}] {text}\n";
            lock (Gate)
            {
                _same = text == _lastText ? _same + 1 : 0;
                _lastText = text;
                if (!_fileWritesSuppressed && _same < MaxSame)
                {
                    if (_size < 0) _size = File.Exists(path) ? new FileInfo(path).Length : 0;
                    if (_size >= MaxBytes) { Rotate(path); _size = 0; }
                    File.AppendAllText(path, line);
                    _size += line.Length;
                }
            }
        }
        catch { }
        // Exceção também vira sinal visível: Configurações → Diagnóstico (antes ficava só no txt).
        if (o is Exception ex) Diagnostics.Record(ex);
    }

    /// <summary>log.txt → log.1.txt → log.2.txt. Público para o teste de rotação.</summary>
    public static void Rotate(string path)
    {
        try
        {
            string second = path + ".2";
            if (File.Exists(second)) File.Delete(second);
            string first = path + ".1";
            if (File.Exists(first)) File.Move(first, second, true);
            if (File.Exists(path)) File.Move(path, first, true);
        }
        catch { }
    }
}

public record ModuleInfo(string Id, string Glyph, string Title);

/// <summary>
/// As regras de ordem das listas arrastáveis (barra da ilha e cartões do Início). Ficam num lugar só para a
/// matemática do índice existir uma vez.
/// </summary>
public static class Ordering
{
    /// <summary>Ordem efetiva: a salva, sem ids desconhecidos nem repetidos, completada com os que faltam no padrão.</summary>
    public static List<string> Resolve(IEnumerable<string>? saved, IEnumerable<string> defaults)
    {
        var all = defaults.ToList();
        if (saved == null) return all;
        var list = saved.Where(all.Contains).Distinct().ToList();
        if (list.Count == 0) return all;
        list.AddRange(all.Where(id => !list.Contains(id)));
        return list;
    }

    /// <summary>Troca o item com o vizinho (delta ±1). Nulo quando o movimento não muda nada.</summary>
    public static List<string>? Swap(IEnumerable<string> order, string id, int delta)
    {
        var list = order.ToList();
        int i = list.IndexOf(id), j = i + delta;
        if (i < 0 || j < 0 || j >= list.Count) return null;
        (list[i], list[j]) = (list[j], list[i]);
        return list;
    }

    /// <summary>
    /// Move o item para a posição final <paramref name="index"/> da lista atual (com o próprio item dentro). Tirar o
    /// item desloca o alvo uma casa para a esquerda quando ele estava antes — sem isso, "depois do último" caía no
    /// fim errado. Nulo quando nada muda.
    /// </summary>
    public static List<string>? MoveTo(IEnumerable<string> order, string id, int index)
    {
        var list = order.ToList();
        int i = list.IndexOf(id);
        if (i < 0) return null;
        index = Math.Clamp(index, 0, list.Count);
        if (index > i) index--;
        if (index == i) return null;
        list.RemoveAt(i); list.Insert(index, id);
        return list;
    }
}

public static class Modules
{
    public static readonly ModuleInfo[] All =
    {
        new("home", "\uE80F", "Início"),
        new("media", "\uE8D6", "Mídia"),
        new("focus", "\uE916", "Foco"),
        new("ambience", "\uE995", "Ambientação"),
        new("inbox", "\uE715", "Notificações"),
        new("productivity", "\uE70F", "Produtividade"),
        new("clipboard", "\uE77F", "Prateleira"),
        new("mixer", "\uE767", "Mixer de volume"),
        new("system", "\uE772", "Sistema"),
        new("ai", "AI", "Agentes de IA"),
#if !LOJA
        new("discord", "\uE717", "Discord"),
#endif
        new("mirror", "\uE722", "Espelho"),
        new("orb", "\uE720", "Orb"),
    };

    internal static void MigrateShelf(AppSettings s)
    {
        if (!s.NavOrder.Contains("files") && !s.Modules.ContainsKey("files")) return;
        // Acesso aos arquivos não concede permissão para registrar cópias.
        s.ClipboardHistoryEnabled &= s.IsOn("clipboard");
        s.Modules["clipboard"] = s.IsOn("clipboard") || !s.Modules.TryGetValue("files", out var enabled) || enabled;
        s.Modules.Remove("files");
        s.NavOrder = s.NavOrder.Select(id => id == "files" ? "clipboard" : id).Distinct().ToList();
    }

    /// <summary>O Orb entrou no lugar do Ditado: mesma posição na barra, ligado ou desligado como estava.</summary>
    internal static void MigrateOrb(AppSettings s)
    {
        if (s.Modules.Remove("dictation", out var on)) s.Modules.TryAdd("orb", on);
        s.NavOrder = s.NavOrder.Select(id => id == "dictation" ? "orb" : id).Distinct().ToList();
    }

    public static string Title(string id) => All.FirstOrDefault(m => m.Id == (id == "files" ? "clipboard" : id))?.Title ?? id;

    /// <summary>Ids na ordem escolhida pelo usuário (Configurações &gt; Módulos).</summary>
    public static IEnumerable<string> Order() => Ordering.Resolve(Settings.Current.NavOrder, All.Select(m => m.Id));

    /// <summary>
    /// A ordem inteira com <paramref name="id"/> na posição <paramref name="at"/> entre as seções à mostra. Entra logo depois
    /// da vizinha visível de cima, e as ocultas não andam: assim cada uma volta para o lugar de onde saiu.
    /// </summary>
    public static List<string> Place(IEnumerable<string> order, Func<string, bool> shown, string id, int at)
    {
        var full = order.ToList();
        int now = full.Where(shown).ToList().IndexOf(id);
        if (now < 0) return full;
        var seen = full.Where(x => x != id && shown(x)).ToList();
        at = Math.Clamp(at, 0, seen.Count);
        if (at == now) return full;
        full.Remove(id);
        // No topo entra logo antes da primeira visível: antes das ocultas do começo ela as empurraria para baixo.
        int slot = at > 0 ? full.IndexOf(seen[at - 1]) + 1 : seen.Count > 0 ? full.IndexOf(seen[0]) : 0;
        full.Insert(slot, id);
        return full;
    }
}

/// <summary>Cartões da página Início, que o usuário liga, desliga e reordena (Configurações &gt; Módulos).</summary>
public static class HomeWidgets
{
    public static readonly (string Id, string Title)[] All =
    {
        // Ordem padrão do painel: composição da referência (relógio + clima | sistema; player | controles).
        // Relógio e clima são um cartão só, como na foto.
        ("clock", "Relógio e clima"),
        ("system", "Sistema"),
        ("nowplaying", "Tocando agora"),
        ("sound", "Controles"),
        ("battery", "Bateria"),
        ("agenda", "Agenda"),
    };

    public static string Title(string id) => All.FirstOrDefault(w => w.Id == id).Title ?? id;

    /// <summary>O cartão aparece no Início? (ausente em HomeHidden = sim)</summary>
    public static bool IsOn(string id) => !Settings.Current.HomeHidden.TryGetValue(id, out var hidden) || !hidden;

    public static IEnumerable<string> Order() => Ordering.Resolve(Settings.Current.HomeOrder, All.Select(w => w.Id));

    public static void Move(string id, int delta)
    {
        if (Ordering.Swap(Order(), id, delta) is not { } list) return;
        Commit(list);
    }

    /// <summary>Move o cartão para uma posição da ordem (arrastar em Configurações &gt; Módulos &gt; Cartões da página Início).</summary>
    public static void MoveTo(string id, int index)
    {
        if (Ordering.MoveTo(Order(), id, index) is not { } list) return;
        Commit(list);
    }

    /// <summary>
    /// Grava a ordem inteira e reescreve junto a ordem dos cartões nativos na seção Início. É o único caminho de
    /// escrita: com a gravação espalhada era possível a lista de Configurações dizer uma ordem e a grade mostrar outra.
    /// </summary>
    public static void Commit(IEnumerable<string> order)
    {
        Settings.Current.HomeOrder = order.ToList();
        CardCatalog.SyncHomeNatives();
        Settings.Apply(SettingsChange.Modules);
    }
}

public class InboxItem
{
    public string Id { get; } = Guid.NewGuid().ToString("N");
    public string Source { get; set; } = "";
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public DateTime Time { get; set; } = DateTime.Now;
    public bool Important { get; set; }
    /// <summary>Já esteve à vista na página Notificações: a bolinha de novo some.</summary>
    public bool Seen { get; set; }
    /// <summary>Ação ao tocar no banner (ex.: "update"); vazio = abrir o Inbox.</summary>
    public string Action { get; set; } = "";
    /// <summary>O aplicativo do Windows que avisou: tocar no aviso o abre. Vazio = aviso da própria ilha.</summary>
    public string AppId { get; set; } = "";
    /// <summary>Com quem é a conversa do WhatsApp que dá para responder pela ilha; vazio = aviso comum. Vale mesmo com o conteúdo oculto.</summary>
    public string Reply { get; set; } = "";
    /// <summary>A foto de quem escreveu, que chega depois do aviso; null (ou resultado null) = o balão fica com as iniciais.</summary>
    public Task<ImageSource?>? Photo { get; set; }
    /// <summary>O ícone do aplicativo que avisou; null (ou resultado null) = o símbolo da ilha para a origem.</summary>
    public Task<ImageSource?>? Icon { get; set; }
    /// <summary>Aviso de exemplo: responder a ele não envia nada.</summary>
    public bool Sample { get; set; }
}

/// <summary>Barramento central: qualquer módulo publica notificações e eventos de agentes aqui.</summary>
public static class Hub
{
    // Uma única atualização da página e do contador, mesmo quando expiram muitos avisos juntos.
    sealed class InboxCollection : ObservableCollection<InboxItem>
    {
        public void RemoveMatching(Predicate<InboxItem> match)
        {
            CheckReentrancy();
            int before = Count;
            for (int i = Count - 1; i >= 0; i--)
                if (match(Items[i])) Items.RemoveAt(i);
            if (Count == before) return;
            OnPropertyChanged(new(nameof(Count)));
            OnPropertyChanged(new("Item[]"));
            OnCollectionChanged(new(System.Collections.Specialized.NotifyCollectionChangedAction.Reset));
        }
    }

    static readonly InboxCollection _inbox = new();
    public static ObservableCollection<InboxItem> Inbox => _inbox;
    public static event Action<InboxItem>? Banner;
    public static event Action<AgentEvent>? AgentEventRaised;

    /// <summary>Mostra um aviso de exemplo na ilha, sem som e sem guardar no Inbox.</summary>
    public static void Preview(InboxItem it) => Banner?.Invoke(it);

    // ---- Não perturbar (Pomodoro ou chamada): enquanto está ligado os banners ficam retidos; as notificações continuam indo para o Inbox.
    static readonly List<InboxItem> _held = new();
    static bool _dndWas;

    /// <summary>
    /// A regra do Não perturbar, sem tocar em serviço: manual (`--dnd on`, paleta), foco do Pomodoro ou
    /// microfone em uso (chamada, reunião). É pura para dar para testar no runner.
    /// </summary>
    public static bool DndRule(bool manual, bool focusDnd, bool pomoFocus, bool micDnd, bool micInUse)
        => manual || (focusDnd && pomoFocus) || (micDnd && micInUse);

    /// <summary>true quando alguma das regras do <see cref="DndRule"/> está valendo agora.</summary>
    public static bool DndActive => Dnd.Active;

    /// <summary>
    /// Programas que ficam com o microfone aberto o tempo todo: tratam o som, gravam a tela ou são a fala do próprio Windows. Não
    /// são uma chamada, e contá-los segurava todos os avisos para sempre.
    /// </summary>
    static readonly string[] AlwaysOn = { "speechruntime", "tzorbity", "nvidia broadcast", "nvidia rtx voice", "nvidia overlay", "nvidia share", "nvcontainer", "nvsphelper", "steelseries", "voicemod", "krisp",
        "voicemeeter", "wavelink", "elgato", "icue", "lghub", "razer", "rtkaud", "rtkuwp", "nahimic", "a-volute", "sonicstudio", "obs32", "obs64", "medal", "audiodg" };
    /// <summary>Quem usa o microfone e pode ser uma chamada.</summary>
    internal static List<string> Callers(IEnumerable<string> apps) => apps.Where(a => !AlwaysOn.Any(o => a.StartsWith(o, StringComparison.OrdinalIgnoreCase))).ToList();

    /// <summary>Por que os avisos não aparecem na ilha agora; vazio = aparecem.</summary>
    internal static string HoldReason()
    {
        var s = Settings.Current;
        if (!s.BannerEnabled) return "\"Mostrar avisos na ilha\" está desligado";
        if (Dnd.UserQuiet) return s.DndSoundOnly ? "" : "o Não Perturbe está ligado";
        if (Dnd.AutoQuiet && s.MicDnd && Callers(Svc.Audio.MicApps) is { Count: > 0 } calls) return "o microfone está em uso por " + string.Join(", ", calls.Take(3));
        if (DndActive) return "o foco está em andamento";
        return Game.HoldBanners ? "o modo jogo está segurando os avisos" : "";
    }
    /// <summary>Regra pura de retenção de banners: Não perturbar ou modo jogo com "segurar avisos".</summary>
    public static bool HoldRule(bool dnd, bool gameHold) => dnd || gameHold;
    /// <summary>true quando os banners estão sendo retidos agora (entregues em resumo ao acabar).</summary>
    public static bool HoldActive => HoldRule(DndActive, Game.HoldBanners);
    public static int HeldCount => _held.Count;
    public static event Action? HeldChanged;

    internal static void RemoveInboxItem(InboxItem item)
    {
        bool held = _held.Remove(item);
        Inbox.Remove(item);
        if (held) HeldChanged?.Invoke();
    }

    internal static void RemoveInboxItems(Predicate<InboxItem> match)
    {
        int held = _held.RemoveAll(match);
        _inbox.RemoveMatching(match);
        if (held > 0) HeldChanged?.Invoke();
    }

    public static void ClearInbox()
    {
        _held.Clear();
        _dndWas = false;
        Inbox.Clear();
        HeldChanged?.Invoke();
    }

    public static void Notify(string source, string title, string text, bool important = false, bool banner = true, bool bypassDnd = false, string reply = "", Task<ImageSource?>? photo = null, Task<ImageSource?>? icon = null, string action = "", string appId = "")
    {
        // Quase tudo aqui veio de outro programa. O "reply" fica como veio: é o nome que o WhatsApp mostra.
        (source, title, text) = (Outside.Line(source, 60), Outside.Line(title), Outside.Body(text));
        try
        {
            Application.Current.Dispatcher.Invoke(() =>
            {
                var it = new InboxItem { Source = source, Title = title, Text = text, Important = important, Reply = reply, Photo = photo, Icon = icon, Action = action, AppId = appId };
                Inbox.Insert(0, it);
                while (Inbox.Count > 200) RemoveInboxItem(Inbox[^1]);
                if (!banner || !Settings.Current.BannerEnabled) return;
                var verdict = HoldActive ? Dnd.Judge(Settings.Current, source, title, bypassDnd, Dnd.UserQuiet, DateTime.UtcNow, action) : Dnd.Verdict.Ring;
                if (verdict == Dnd.Verdict.Hold) { _held.Add(it); _dndWas = true; HeldChanged?.Invoke(); return; }
                if (verdict == Dnd.Verdict.Ring && !(appId.StartsWith("agent:", StringComparison.Ordinal) && Approvals.Waiting(appId[6..]))) SoundFx.Alarm();      // o cartão já tocou
                if (TakeOver?.Invoke(it) != true) Banner?.Invoke(it);
            });
        }
        catch (Exception e) { Log.Write(e); }
    }

    /// <summary>Quem mostra um aviso do seu jeito devolve true e o balão não sai. O Inbox e o som são os de sempre.</summary>
    internal static Func<InboxItem, bool>? TakeOver;

    /// <summary>
    /// Chamado a cada mudança que mexe no Não perturbar (foco, microfone, manual): se ele acabou, entrega o
    /// resumo do que chegou. Ligar é só marcar: nada é entregue.
    /// </summary>
    public static void EvaluateDnd()
    {
        bool now = HoldActive;
        if (_dndWas && !now) { var held = TakeHeld(); if (held.Count > 0 && Settings.Current.DndSummary) Banner?.Invoke(Summary(held)); }
        _dndWas = now;
        Dnd.Sync();
    }

    /// <summary>Esvazia a fila de retidos (usado quando o próprio aviso de fim de foco vai carregar o resumo).</summary>
    public static List<InboxItem> TakeHeld()
    {
        var l = _held.ToList(); _held.Clear(); _dndWas = HoldActive;
        if (l.Count > 0) HeldChanged?.Invoke();
        return l;
    }

    public static InboxItem Summary(List<InboxItem> held)
    {
        var names = held.Select(h => h.Source).Where(x => x.Length > 0).GroupBy(x => x).OrderByDescending(g => g.Count()).Select(g => g.Key).ToList();
        string who = names.Count switch { 0 => "", 1 => names[0], 2 => $"{names[0]} e {names[1]}", _ => $"{names[0]}, {names[1]} e mais {names.Count - 2}" };
        return new InboxItem
        {
            Source = "Não Perturbe",
            Title = held.Count == 1 ? "1 notificação esperando" : $"{held.Count} notificações esperando",
            Text = who.Length > 0 ? $"{who} — toque para ver" : "Toque para ver",
            Important = true
        };
    }

    static readonly Queue<long> _fromPrograms = new(), _fromAgents = new();
    /// <summary>Um programa em laço não toma a ilha: passam 5 balões a cada 10 s, e o resto vai direto para a lista.</summary>
    /// <param name="agents">Os agentes contam à parte: um script em laço não pode calar o pedido de um deles.</param>
    internal static bool Room(long now, bool agents = false)
    {
        var shown = agents ? _fromAgents : _fromPrograms;
        while (shown.Count > 0 && now - shown.Peek() >= 10_000) shown.Dequeue();
        if (shown.Count >= 5) return false;
        shown.Enqueue(now);
        return true;
    }

    public static void HandleIpc(IpcMessage m)
    {
        switch (m.Type)
        {
            case "notify":
                Notify("Mensagem", m.Title ?? "", m.Text ?? "", banner: Room(Environment.TickCount64));
                break;
            case "agent":
                if (!string.IsNullOrWhiteSpace(m.Agent))
                    AgentEventRaised?.Invoke(new AgentEvent(m.Agent!.ToLowerInvariant(), m.State, m.Text, m.Progress, m.UsageSession, m.UsageWeekly));
                break;
            // ---- Controle local (scripts, AutoHotkey, Stream Deck, atalhos do Windows)
            case "timer":
            {
                // m.Value chega em SEGUNDOS da CLI (--timer 90s = 1:30). Dividir e arredondar perdia a parte
                // certa: 90 s viravam 2:30 e 45 s viravam 1:45. O total é decomposto em minutos + segundos.
                int total = (int)Math.Round(m.Value ?? 1500);
                if (m.Mode is null or "start") Svc.Focus.TimerBegin(total / 60, total % 60);
                else if (m.Mode == "pause") Svc.Focus.TimerPause();
                else if (m.Mode == "stop") Svc.Focus.TimerReset();
                IslandWindow.Instance?.OpenPage("focus");
                break;
            }
            case "volume":
            {
                double v = m.Value ?? 0.4;
                if (m.Mode is "up" or "down")
                    v = Svc.Audio.Volume + (m.Mode == "up" ? v : -v);
                if (m.Mode == "down") Svc.Audio.Volume = (float)v; else Svc.Audio.SetLevel(Math.Clamp(v, 0, 1));
                break;
            }
            case "mute":
                Svc.Audio.Muted = m.Mode == "off" ? false : m.Mode == "on" ? true : !Svc.Audio.Muted;
                break;
            case "dnd":
            {
                bool on = m.Mode switch { "on" => true, "off" => false, _ => !Dnd.Active };
                if (on) Dnd.On(Dnd.UntilOff); else Dnd.Off();
                // A resposta aparece calada e não entra na lista: é o próprio silêncio se apresentando.
                Banner?.Invoke(new InboxItem { Source = "Não Perturbe", Title = on ? "Ativado" : "Desativado", Text = on ? "Os avisos esperam até você desligar." : "Os avisos voltam a aparecer." });
                break;
            }
            case "page":
                if (!string.IsNullOrWhiteSpace(m.Mode)) IslandWindow.Instance?.OpenPage(m.Mode!);
                break;
            case "media":
                switch (m.Mode)
                {
                    case "next": Svc.Media.Next(); break;
                    case "prev": Svc.Media.Prev(); break;
                    case "play": if (!Svc.Media.Playing) Svc.Media.PlayPause(); break;
                    case "pause": if (Svc.Media.Playing) Svc.Media.PlayPause(); break;
                    default: Svc.Media.PlayPause(); break;
                }
                break;
        }
    }
}
