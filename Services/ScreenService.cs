using System.Runtime.InteropServices;

namespace TzOrbity;

/// <summary>Uma tela ligada: o nome de fábrica, a frequência de agora, as que ela aceita nesta resolução e o papel de parede.</summary>
public sealed class ScreenInfo
{
    public string Name = "", Key = "", Device = "";
    /// <summary>A tela do próprio notebook. Num computador de mesa nenhuma é.</summary>
    public bool Laptop;
    public bool Primary;
    public int X, Width, Height, Hz;
    public IReadOnlyList<int> Rates = Array.Empty<int>();
    public ImageSource? Picture;

    /// <summary>O que muda o desenho da página; o papel de parede é comparado à parte.</summary>
    internal string Face => $"{Key}|{Device}|{Name}|{Laptop}|{Width}x{Height}|{Hz}|{string.Join(",", Rates)}";
}

/// <summary>Uma frequência em prova: sem confirmação até <see cref="Until"/>, volta a anterior.</summary>
public sealed record HzTrial(string Device, string Name, int From, int To, long Until);

/// <summary>As telas do Windows, a frequência de cada uma e a troca com volta automática.</summary>
public sealed class ScreenService
{
    public const int TrialSeconds = 15;

    public IReadOnlyList<ScreenInfo> All { get; private set; } = Array.Empty<ScreenInfo>();
    public HzTrial? Trial { get; private set; }
    /// <summary>O Windows ainda está trocando a frequência.</summary>
    public bool Busy { get; private set; }
    /// <summary>Lista relida, prova começada, segundo passado ou prova encerrada. Sempre na thread da ilha.</summary>
    public event Action? Changed;

    /// <summary>Troca de verdade: aparelho, frequência e se fica gravada. Os testes põem outra no lugar.</summary>
    internal Func<string, int, bool, bool> Apply = SetRate;
    internal Func<long> Clock = () => Environment.TickCount64;
    readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly Dictionary<string, (string Stamp, ImageSource? Picture)> _pictures = new(StringComparer.OrdinalIgnoreCase);
    int _left = -1;
    bool _reading;

    public ScreenService() => _t.Tick += (_, _) => Tick();

    public async Task RefreshAsync()
    {
        if (Demo.On || _reading) return;
        _reading = true;
        try
        {
            var list = await Task.Run(Read);
            All = list;
            Changed?.Invoke();
        }
        catch (Exception e) { Log.Write(e); }
        finally { _reading = false; }
    }

    internal void Fixture(params ScreenInfo[] screens) { All = screens; Changed?.Invoke(); }

    // ---------------- troca de frequência ----------------

    public int SecondsLeft => Trial == null ? 0 : (int)Math.Ceiling(Math.Max(0, Trial.Until - Clock()) / 1000.0);

    /// <summary>Muda a frequência em caráter de prova. Falso = o monitor ou o Windows recusou, e nada mudou.</summary>
    public async Task<bool> TryAsync(ScreenInfo s, int hz)
    {
        if (Busy || Trial != null || hz == s.Hz || !s.Rates.Contains(hz)) return false;
        int from = s.Hz;
        Busy = true;
        bool ok;
        try { ok = await Task.Run(() => Apply(s.Device, hz, false)); }
        catch (Exception e) { Log.Write(e); ok = false; }
        finally { Busy = false; }
        if (!ok) { Changed?.Invoke(); return false; }
        // A contagem só começa com a tela já trocada: há monitor que passa segundos preto.
        s.Hz = hz;
        Trial = new HzTrial(s.Device, s.Name, from, hz, Clock() + TrialSeconds * 1000);
        _left = TrialSeconds;
        _t.Start();
        Changed?.Invoke();
        return true;
    }

    /// <summary>A pessoa confirmou que está vendo: a frequência fica gravada no Windows.</summary>
    public Task KeepAsync() => EndAsync(true);
    public Task UndoAsync() => EndAsync(false);

