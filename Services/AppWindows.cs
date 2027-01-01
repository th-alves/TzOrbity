using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace TzOrbity;

/// <summary>
/// As janelas dos programas abertos, para o Orb fechar. Fecha como o X da janela: o programa ainda pergunta se há algo por salvar, e nada é
/// encerrado à força.
/// </summary>
internal static class AppWindows
{
    internal sealed record Shown(IntPtr Handle, string Title, string Id, string File, string About, bool Own)
    {
        // Os apps da Loja rodam dentro de uma moldura do Windows: o nome deles é o título.
        public string Name => About.Length > 0 && !File.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase) ? About : Title;
    }

    delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, uint what);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", SetLastError = true)] static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr w, IntPtr l);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int what, out int value, int size);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(IntPtr process, ref int size, StringBuilder id);

    /// <summary>A área de trabalho e a barra de tarefas também são janelas do Explorer: nunca entram.</summary>
    static readonly HashSet<string> Shell = new() { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow", "TopLevelWindowForOverflowXamlIsland" };

    static string Text(Func<IntPtr, StringBuilder, int, int> read, IntPtr hwnd) { var sb = new StringBuilder(260); read(hwnd, sb, sb.Capacity); return sb.ToString(); }

    static Shown? See(IntPtr hwnd)
    {
        const long tool = 0x80;
        if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd) || GetWindow(hwnd, 4) != IntPtr.Zero || (GetWindowLongPtr(hwnd, -20).ToInt64() & tool) != 0) return null;
        if (Shell.Contains(Text(GetClassName, hwnd)) || DwmGetWindowAttribute(hwnd, 14, out int cloaked, 4) == 0 && cloaked != 0) return null;
        string title = Text(GetWindowText, hwnd);
        if (title.Length == 0) return null;
        GetWindowThreadProcessId(hwnd, out uint pid);
        string id = AppProcess.WindowAppId(hwnd) ?? "", file = "", about = "";
        var process = OpenProcess(0x1000, false, pid);
        if (process != IntPtr.Zero)
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                if (QueryFullProcessImageName(process, 0, sb, ref size)) file = sb.ToString();
                size = 256;
                var own = new StringBuilder(size);
                if (id.Length == 0 && GetApplicationUserModelId(process, ref size, own) == 0) id = own.ToString();
            }
            finally { CloseHandle(process); }
        try { if (file.Length > 0) about = FileVersionInfo.GetVersionInfo(file).FileDescription?.Trim() ?? ""; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return new(hwnd, title, id, file, about, pid == Environment.ProcessId);
    }

    internal static List<Shown> All()
    {
        var found = new List<Shown>();
        EnumWindows((hwnd, _) => { if (See(hwnd) is { Own: false } window) found.Add(window); return true; }, IntPtr.Zero);
        return found;
    }

    /// <summary>A janela de uma pergunta feita antes, se ainda existe.</summary>
    internal static Shown? Again(string handle) => long.TryParse(handle, out long at) && IsWindow(new(at)) && See(new(at)) is { Own: false } window ? window : null;

    /// <summary>A janela em uso; nula se é a da própria ilha ou a área de trabalho.</summary>
    internal static Shown? Front() => See(GetForegroundWindow()) is { Own: false } window ? window : null;

    /// <summary>
    /// Esta janela é deste programa? Pelo identificador que o Windows dá aos dois; sem ele, pelo arquivo; e, por último, pelo nome que o
    /// próprio programa declara ("AutoCAD Application" é o "AutoCAD 2027 - English").
    /// </summary>
    internal static bool Belongs(Shown window, InstalledApp app)
    {
        // Um site instalado pelo navegador é outro programa, mesmo com o identificador começando igual.
        if (window.Id.Contains("._crx_", StringComparison.OrdinalIgnoreCase) && !window.Id.Equals(app.Id, StringComparison.OrdinalIgnoreCase)) return false;
        if (window.Id.Length > 0 && (window.Id.Equals(app.Id, StringComparison.OrdinalIgnoreCase) || window.Id.StartsWith(app.Id + ".", StringComparison.OrdinalIgnoreCase))) return true;
        string file = Path.GetFileName(window.File);
        if (app.Id.Equals("Microsoft.Windows.Explorer", StringComparison.OrdinalIgnoreCase)) return window.Id.Length == 0 && file.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase);
        if (app.Id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return file.Equals(Path.GetFileName(app.Id), StringComparison.OrdinalIgnoreCase);
        // Com identificador dos dois lados, e diferentes, são programas diferentes: um site instalado pelo Chrome não é o Chrome.
        if (window.Id.Length > 0 && !app.Id.StartsWith("Microsoft.AutoGenerated", StringComparison.OrdinalIgnoreCase)) return false;
        string about = OrbGrammar.Plain(window.About), plain = OrbGrammar.Plain(Path.GetFileNameWithoutExtension(file));
        return OrbGrammar.AppNames(app.Name).Select(OrbGrammar.Plain).Any(n => n.Length >= 4 && (n == plain || about == n || about.StartsWith(n + " ", StringComparison.Ordinal)));
    }

    internal enum Ending { Closed, Asking, Denied }

    /// <summary>Pede para as janelas fecharem e espera um pouco. Asking = continua aberta: deve estar perguntando se salva.</summary>
    internal static async Task<Ending> CloseAsync(IReadOnlyList<Shown> windows)
    {
        int denied = 0;
        foreach (var window in windows)
            if (!PostMessage(window.Handle, 0x10, IntPtr.Zero, IntPtr.Zero) && Marshal.GetLastWin32Error() == 5) denied++;
        if (denied == windows.Count) return Ending.Denied;
        for (int i = 0; i < 25; i++)
        {
            if (windows.All(w => !IsWindow(w.Handle) || !IsWindowVisible(w.Handle))) return Ending.Closed;
            await Task.Delay(100);
        }
        return denied > 0 ? Ending.Denied : Ending.Asking;
    }
}
