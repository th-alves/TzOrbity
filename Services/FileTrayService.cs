namespace TzOrbity;

public class TrayFile
{
    public string Path { get; set; } = "";
    public DateTime Added { get; set; } = DateTime.Now;
    public bool Auto { get; set; }
    public string Origin { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore] public string Name => System.IO.Path.GetFileName(Path.TrimEnd('\\', '/'));
}

/// <summary>Bandeja de arquivos (somente referências — nunca copia nem apaga arquivos) + monitoramento de pastas.</summary>
public sealed class FileTrayService
{
    readonly JsonStore<List<TrayFile>> _store = new("tray");
    public ObservableCollection<TrayFile> Items { get; } = new();
    sealed class Watch(string path)
    {
        public readonly FileSystemWatcher Files = new(path) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite };
        public readonly CancellationTokenSource Lifetime = new();
    }

    Watch? _dl, _ss;
    readonly Dictionary<string, CancellationToken> _recent = new(StringComparer.OrdinalIgnoreCase);
    static Dispatcher Ui => Application.Current.Dispatcher;
    static readonly string[] Temp = { ".crdownload", ".tmp", ".part", ".partial", ".download", ".opdownload" };
    bool _started;
    readonly List<TrayFile> _away = new();     // num pendrive ou disco desligado agora: fora da lista, mas não esquecidos
    DispatcherTimer? _retry;

    /// <summary>Um arquivo apagado sai da bandeja; um que está num disco desligado espera o disco voltar.</summary>
    internal static (List<TrayFile> Here, List<TrayFile> Away) Sort(IEnumerable<TrayFile> files, Func<string, bool> exists)
    {
        var drives = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        List<TrayFile> here = new(), away = new();
        foreach (var f in files)
        {
            string root = System.IO.Path.GetPathRoot(f.Path) ?? "";
            if (root.Length > 0 && !drives.TryGetValue(root, out _)) drives[root] = exists(root);
            if (root.Length > 0 && !drives[root]) away.Add(f);
            else if (exists(f.Path)) here.Add(f);
        }
        return (here, away);
    }

    public void Start()
    {
        if (_started) return;
        _started = true;
        var (here, away) = Sort(_store.Data, System.IO.Path.Exists);
        _away.AddRange(away);
        foreach (var f in here) Items.Add(f);
        Rewatch();
        Settings.Changed += Rewatch;
    }

    public void Stop()
    {
        if (!_started) return;
        _started = false;
        Settings.Changed -= Rewatch;
        _retry?.Stop();
        StopWatch(ref _dl);
        StopWatch(ref _ss);
    }

    void Rewatch()
    {
        var s = Settings.Current;
        bool enabled = s.IsOn("clipboard");
        Setup(ref _dl, enabled && s.WatchDownloads, s.DownloadsPath, "Downloads");
        string? directory = s.ShowDownloadProgress ? _dl?.Files.Path : null;
        if (Svc.Downloads.Reconfigure(directory) && directory != null && _dl != null)
            Svc.Downloads.Wake(_dl.Lifetime.Token); // também detecta o que já estava na pasta ao abrir
        Setup(ref _ss, enabled && s.WatchScreenshots, s.ScreenshotsPath, "Capturas de tela");
        // A pasta pode estar num disco que ainda não voltou: sem olhar de novo, os avisos ficariam mudos até mexer nos Ajustes.
        bool missing = enabled && (s.WatchDownloads && _dl == null || s.WatchScreenshots && _ss == null);
        if (missing && _retry == null) { _retry = new() { Interval = RetryEvery }; _retry.Tick += OnRetry; }
        if (missing) _retry!.Start(); else _retry?.Stop();
    }

    internal static TimeSpan RetryEvery = TimeSpan.FromMinutes(1);

    async void OnRetry(object? sender, EventArgs e)
    {
        var s = Settings.Current;
        string[] wanted = { s.WatchDownloads && _dl == null ? s.DownloadsPath : "", s.WatchScreenshots && _ss == null ? s.ScreenshotsPath : "" };
        // Fora da tela: perguntar por uma pasta de rede desligada demora segundos.
        if (await Task.Run(() => wanted.Any(Directory.Exists)) && _started) Rewatch();
    }

    /// <summary>O Windows parou de avisar sobre a pasta (disco tirado, pasta apagada). Avisos demais de uma vez não contam: ele continua.</summary>
    void Lost(CancellationToken token) => Ui.InvokeAsync(() =>
    {
        if (!_started || token.IsCancellationRequested) return;
        if (_dl?.Lifetime.Token == token) StopWatch(ref _dl);
        else if (_ss?.Lifetime.Token == token) StopWatch(ref _ss);
        Rewatch();
    });

    void StopWatch(ref Watch? watch)
    {
        var old = watch;
        watch = null;
        if (old == null) return;
        old.Lifetime.Cancel();
        lock (_recent)
        {
            // Uma pasta pode ser reativada antes de os workers cancelados terminarem.
            var token = old.Lifetime.Token;
            foreach (var path in _recent.Where(pair => pair.Value == token).Select(pair => pair.Key).ToArray())
                _recent.Remove(path);
        }
        try { old.Files.Dispose(); }
        catch (Exception e) { Log.Write(e); }
        finally { old.Lifetime.Dispose(); }
    }

    void Setup(ref Watch? w, bool on, string path, string origin)
    {
        if (w != null && on && string.Equals(w.Files.Path, path, StringComparison.OrdinalIgnoreCase)) return;
        StopWatch(ref w);
        if (!on || !Directory.Exists(path)) return;
        try
        {
            var nw = new Watch(path);
            w = nw;
            var token = nw.Lifetime.Token;
            nw.Files.Created += (_, e) => OnFs(e.FullPath, origin, token);
            nw.Files.Renamed += (_, e) => OnFs(e.FullPath, origin, token, e.OldFullPath);
            nw.Files.Changed += (_, e) =>
            {
                if (!token.IsCancellationRequested && origin == "Downloads" && Temp.Contains(System.IO.Path.GetExtension(e.FullPath).ToLowerInvariant()))
                    Svc.Downloads.Wake(token);
            };
            nw.Files.Deleted += (_, e) =>
            {
                if (!token.IsCancellationRequested && origin == "Downloads" && Temp.Contains(System.IO.Path.GetExtension(e.FullPath).ToLowerInvariant()))
                    Svc.Downloads.Wake(token); // remove a baseline de um temporário cancelado, inclusive enquanto pausado
            };
            nw.Files.Error += (_, e) =>
            {
                if (token.IsCancellationRequested) return;
                Log.Write(e.GetException());
                if (e.GetException() is not InternalBufferOverflowException) Lost(token);
                else if (origin == "Downloads") Svc.Downloads.Wake(token);
            };
            nw.Files.EnableRaisingEvents = true;
        }
        catch (Exception e) { StopWatch(ref w); Log.Write(e); }
    }

    void OnFs(string path, string origin, CancellationToken token, string? oldPath = null)
    {
        if (token.IsCancellationRequested) return;
        if (Temp.Contains(System.IO.Path.GetExtension(path).ToLowerInvariant())) { if (origin == "Downloads") Svc.Downloads.Wake(token); return; }
        if (origin == "Downloads" && oldPath != null) Svc.Downloads.Completed(path, oldPath, token);
        _ = DetectedAsync(path, origin, token);
    }

    internal Task DetectedAsync(string path, string origin, CancellationToken token)
    {
        if (Temp.Contains(System.IO.Path.GetExtension(path).ToLowerInvariant())) return Task.CompletedTask;
        lock (_recent)
        {
            if (token.IsCancellationRequested || !_recent.TryAdd(path, token)) return Task.CompletedTask;
        }
        return Task.Run(async () =>
        {
            try
            {
                if (Directory.Exists(path)) return;
                // Espera quem está gravando soltar o arquivo: uma gravação de tela ou cópia grande passa fácil de um minuto.
                // Quem só lê (o antivírus, um player que já abriu) não segura o aviso.
                for (var since = DateTime.UtcNow; ;)
                {
                    token.ThrowIfCancellationRequested();
                    try { using var fs = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete); break; }
                    catch (FileNotFoundException) { return; }
                    catch (DirectoryNotFoundException) { return; }
                    catch (IOException)
                    {
                        var waited = DateTime.UtcNow - since;
                        if (waited > TimeSpan.FromHours(3)) return;
                        await Task.Delay(waited.TotalSeconds < 30 ? 500 : 3000, token);
                    }
                }
                token.ThrowIfCancellationRequested();
                var published = await Ui.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested || !Settings.Current.IsOn("clipboard") || !File.Exists(path)) return false;
                    Add(path, true, origin);
                    if (origin == "Downloads") Svc.Downloads.Completed(path, token: token);
                    return true;
                }, DispatcherPriority.Normal, token);
                // A mini ilha mostra que terminou antes de o aviso abrir por cima dela.
                if (published && origin == "Downloads" && Settings.Current.ShowDownloadProgress && Svc.Downloads.FinishedAt.AddSeconds(1.4) - DateTime.UtcNow is { Ticks: > 0 } rest)
                    await Task.Delay(rest, token);
                if (published) await Ui.InvokeAsync(() => Hub.Notify(origin, origin == "Downloads" ? "Novo download" : "Nova captura", System.IO.Path.GetFileName(path)), DispatcherPriority.Normal, token);
                if (published) await Task.Delay(5000, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception e) { Log.Write(e); }
            finally
            {
                lock (_recent)
                {
                    if (_recent.TryGetValue(path, out var owner) && owner == token) _recent.Remove(path);
                }
            }
        });
    }

    public void Add(string path, bool auto = false, string origin = "Manual")
    {
        if (!Settings.Current.IsOn("clipboard") || Items.Any(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase))) return;
        _away.RemoveAll(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));      // o disco voltou: não guardar duas vezes
        var t = new TrayFile { Path = path, Auto = auto, Origin = origin };
        Items.Insert(0, t);
        while (Items.Count > 60) Items.RemoveAt(Items.Count - 1);
        Persist();
    }

    /// <summary>Remove somente da bandeja. O arquivo no disco permanece intacto.</summary>
    public void Remove(TrayFile f) { Items.Remove(f); Persist(); }

    void Persist()
    {
        _store.Data.Clear();
        _store.Data.AddRange(Items);
        _store.Data.AddRange(_away.Take(60));
        _store.Save();
    }

    public void Clear() { Items.Clear(); _away.Clear(); Persist(); }
}
