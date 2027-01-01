using System.Windows.Automation;

namespace TzOrbity;

/// <summary>Grupo ILHA: aparência, movimento, comportamento e ilha fechada.</summary>
sealed partial class SettingsPage
{
    // ---------------- Aparência ----------------

    public void Appearance()
    {
        var preview = Section("Prévia");
        var stage = new IslandPreview();
        Row(preview, "", keys: "vidro amostra", searchTitle: "Prévia da ilha").Below(stage);
        stage.Margin = new Thickness(6);   // vai quase até a borda do cartão, com o raio concêntrico
        _syncs.Add(stage.Sync);

        var style = Section("Estilo");
        Choices(style, "Formato", "", new[] { ("Clássico", IslandStyle.Classic), ("Flutuante", IslandStyle.Floating) },
            () => S.Style, v => S.Style = v, FormatCard, SettingsChange.Look | SettingsChange.Layout, "notch cápsula estilo");
        var theme = Choices(style, "Tema", "", new[] { ("Vidro claro", IslandLook.LiquidGlass), ("Vidro escuro", IslandLook.DarkGlass), ("Preto", IslandLook.SolidBlack) },
            () => S.Look, v => S.Look = v, ThemeCard, SettingsChange.Look, "vidro material preto liquid dark glass solid black");
        _syncs.Add(() => theme.SetHelp(S.Look switch
        {
            IslandLook.LiquidGlass => "Transparente e brilhante. O que está atrás aparece bem borrado.",
            IslandLook.DarkGlass => "Escuro e fosco. O que está atrás quase não aparece.",
            _ => "Preto sólido, sem transparência."
        }));
        AccentRow(style);

        var glass = Section("Vidro");
        bool Glass() => S.Look != IslandLook.SolidBlack;
        const string Solid = "Só vale nos temas de vidro. Escolha um deles acima para usar.";
        var opacity = Slider(glass, "Opacidade do vidro", "Quanto o vidro cobre o que está atrás.", 1, 100,
            () => Math.Round(S.Opacity * 100), v => S.Opacity = v / 100, Math.Round(new AppSettings().Opacity * 100), "%",
            SettingsChange.Look, preview: true, keys: "vidro transparência", when: Glass);
        var blur = Slider(glass, "Desfoque", "Quanto o fundo aparece borrado. Em zero, ele fica nítido.", 0, 60,
            () => S.BlurAmount, v => S.BlurAmount = v, new AppSettings().BlurAmount, "",
            SettingsChange.Look, preview: true, keys: "vidro borrão", when: Glass);
        _syncs.Add(() =>
        {
            opacity.SetHelp(Glass() ? "Quanto o vidro cobre o que está atrás." : Solid);
            blur.SetHelp(Glass() ? "Quanto o fundo aparece borrado. Em zero, ele fica nítido." : Solid);
        });
        Switch(glass, "Sombra", "Uma sombra em volta da ilha aberta. Só vale no formato Flutuante.", () => S.WindowShadow, v => S.WindowShadow = v,
            SettingsChange.Look, "halo", () => S.Style == IslandStyle.Floating);

        var top = Section("Bateria");
        var battery = Switch(top, "Mostrar a bateria no topo", "", () => S.ShowBattery, v => S.ShowBattery = v,
            SettingsChange.Service, "notebook carga cápsula porcentagem", () => Svc.Battery.HasBattery);
        _syncs.Add(() => battery.SetHelp(Svc.Battery.HasBattery
            ? "A carga aparece ao lado da data, com a ilha aberta. Verde: carregando. Vermelha: 20% ou menos."
            : "Este computador não tem bateria, então não há o que mostrar."));

        var eyes = Section("Olhos");
        Switch(eyes, "Olhos na ilha", "Um par de olhos no topo da ilha aberta. Eles ficam mais calmos de madrugada, durante o foco e em tela cheia.",
            () => S.EyesEnabled, v => S.EyesEnabled = v, SettingsChange.Behavior, "expressões rosto");
        Segmented(eyes, "Com que frequência fazem caretas", "", EyeModes.All, () => S.EyesFrequency, v => S.EyesFrequency = v,
            SettingsChange.Behavior, "olhos expressões frequência", () => S.EyesEnabled);

        SizeSection();
        PositionSection();
    }