    async Task EndAsync(bool keep)
    {
        if (Trial is not { } t) return;
        Trial = null;
        _t.Stop();
        Busy = true;
        try
        {
            if (!await Task.Run(() => Apply(t.Device, keep ? t.To : t.From, true)))
                Log.Write($"A frequência da tela não pôde ser {(keep ? "gravada" : "desfeita")}.");
        }
        catch (Exception e) { Log.Write(e); }
        finally { Busy = false; }
        if (!keep && All.FirstOrDefault(x => x.Device == t.Device) is { } s) s.Hz = t.From;
        Changed?.Invoke();
        await RefreshAsync();
    }

    internal void Tick()
    {
        if (Trial == null) { _t.Stop(); return; }
        int left = SecondsLeft;
        if (left <= 0) { _ = UndoAsync(); return; }
        if (left == _left) return;
        _left = left;
        Changed?.Invoke();
    }

    /// <summary>O app está fechando no meio de uma prova: ninguém mais estaria aqui para desfazer.</summary>
    public void Stop()
    {
        _t.Stop();
        if (Trial is not { } t) return;
        Trial = null;
        try { Apply(t.Device, t.From, true); } catch (Exception e) { Log.Write(e); }
    }

    /// <summary>
    /// As frequências do menu, da maior para a menor. O Windows lista 59 e 60 (59,94 e 60) como duas: fica a cheia, a não ser
    /// que a quebrada seja a que está em uso.
    /// </summary>
    internal static List<int> Rates(IEnumerable<int> raw, int now)
    {
        var all = raw.Where(r => r > 1).Append(now).Where(r => r > 1).ToHashSet();
        return all.Where(r => r == now || !(all.Contains(r + 1) && Fraction(r)) && !(r - 1 == now && Fraction(now))).OrderByDescending(r => r).ToList();
    }
    static bool Fraction(int r) => r is 23 or 29 or 47 or 59 or 71 or 74 or 99 or 119 or 143 or 164 or 239;

    /// <summary>O nome que aparece: a tela embutida do notebook, o modelo do monitor ou, sem modelo, o número dele.</summary>
    internal static string NameOf(string model, bool builtIn, bool laptop, int number) =>
        builtIn && laptop ? "Tela do notebook" : model.Trim(' ', '-') is { Length: > 0 } known ? known : builtIn ? "Tela integrada" : $"Monitor {number}";

    // ---------------- leitura do Windows ----------------

    List<ScreenInfo> Read()
    {
        bool laptop = Svc.Battery.HasBattery;
        var found = new List<(ScreenInfo Screen, string Model, bool BuiltIn, string Path)>();
        foreach (var p in Paths())
        {
            var source = new SourceName { type = 1, size = (uint)Marshal.SizeOf<SourceName>(), adapter = p.sourceAdapter, id = p.sourceId };
            var target = new TargetName { type = 2, size = (uint)Marshal.SizeOf<TargetName>(), adapter = p.targetAdapter, id = p.targetId };
            if (DisplayConfigGetDeviceInfo(ref source) != 0 || DisplayConfigGetDeviceInfo(ref target) != 0) continue;
            var mode = NewMode();
            if (!EnumDisplaySettingsEx(source.device, CurrentMode, ref mode, 0)) continue;
            var raw = new List<int>();
            var other = NewMode();
            for (int i = 0; EnumDisplaySettingsEx(source.device, i, ref other, 0); i++)
                if (other.width == mode.width && other.height == mode.height && other.bits == mode.bits && (other.flags & Interlaced) == 0) raw.Add((int)other.hz);
            // 0x80000000 = interna; LVDS, DisplayPort e UDI embutidos são os outros jeitos de um painel de notebook aparecer.
            bool builtIn = p.technology is 0x80000000 or 6 or 11 or 13;
            found.Add((new ScreenInfo
            {
                Key = DisplayDevice.KeyOfInterface(target.path), Device = source.device, Laptop = builtIn && laptop,
                Primary = mode.x == 0 && mode.y == 0, X = mode.x, Width = (int)mode.width, Height = (int)mode.height,
                Hz = (int)mode.hz, Rates = Rates(raw, (int)mode.hz)
            }, target.model ?? "", builtIn, target.path ?? ""));
        }
        var ordered = found.OrderByDescending(f => f.Screen.Laptop).ThenByDescending(f => f.Screen.Primary).ThenBy(f => f.Screen.X).ToList();
        for (int i = 0; i < ordered.Count; i++) ordered[i].Screen.Name = NameOf(ordered[i].Model, ordered[i].BuiltIn, ordered[i].Screen.Laptop, i + 1);
        Number(ordered.Select(f => f.Screen).ToList());
        ReadPictures(ordered.Select(f => (f.Screen, f.Path)).ToList());
        return ordered.Select(f => f.Screen).ToList();
    }

