namespace TzOrbity;

/// <summary>Um ajuste que pesa: aparece na página Desempenho e é desligado pelo modo leve.</summary>
public sealed record HeavySetting(string Id, string Title, string Help, SettingsChange Kind, Func<AppSettings, bool> Get, Action<AppSettings, bool> Set,
    string Keys, Func<AppSettings, bool>? When = null);

/// <summary>
/// Modo leve: um toque no topo da ilha desliga tudo o que pesa, e outro devolve só o que ele mesmo desligou. São os ajustes de
/// verdade, os mesmos das outras páginas: o que está escrito nos interruptores é sempre o que vale.
/// </summary>
public static class LightMode
{
    const string Listen = "escuta";

    public static readonly HeavySetting[] All =
    {
        new("animacoes", "Animações", "Abrir, fechar e trocar de página com movimento. Desligado, tudo muda na hora.", SettingsChange.Motion,
            s => s.Animations, (s, v) => s.Animations = v, "movimento transição"),
        new("vidro", "Vidro ao vivo", "Com a ilha aberta, o vidro acompanha o que se mexe atrás dela. Desligado, ele usa uma foto tirada ao abrir. Só vale nos temas de vidro.", SettingsChange.Look,
            s => s.LiveGlass, (s, v) => s.LiveGlass = v, "transparência desfoque fundo tela captura", s => s.Look != IslandLook.SolidBlack && s.BlurAmount > 0),
        new("sombra", "Sombra", "Uma sombra em volta da ilha aberta. Só vale no formato Flutuante.", SettingsChange.Look,
            s => s.WindowShadow, (s, v) => s.WindowShadow = v, "halo", s => s.Style == IslandStyle.Floating),
        new("ondas", "Ondas de som", "As barrinhas que dançam com a música. Desligadas, elas ficam paradas.", SettingsChange.Service,
            s => s.SoundBars, (s, v) => s.SoundBars = v, "espectro equalizador áudio música"),
        new("capa", "Capa como fundo", "A capa da música vira o fundo da página Mídia, com as bordas borradas.", SettingsChange.Service,
            s => s.MediaBlurBackground, (s, v) => s.MediaBlurBackground = v, "mídia desfoque"),
        new("olhos", "Olhos na ilha", "Os olhos no topo da ilha, que piscam e seguem o mouse.", SettingsChange.Behavior,
            s => s.EyesEnabled, (s, v) => s.EyesEnabled = v, "expressões rosto"),
        new("miniorb", "Mini Orb", "O pequeno Orb encaixado embaixo da ilha fechada. Precisa dos olhos ligados.", SettingsChange.Behavior,
            s => s.MiniOrbEnabled, (s, v) => s.MiniOrbEnabled = v, "esfera", s => s.IsOn("orb") && s.EyesEnabled),
        new(Listen, "Escutar sempre", "O microfone fica ligado esperando você chamar o Orb. Desligado, use o atalho para falar com ele.", SettingsChange.Behavior,
            s => s.OrbAlways, (s, v) => s.OrbAlways = v, "voz microfone orb", s => s.IsOn("orb")),
    };

    /// <summary>Liga ou desliga nos ajustes dados; devolve o que mudou, para uma aplicação só.</summary>
    public static SettingsChange Switch(AppSettings s, bool on)
    {
        if (on == s.LightMode) return SettingsChange.None;
        s.LightMode = on;
        var kind = SettingsChange.Service;
        foreach (var item in All)
        {
            if (on ? !item.Get(s) : !s.LightOff.Contains(item.Id)) continue;
            if (on) s.LightOff.Add(item.Id);
            item.Set(s, !on);
            kind |= item.Kind;
        }
        if (!on) s.LightOff.Clear();
        return kind;
    }

    /// <summary>O que a pessoa religou com o modo leve ativo passa a ser escolha dela: a volta não mexe mais nisso.</summary>
    public static void Reconcile(AppSettings s)
    {
        if (!s.LightMode) { s.LightOff.Clear(); return; }
        s.LightOff.RemoveAll(id => All.FirstOrDefault(x => x.Id == id) is not { } item || item.Get(s));
        // Tudo ligado de novo: não sobrou nada de leve no modo.
        if (All.All(x => x.Get(s))) s.LightMode = false;
    }

    public static void Toggle()
    {
        var kind = Switch(Settings.Current, !Settings.Current.LightMode);
        Log.Write(Settings.Current.LightMode ? "modo leve: ligado (" + string.Join(", ", Settings.Current.LightOff) + ")" : "modo leve: desligado");
        Settings.Apply(kind);
    }

    /// <summary>O microfone está ligado, ou voltaria a ligar ao sair do modo leve.</summary>
    internal static bool Listens(AppSettings s) => s.OrbAlways || s.LightMode && s.LightOff.Contains(Listen);

    /// <summary>Muda a escolha guardada, sem ligar o microfone no meio do modo leve.</summary>
    internal static void SetListens(AppSettings s, bool on)
    {
        s.LightOff.Remove(Listen);
        s.OrbAlways = on && !s.LightMode;
        if (on && s.LightMode) s.LightOff.Add(Listen);
    }
}
