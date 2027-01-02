using System.IO;
using System.Net;

namespace TzOrbity.Tests;

/// <summary>A versão da Microsoft Store sai sem a chamada do Discord, sem o LRCMux e sem "Só a ilha avisa", também para quem vem da do GitHub.</summary>
static partial class Program
{
    static void LojaTests()
    {
        Console.WriteLine("versão da Microsoft Store");
        string dir = Directory.CreateDirectory(TempDir()).FullName, was = Settings.DataDir;
        bool ephemeral = Settings.Ephemeral;
        Settings.Ephemeral = true;      // lê de verdade, mas não agenda gravação
        try
        {
            // Como a do GitHub deixa: os três ligados, o Discord conectado e um aviso do Windows calado.
            var from = new AppSettings
            {
                SettingsVersion = 9, OnlineAsked = true, LyricsEnabled = true, LyricsMoreEnabled = true, OnlyIslandNotifies = true, OnlyIslandAsked = true, DiscordPill = true,
                NavOrder = ["discord", "media", "orb"], Modules = new() { ["discord"] = true }, CardOrder = new() { ["discord"] = ["a"] },
                WindowsBannersBefore = new() { ["App.Um"] = new BannerState(1, "ding.wav") }
            };
            string file = Path.Combine(dir, "settings.json");
            File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(from, Settings.JsonOpt));
            File.WriteAllText(Path.Combine(dir, "discord.bin"), "segredo");
            Settings.DataDir = dir;
            AtomicFile.Reset();
            Settings.Load();
            var s = Settings.Current;
            Check("a seção do Discord não existe, nem na ordem guardada", !Modules.Order().Contains("discord") && !s.NavOrder.Contains("discord") && s.NavOrder[0] == "media" && Modules.All.All(m => m.Id != "discord"));
            Check("o LRCMux e a pergunta dos avisos ficam de fora, mesmo ligados antes", s.LyricsOn && !s.LyricsMoreOn && !Settings.AlertsPending);
            Check("as escolhas da versão do GitHub não se perdem", s is { LyricsMoreEnabled: true, OnlyIslandNotifies: true, DiscordPill: true } && s.WindowsBannersBefore["App.Um"] == new BannerState(1, "ding.wav"));
            var keep = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(System.Text.Json.JsonSerializer.Serialize(s, Settings.JsonOpt), Settings.JsonOpt)!;
            Check("e continuam no arquivo depois de gravar", keep is { LyricsMoreEnabled: true, OnlyIslandNotifies: true, DiscordPill: true } && keep.WindowsBannersBefore.Count == 1);
            Settings.DeleteUserData(dir);
            Check("excluir os dados apaga também a permissão do Discord", !File.Exists(Path.Combine(dir, "discord.bin")));
        }
        finally { Settings.DataDir = was; Settings.Load(); Settings.Ephemeral = ephemeral; AtomicFile.Reset(); try { Directory.Delete(dir, true); } catch (IOException) { } }

        var fresh = new AppSettings(); fresh.AnswerOnline(true);
        Check("permitir a internet aqui não vale como sim para o LRCMux", fresh.LyricsOn && !fresh.LyricsMoreEnabled);
        var web = new LyricWeb(_ => (HttpStatusCode.OK, "[]"));
        using (var finder = new LyricsFinder(web)) finder.Find([new SongName("Mar Alto", "Banda Lua")], "", 200, true, default).GetAwaiter().GetResult();
        Check("a busca de letras só fala com o LRCLIB", web.Asked.Count > 0 && web.Asked.All(u => u.Host == "lrclib.net"));
        FoundLyrics? Ask(HttpStatusCode code, string body) { using var f = new LyricsFinder(new LyricWeb(_ => (code, body))); return f.Find([new SongName("Mar Alto", "Banda Lua")], "", 200, true, default).GetAwaiter().GetResult(); }
        string lib = "{\"trackName\":\"Mar Alto\",\"artistName\":\"Banda Lua\",\"duration\":200,\"instrumental\":false,\"plainLyrics\":null,\"syncedLyrics\":\"[00:01.00]Onda\"}";
        Check("o LRCLIB sozinho acha a letra", Ask(HttpStatusCode.OK, lib) is { Kind: "synced", Sure: true, More: false });
        Check("sem a letra é \"não encontrada\"; com ele fora do ar é falha", Ask(HttpStatusCode.NotFound, "") is { Kind: "none", Sure: true } && Ask(HttpStatusCode.ServiceUnavailable, "") == null);

        var types = typeof(AppSettings).Assembly.GetTypes().Select(t => t.Name).ToList();
        Check("não há código da chamada nem dos avisos do Windows", !types.Any(t => t.Contains("Discord") || t is "WindowsBanners" or "AlertsAsk" or "VoiceLevels" or "CallView"), string.Join(" ", types.Where(t => t.Contains("Discord"))));
        string news = string.Join("\n", Changelog.All.SelectMany(r => r.News.Concat(r.Fixes).Append(r.Title).Append(r.Lead).Concat(r.Highlights.SelectMany(h => new[] { h.Title, h.Text, h.Go }))));
        Check("as Novidades não falam do que não existe aqui", !new[] { "Discord", "LRCMux", "só a ilha avisa", "Sua chamada", "chamada à esquerda" }.Any(w => news.Contains(w, StringComparison.OrdinalIgnoreCase)));
        byte[] dll = File.ReadAllBytes(typeof(AppSettings).Assembly.Location);
        string[] views = [System.Text.Encoding.Unicode.GetString(dll), System.Text.Encoding.Unicode.GetString(dll, 1, dll.Length - 1), System.Text.Encoding.UTF8.GetString(dll)];
        var left = new[] { "207646673902501888", "lrcmux", "streamkit", "discord-ipc", "Só a ilha avisa", "Mais letras" }.Where(w => views.Any(v => v.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
        Check("nenhum endereço, identificador ou texto dos três no programa", left.Count == 0, string.Join(", ", left));
    }
}
