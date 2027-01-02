namespace TzOrbity;

/// <summary>
/// O que a ilha mudou fora da própria pasta volta ao que era quando ela é desinstalada: as ligações com os agentes, o início com
/// o Windows, os balões dos outros aplicativos e o mudo do PC. Só sai o que aponta para esta instalação; outra cópia do app
/// continua ligada. As anotações e os ajustes da pessoa ficam. Roda sem janela, com o app já fechado e 30 s de prazo.
/// </summary>
static class Uninstall
{
    internal static void Run()
    {
        string root = RootOf(AppContext.BaseDirectory);
        Step("agentes", () => { foreach (var agent in AgentHooks.Every) if (agent.Forget(root) is { } problem) Log.Write("desinstalação: " + problem); });
        Step("OpenCode", () => OpenCodePlugin.Forget(root));
        Step("início com o Windows", Autostart.Forget);
        Step("avisos do Windows", () =>
        {
            Settings.Load();
#if !LOJA
            WindowsBanners.Restore();
#endif
            if (Settings.Current.DndMutedPc)
            {
                using var devices = new NAudio.CoreAudioApi.MMDeviceEnumerator();
                using var device = devices.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.Role.Multimedia);
                device.AudioEndpointVolume.Mute = false;
                Settings.Current.DndMutedPc = false;
                Settings.Save();
            }
            Settings.Flush();
        });
        Log.Write("desinstalação: ligações desfeitas");
    }

    // Uma parte com problema não impede as outras.
    static void Step(string what, Action undo)
    {
        try { undo(); }
        catch (Exception e) { Log.Write("desinstalação (" + what + "): " + e.Message); }
    }

    /// <summary>A pasta da instalação: no Velopack o programa fica em "current", e o atalho estável, um nível acima.</summary>
    internal static string RootOf(string folder)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        return Path.GetFileName(folder).Equals("current", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(folder)! : folder;
    }

    internal static bool Under(string root, string? file)
    {
        if (string.IsNullOrWhiteSpace(file)) return false;
        try { return Path.GetFullPath(Environment.ExpandEnvironmentVariables(file)).StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException) { return false; }
    }
}
