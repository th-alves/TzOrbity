namespace TzOrbity;

/// <summary>Abrir o aplicativo que avisou, como tocar numa notificação no celular.</summary>
internal static class AppJump
{
    /// <summary>Os programas do menu Iniciar e como abrir um deles; o runner responde no lugar do Windows.</summary>
    internal static Func<Task<IReadOnlyList<InstalledApp>>> Apps = AppCatalog.LoadAsync;
    internal static Action<InstalledApp> Launch = AppCatalog.Open;

    /// <summary>
    /// Só abre o que está no menu Iniciar: o identificador vem de um aviso, e o Explorer abriria uma pasta qualquer no
    /// lugar de um que não conhece. Falso = não abriu nada.
    /// </summary>
    public static async Task<bool> OpenAsync(string appId)
    {
        if (appId.Length == 0) return false;
        if (appId.StartsWith("agent:", StringComparison.Ordinal)) return await OpenAgentAsync(appId[6..]);
        try
        {
            if ((await Apps()).FirstOrDefault(a => a.Id.Equals(appId, StringComparison.OrdinalIgnoreCase)) is not { } app) return false;
            Launch(app);
            return true;
        }
        catch (Exception e) { Log.Write(e); return false; }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);

    const string CodexPackage = "OpenAI.Codex_";

    /// <summary>Pelo pacote, e não pelo nome: "ChatGPT" também é o nome do aplicativo antigo, que não tem o Codex.</summary>
    internal static bool CodexWindow(AppWindows.Shown w) => w.Id.StartsWith(CodexPackage, StringComparison.OrdinalIgnoreCase)
        || w.File.Contains(@"\WindowsApps\" + CodexPackage, StringComparison.OrdinalIgnoreCase);

    // O Windows pode recusar trazer para a frente (aí ele pisca o programa na barra de tarefas). A janela existe do mesmo jeito.
    internal static void Raise(IntPtr window)
    {
        if (IsIconic(window)) ShowWindow(window, 9);
        SetForegroundWindow(window);
    }

    /// <summary>Traz a janela do agente para a frente; sem janela aberta, abre pelo menu Iniciar.</summary>
    public static async Task<bool> OpenAgentAsync(string id)
    {
        try
        {
            string name = id is "claude" or "codex" or "cursor" or "ollama" ? id : id == "lmstudio" ? "LM Studio" : id == "opencode" ? "opencode-desktop" : "";
            if (name.Length == 0) return false;
            // O Codex vive no aplicativo ChatGPT: o processo "codex" é só o motor, sem janela.
            if (id == "codex" && (await Task.Run(AppWindows.All)).FirstOrDefault(CodexWindow) is { } codex) { Raise(codex.Handle); return true; }
            foreach (var p in Process.GetProcessesByName(name))
                using (p)
                {
                    var window = p.MainWindowHandle;
                    if (window == IntPtr.Zero) continue;
                    Raise(window);
                    return true;
                }
            string wanted = id == "codex" ? "Codex" : id == "lmstudio" ? "LM Studio" : id == "opencode" ? "OpenCode" : char.ToUpper(id[0]) + id[1..];
            var apps = await Apps();
            if (((id == "codex" ? apps.FirstOrDefault(a => a.Id.StartsWith(CodexPackage, StringComparison.OrdinalIgnoreCase)) : null)
                ?? apps.FirstOrDefault(a => a.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase))) is not { } app) return false;
            Launch(app);
            return true;
        }
        catch (Exception e) { Log.Write(e); return false; }
    }
}
