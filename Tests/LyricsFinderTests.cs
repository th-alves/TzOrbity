using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace TzOrbity.Tests;

/// <summary>Busca de letras: o nome por trás do título do vídeo, a conferência, os dois serviços e as falhas. Letras inventadas, sem rede.</summary>
static partial class Program
{
    sealed class LyricWeb(Func<Uri, (HttpStatusCode Code, string Body)> answer) : HttpMessageHandler
    {
        internal readonly List<Uri> Asked = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
        {
            Asked.Add(request.RequestUri!);
            var (code, body) = answer(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body) });
        }
        internal int Mux => Asked.Count(u => u.Host == "api.lrcmux.dev");
        internal int Lib => Asked.Count(u => u.Host == "lrclib.net");
    }

    static void LyricsFinderTests()
    {
        Console.WriteLine("busca de letras");
        void Name(string title, string channel, string song, string artist) =>
            Check($"lê \"{title}\"", SongName.Clean(title, channel) == (song, artist), SongName.Clean(title, channel).ToString());
        Name("Banda Lua - Mar Alto (Clipe Oficial)", "BandaLuaVEVO", "Mar Alto", "Banda Lua");
        Name("Banda Lua – Mar Alto [4K UPGRADE] | Disco Azul", "Banda Lua Oficial", "Mar Alto", "Banda Lua");
        Name("Banda Lua - Mar Alto - DVD Ao Vivo na Praia", "Banda Lua", "Mar Alto", "Banda Lua");
        Name("Mar Alto - Remastered 2011", "Banda Lua", "Mar Alto", "Banda Lua");
        Name("Mar Alto - Ao Vivo", "Banda Lua", "Mar Alto", "Banda Lua");
        Name("Banda Lua - Live Forever", "Banda Lua", "Live Forever", "Banda Lua");
        Name("Banda Lua - Mar Alto (feat. Sol) (prod. Vento)", "Banda Lua", "Mar Alto", "Banda Lua");
        Name("Banda Lua - Mar Alto ft. Sol", "canal qualquer 99", "Mar Alto", "Banda Lua");
        Name("Mar Alto - Banda Lua", "Banda Lua", "Mar Alto", "Banda Lua");
        Name("Banda Lua Mar Alto Clipe Oficial", "Banda Lua", "Mar Alto", "Banda Lua");
        Name("Mar Alto (Parte 2)", "Banda Lua", "Mar Alto (Parte 2)", "Banda Lua");
        Name("333", "Banda Lua", "333", "Banda Lua");
        Check("o primeiro de vários artistas também é tentado", SongName.Readings("Lua, Sol & Vento - Mar", "SELO").Any(x => x == new SongName("Mar", "Lua")));
        Check("nome vazio ou só com enfeite não derruba", SongName.Readings("", "").Count == 1 && SongName.Readings("(Official Video)", null).Count >= 1 && SongName.Readings(" - ", " ").Count >= 1 && SongName.Readings("\ud800", "\udc00").Count >= 1);

        var song = new SongName("Mar Alto", "Banda Lua");
        Check("aceita outra gravação, sem acento ou com o artista entre vários", song.Fits("Mar Alto (Ao Vivo em Recife)", "BANDA LUA") && song.Fits("Már alto", "Sol, Banda Lua") && song.Fits("Mar Alto - Remastered 2011", "Banda Lua"));
        Check("recusa outra música do mesmo artista", !song.Fits("Mar Baixo", "Banda Lua") && !song.Fits("Alto", "Banda Lua"));
        Check("recusa a mesma música de outro artista", !song.Fits("Mar Alto", "Trio Vento") && !song.Fits("Mar Alto", "") && !new SongName("Mar Alto", "").Fits("Mar Alto", "Banda Lua"));
        Check("parte 1 não é a parte 2", !new SongName("Rua, Pt. 2", "Lua").Fits("Rua, Pt. 1", "Lua") && new SongName("Rua, Pt. 2", "Lua").Fits("Rua (Parte II)", "Lua"));
        Check("o que está entre parênteses pode ser parte do nome", new SongName("Ilha Distante", "Lua").Fits("Ilha (Distante)", "Lua"));
        Check("nome curto precisa ser igual", !new SongName("Amor", "Lua").Fits("Amar", "Lua") && !new SongName("Rio", "Ana").Fits("Rio", "Anabela Reis"));
        Check("dupla escrita de outro jeito", new SongName("Rio", "Zeca e Tonho").Fits("Rio", "Zeca & Tonho"));

#if !LOJA
        (HttpStatusCode, string) No = (HttpStatusCode.NotFound, "{}"), Empty = (HttpStatusCode.OK, "[]");
        string Mux(double dur, string title = "Mar Alto") => "{\"track\":{\"title\":\"" + title + "\",\"artist\":\"Banda Lua\",\"duration\":" + dur + "},\"meta\":{\"level\":\"word\"},\"lines\":[" +
            "{\"start\":1000,\"end\":2500,\"text\":\"Onda\\nvai\",\"words\":[{\"text\":\"On\",\"start\":1000,\"end\":1200},{\"text\":\"da\\n\",\"start\":1200,\"end\":1500},{\"text\":\"vai\",\"start\":1500,\"end\":2500}]},{\"text\":\"\",\"words\":null},{\"start\":4000,\"text\":\"Volta\"}]}";
        string Lib(double dur, string? synced, string? plain = null) => "{\"trackName\":\"Mar Alto\",\"artistName\":\"Banda Lua\",\"duration\":" + dur + ",\"instrumental\":false,\"plainLyrics\":" + JsonSerializer.Serialize(plain) + ",\"syncedLyrics\":" + JsonSerializer.Serialize(synced) + "}";
        (FoundLyrics? Found, LyricWeb Web) Ask(Func<Uri, (HttpStatusCode, string)> answer, bool more = true, double dur = 200, int times = 1)
        {
            var web = new LyricWeb(answer);
            using var finder = new LyricsFinder(web);
            FoundLyrics? found = null;
            for (int i = 0; i < times; i++) found = finder.Find([song], "", dur, more, default).GetAwaiter().GetResult();
            return (found, web);
        }
        bool IsMux(Uri u) => u.Host == "api.lrcmux.dev";
        bool IsSearch(Uri u) => u.AbsolutePath == "/api/search";

        var (hit, net) = Ask(u => IsMux(u) ? (HttpStatusCode.OK, Mux(201)) : Empty);
        var lines = LyricsService.ParseLrc(hit?.Text ?? "");
        Check("acha no LRCMux com um pedido só", hit is { Kind: "synced", Sure: true, Duration: 201 } && net.Asked.Count == 1, $"{hit?.Kind} {net.Asked.Count}");
        Check("junta as sílabas e guarda o tempo de cada palavra", lines.Count == 3 && lines[0] is { Text: "Onda vai", Time: 1, Words: [{ Text: "Onda", Start: 1, End: 1.5 }, { Text: "vai", Start: 1.5, End: 2.5 }] } && lines[1].Text == "" && lines[2] is { Text: "Volta", Words: null }, hit?.Text);
        (hit, net) = Ask(u => IsMux(u) ? (HttpStatusCode.OK, Mux(201)) : (HttpStatusCode.OK, IsSearch(u) ? "[" + Lib(200, "[00:01.00]Onda") + "]" : Lib(200, "[00:01.00]Onda")), more: false);
        Check("sem o sim da pessoa o LRCMux não recebe nada", hit is { Kind: "synced" } && net.Mux == 0 && net.Lib == 1);
        (hit, net) = Ask(u => IsMux(u) ? No : IsSearch(u) ? (HttpStatusCode.OK, "[" + Lib(200, null, "Onda") + "," + Lib(230, "[00:09.00]Longe") + "," + Lib(203, "[00:01.00]Onda") + "]") : (HttpStatusCode.OK, Lib(200, null, "Onda")));
        Check("a letra com tempo vale mais que o texto achado antes", hit is { Kind: "synced", Duration: 203 }, hit?.ToString());
        (hit, _) = Ask(u => IsMux(u) ? (HttpStatusCode.OK, Mux(260)) : IsSearch(u) ? Empty : No);
        Check("letra de outra gravação aparece sem o tempo", hit is { Kind: "plain", Text: "Onda vai\n\nVolta\n" or "Onda vai\n\nVolta" }, hit?.Text);
        (hit, _) = Ask(u => IsMux(u) ? (HttpStatusCode.OK, Mux(260)) : IsSearch(u) ? (HttpStatusCode.OK, "[" + Lib(204, "[00:01.00]Onda") + "]") : No);
        Check("se o LRCLIB tem a gravação certa, é ela", hit is { Kind: "synced", Duration: 204 });
        (hit, net) = Ask(u => IsMux(u) ? (HttpStatusCode.OK, Mux(200, "Outra Coisa")) : IsSearch(u) ? Empty : (HttpStatusCode.BadRequest, "x"));
        Check("letra de outra música é recusada, e 400 não é queda", hit is { Kind: "none", Sure: true });
        (hit, net) = Ask(u => IsMux(u) ? (HttpStatusCode.OK, Mux(200)) : Empty, dur: 0);
        Check("sem a duração, ela não vai no pedido", hit is { Kind: "synced" } && !net.Asked[0].Query.Contains("duration"));

        Diagnostics.Clear();
        (hit, net) = Ask(u => IsMux(u) ? (HttpStatusCode.ServiceUnavailable, "") : IsSearch(u) ? Empty : No, times: 3);
        Check("LRCMux fora do ar: um pedido só, e o LRCLIB continua", net.Mux == 1 && net.Lib >= 6, $"{net.Mux} {net.Lib}");
        Check("não achar com um serviço fora não vira resposta final", hit is { Kind: "none", Sure: false });
        (hit, net) = Ask(u => (HttpStatusCode.TooManyRequests, ""), times: 2);
        Check("os dois fora: é falha, não \"letra não encontrada\", e ninguém é cobrado de novo", hit == null && net.Asked.Count == 2, $"{net.Asked.Count}");
        (hit, _) = Ask(u => IsMux(u) ? (HttpStatusCode.OK, "<html>") : (HttpStatusCode.OK, "nada de json"));
        Check("resposta estragada não derruba", hit is { Kind: "none" });
        Check("a letra diz se o LRCMux respondeu", Ask(u => IsMux(u) ? (HttpStatusCode.BadGateway, "") : (HttpStatusCode.OK, Lib(200, "[00:01.00]Onda"))).Found is { Kind: "synced", Sure: true, More: false }
            && Ask(u => IsMux(u) ? No : (HttpStatusCode.OK, Lib(200, "[00:01.00]Onda"))).Found is { Kind: "synced", More: true });
        Check("letra guardada sem ele aparece e é melhorada por trás; com ele, basta", LyricsService.Better("synced", false, true) && !LyricsService.Better("synced", true, true) && !LyricsService.Better("synced", false, false) && !LyricsService.Better("none", false, true));
        Diagnostics.Clear();

#endif
        var odd = LyricsService.ParseLrc("[00:05.00]<00:05.00>Onda <00:04.00>vai\n[00:08.00]<00:08.00>Onda <00:09.00>volta<00:09.50>\n[00:20.00][00:30.00]<00:20.00>Refrão");
        Check("tempo de palavra que volta atrás é ignorado, e as marcas somem do texto", odd.Count == 4 && odd[0] is { Text: "Onda vai", Words: null } && odd[1].Words is [{ End: 9 }, { End: 9.5 }] && odd[2] is { Text: "Refrão", Words: null });
        var take = LyricBeat.Build(odd)[1];
        Check("a tela cheia usa o tempo real da palavra", take.Words is [{ Start: 8, End: 9 }, { Start: 9, End: 9.5 }] && take.Start == 8 && take.End == 9.5);
        string many = string.Join(' ', Enumerable.Range(0, 40).Select(i => "pala" + (char)('a' + i % 20)));
        var longer = new LyricLine(10, many) { Words = many.Split(' ').Select((w, i) => new LyricWord(w, 10 + i * .25, 10.25 + i * .25)).ToArray() };
        var halves = LyricBeat.Build([longer], 60);
        Check("linha longa se divide sem perder o tempo das palavras", halves.Count >= 2 && halves.SelectMany(h => h.Words).Select(w => w.Start).SequenceEqual(longer.Words.Select(w => w.Start)) && halves[1].Start == halves[1].Words[0].Start);

        Check("a duração que chega depois do nome refaz a busca",
            LyricsService.Shifted(LyricsState.NotFound, 0, 0, 200) && LyricsService.Shifted(LyricsState.NotFound, 340, 0, 200) && LyricsService.Shifted(LyricsState.Synced, 0, 260, 200));
        Check("sem mudança, ou com a letra já certa, não refaz",
            !LyricsService.Shifted(LyricsState.NotFound, 200, 0, 201) && !LyricsService.Shifted(LyricsState.Synced, 0, 203, 200) && !LyricsService.Shifted(LyricsState.NotFound, 200, 0, 0));
        Check("guardado: vale para a duração certa e tem prazo",
            LyricsService.Fresh("synced", 200, 200, false, 400, 203, true) && !LyricsService.Fresh("synced", 200, 200, true, 1, 240, true)
            && LyricsService.Fresh("none", 0, 200, true, 1, 200, true) && !LyricsService.Fresh("none", 0, 200, true, 4, 200, true) && !LyricsService.Fresh("none", 0, 200, false, 1, 200, true));

        // Vozes que se cruzam: a segunda linha começa antes de a primeira acabar.
        var cross = LyricBeat.Build(LyricsService.ParseLrc("[00:01.00]<00:01.00>Vem <00:02.00>comigo<00:05.00>\n[00:03.00]<00:03.00>Já <00:03.40>vou<00:04.00>"));
        Check("linhas que se cruzam não se atropelam", cross.Count == 2 && cross[0].End == 3 && cross[1].Start == 3 && cross.All(x => x.Words.All(w => w.End >= w.Start && w.Start >= x.Start)));

        var was = new AppSettings { OnlineAsked = true };
        Check("quem só aceitou o LRCLIB não passa a usar o LRCMux", was.LyricsOn && !was.LyricsMoreOn);
        var yes = new AppSettings(); yes.AnswerOnline(true);
        var no = new AppSettings(); no.AnswerOnline(false);
#if !LOJA
        Check("a pergunta nova vale para os dois serviços", yes.LyricsMoreOn && !no.LyricsMoreOn && !no.LyricsMoreEnabled);
#endif
    }
}