    void SizeSection()
    {
        var size = Section("Tamanho");
        var d = new AppSettings();
        var open = Slider(size, "Ilha aberta", "", AppSettings.MinScale * 100, AppSettings.MaxScale * 100,
            () => S.ExpandedScale * 100, pct => S.ScaleExpanded(pct / 100), 100, "%", SettingsChange.Layout, preview: true, keys: "largura altura dimensões escala");
        var closed = Slider(size, "Ilha fechada", "", 60, 240,
            () => Math.Clamp(S.CollapsedWidth / d.CollapsedWidth * 100, 60, 240),
            pct =>
            {
                S.CollapsedWidth = Math.Clamp(d.CollapsedWidth * pct / 100, Placement.ManualMinCollapsedWidth, Placement.ManualMaxCollapsedWidth);
                S.CollapsedHeight = Math.Clamp(d.CollapsedHeight * pct / 100, Placement.ManualMinCollapsedHeight, Placement.ManualMaxCollapsedHeight);
            }, 100, "%", SettingsChange.Layout, keys: "largura altura dimensões escala");

        var openFields = SizeFields(size, "Ilha aberta: largura e altura", () => S.ExpandedWidth, () => S.ExpandedHeight,
            (w, h) => { S.ExpandedWidth = w; S.ExpandedHeight = h; }, preview: true,
            Placement.ManualMinWidth, Placement.ManualMaxWidth, Placement.ManualMinHeight, Placement.ManualMaxHeight);
        var closedFields = SizeFields(size, "Ilha fechada: largura e altura", () => S.CollapsedWidth, () => S.CollapsedHeight,
            (w, h) => { S.CollapsedWidth = w; S.CollapsedHeight = h; }, preview: false,
            Placement.ManualMinCollapsedWidth, Placement.ManualMaxCollapsedWidth, Placement.ManualMinCollapsedHeight, Placement.ManualMaxCollapsedHeight);

        Switch(size, "Largura e altura separadas", "Ligue para digitar a largura e a altura que quiser.",
            () => S.ManualSize, v => { S.ManualSize = v; if (!v) S.ScaleExpanded(S.ExpandedScale); }, SettingsChange.Layout, "livre manual pixels");

        var warn = Row(size, "", index: false);
        var warnText = SettingsUi.Wrapped("", 12, K.Orange);
        AutomationProperties.SetLiveSetting(warnText, AutomationLiveSetting.Polite);
        warn.Below(warnText);

        _syncs.Add(() =>
        {
            bool manual = S.ManualSize;
            open.Visibility = closed.Visibility = manual ? Visibility.Collapsed : Visibility.Visible;
            openFields.Visibility = closedFields.Visibility = manual ? Visibility.Visible : Visibility.Collapsed;
            open.SetHelp($"Agora: {S.ExpandedWidth:0} × {S.ExpandedHeight:0}. As páginas Início e Mídia têm tamanho próprio.");
            closed.SetHelp($"Agora: {S.CollapsedWidth:0} × {S.CollapsedHeight:0}.");
            string text = FitWarning();
            warnText.Text = text;
            warn.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        });

        Row(size, "Restaurar tamanho padrão", "A ilha volta às medidas originais, aberta e fechada.", SettingsUi.MakeButton("Restaurar…", () =>
        {
            var def = new AppSettings();
            if (!Confirm($"Voltar o tamanho da ilha ao padrão ({def.ExpandedWidth:0}×{def.ExpandedHeight:0} aberta, {def.CollapsedWidth:0}×{def.CollapsedHeight:0} fechada)?",
                    MessageBoxImage.Question) || Dead) return;
            S.ExpandedWidth = def.ExpandedWidth; S.ExpandedHeight = def.ExpandedHeight;
            S.CollapsedWidth = def.CollapsedWidth; S.CollapsedHeight = def.CollapsedHeight;
            S.ManualSize = def.ManualSize;
            Changed(SettingsChange.Layout, preview: true);
        }), "dimensões voltar");
    }

