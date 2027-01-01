using System.Text.RegularExpressions;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace TzOrbity;

/// <summary>
/// O que um navegador está tocando quando ele não se anuncia aos controles de mídia do Windows (acontece com o Opera GX): o
/// som que sai dele e o título da janela. Só serve para mostrar; não há como comandar o player por aqui.
/// </summary>
internal static class BrowserSound
{
    internal readonly record struct Heard(string App, string AppId, IntPtr Window, string Title, bool Named);

    static readonly Dictionary<string, string> Browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["opera"] = "Opera", ["chrome"] = "Chrome", ["msedge"] = "Edge", ["firefox"] = "Firefox", ["brave"] = "Brave", ["vivaldi"] = "Vivaldi"
    };

    // Só sites de vídeo e música: o título de outra aba qualquer não diz o que está tocando.
    static readonly Regex Site = new(@"^(?:\(\d+\+?\)\s*)?(?<title>.+?)\s*[-–—|]\s*(?:YouTube(?: Music)?|Netflix|Prime Video|Crunchyroll|Twitch|Spotify|SoundCloud|Disney\+|Max|Globoplay)(?<tail>\s*[-–—]\s*[^-–—]*)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // Edge, Chrome e Firefox dizem no fim do título que a janela é anônima. O Opera não diz.
    static readonly Regex Private = new(@"incognito|an[oô]nim|inprivate|privad|privativ|private", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>O título do vídeo dentro do título da janela; null se a aba da frente não é de um site conhecido, ou se é anônima.</summary>
    internal static string? VideoTitle(string window) =>
        Site.Match(window) is { Success: true } m && !Private.IsMatch(m.Groups["tail"].Value) ? m.Groups["title"].Value.Trim() : null;

    /// <summary>A sessão de mídia é do navegador que está soando? O Opera e o Edge põem o nome no código do aplicativo; o Firefox, não.</summary>
    internal static bool Same(Heard heard, string appId) =>
        heard.AppId.Length > 0 && heard.AppId.Equals(appId, StringComparison.OrdinalIgnoreCase) || appId.Contains(heard.App, StringComparison.OrdinalIgnoreCase);

    /// <summary>Null = nenhum navegador fazendo som agora. Lê o áudio do Windows: chamar fora da interface.</summary>
    public static Heard? Listen()
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            using var device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var sessions = device.AudioSessionManager.Sessions;
            for (int i = 0; i < sessions.Count; i++)
            {
                using var s = sessions[i];
                if (s.State != AudioSessionState.AudioSessionStateActive || s.IsSystemSoundsSession || s.AudioMeterInformation.MasterPeakValue < .0005f) continue;
                string name;
                try { using var p = Process.GetProcessById((int)s.GetProcessID); name = p.ProcessName; }
                catch (ArgumentException) { continue; }
                if (Browsers.TryGetValue(name, out var app)) return Window(name, app);
            }
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return null;
    }

    static Heard Window(string process, string app)
    {
        Heard found = new(app, "", IntPtr.Zero, "", false);
        foreach (var p in Process.GetProcessesByName(process))
            using (p)
            {
                if (p.MainWindowHandle == IntPtr.Zero) continue;
                var title = VideoTitle(p.MainWindowTitle);
                if (title != null) return new(app, AppProcess.WindowAppId(p.MainWindowHandle) ?? "", p.MainWindowHandle, title, true);
                if (found.Window == IntPtr.Zero) found = new(app, AppProcess.WindowAppId(p.MainWindowHandle) ?? "", p.MainWindowHandle, app, false);
            }
        return found.Title.Length > 0 ? found : found with { Title = app };
    }
}
