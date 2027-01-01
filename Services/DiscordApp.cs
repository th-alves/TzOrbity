namespace TzOrbity;

/// <summary>Traz o Discord para a frente, ou o abre pelo menu Iniciar.</summary>
internal static class DiscordApp
{
    public static async Task<bool> ShowAsync()
    {
        try
        {
            if ((await Task.Run(AppWindows.All)).FirstOrDefault(w => DiscordWire.IsDiscord(Path.GetFileNameWithoutExtension(w.File))) is { } open) { AppJump.Raise(open.Handle); return true; }
            var apps = await AppJump.Apps();
            // Minimizado para perto do relógio ele não tem janela: abrir de novo pelo menu Iniciar a traz de volta.
            if (apps.FirstOrDefault(a => a.Name.Equals("Discord", StringComparison.OrdinalIgnoreCase)) is not { } app)
            {
                Hub.Notify("Discord", "Não encontrei o Discord", "Abra o Discord pelo menu Iniciar.", important: true, bypassDnd: true);
                return false;
            }
            AppJump.Launch(app);
            return true;
        }
        catch (Exception e) { Log.Write(e); return false; }
    }
}