    /// <summary>Largura × altura em px. Grava só ao sair do campo ou no Enter: a ilha não pula a cada tecla.</summary>
    SettingsRow SizeFields(SettingsSection section, string title, Func<double> getW, Func<double> getH, Action<double, double> set,
        bool preview, double wMin, double wMax, double hMin, double hMax)
    {
        TextBox Number(string name)
        {
            var t = SettingsUi.ValueBox(name);
            t.MaxLength = 5;
            return t;
        }
        var fw = Number(title + ": largura");
        var fh = Number(title + ": altura");
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var times = K.Lbl("×", 12, K.Label, false);
        times.Margin = new Thickness(8, 0, 8, 0);
        var unit = K.Lbl("px", 12, K.Label, false);
        unit.Margin = new Thickness(8, 0, 0, 0);
        panel.Children.Add(SettingsUi.Pill(fw, 64));
        panel.Children.Add(times);
        panel.Children.Add(SettingsUi.Pill(fh, 64));
        panel.Children.Add(unit);
        var row = Row(section, title, $"Largura de {wMin:0} a {wMax:0}, altura de {hMin:0} a {hMax:0}. Aperte Enter para aplicar.", panel, "dimensões pixels tamanho");

        string shownW = "", shownH = "";
        void Read()
        {
            fw.Text = shownW = getW().ToString("0", CultureInfo.InvariantCulture);
            fh.Text = shownH = getH().ToString("0", CultureInfo.InvariantCulture);
        }
        void Commit()
        {
            if (Dead || (fw.Text == shownW && fh.Text == shownH)) return;
            if (double.TryParse(fw.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var w)
                && double.TryParse(fh.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var h))
            {
                shownW = fw.Text; shownH = fh.Text;
                set(Math.Round(Math.Clamp(w, wMin, wMax)), Math.Round(Math.Clamp(h, hMin, hMax)));
                Read();
                Changed(SettingsChange.Layout, preview);
            }
            else Read();
        }
        foreach (var field in new[] { fw, fh })
        {
            var f = field;
            f.LostKeyboardFocus += (_, _) => Commit();
            f.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Commit(); f.SelectAll(); } };
            f.GotKeyboardFocus += (_, _) => f.SelectAll();
        }
        _commits.Add(Commit);
        _syncs.Add(() => { if (!fw.IsKeyboardFocused && !fh.IsKeyboardFocused) Read(); });
        return row;
    }

    /// <summary>Monitor cujo tamanho vale para os avisos: o escolhido, ou o da posição livre.</summary>
    static System.Windows.Forms.Screen ActiveScreen()
    {
        var screens = System.Windows.Forms.Screen.AllScreens;
        if (S.Anchor == IslandAnchor.Custom)
            return System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)S.CustomX, (int)S.CustomY));
        return screens[Math.Clamp(S.Monitor, 0, screens.Length - 1)];
    }

    /// <summary>Aviso do modo livre: o tamanho digitado não cabe no monitor ativo. Em DIPs, como os campos.</summary>
    static string FitWarning()
    {
        if (!S.ManualSize) return "";
        var sc = ActiveScreen();
        double dpi = Native.ScaleFor(sc.Bounds) ?? 1;
        var area = new System.Windows.Int32Rect(sc.Bounds.X, sc.Bounds.Y, sc.Bounds.Width, sc.Bounds.Height);
        var parts = new List<string>();
        void Check(string label, double w, double h, double minW, double minH)
        {
            var (fw, fh) = Placement.FitSize(w, h, area, dpi, minW, minH);
            if (fw >= w && fh >= h) return;
            var fits = new List<string>();
            if (fw < w) fits.Add($"{fw:0} de largura");
            if (fh < h) fits.Add($"{fh:0} de altura");
            parts.Add($"{label} cabe até {string.Join(" e ", fits)}");
        }
        Check("aberta", S.ExpandedWidth, S.ExpandedHeight, Placement.ManualMinWidth, Placement.ManualMinHeight);
        Check("fechada", S.CollapsedWidth, S.CollapsedHeight, Placement.ManualMinCollapsedWidth, Placement.ManualMinCollapsedHeight);
        if (parts.Count == 0) return "";
        string zoom = Math.Abs(dpi - 1) < 0.01 ? "" : $" a {Math.Round(dpi * 100)}%";
        return $"Não cabe na tela de {sc.Bounds.Width}×{sc.Bounds.Height}{zoom}: {string.Join("; ", parts)}.";
    }

    void PositionSection()
    {
        var position = Section("Posição");
        Segmented(position, "Lugar no topo da tela", "\"Livre\" mantém a ilha onde você a soltar. Para arrastá-la, ligue \"Permitir arrastar\", logo abaixo.",
            new[] { ("Centro", IslandAnchor.TopCenter), ("Esquerda", IslandAnchor.TopLeft), ("Direita", IslandAnchor.TopRight), ("Livre", IslandAnchor.Custom) },
            () => S.Anchor, v => S.Anchor = v, SettingsChange.Layout, "posição arrastar canto");

        var screens = System.Windows.Forms.Screen.AllScreens;
        if (screens.Length > 1)
        {
            var names = screens.Select((s, i) => $"Monitor {i + 1}{(s.Primary ? " (principal)" : "")}").ToArray();
            int primary = Math.Max(0, Array.FindIndex(screens, s => s.Primary));
            int Current() => S.Monitor < 0 ? primary : Math.Min(S.Monitor, names.Length - 1);
            void Pick(int v)
            {
                S.Monitor = v;
                var all = System.Windows.Forms.Screen.AllScreens;
                if (v < 0 || v >= all.Length) return;
                var b = all[v].Bounds;
                // Posição livre: escolher o monitor leva a ilha ao topo centrado nele.
                if (S.Anchor == IslandAnchor.Custom)
                {
                    S.CustomX = b.Left + b.Width / 2.0;
                    S.CustomY = b.Top;
                }
                // O tamanho livre vale para todos os monitores: num menor, a ilha reduz ao que cabe.
                Placement.FitManualSizes(S, new System.Windows.Int32Rect(b.X, b.Y, b.Width, b.Height), Native.ScaleFor(b) ?? 1);
            }
            const string Help = "Em qual tela a ilha aparece.";
            if (names.Length <= 3)
                Segmented(position, "Monitor", Help, names.Select((n, i) => (n, i)).ToArray(), Current, Pick, SettingsChange.Layout, "tela");
            else
            {
                var list = new Dropdown("Monitor") { Width = 200, VerticalAlignment = VerticalAlignment.Center };
                list.Picked += i => { Pick(i); Changed(SettingsChange.Layout); };
                Row(position, "Monitor", Help, list, "tela");
                _syncs.Add(() => list.SetItems(names, Current(), true));
            }
        }

        Switch(position, "Permitir arrastar", "Segure Ctrl e arraste a ilha fechada para mudá-la de lugar.", () => S.AllowDrag, v => S.AllowDrag = v,
            SettingsChange.Behavior, "mover reposicionar");
    }

    // ---- cartões de escolha com miniatura ----

    SettingsRow Choices<T>(SettingsSection section, string title, string help, (string, T)[] items, Func<T> get, Action<T> set,
        Func<T, FrameworkElement> art, SettingsChange kind, string keys) where T : notnull
    {
        var wrap = new WrapPanel();
        AutomationProperties.SetName(wrap, title);
        var group = new ChoiceGroup<T>(wrap);
        foreach (var (name, value) in items)
        {
            var label = K.Lbl(name, 12, K.Dim, true);
            label.Margin = new Thickness(0, 8, 0, 0);
            var col = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            col.Children.Add(art(value));
            col.Children.Add(label);
            var card = new Border
            {
                Width = 140, Height = 88, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 8, 4), Child = col
            };
            group.Add(value, title + ": " + name, card, (on, hover, enabled) =>
            {
                card.Background = on ? K.AccentTint(0x1F) : hover ? K.RowHover : K.Bg;
                card.BorderBrush = on ? K.Accent : K.Stroke;
                label.Foreground = on ? K.Accent : hover ? K.Fg : K.Dim;
            });
        }
        var row = Row(section, title, help, null, keys);
        row.Below(wrap);
        group.Picked += v => { set(v); Changed(kind); };
        _hovers.Add(group.HoverForShot);
        _syncs.Add(() => group.Set(get()));
        return row;
    }

    /// <summary>Tela em miniatura: o Clássico nasce colado no topo, o Flutuante solto.</summary>
    static FrameworkElement FormatCard(IslandStyle style)
    {
        bool floating = style == IslandStyle.Floating;
        var island = new Border
        {
            Width = 44, Height = 12, Background = K.Fg, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, floating ? 6 : 0, 0, 0),
            CornerRadius = floating ? new CornerRadius(6) : new CornerRadius(0, 0, 7, 7)
        };
        return new Border
        {
            Width = 96, Height = 36, CornerRadius = new CornerRadius(6), Background = K.Raised,
            BorderBrush = K.StrokeHi, BorderThickness = new Thickness(0, 1, 0, 0), Child = island
        };
    }

    /// <summary>Os três materiais sobre o mesmo fundo colorido.</summary>
    static FrameworkElement ThemeCard(IslandLook look)
    {
        Brush material = look switch
        {
            IslandLook.LiquidGlass => new LinearGradientBrush(Color.FromArgb(0x70, 28, 30, 36), Color.FromArgb(0x90, 4, 5, 8), 90),
            IslandLook.DarkGlass => new SolidColorBrush(Color.FromArgb(0xD9, 6, 6, 8)),
            _ => Brushes.Black
        };
        var pill = new Border
        {
            Width = 64, Height = 20, CornerRadius = new CornerRadius(10), Background = material,
            BorderThickness = new Thickness(1), BorderBrush = look == IslandLook.LiquidGlass ? K.CardStrokeHi : K.Stroke
        };
        var stage = new Grid { Width = 96, Height = 36 };
        stage.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(6),
            Background = new LinearGradientBrush(((SolidColorBrush)K.Violet).Color, ((SolidColorBrush)K.Sky).Color, 0)
        });
        stage.Children.Add(pill);
        return stage;
    }

    void AccentRow(SettingsSection section)
    {
        var wrap = new WrapPanel();
        AutomationProperties.SetName(wrap, "Cor de destaque");
        var group = new ChoiceGroup<string>(wrap);
        foreach (var (id, name, color) in K.Accents)
        {
            var dot = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = new SolidColorBrush(color) };
            var ring = new Border
            {
                Width = 32, Height = 32, CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(2),
                HorizontalAlignment = HorizontalAlignment.Center, Child = dot
            };
            var label = K.Lbl(name, 12, K.Label, false);
            label.Margin = new Thickness(0, 6, 0, 0);
            var col = new StackPanel { Width = 78, Background = K.Clear, Margin = new Thickness(0, 0, 4, 4), ToolTip = name };
            col.Children.Add(ring);
            col.Children.Add(label);
            group.Add(id, name, col, (on, hover, enabled) =>
            {
                ring.BorderBrush = on ? K.Fg : hover ? K.CardStrokeHi : K.Clear;
                label.Foreground = on || hover ? K.Fg : K.Label;
            });
        }
        var row = Row(section, "Cor de destaque", "", null, "tema cor");
        row.Below(wrap);
        group.Picked += id =>
        {
            S.AccentId = id;
            K.SetAccent(id);
            Changed(SettingsChange.Look);
        };
        _hovers.Add(group.HoverForShot);
        _syncs.Add(() => group.Set(S.AccentId));
    }

    // ---------------- Movimento ----------------

    public void MotionPage()
    {
        var anim = Section("Transições");
        var system = SettingsUi.MakeButton("Abrir ajuste do Windows", () => OpenShell("ms-settings:easeofaccess-visualeffects"));
        var warn = Row(anim, "As animações estão desligadas no Windows", "Por isso a ilha também fica parada. Abra o ajuste e ligue \"Efeitos de animação\".",
            system, "reduzir movimento");
        _syncs.Add(() => warn.Visibility = SystemMotion.Reduced ? Visibility.Visible : Visibility.Collapsed);

        Switch(anim, "Animações", "Desligue se preferir que tudo mude na hora.", () => S.Animations, v => S.Animations = v,
            SettingsChange.Motion, "mola física");
        var style = Segmented(anim, "Estilo ao abrir e fechar", "", AnimProfiles.All, () => S.IslandAnim, v => S.IslandAnim = v,
            SettingsChange.Motion, "mola fluida elástica cristal precisa bolha", () => S.Animations);
        _syncs.Add(() => style.SetHelp(AnimProfiles.Get(S.IslandAnim).Hint));
        Segmented(anim, "Intensidade", "Quanto a ilha balança ao se mexer.", AnimProfiles.AllIntensity, () => S.MotionIntensity,
            v => S.MotionIntensity = v, SettingsChange.Motion, "mola discreto expressivo", () => S.Animations);
        Segmented(anim, "Velocidade ao fechar", "",
            new[] { ("Instantânea", CollapseMode.Instant), ("Rápida", CollapseMode.Fast), ("Suave", CollapseMode.Smooth) },
            () => S.CollapseSpeed, v => S.CollapseSpeed = v, SettingsChange.Motion, "fechar", () => S.Animations);
        var see = Row(anim, "Ver a animação", "A ilha abre e fecha uma vez, do jeito que você escolheu acima.",
            SettingsUi.MakeButton("Ver agora", () => { _win.Flush(); Settings.RequestPreview(); }), "mola testar prévia");
        _syncs.Add(() => see.SetActive(S.Animations));

        var opening = Section("Abertura");
        Switch(opening, "Cometa ao abrir", "Quando o TzOrbity inicia, um cometa dá uma volta e bate na ilha.", () => S.CometIntro, v => S.CometIntro = v,
            SettingsChange.Service, "intro abertura");
        var comet = Row(opening, "Ver o cometa", "Mostra a animação agora, sem fechar o TzOrbity.",
            SettingsUi.MakeButton("Ver agora", () => { _win.Flush(); Settings.RequestCometPreview(); }), "abertura testar");
        _syncs.Add(() => comet.SetActive(S.Animate));
    }

    // ---------------- Comportamento ----------------

    public void Behavior()
    {
        var open = Section("Abrir");
        Segmented(open, "Abrir a ilha ao", "Escolha \"Clicar\" se ela costuma abrir sem querer.",
            new[] { ("Clicar", 0), ("Passar o mouse", 1), ("Os dois", 2) },
            () => S.ExpandOnHover && S.ExpandOnClick ? 2 : S.ExpandOnHover ? 1 : 0,
            v => { S.ExpandOnHover = v != 0; S.ExpandOnClick = v != 1; }, SettingsChange.Behavior, "clique mouse");
        Slider(open, "Espera ao passar o mouse", "Por quanto tempo o mouse fica em cima antes de a ilha abrir.", 0, .6,
            () => S.HoverDelayMs / 1000.0, v => S.HoverDelayMs = (int)Math.Round(v * 1000), new AppSettings().HoverDelayMs / 1000.0, "s",
            SettingsChange.Behavior, keys: "atraso tempo", when: () => S.ExpandOnHover, decimals: 2);

        var close = Section("Fechar");
        Switch(close, "Ilha fixa", "A ilha fica sempre aberta. Você também pode ligar e desligar pelo alfinete no topo dela.",
            () => S.PinIsland, v => S.PinIsland = v, SettingsChange.Behavior, "alfinete fixar");
        Slider(close, "Espera antes de fechar", "Quanto tempo a ilha espera depois que o mouse sai. Aumente se ela fecha rápido demais para você.", 0, 2,
            () => S.CollapseDelayMs / 1000.0, v => S.CollapseDelayMs = (int)Math.Round(v * 1000), new AppSettings().CollapseDelayMs / 1000.0, "s",
            SettingsChange.Behavior, keys: "recolher fechar tempo", when: () => !S.PinIsland, decimals: 2);
        Slider(close, "Fechar se o mouse ficar parado", "A ilha fecha depois desse tempo, mesmo com o mouse em cima dela.", 0, 30,
            () => S.IdleCollapseSeconds, v => S.IdleCollapseSeconds = v, new AppSettings().IdleCollapseSeconds, "s",
            SettingsChange.Behavior, keys: "recolher fechar", when: () => !S.PinIsland, zero: "Nunca");

        var full = Section("Tela cheia");
        Segmented(full, "Quando algo ocupa a tela toda", "Num vídeo ou jogo em tela cheia, a ilha pode sumir, ficar à vista sem abrir, ou funcionar normalmente.",
            new[] { ("Sumir", FullscreenMode.Hide), ("Não abrir", FullscreenMode.NoExpand), ("Normal", FullscreenMode.Keep) },
            () => S.Fullscreen, v => S.Fullscreen = v, SettingsChange.Behavior, "jogo vídeo ocultar visível");
    }

    // ---------------- Ilha fechada ----------------

    public void Collapsed()
    {
        var always = Section("Sempre à vista");
        Row(always, "Música e vídeo", "A capa e as ondas do som aparecem enquanto algo estiver tocando.",
            keys: "mídia espectro capa thumbnail", icon: SettingsUi.IconBadge("music"));
        Row(always, "Timers", "O tempo do Timer, do Pomodoro ou do Cronômetro aparece com uma borda colorida em volta da ilha.",
            keys: "cronômetro pomodoro foco", icon: SettingsUi.IconBadge("timer"));

        var download = Switch(always, "Download em andamento", "", () => S.ShowDownloadProgress, v => S.ShowDownloadProgress = v,
            SettingsChange.Service, "baixando barra progresso porcentagem mini ilha", () => S.WatchDownloads);
        _syncs.Add(() => download.SetHelp(S.WatchDownloads
            ? "Ao lado da ilha aparece quanto já baixou. Passe o mouse para ver o nome e a velocidade. Clique para abrir a pasta."
            : "Para usar, ligue \"Acompanhar a pasta Downloads\", em Integrações."));

        var room = Section("Agenda");
        Slider(room, "Avisar antes do compromisso",
            "O nome e quanto falta aparecem na ilha esse tempo antes. Se houver música ou timer nela, chega como um aviso.", 0, 60,
            () => S.AgendaAlertMinutes, v => S.AgendaAlertMinutes = (int)v, new AppSettings().AgendaAlertMinutes, "min",
            SettingsChange.Service, keys: "calendário antecedência", zero: "Desligado");

        var gestures = Section("Gestos");
        Switch(gestures, "Ativar gestos", "Atalhos do mouse sobre a ilha fechada. Os de música só valem com algo tocando.",
            () => S.CollapsedGestures, v => S.CollapsedGestures = v, SettingsChange.Service, "mouse arrastar rolar");
        Gesture(gestures, "volume", "Girar a roda do mouse", "Volume do computador", () => S.CollapsedGestures, "som volume");
        Gesture(gestures, "play", "Clicar com a roda do mouse", "Tocar ou pausar", () => S.CollapsedGestures, "mídia play pausa");
        Gesture(gestures, "skip-forward", "Arrastar para a esquerda", "Próxima faixa", () => S.CollapsedGestures, "música pular");
        Gesture(gestures, "skip-back", "Arrastar para a direita", "Faixa anterior", () => S.CollapsedGestures, "música voltar");
        var move = Gesture(gestures, "move", "Ctrl + arrastar", "Mover a ilha", () => S.AllowDrag, "posição");
        _syncs.Add(() => move.SetHelp("Para usar, ligue \"Permitir arrastar\", em Aparência."));
    }

    SettingsRow Gesture(SettingsSection section, string icon, string gesture, string action, Func<bool> when, string keys)
    {
        var value = K.T(action, 12.8, K.Dim);
        value.VerticalAlignment = VerticalAlignment.Center;
        var badge = SettingsUi.IconBadge(icon);
        var row = Row(section, gesture, "", value, keys + " " + action, badge);
        row.Dim = on => { value.Foreground = on ? K.Dim : K.Muted; badge.Opacity = on ? 1 : 0.4; };
        _syncs.Add(() => row.SetActive(when()));
        return row;
    }
}