    /// <summary>Dois monitores do mesmo modelo ganham um número: sem ele não dá para saber qual é qual.</summary>
    internal static void Number(IReadOnlyList<ScreenInfo> screens)
    {
        foreach (var same in screens.GroupBy(s => s.Name).Where(g => g.Count() > 1).ToList())
        {
            int n = 1;
            foreach (var s in same) s.Name += " (" + n++ + ")";
        }
    }

    static IEnumerable<PathInfo> Paths()
    {
        const uint active = 2;
        for (int turn = 0; turn < 3; turn++)
        {
            if (GetDisplayConfigBufferSizes(active, out uint np, out uint nm) != 0) return Array.Empty<PathInfo>();
            var paths = new PathInfo[np];
            var modes = new ModeInfo[nm];
            int r = QueryDisplayConfig(active, ref np, paths, ref nm, modes, IntPtr.Zero);
            if (r == 0) return paths.Take((int)np).ToArray();
            if (r != 122) return Array.Empty<PathInfo>();       // 122 = uma tela chegou entre as duas chamadas
        }
        return Array.Empty<PathInfo>();
    }

    static bool SetRate(string device, int hz, bool save)
    {
        var mode = NewMode();
        if (!EnumDisplaySettingsEx(device, CurrentMode, ref mode, 0)) return false;
        mode.hz = (uint)hz;
        mode.fields = 0x40000 | 0x80000 | 0x100000 | 0x400000;      // cores, largura, altura e frequência
        const uint test = 2, registry = 1;
        if (ChangeDisplaySettingsEx(device, ref mode, IntPtr.Zero, test, IntPtr.Zero) != 0) return false;
        // Sem gravar durante a prova: se o PC travar com a tela preta, reiniciar já devolve a frequência antiga.
        int r = ChangeDisplaySettingsEx(device, ref mode, IntPtr.Zero, save ? registry : 0, IntPtr.Zero);
        if (r != 0) Log.Write($"O Windows recusou {hz} Hz (código {r}).");
        return r == 0;
    }

    /// <summary>Pergunta ao Windows se a tela aceita a frequência, sem trocar nada.</summary>
    internal static bool Accepts(string device, int hz)
    {
        var mode = NewMode();
        if (!EnumDisplaySettingsEx(device, CurrentMode, ref mode, 0)) return false;
        mode.hz = (uint)hz;
        mode.fields = 0x40000 | 0x80000 | 0x100000 | 0x400000;
        return ChangeDisplaySettingsEx(device, ref mode, IntPtr.Zero, 2, IntPtr.Zero) == 0;
    }

    // ---------------- papel de parede ----------------

    void ReadPictures(List<(ScreenInfo Screen, string Path)> screens)
    {
        IDesktopWallpaper? desk = null;
        try { desk = (IDesktopWallpaper)new DesktopWallpaper(); }
        catch (Exception e) { Log.Write(e); }
        try
        {
            foreach (var (s, path) in screens)
            {
                string file = "";
                if (desk != null && desk.GetWallpaper(path, out IntPtr p) >= 0 && p != IntPtr.Zero)
                {
                    file = Marshal.PtrToStringUni(p) ?? "";
                    Marshal.FreeCoTaskMem(p);
                }
                s.Picture = file.Length == 0 && desk != null && desk.GetBackgroundColor(out uint rgb) >= 0 ? Plain(rgb) : Picture(file);
            }
        }
        catch (Exception e) { Log.Write(e); }
        finally { if (desk != null) Marshal.FinalReleaseComObject(desk); }
    }

