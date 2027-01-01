using System.Windows.Automation;

namespace TzOrbity;

/// <summary>Um arquivo da bandeja num botão qualquer: abrir, arrastar para fora e o menu de contexto.</summary>
static class FileItem
{
    public static void Open(TrayFile file)
    {
        // Um clique na ilha é para ver um arquivo. "Relatório.pdf.exe" chegou sozinho da internet: quem decide rodar vê o nome
        // inteiro no Explorador, com o aviso do Windows.
        if (Outside.Runs(file.Path) && (file.Auto || Outside.Downloaded(file.Path)))
        {
            Reveal(file);
            Hub.Notify("Arquivos", "Isto é um programa", Outside.FileName(file.Name, 60) + " pode mexer neste PC. Se você confia nele, abra pelo Explorador.", false);
            return;
        }
        try { Process.Start(new ProcessStartInfo(file.Path) { UseShellExecute = true }); }
        catch (Exception e) { Log.Write(e); Hub.Notify("Arquivos", "Não foi possível abrir", file.Name, false); }
    }

    static void Reveal(TrayFile file)
    {
        // Uma aspa no caminho terminaria o argumento do Explorador; nenhum arquivo de verdade tem uma.
        if (file.Path.Contains('"')) return;
        try { Process.Start(Native.Explorer, "/select,\"" + file.Path + "\"")?.Dispose(); }
        catch (Exception e) { Log.Write(e); }
    }

    /// <param name="file">Lido no começo do gesto e mantido até o fim: um download que chega no meio dele troca o
    /// arquivo da linha, mas não o que o usuário apertou.</param>
    public static void Attach(Button button, Func<TrayFile?> file)
    {
        Point? down = null;
        TrayFile? held = null, target = null;
        button.PreviewMouseLeftButtonDown += (_, e) => { down = e.GetPosition(button); held = file(); };
        button.PreviewKeyDown += (_, _) => held = null;
        button.Click += (_, _) => { if ((held ?? file()) is { } f) Open(f); held = null; };
        button.ContextMenuOpening += (_, _) => target = file();
        button.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || down == null) return;
            if ((e.GetPosition(button) - down.Value).Length < 8) return;
            down = null;
            if (held is { } f && (File.Exists(f.Path) || Directory.Exists(f.Path)))
                DragDrop.DoDragDrop(button, new DataObject(DataFormats.FileDrop, new[] { f.Path }), DragDropEffects.Copy | DragDropEffects.Move);
        };
        var menu = new ContextMenu();
        void Item(string text, Action<TrayFile> run)
        {
            var item = new MenuItem { Header = text };
            item.Click += (_, _) => { if (target is { } f) run(f); };
            menu.Items.Add(item);
        }
        Item("Abrir", Open);
        Item("Mostrar no Explorador", Reveal);
        Item("Remover da lista (não apaga o arquivo)", f => Svc.Files.Remove(f));
        button.ContextMenu = menu;
    }
}

/// <summary>
/// Painel Arquivos do ambiente unificado Prateleira/Arquivos: lista de arquivos arrastados,
/// monitoramento de downloads e capturas de tela e acesso rápido ao Explorador.
/// </summary>
sealed class FilesPanel : Grid
{
    readonly WrapPanel _tiles = new();
    internal int TileCount => _tiles.Children.Count;
    readonly Button _dl, _ss, _clear;
    readonly StackPanel _empty;
    bool _shown;

