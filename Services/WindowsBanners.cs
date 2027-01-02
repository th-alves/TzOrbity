using Microsoft.Win32;

namespace TzOrbity;

#if !LOJA
/// <summary>
/// "Só a ilha avisa": enquanto a ilha está lendo e mostrando os avisos, o balão e o som do Windows ficam desligados,
/// aplicativo por aplicativo. O aviso continua indo para a Central de Notificações, que é de onde a ilha lê: desligar
/// os avisos do Windows de uma vez calaria a ilha junto. O que cada aplicativo tinha antes fica guardado e volta quando a
/// opção sai, quando a ilha para de ler e quando o app fecha.
/// </summary>
public static class WindowsBanners
{
    internal static string Root = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Notifications\Settings";
    /// <summary>Os testes trocam a <see cref="Root"/> e ligam isto; fora deles uma sessão efêmera não toca no Windows.</summary>
    internal static bool Testing;
    /// <summary>Duas vezes de propósito: a segunda leva o original também para o .bak, que vale se o principal estragar.</summary>
    internal static void KeepOriginals() { Settings.FlushSettingsOrThrow(); Settings.FlushSettingsOrThrow(); }
    internal static Action BeforeSilence = KeepOriginals;

    static AppSettings S => Settings.Current;
    static bool _started;

    static bool Allowed => Testing || !Settings.Ephemeral;
    internal static bool Wanted(AppSettings s, bool reading) => s.OnlyIslandNotifies && s.BannerEnabled && reading;
    static bool Now => Wanted(S, Svc.WinNotifs.Active && !Svc.WinNotifs.Muted);

    /// <summary>Alerta de segurança continua aparecendo pelo Windows, com a ilha ou sem ela.</summary>
    static bool Keeps(string appId) => appId.Length == 0 || appId.StartsWith("Windows.Defender", StringComparison.OrdinalIgnoreCase);

    public static void Start()
    {
        if (_started) return;
        _started = true;
        Settings.Changed += Sync;
        Svc.WinNotifs.StatusChanged += Sync;
        // Sobra de uma vez que fechou sem devolver: só fica calado o que ainda deve ficar.
        if (!S.OnlyIslandNotifies) Restore();
        Sync();
    }

    public static void Stop()
    {
        if (!_started) return;
        _started = false;
        Settings.Changed -= Sync;
        Svc.WinNotifs.StatusChanged -= Sync;
        Restore();
    }

    static void Sync()
    {
        // Enquanto o acesso é conferido nada muda: devolver e tirar de novo faria o balão piscar de volta.
        if (Svc.WinNotifs.Status == "Verificando acesso") return;
        if (!Now) { Restore(); return; }
        Hide(Senders());
    }

    /// <summary>Os aplicativos que já mandaram algum aviso neste Windows.</summary>
    static List<string> Senders()
    {
        var found = new List<string>();
        if (!Allowed) return found;
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(Root);
            if (root == null) return found;
            foreach (var name in root.GetSubKeyNames())
            {
                using var app = root.OpenSubKey(name);
                if (app?.GetValue("LastNotificationAddedTime") != null) found.Add(name);
            }
        }
        catch (Exception e) { Log.Write(e); }
        return found;
    }

    /// <summary>Um aviso deste aplicativo acabou de chegar à ilha.</summary>
    internal static void Seen(string appId)
    {
        if (Now) Hide([appId]);
    }

    internal static void Hide(IReadOnlyList<string> appIds)
    {
        if (!Allowed) return;
        var loud = new List<string>();
        var fresh = new List<string>();
        foreach (var appId in appIds)
        {
            if (Keeps(appId)) continue;
            try
            {
                using var app = Registry.CurrentUser.OpenSubKey(Root + "\\" + appId);
                object? banner = app?.GetValue("ShowBanner"), sound = app?.GetValue("SoundFile");
                if (banner is 0 && sound is "") continue;
                loud.Add(appId);
                // Uma vez só: repetir guardaria o que a própria ilha escreveu.
                if (S.WindowsBannersBefore.TryAdd(appId, new BannerState(banner as int?, sound as string))) fresh.Add(appId);
            }
            catch (Exception e) { Log.Write(e); }
        }
        // O original vai para o disco antes de mexer: com a gravação adiada, uma queda no meio deixava os aplicativos calados para sempre.
        if (fresh.Count > 0)
            try { BeforeSilence(); }
            catch (Exception e)
            {
                Log.Write(e);
                foreach (var appId in fresh) S.WindowsBannersBefore.Remove(appId);
                return;
            }
        foreach (var appId in loud)
        {
            try
            {
                using var app = Registry.CurrentUser.CreateSubKey(Root + "\\" + appId);
                app.SetValue("ShowBanner", 0, RegistryValueKind.DWord);
                app.SetValue("SoundFile", "", RegistryValueKind.String);
            }
            catch (Exception e) { Log.Write(e); }
        }
    }

    internal static void Restore()
    {
        if (!Allowed || S.WindowsBannersBefore.Count == 0) return;
        foreach (var (appId, before) in S.WindowsBannersBefore.ToList())
        {
            try
            {
                using var app = Registry.CurrentUser.OpenSubKey(Root + "\\" + appId, writable: true);
                if (app != null)
                {
                    if (before.Banner is { } b) app.SetValue("ShowBanner", b, RegistryValueKind.DWord);
                    else app.DeleteValue("ShowBanner", throwOnMissingValue: false);
                    if (before.Sound is { } f) app.SetValue("SoundFile", f, RegistryValueKind.String);
                    else app.DeleteValue("SoundFile", throwOnMissingValue: false);
                }
                S.WindowsBannersBefore.Remove(appId);
            }
            catch (Exception e) { Log.Write(e); }
        }
        Settings.Save();
    }
}
#endif

/// <summary>Como o Windows tratava um aplicativo antes da ilha mexer; nulo = o valor não existia.</summary>
public sealed record BannerState(int? Banner, string? Sound);