    static ImageSource Plain(uint rgb)
    {
        var ink = new SolidColorBrush(Color.FromRgb((byte)rgb, (byte)(rgb >> 8), (byte)(rgb >> 16)));
        var d = new DrawingImage(new GeometryDrawing(ink, null, new RectangleGeometry(new Rect(0, 0, 16, 9))));
        d.Freeze();
        return d;
    }

    ImageSource? Picture(string file)
    {
        // O Windows guarda uma cópia pronta do papel de parede: serve quando o original sumiu ou está num formato que o WPF não abre.
        string copy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows", "Themes", "TranscodedWallpaper");
        foreach (string f in new[] { file, copy })
        {
            if (f.Length == 0) continue;
            try
            {
                var info = new FileInfo(f);
                if (!info.Exists) continue;
                string stamp = info.LastWriteTimeUtc.Ticks + "|" + info.Length;
                if (_pictures.TryGetValue(f, out var old) && old.Stamp == stamp) { if (old.Picture != null) return old.Picture; continue; }
                var made = Thumb(f);
                _pictures[f] = (stamp, made);
                if (made != null) return made;
            }
            catch (Exception e) { Log.Write(e); }
        }
        return null;
    }

    internal static ImageSource? Thumb(string file)
    {
        try
        {
            using var data = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            int width = SafeImage.Size(data).Width;
            data.Position = 0;
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (width > 480) b.DecodePixelWidth = 480;
            b.StreamSource = data;
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or FileFormatException or UnauthorizedAccessException or COMException or ArgumentException or OverflowException) { return null; }
    }

    // ---------------- Windows ----------------

    const int CurrentMode = -1;
    const uint Interlaced = 2;

    static DevMode NewMode() => new() { size = (ushort)Marshal.SizeOf<DevMode>() };

    [StructLayout(LayoutKind.Sequential)]
    struct PathInfo
    {
        public long sourceAdapter; public uint sourceId, sourceMode, sourceStatus;
        // Não é "long": o alinhamento de 8 poria um buraco entre a origem e o destino.
        public uint targetAdapterLow, targetAdapterHigh; public uint targetId, targetMode, technology, rotation, scaling, hzTop, hzBottom, scanLines; public int available; public uint targetStatus, flags;
        public readonly long targetAdapter => (long)((ulong)targetAdapterHigh << 32 | targetAdapterLow);
    }
    [StructLayout(LayoutKind.Sequential, Size = 64)] struct ModeInfo { public uint type; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
    struct SourceName
    {
        public uint type, size; public long adapter; public uint id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string device;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
    struct TargetName
    {
        public uint type, size; public long adapter; public uint id, flags, technology; public ushort maker, product; public uint connector;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string model;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string path;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name;
        public ushort spec, driver, size, extra; public uint fields; public int x, y; public uint orientation, output;
        public short color, duplex, yResolution, trueType, collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string form;
        public ushort logPixels; public uint bits, width, height, flags, hz, icm, intent, media, dither, reserved1, reserved2, panX, panY;
    }

    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint paths, [Out] PathInfo[] path, ref uint modes, [Out] ModeInfo[] mode, IntPtr topology);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref SourceName info);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref TargetName info);
    [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsExW", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsEx(string device, int index, ref DevMode mode, uint flags);
    [DllImport("user32.dll", EntryPoint = "ChangeDisplaySettingsExW", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string device, ref DevMode mode, IntPtr hwnd, uint flags, IntPtr param);

    [ComImport, Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD")] class DesktopWallpaper { }
    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDesktopWallpaper
    {
        [PreserveSig] int SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitor, [MarshalAs(UnmanagedType.LPWStr)] string file);
        [PreserveSig] int GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitor, out IntPtr file);
        [PreserveSig] int GetMonitorDevicePathAt(uint index, out IntPtr path);
        [PreserveSig] int GetMonitorDevicePathCount(out uint count);
        [PreserveSig] int GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitor, out Native.RECT rect);
        [PreserveSig] int SetBackgroundColor(uint color);
        [PreserveSig] int GetBackgroundColor(out uint color);
    }
}