    public FilesPanel()
    {
        IsVisibleChanged += (_, _) => ReleaseHiddenTiles();
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = K.GL("*") });

        var top = new WrapPanel { Margin = new Thickness(4, 8, 4, 8) };
        _dl = K.TextBtn("Downloads", () => Toggle(true)); _ss = K.TextBtn("Capturas de tela", () => Toggle(false));
        top.Children.Add(_dl); top.Children.Add(_ss.M(6, 0, 0, 0));
        var add = K.TextBtn("+ Adicionar", Pick, true);
        top.Children.Add(add.M(6, 0, 0, 0));
        _clear = K.TextBtn("Esvaziar", () => Svc.Files.Clear());
        top.Children.Add(_clear.M(6, 0, 0, 0));
        top.SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged) return;
            bool compact = e.NewSize.Width < 462;
            ((TextBlock)_ss.Content).Text = compact ? "Capturas" : "Capturas de tela";
            foreach (Button button in top.Children)
                button.Padding = new Thickness(compact ? 9 : 13, 0, compact ? 9 : 13, 0);
        };
        Children.Add(top.At(row: 0));

        _empty = AyaKit.EmptyState(Ico.Make("folder", 28, K.Dim, 1.4),
            "Nenhum arquivo", "Arraste arquivos para cá ou clique em Adicionar.");
        var host = new Grid { Margin = new Thickness(4, 0, 4, 0) };
        host.Children.Add(K.Scroll(_tiles));
        host.Children.Add(_empty);
        Children.Add(host.At(row: 1));
        SyncToggles();
    }

    public void Shown()
    {
        if (_shown) return;
        _shown = true;
        Svc.Files.Items.CollectionChanged += OnChange;
        SyncToggles();
        Rebuild();
    }

    public void Hidden()
    {
        if (!_shown) return;
        _shown = false;
        Svc.Files.Items.CollectionChanged -= OnChange;
        ReleaseHiddenTiles();
    }

    void ReleaseHiddenTiles()
    {
        if (!_shown && !IsVisible) ClearTiles();
    }

    void ClearTiles()
    {
        // Encerra as entradas antes de remover os botões, mesmo com o relógio de animações pausado.
        foreach (FrameworkElement tile in _tiles.Children) Motion.Rest(tile);
        _tiles.Children.Clear();
    }

    void OnChange(object? s, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => Rebuild();

    void Toggle(bool downloads)
    {
        if (downloads) Settings.Current.WatchDownloads = !Settings.Current.WatchDownloads;
        else Settings.Current.WatchScreenshots = !Settings.Current.WatchScreenshots;
        Settings.Apply(); SyncToggles();
    }

    void SyncToggles()
    {
        _dl.Background = Settings.Current.WatchDownloads ? K.StrokeHi : K.Card;
        _ss.Background = Settings.Current.WatchScreenshots ? K.StrokeHi : K.Card;
        _dl.ToolTip = "Monitoramento automático da pasta Downloads: " + (Settings.Current.WatchDownloads ? "ativo" : "inativo");
        _ss.ToolTip = "Monitoramento automático da pasta de capturas: " + (Settings.Current.WatchScreenshots ? "ativo" : "inativo");
    }

    void Pick()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "Adicionar arquivos" };
        if (dlg.ShowDialog() == true) foreach (var f in dlg.FileNames) Svc.Files.Add(f);
    }

    void Rebuild()
    {
        ClearTiles();
        _clear.IsEnabled = Svc.Files.Items.Count > 0;
        _empty.Visibility = Svc.Files.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        int i = 0;
        foreach (var f in Svc.Files.Items)
        {
            var t = Tile(f);
            if (i < 12) K.FadeIn(t, i * 30, 6);
            _tiles.Children.Add(t); i++;
        }
    }

    static readonly string[] ImgExt = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp" };

    UIElement Tile(TrayFile f)
    {
        var s = new StackPanel { Width = 80 };
        UIElement thumb;
        if (ImgExt.Contains(System.IO.Path.GetExtension(f.Path).ToLowerInvariant()) && File.Exists(f.Path))
        {
            try
            {
                using var file = new System.IO.FileStream(f.Path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete);
                thumb = new Image { Source = SafeImage.Open(file, 240), Stretch = Stretch.UniformToFill };
            }
            catch { thumb = K.Glyph("\uE8B9", 22); }
        }
        else thumb = K.Glyph(Directory.Exists(f.Path) ? "\uE8B7" : "\uE8A5", 22, K.Dim);

        var tb = new Border { Width = 60, Height = 50, CornerRadius = new CornerRadius(10), Background = K.CardStrong, Child = thumb, HorizontalAlignment = HorizontalAlignment.Center };
        if (thumb is FrameworkElement thumbFe) K.RoundClip(thumbFe, 9);
        s.Children.Add(tb);
        var name = K.T(Outside.FileName(f.Name, 15), 10, K.Fg); name.TextAlignment = TextAlignment.Center; name.Margin = new Thickness(0, 3, 0, 0);
        // Letra larga não cabe nos mesmos 15 sinais: encurtar no meio até caber, senão a reticência de novo no fim escondia a extensão.
        for (int most = 15; most > 8; name.Text = Outside.FileName(f.Name, --most))
        {
            name.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (name.DesiredSize.Width <= s.Width) break;
        }
        s.Children.Add(name);
        if (f.Auto) { var o = K.T(f.Origin == "Downloads" ? "↓ novo" : "▣ nova", 9, K.Sky); o.HorizontalAlignment = HorizontalAlignment.Center; s.Children.Add(o); }

        var btn = new Button { Content = s, Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(4), Background = K.Clear, Tag = new CornerRadius(12), ToolTip = Outside.Line(f.Path, 1000) };
        btn.Style = K.Ghost;
        FK.Accessible(btn, Outside.Line(f.Name));
        Interaction.Press(btn, 0.96);
        FileItem.Attach(btn, () => f);
        return btn;
    }
}
