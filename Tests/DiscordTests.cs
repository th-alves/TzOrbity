using System.Buffers.Binary;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace TzOrbity.Tests;

/// <summary>A chamada do Discord: o protocolo e os estados, com um Discord de mentira num canal de nome próprio. Nunca toca no de verdade.</summary>
static partial class Program
{
    /// <summary>Responde como o Discord: recebe os recados, guarda o que foi pedido e manda avisos quando o teste quer.</summary>
    sealed class FakeDiscord : IAsyncDisposable
    {
        public readonly string Name = "tzorbity-teste-" + Guid.NewGuid().ToString("N");
        public readonly List<(int Kind, string Cmd, string Evt, string Body)> Got = new();
        public Func<string, string, JsonElement, string?>? Answer;      // o "data" da resposta; "!4009" = erro; null = o padrão
        public string? Selected;                                         // a sala atual, em JSON
        public volatile bool Mute, Deaf;
        NamedPipeServerStream _pipe;
        readonly SemaphoreSlim _write = new(1, 1);
        readonly CancellationTokenSource _end = new();
        Task _loop;

        public FakeDiscord() { _pipe = New(); _loop = Task.Run(Serve); }
        NamedPipeServerStream New() => new(Name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

        public async Task<Stream?> Open(CancellationToken stop)
        {
            var c = new NamedPipeClientStream(".", Name, PipeDirection.InOut, PipeOptions.Asynchronous);
            await c.ConnectAsync(3000, stop);
            return c;
        }

        public string[] Cmds(string cmd) { lock (Got) return Got.Where(g => g.Cmd == cmd).Select(g => g.Body).ToArray(); }

        async Task Serve()
        {
            while (!_end.IsCancellationRequested)
            {
                try
                {
                    await _pipe.WaitForConnectionAsync(_end.Token);
                    var head = new byte[8];
                    while (true)
                    {
                        await _pipe.ReadExactlyAsync(head, _end.Token);
                        int kind = BinaryPrimitives.ReadInt32LittleEndian(head);
                        var body = new byte[BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(4))];
                        await _pipe.ReadExactlyAsync(body, _end.Token);
                        string text = Encoding.UTF8.GetString(body);
                        using var json = JsonDocument.Parse(text);
                        var root = json.RootElement;
                        string cmd = DiscordCall.Text(root, "cmd"), evt = DiscordCall.Text(root, "evt");
                        lock (Got) Got.Add((kind, cmd, evt, text));
                        if (kind == DiscordWire.Handshake) { await Push("READY", "{\"v\":1}"); continue; }
                        if (kind != DiscordWire.Frame) continue;
                        root.TryGetProperty("args", out var args);
                        string data = Answer?.Invoke(cmd, evt, args) ?? Usual(cmd, args);
                        string nonce = JsonSerializer.Serialize(DiscordCall.Text(root, "nonce"));
                        await Send(DiscordWire.Frame, data.StartsWith('!')
                            ? $"{{\"cmd\":\"{cmd}\",\"evt\":\"ERROR\",\"nonce\":{nonce},\"data\":{{\"code\":{data[1..]},\"message\":\"x\"}}}}"
                            : $"{{\"cmd\":\"{cmd}\",\"evt\":null,\"nonce\":{nonce},\"data\":{data}}}");
                        if (cmd == "SET_VOICE_SETTINGS") await Push("VOICE_SETTINGS_UPDATE", Voice());
                        if (cmd == "SELECT_VOICE_CHANNEL") { Selected = null; await Push("VOICE_CHANNEL_SELECT", "{\"channel_id\":null}"); }
                    }
                }
                catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { }
                try { _pipe.Dispose(); } catch { }
                if (!_end.IsCancellationRequested) _pipe = New();
            }
        }

        string Voice() => $"{{\"mute\":{(Mute ? "true" : "false")},\"deaf\":{(Deaf ? "true" : "false")}}}";
        string Usual(string cmd, JsonElement args)
        {
            if (cmd == "SET_VOICE_SETTINGS") { Mute = DiscordCall.Flag(args, "mute") ?? Mute; Deaf = DiscordCall.Flag(args, "deaf") ?? Deaf; }
            return cmd switch
            {
                "AUTHORIZE" => "{\"code\":\"codigo\"}",
                "AUTHENTICATE" => "{\"user\":{\"id\":\"10001\",\"username\":\"eu\"},\"scopes\":[]}",
                "GET_VOICE_SETTINGS" or "SET_VOICE_SETTINGS" => Voice(),
                "GET_SELECTED_VOICE_CHANNEL" => Selected ?? "null",
                _ => "{}"
            };
        }

        public Task Push(string evt, string data) => Send(DiscordWire.Frame, $"{{\"cmd\":\"DISPATCH\",\"evt\":\"{evt}\",\"nonce\":null,\"data\":{data}}}");
        public async Task Send(int kind, string text)
        {
            var body = Encoding.UTF8.GetBytes(text);
            var frame = new byte[8 + body.Length];
            BinaryPrimitives.WriteInt32LittleEndian(frame, kind); BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4), body.Length);
            body.CopyTo(frame, 8);
            await _write.WaitAsync();
            // Em dois pedaços: um recado pode chegar partido.
            try { await _pipe.WriteAsync(frame.AsMemory(0, 5)); await _pipe.FlushAsync(); await _pipe.WriteAsync(frame.AsMemory(5)); await _pipe.FlushAsync(); }
            finally { _write.Release(); }
        }
        public void Drop() { try { _pipe.Disconnect(); } catch (InvalidOperationException) { } }
        public async ValueTask DisposeAsync() { _end.Cancel(); try { _pipe.Dispose(); } catch { } try { await _loop; } catch { } }
    }

    sealed class FakeAuth(Func<string>? give = null) : IDiscordAuth
    {
        public int Times;
        public string ClientId => "42";
        public IReadOnlyList<string> Scopes { get; } = ["rpc"];
        public Task<string> ExchangeAsync(string code, CancellationToken stop) { Times++; return Task.FromResult(give?.Invoke() ?? "chave-" + code); }
    }

    static string Person(string id, string name, bool mute = false, string extra = "") =>
        $"{{\"nick\":\"{name}\",\"volume\":100,\"mute\":false,\"voice_state\":{{\"mute\":false,\"deaf\":false,\"self_mute\":{(mute ? "true" : "false")},\"self_deaf\":false,\"suppress\":false}},\"user\":{{\"id\":\"{id}\",\"username\":\"u{id}\",\"avatar\":null}}{extra}}}";
    static string Room(string id, string name, params string[] people) => $"{{\"id\":\"{id}\",\"name\":\"{name}\",\"type\":2,\"voice_states\":[{string.Join(',', people)}]}}";

    static bool Until(Func<bool> when, int ms = 5000)
    {
        for (long end = Environment.TickCount64 + ms; Environment.TickCount64 < end; Thread.Sleep(5)) if (when()) return true;
        return when();
    }

    static void DiscordTests()
    {
        Console.WriteLine("discord: chamada");
        DiscordStates();
        DiscordCastTests();
        Task.Run(DiscordTalkAsync).GetAwaiter().GetResult();
        Task.Run(DiscordAuthAsync).GetAwaiter().GetResult();
        DiscordPrivacy();
        DiscordLayoutTests();
        DiscordPageTests();
        DiscordEndToEnd();
        DiscordFaultStates();
        DiscordLeaveTests();
        Task.Run(DiscordFaultsAsync).GetAwaiter().GetResult();
    }

    static void DiscordStates()
    {
        static JsonElement J(string s) => JsonDocument.Parse(s).RootElement.Clone();
        var t = new DateTime(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);
        var call = new DiscordCall();
        call.Iam("10001");
        call.Enter("900", true, t);
        call.Fill(J(Room("900", "Lobby", Person("10001", "Eu"), Person("10002", "Ana", true))));
        var v = call.View(DiscordPhase.Ready);
        Check("a sala chega com nome, gente e quem é a própria pessoa", v is { InCall: true, Room: "Lobby", People.Count: 2 } && v.People[0].Me && !v.People[1].Me);
        Check("quem está mudo vem marcado", v.People[1].Muted && !v.People[0].Muted);
        Check("o tempo conta desde a entrada vista", v.Elapsed(t.AddSeconds(768)) == "12:48" && v.Elapsed(t.AddSeconds(3661)) == "1:01:01");
        Check("falar e parar", call.Take("SPEAKING_START", J("{\"user_id\":\"10002\"}"), t) && call.View(DiscordPhase.Ready).People[1].Speaking
            && !call.Take("SPEAKING_START", J("{\"user_id\":\"10002\"}"), t) && call.Take("SPEAKING_STOP", J("{\"user_id\":\"10002\"}"), t) && !call.View(DiscordPhase.Ready).AnyoneSpeaking);
        Check("fala de outra sala é ignorada", !call.Take("SPEAKING_START", J("{\"user_id\":\"10002\",\"channel_id\":\"901\"}"), t));
        Check("uma foto antiga não muda", v.People.Count == 2 && call.Take("VOICE_STATE_CREATE", J(Person("10003", "Beto")), t) && v.People.Count == 2 && call.View(DiscordPhase.Ready).People.Count == 3);
        call.Take("SPEAKING_START", J("{\"user_id\":\"10003\"}"), t);
        call.Take("VOICE_STATE_UPDATE", J(Person("10003", "Beto B")), t);
        Check("trocar de nome não apaga que a pessoa fala, nem a troca de lugar", call.View(DiscordPhase.Ready).People[2] is { Speaking: true, Name: "Beto B" });
        Check("quem sai some", call.Take("VOICE_STATE_DELETE", J(Person("10002", "Ana")), t) && call.View(DiscordPhase.Ready).People.All(p => p.Id != "10002"));
        call.Take("VOICE_CONNECTION_STATUS", J("{\"state\":\"VOICE_CONNECTED\",\"average_ping\":41.7}"), t);
        Check("sinal bom com demora baixa", call.View(DiscordPhase.Ready) is { Route: VoiceRoute.Ok, Bars: 3 });
        call.Take("VOICE_CONNECTION_STATUS", J("{\"state\":\"VOICE_CONNECTED\",\"average_ping\":300}"), t);
        Check("sinal ruim com demora alta", call.View(DiscordPhase.Ready).Bars == 1);
        call.Take("VOICE_CONNECTION_STATUS", J("{\"state\":\"NO_ROUTE\"}"), t);
        Check("sem rota, sem barras", call.View(DiscordPhase.Ready) is { Route: VoiceRoute.Lost, Bars: 0 });
        call.Take("VOICE_SETTINGS_UPDATE", J("{\"mute\":true}"), t);
        Check("aviso sem o som não mexe no som", call.Mute && !call.Deaf && !call.Take("VOICE_SETTINGS_UPDATE", J("{\"input\":{}}"), t) && call.Mute);
        foreach (string odd in new[] { "null", "[]", "{}", "{\"user\":3}", "{\"user\":{\"id\":7}}", "{\"user_id\":null}" })
            foreach (string evt in new[] { "VOICE_STATE_CREATE", "VOICE_STATE_DELETE", "SPEAKING_START", "VOICE_CONNECTION_STATUS", "OUTRO" })
                call.Take(evt, J(odd), t);
        Check("recado estranho não derruba nem inventa gente", call.View(DiscordPhase.Ready).People.Count == 2);
        call.Enter("950", false, t);
        call.Fill(J("{\"id\":\"950\",\"name\":\"\",\"type\":1,\"voice_states\":[" + Person("10001", "Eu") + "," + Person("10009", "Léo") + "]}"));
        Check("chamada particular sem nome usa quem está nela, e entrar no meio não inventa tempo", call.View(DiscordPhase.Ready) is { Room: "Léo", Since: null } p2 && p2.Elapsed(t) == null);
        call.Fill(J(Room("900", "Velha", Person("10007", "Fantasma"))));
        Check("resposta da sala anterior é descartada", call.View(DiscordPhase.Ready) is { Room: "Léo", People.Count: 2 });
        call.Enter("", true, t);
        Check("fora da chamada", call.View(DiscordPhase.Ready) is { InCall: false, People.Count: 0 });
    }

    static void DiscordCastTests()
    {
        var t = new DateTime(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);
        CallPerson P(string id, bool on, double ago = 0) => new(id, id, "", Speaking: on, SpokeAt: ago < 0 ? default : t.AddSeconds(-ago));
        CallView V(params CallPerson[] p) => CallView.Idle with { Phase = DiscordPhase.Ready, Channel = "1", People = p };
        var cast = new CallCast();
        Check("ninguém falando, ninguém em cena", cast.Look(V(P("a", false, -1), P("b", false, 60)), t) is { People.Count: 0, More: 0, Next: null });
        var one = cast.Look(V(P("a", true), P("b", false, -1)), t);
        Check("um falando", one.People.Single().Id == "a" && one.Next == null);
        var rest = cast.Look(V(P("a", false, .5), P("b", false, -1)), t);
        Check("quem acabou de falar fica mais um instante, com hora de sair", rest.People.Single().Id == "a" && rest.Next == t.AddSeconds(.9));
        cast = new CallCast();
        cast.Look(V(P("b", true)), t);
        Check("quem já estava em cena não troca de lugar", string.Join("", cast.Look(V(P("a", true), P("b", true)), t).People.Select(p => p.Id)) == "ba");
        var three = cast.Look(V(P("a", true), P("b", true), P("c", true)), t);
        Check("três falando: dois à vista e mais um", three.People.Count == 2 && three.More == 1);
        Check("quem fala toma o lugar de quem parou", string.Join("", cast.Look(V(P("a", true), P("b", false, .3), P("c", true)), t).People.Select(p => p.Id)) == "ac");
    }

    static async Task DiscordTalkAsync()
    {
        string dir = Directory.CreateDirectory(TempDir()).FullName;
        await using var fake = new FakeDiscord { Selected = Room("900", "Lobby", Person("10001", "Eu"), Person("10002", "Ana")) };
        var auth = new FakeAuth();
        var vault = new DiscordVault(Path.Combine(dir, DiscordVault.FileName));
        int posts = 0;
        DiscordService New(DiscordVault v) => new(auth, v, fake.Open, _ => Interlocked.Increment(ref posts), _ => TimeSpan.FromMilliseconds(30));
        var s = New(vault);
        Check("sem pedido, nada é aberto", s.View.Phase == DiscordPhase.Off && !s.Linked && fake.Got.Count == 0);
        s.Connect();
        Check("conecta e já mostra a chamada em andamento", Until(() => s.View is { InCall: true, People.Count: 2 }), s.View.Phase.ToString());
        Check("entrar no meio não mostra tempo", s.View.Since == null);
        Check("a ordem é autorizar, trocar o código e entrar com a chave", auth.Times == 1 && fake.Cmds("AUTHENTICATE").Single().Contains("chave-codigo") && s.Linked);
        Check("assina os cinco avisos da sala", fake.Got.Count(g => g.Cmd == "SUBSCRIBE" && DiscordWire.RoomEvents.Contains(g.Evt) && g.Body.Contains("900")) == 5);
        await fake.Push("SPEAKING_START", "{\"channel_id\":\"900\",\"user_id\":\"10002\"}");
        Check("a fala chega à tela", Until(() => s.View.AnyoneSpeaking));
        await fake.Send(DiscordWire.Ping, "{\"x\":1}");
        Check("responde ao sinal de vida com o mesmo conteúdo", Until(() => { lock (fake.Got) return fake.Got.Any(g => g.Kind == DiscordWire.Pong && g.Body == "{\"x\":1}"); }));

        // Troca de sala: um aviso atrasado da sala velha chega antes do fim da troca.
        fake.Selected = Room("901", "Jogo", Person("10001", "Eu"), Person("10005", "Bia"));
        fake.Answer = (cmd, evt, _) => { if (cmd == "UNSUBSCRIBE" && evt == "VOICE_STATE_CREATE") fake.Push("VOICE_STATE_CREATE", Person("10099", "Fantasma")).Wait(); return null; };
        await fake.Push("VOICE_CHANNEL_SELECT", "{\"channel_id\":\"901\",\"guild_id\":\"1\"}");
        Check("troca de sala", Until(() => s.View is { Channel: "901", Room: "Jogo", People.Count: 2 }), $"{s.View.Channel} {s.View.People.Count}");
        Check("aviso atrasado da sala velha não põe gente na nova, e agora o tempo conta", s.View.People.All(p => p.Id != "10099") && s.View.Since != null);
        fake.Answer = null;
        await fake.Push("VOICE_STATE_CREATE", Person("10006", "Caio"));
        Check("depois da troca, quem entra aparece", Until(() => s.View.People.Count == 3));

        // Chamada particular: o Discord não diz a sala atual.
        fake.Selected = null;
        fake.Answer = (cmd, _, _) => cmd == "GET_CHANNEL" ? "{\"id\":\"777\",\"name\":\"\",\"type\":1,\"messages\":[{\"content\":\"segredo\"}],\"voice_states\":[" + Person("10001", "Eu") + "," + Person("10008", "Duda") + "]}" : null;
        await fake.Push("VOICE_CHANNEL_SELECT", "{\"channel_id\":\"777\"}");
        Check("chamada particular pela sala do aviso", Until(() => s.View is { Channel: "777", Room: "Duda", People.Count: 2 }), s.View.Room);
        fake.Answer = null;

        // Microfone.
        s.ToggleMute();
        Check("silenciar manda só o microfone", Until(() => s.View.Mute && vault.MutedHere) && fake.Cmds("SET_VOICE_SETTINGS")[^1] is var m && m.Contains("\"mute\":true") && !m.Contains("deaf"));
        Check("silenciado pela ilha numa chamada: fechar pede aviso", s.MuteDependsOnUs);
        s.ToggleMute();
        Check("abrir de novo solta a marca", Until(() => !s.View.Mute && !vault.MutedHere) && !s.MuteDependsOnUs);
        s.ToggleDeaf();
        Check("desligar o som também cala o microfone", Until(() => s.View.Deaf && vault.MutedHere) && s.View.MicOff);
        s.ToggleMute();
        Check("abrir o microfone com o som desligado religa os dois", Until(() => !s.View.MicOff) && fake.Cmds("SET_VOICE_SETTINGS")[^1].Contains("\"deaf\":false"));
        s.SetVolume("10008", 999);
        Check("volume de um participante tem teto", Until(() => fake.Cmds("SET_USER_VOICE_SETTINGS").Length == 1) && fake.Cmds("SET_USER_VOICE_SETTINGS")[0].Contains("\"volume\":200"));

        // Queda com o microfone silenciado por aqui.
        s.ToggleMute();
        Until(() => vault.MutedHere);
        fake.Mute = false;                     // o Discord devolve o que era
        fake.Selected = Room("777", "", Person("10001", "Eu"), Person("10008", "Duda"));
        int before = posts, exchanged = auth.Times;
        fake.Drop();
        Check("a ligação cai e volta sozinha, sem pedir autorização", Until(() => fake.Cmds("AUTHENTICATE").Length == 2 && s.View.InCall) && auth.Times == exchanged && fake.Cmds("AUTHORIZE").Length == 1, s.View.Phase.ToString());
        Check("a queda com o microfone silenciado é lembrada e avisada uma vez", Until(() => !vault.MutedHere) && posts > before);
        Check("depois da queda não se sabe o tempo", s.View.Since == null);

        s.Leave();
        Check("sair manda a sala vazia por escrito", Until(() => s.View is { Phase: DiscordPhase.Ready, InCall: false }) && fake.Cmds("SELECT_VOICE_CHANNEL").Single().Contains("\"channel_id\":null"));

        // Outra abertura da ilha usa a chave guardada.
        await s.ShutdownAsync();
        var again = New(new DiscordVault(Path.Combine(dir, DiscordVault.FileName)));
        Check("a chave guardada vale na próxima abertura", again.Linked);
        fake.Answer = (cmd, _, _) => cmd == "AUTHENTICATE" ? "!4009" : null;
        again.Connect();
        Check("permissão vencida pede para conectar de novo e é apagada", Until(() => again.View.Phase == DiscordPhase.Expired) && !again.Linked && fake.Cmds("AUTHORIZE").Length == 1);
        fake.Answer = (cmd, _, _) => cmd == "AUTHORIZE" ? "!5000" : null;
        again.Connect();
        Check("a pessoa disse não: para, sem insistir", Until(() => again.View.Phase == DiscordPhase.Refused) && !again.Linked);
        int asks = fake.Cmds("AUTHORIZE").Length;
        await Task.Delay(200);
        Check("nenhum pedido novo aparece sozinho", fake.Cmds("AUTHORIZE").Length == asks);
        fake.Answer = null;
        again.Connect();
        Until(() => again.Linked && again.View.Phase == DiscordPhase.Ready);
        again.Disconnect();
        Check("desconectar apaga a permissão e o arquivo", !again.Linked && again.View.Phase == DiscordPhase.Off && !File.Exists(Path.Combine(dir, DiscordVault.FileName)) && !File.Exists(Path.Combine(dir, DiscordVault.FileName + ".bak")));
        await again.ShutdownAsync();

        // Discord fechado, trancado e um método que parou.
        DiscordService With(Func<CancellationToken, Task<Stream?>> open, IDiscordAuth? a = null) => new(a ?? auth, new DiscordVault(Path.Combine(dir, Guid.NewGuid() + ".bin")), open, _ => { }, _ => TimeSpan.FromMilliseconds(20));
        var closed = With(_ => Task.FromResult<Stream?>(null)); closed.Connect();
        Check("Discord fechado", Until(() => closed.View.Phase == DiscordPhase.Closed));
        var blocked = With(_ => throw new UnauthorizedAccessException()); blocked.Connect();
        Check("canal trancado tem recado próprio", Until(() => blocked.View.Phase == DiscordPhase.Blocked));
        var broken = With(fake.Open, new FakeAuth(() => throw new DiscordAuthException("x"))); broken.Connect();
        Check("método que parou não guarda nada", Until(() => broken.View.Phase == DiscordPhase.Broken) && !broken.Linked);

        // Com permissão guardada, tenta de novo quando o Discord abre.
        string kept = Path.Combine(dir, "volta.bin");
        new DiscordVault(kept).Save("chave");
        int tries = 0;
        var back = new DiscordService(auth, new DiscordVault(kept), t => Interlocked.Increment(ref tries) < 4 ? Task.FromResult<Stream?>(null) : fake.Open(t), _ => { }, _ => TimeSpan.FromMilliseconds(20));
        back.Connect();
        Check("liga sozinha quando o Discord abre", Until(() => back.View.Phase == DiscordPhase.Ready) && tries == 4);
        await back.ShutdownAsync();
        Check("a espera cresce e tem teto", DiscordService.Backoff(1).TotalSeconds == 2 && DiscordService.Backoff(3).TotalSeconds == 8 && DiscordService.Backoff(50).TotalSeconds == 60);
        foreach (var x in new[] { closed, blocked, broken }) await x.ShutdownAsync();
    }

    sealed class Reply(HttpStatusCode code, string body) : HttpMessageHandler
    {
        public string Sent = "", To = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken stop)
        {
            Sent = await r.Content!.ReadAsStringAsync(stop); To = r.RequestUri!.ToString();
            return new HttpResponseMessage(code) { Content = new StringContent(body) };
        }
    }

    static async Task DiscordAuthAsync()
    {
        var ok = new Reply(HttpStatusCode.OK, "{\"access_token\":\"abc\"}");
        string token = await new StreamKitAuth(ok).ExchangeAsync("c1", default);
        Check("StreamKit: troca o código pela chave", token == "abc" && ok.To == "https://streamkit.discord.com/overlay/token" && ok.Sent == "{\"code\":\"c1\"}");
        foreach (var (code, body) in new[] { (HttpStatusCode.Forbidden, "segredo"), (HttpStatusCode.OK, "<html>segredo"), (HttpStatusCode.OK, "{}"), (HttpStatusCode.Redirect, "") })
        {
            string? said = null;
            try { await new StreamKitAuth(new Reply(code, body)).ExchangeAsync("c1", default); } catch (DiscordAuthException e) { said = e.Message; }
            Check($"StreamKit: resposta {(int)code} inesperada vira erro sem repetir o conteúdo", said != null && !said.Contains("segredo") && !said.Contains("c1"));
        }
    }

    static void DiscordLayoutTests()
    {
        const double wide = 620, high = 150;
        var fit = Enumerable.Range(1, 25).Select(n => (N: n, L: CallLayout.For(n, wide, high))).ToArray();
        Check("quanto mais gente, menor a foto", fit.Zip(fit.Skip(1)).All(p => p.Second.L.Face <= p.First.L.Face + .01) && fit[1].L.Face > fit[3].L.Face && fit[4].L.Face > fit[5].L.Face);
        Check("até oito cabem sem correr", fit.Where(f => f.N <= 8).All(f => !f.L.Glide && f.L.Slot * f.N <= wide + .01));
        Check("nove ou mais correm para os lados quando não cabem", fit.Where(f => f.N >= 9).All(f => f.L.Glide) && !CallLayout.For(9, 1200, high).Glide);
        Check("o anel não invade o vizinho nem a borda de cima", new[] { (460.0, 120.0), (620, 150), (900, 330), (300, 80) }.All(s => Enumerable.Range(1, 12).All(n =>
            CallLayout.For(n, s.Item1, s.Item2) is var l && l.Face * 1.34 <= l.Slot + .6 && l.Face * CallArt.Reach + CallLayout.NameHigh <= s.Item2 + .6)));
        Check("ilha mais alta, fotos maiores", CallLayout.For(4, 900, 330).Face > CallLayout.For(4, 900, 150).Face);

        Check("a chamada cede a pílula à música e ao timer", IslandWindow.PickLive(false, true, false, true) == IslandWindow.Live.Media && IslandWindow.PickLive(false, false, true, true) == IslandWindow.Live.Timer
            && IslandWindow.PickLive(false, true, true, true) == IslandWindow.Live.Both);
        Check("e fica na frente do compromisso", IslandWindow.PickLive(true, false, false, true) == IslandWindow.Live.Call && IslandWindow.PickLive(false, false, false) == IslandWindow.Live.None);

        string seats = "";
        static (bool, bool)? Spot(bool? slot, bool l = true, bool r = true, bool outer = true) => IslandWindow.CallSpot(slot, (left, far) => far ? outer : left ? l : r);
        Check("a chamada fica à esquerda, com ou sem vizinha", Spot(null) == (true, false) && Spot(false) == (true, false));
        Check("sem espaço à esquerda, vai para o outro lado", Spot(null, l: false) == (false, false) && Spot(true) == (false, false));
        Check("com ele tomado, fica por fora da vizinha", Spot(false, l: false) == (false, true) && Spot(true, r: false) == (true, true));
        Check("sem lugar nenhum, não aparece", Spot(false, l: false, outer: false) == null && Spot(null, l: false, r: false) == null);
        foreach (bool floating in new[] { true, false })
            foreach (double h in new[] { 20d, 28, 36, 44, 56 })
                foreach (double dpi in new[] { 1, 1.25, 1.5, 2 })
                {
                    var (size, rest) = IslandWindow.MiniFit(h, floating);
                    var pill = new Rect(800, floating ? 10 * dpi : 0, 250 * dpi, h * dpi);
                    var room = MiniDrop.Room(size, rest);
                    Point l = IslandWindow.MiniPlace(pill, dpi, floating, h, true), r = IslandWindow.MiniPlace(pill, dpi, floating, h, false);
                    // A cápsula dentro da janela: Pad em cima; à direita da pílula, começa em size/2 + rest.
                    double gapL = pill.Left - (l.X + (room.Width - size / 2 - rest) * dpi), gapR = r.X + (size / 2 + rest) * dpi - pill.Right, top = l.Y + MiniDrop.Pad * dpi - pill.Top;
                    double want = (rest - (floating ? 0 : TzOrbity.HitRegion.Ear(h))) * dpi;
                    if (Math.Abs(gapL - want) > .01 || Math.Abs(gapR - want) > .01 || l.Y != r.Y || Math.Abs(top - (floating ? 0 : 2 * dpi)) > .01) seats += $" {h}/{dpi}/{floating}: {gapL:0.0} {gapR:0.0} {top:0.0}";
                }
        Check("vãos iguais dos dois lados e topos alinhados, em toda altura e escala", seats == "", seats);
        _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
        if (Application.Current == null) _ = new Application();
        // O tempo de chamada não pode mexer na largura a cada segundo: era o que mantinha a ilha a 60 quadros a chamada inteira.
        {
            var widths = new HashSet<double>(); var actor = new CallActor();
            for (int i = 0; i < 60; i++) { actor.Set(CallView.Idle, [], 0, $"12:{i:00}", false); widths.Add(actor.IdleWide(1.25)); }
            Check("o relógio da chamada anda sem mudar a largura da pílula", widths.Count == 1, widths.Count.ToString());
            Check("e a largura reservada cabe em qualquer número", Enumerable.Range(0, 10).All(d => CallArt.Write(CallArt.Steady("0:00"), 12, Brushes.White, 1).Width >= CallArt.Write($"{d}:{d}{d}", 12, Brushes.White, 1).Width - .01));
            Check("um mesmo texto é medido uma vez só", ReferenceEquals(CallArt.Write("Nina", 12, Brushes.White, 1), CallArt.Write("Nina", 12, Brushes.White, 1)));
        }
        var talk = new DiscordDot(); talk.Fit(33, 10, true);
        double Wide(CallView v, string idle = "00:57") { var (cast, more, _) = new CallCast().Look(v, DateTime.UtcNow); talk.Shot(v, cast, more, idle, .6, 1); return talk.Wide; }
        double calm = Wide(TileView(4)), busy = Wide(TileView(4, 2));
        Check("alguém falando não muda a largura da cápsula", calm == busy, $"{calm} x {busy}");
        Check("o tempo com horas e o aviso sem conexão cabem", Wide(TileView(4), "1:02:33") <= MiniDrop.Widest(33) && Wide(TileView(4), "Sem conexão") <= MiniDrop.Widest(33));
        Check("sem espaço, sobram o símbolo e o microfone", talk.Squeeze(70) && talk.Tight && talk.MicZone.Left > talk.Body.Left + 20 && talk.MicZone.Right <= talk.Body.Right + .01);

        var ring = new VoiceRing();
        for (int i = 0; i < 40; i++) ring.Step(1 / 30.0, true, .9);
        double loud = ring.Level;
        for (int i = 0; i < 40; i++) ring.Step(1 / 30.0, true, .1);
        Check("o anel sobe e desce com a força da voz", loud > .8 && ring.Level < .15 && ring.Energy > .95);
        int frames = 0;
        while (ring.Step(1 / 30.0, false, null) && frames < 200) frames++;
        Check("parou de falar: some aos poucos e para de pedir quadros", frames is > 10 and < 60 && ring.Energy == 0);
        for (int i = 0; i < 90; i++) ring.Step(1 / 30.0, true, null);
        Check("sem medidor, o tamanho é fixo", Math.Abs(ring.Level - VoiceRing.Flat) < .01);
        var now = new DateTime(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);
        Check("entrou no meio: não inventa duração", IslandWindow.CallIdle(CallView.Idle, now) == "Em chamada" && IslandWindow.CallIdle(CallView.Idle with { Since = now.AddSeconds(-65) }, now) == "01:05");
        Check("todo estado sem chamada diz o que fazer", Enum.GetValues<DiscordPhase>().All(p => DiscordPage.Say(p, false) is { Title.Length: > 0, Text.Length: > 0 } t && (t.Main.Do != null || t.Second.Do != null)));
        Check("vencida pede para conectar de novo", DiscordPage.Say(DiscordPhase.Expired, false).Main.Text == "Conectar de novo");
    }

    static CallView TileView(int n, int speaking = -1, bool mute = false) => new(DiscordPhase.Ready, "900", "Lobby", null, VoiceRoute.Ok, 30,
        Enumerable.Range(0, n).Select(i => new CallPerson("2000" + i, "Pessoa " + i, "", i == 0, i == 0 && mute, Speaking: i == speaking)).ToArray(), mute, false);

    static void DiscordPageTests()
    {
        var app = Application.Current ?? new Application();
        var previous = (app.ShutdownMode, Settings.Ephemeral, Settings.Current.Animations, Settings.Current.IsOn("discord"));
        IslandWindow? win = null;
        try
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Settings.Ephemeral = true;
            Settings.Current.Animations = false;
            Settings.Current.Modules["discord"] = true;
            Svc.Discord.Fixture(CallView.Idle);
            win = new IslandWindow { RenderOnly = true, Left = -30000, Top = -30000, ShowActivated = false };
            win.Show();
            win.OpenPage("discord");
            var page = (DiscordPage)win.LivePage!;
            Check("abrir a seção não conecta sozinho", Svc.Discord.View.Phase == DiscordPhase.Off && !page.ShowsCall && page.StateText.Contains("StreamKit"));
            foreach (int n in new[] { 1, 2, 4, 7, 10 })
            {
                Svc.Discord.Fixture(TileView(n)); win.UpdateLayout();
                Check($"{n} na chamada: todos na tela", page.ShowsCall && page.Tiles.Count == n && (n >= 9) == (page.Belt.ScrollableWidth > 1), $"{page.Tiles.Count} {page.Belt.ScrollableWidth:0}");
            }
            var keep = page.Tiles[3];
            Svc.Discord.Fixture(TileView(10, 3) with { People = TileView(10, 3).People.Skip(1).ToArray() }); win.UpdateLayout();
            Check("sai um, os outros continuam os mesmos", page.Tiles.Count == 9 && page.Tiles[2] == keep && keep.Speaking);
            Check("com nome para leitores de tela", System.Windows.Automation.AutomationProperties.GetName(keep) == "Pessoa 3, falando" && keep.Focusable);
            Svc.Discord.Fixture(TileView(3, mute: true));
            Check("mudo: o botão oferece abrir", System.Windows.Automation.AutomationProperties.GetName(page.Mic) == "Abrir o microfone");
            Svc.Discord.Fixture(TileView(3));
            Check("aberto: o botão oferece silenciar", page.Mic.ToolTip is "Silenciar o microfone");
            Svc.Discord.Fixture(CallView.Idle with { Phase = DiscordPhase.Expired });
            Check("a autorização venceu no meio: a seção explica", !page.ShowsCall && page.StateText.Contains("venceu"));
        }
        finally
        {
            win?.Close();
            Svc.Discord.Fixture(CallView.Idle);
            (app.ShutdownMode, Settings.Ephemeral, Settings.Current.Animations) = (previous.ShutdownMode, previous.Ephemeral, previous.Animations);
            Settings.Current.Modules["discord"] = previous.Item4;
        }
    }

    /// <summary>Do canal até a tela, pelo caminho de verdade: o Discord de mentira fala e a página responde.</summary>
    static void DiscordEndToEnd()
    {
        static bool Pump(Func<bool> done, int ms = 6000)
        {
            for (long end = Environment.TickCount64 + ms; Environment.TickCount64 < end && !done();)
            {
                var frame = new System.Windows.Threading.DispatcherFrame();
                System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeAsync(() => frame.Continue = false, System.Windows.Threading.DispatcherPriority.Background);
                System.Windows.Threading.Dispatcher.PushFrame(frame);
                Thread.Sleep(5);
            }
            return done();
        }
        var app = Application.Current ?? new Application();
        var previous = (app.ShutdownMode, Settings.Ephemeral, Settings.Current.Animations, Settings.Current.IsOn("discord"));
        var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        var fake = new FakeDiscord { Selected = Room("900", "Lobby", Person("10001", "Eu"), Person("10002", "Ana")) };
        var vault = new DiscordVault(Path.Combine(Directory.CreateDirectory(TempDir()).FullName, DiscordVault.FileName));
        DiscordService? link = null; IslandWindow? win = null; int foreign = 0;
        try
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Settings.Ephemeral = true; Settings.Current.Animations = false; Settings.Current.Modules["discord"] = true;
            Svc.DiscordStandIn = link = new DiscordService(new FakeAuth(), vault, fake.Open, a => ui.InvokeAsync(a), _ => TimeSpan.FromMilliseconds(40));
            link.Changed += () => { if (!ui.CheckAccess()) foreign++; };
            win = new IslandWindow { RenderOnly = true, Left = -30000, Top = -30000, ShowActivated = false };
            win.Show(); win.OpenPage("discord");
            var page = (DiscordPage)win.LivePage!;
            Pump(() => false, 150);
            Check("tela: aberta, ainda não falou com o Discord", fake.Cmds("AUTHORIZE").Length == 0 && !page.ShowsCall);
            link.Connect();
            Check("tela: conectou e a sala apareceu", Pump(() => page.ShowsCall && page.Tiles.Count == 2), link.View.Phase + " " + page.StateText);
            fake.Push("SPEAKING_START", "{\"user_id\":\"10002\"}").Wait();
            Check("tela: a fala acende o anel certo", Pump(() => page.Tiles.Any(t => t.Who.Name == "Ana" && t.Speaking)) && !page.Tiles.Any(t => t.Who.Me && t.Speaking));
            page.Mic.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Check("tela: o clique no microfone chega ao Discord e volta", Pump(() => System.Windows.Automation.AutomationProperties.GetName(page.Mic) == "Abrir o microfone")
                && fake.Mute && fake.Cmds("SET_VOICE_SETTINGS") is [var sent] && sent.Contains("\"mute\":true"));
            Check("tela: a ilha sabe que o mudo depende dela", Pump(() => link.MuteDependsOnUs));
            fake.Drop();
            Check("tela: a conexão caiu e voltou sozinha", Pump(() => fake.Cmds("AUTHENTICATE").Length >= 2 && page.ShowsCall && page.Tiles.Count == 2), link.View.Phase.ToString());
            page.Hang.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Check("falha: ao sair, ninguém continua se mexendo por trás", Pump(() => !page.ShowsCall) && page.Tiles.Count == 0);
            Check("tela: sair da chamada", Pump(() => !page.ShowsCall && page.StateText.Contains("Nenhuma chamada")) && fake.Cmds("SELECT_VOICE_CHANNEL").Length == 1);
            Check("tela: tudo chega na linha da interface", foreign == 0);
        }
        finally
        {
            win?.Close(); link?.Stop(); Svc.DiscordStandIn = null;
            Task.Run(async () => await fake.DisposeAsync()).Wait(3000);
            (app.ShutdownMode, Settings.Ephemeral, Settings.Current.Animations) = (previous.ShutdownMode, previous.Ephemeral, previous.Animations);
            Settings.Current.Modules["discord"] = previous.Item4;
        }
    }

    // ---------------- Falhas achadas na revisão de 31/12/2026: cada uma tem o seu teste ----------------

    static void DiscordFaultStates()
    {
        static JsonElement J(string s) => JsonDocument.Parse(s).RootElement.Clone();
        var t = new DateTime(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);
        DiscordCall New()
        {
            var c = new DiscordCall();
            c.Iam("10001"); c.Enter("900", true, t); c.Fill(J(Room("900", "Lobby", Person("10001", "Eu"), Person("10002", "Ana"))));
            foreach (string id in new[] { "10001", "10002" }) c.Take("SPEAKING_START", J($"{{\"user_id\":\"{id}\"}}"), t);
            return c;
        }
        bool Talks(DiscordCall c, string id) => c.View(DiscordPhase.Ready).People.Any(p => p.Id == id && p.Speaking);
        var call = New();
        call.Take("VOICE_STATE_UPDATE", J(Person("10002", "Ana", true)), t);
        Check("falha: quem ficou mudo no meio da fala não fica preso falando", !Talks(call, "10002") && Talks(call, "10001"));
        call = New();
        call.Take("VOICE_SETTINGS_UPDATE", J("{\"mute\":true}"), t);
        Check("falha: silenciar a si mesmo no meio da fala apaga o próprio anel", !Talks(call, "10001") && Talks(call, "10002"));
        call = New();
        call.Take("VOICE_CONNECTION_STATUS", J("{\"state\":\"DISCONNECTED\"}"), t);
        Check("falha: a voz caiu, ninguém fica preso falando", !call.View(DiscordPhase.Ready).AnyoneSpeaking);
        call.Enter("", true, t);
        call.Take("VOICE_CONNECTION_STATUS", J("{\"state\":\"DISCONNECTED\"}"), t);
        call.Enter("901", true, t);
        Check("falha: a sala nova não herda o \"sem conexão\" da saída anterior", call.View(DiscordPhase.Ready).Route == VoiceRoute.Unknown);
        call = New();
        call.Take("VOICE_STATE_DELETE", J("{\"user\":{\"id\":\"10002\"}}"), t);
        Check("sair da sala enquanto fala tira a pessoa de cena", !Talks(call, "10002") && new CallCast().Look(call.View(DiscordPhase.Ready), t).People.All(p => p.Id != "10002"));
        call.Take("VOICE_STATE_CREATE", J(Person("10007", "😀🎮 ")), t);
        Check("nome só com emoji não quebra", call.View(DiscordPhase.Ready).People.Any(p => p.Id == "10007") && CallArt.Letter("😀🎮") == "?" && CallActor.Names([new("1", "😀 Bia", ""), new("2", "Caio", "")], 1) == "😀 e Caio +1");
    }

    /// <summary>Um canal que aceita o aperto de mão e depois trava: nem lê nem responde.</summary>
    sealed class StuckStream : Stream
    {
        readonly byte[] _hello; int _at, _writes;
        public StuckStream()
        {
            byte[] body = Encoding.UTF8.GetBytes("{\"cmd\":\"DISPATCH\",\"evt\":\"READY\",\"nonce\":null,\"data\":{}}");
            _hello = new byte[8 + body.Length];
            BinaryPrimitives.WriteInt32LittleEndian(_hello, 1); BinaryPrimitives.WriteInt32LittleEndian(_hello.AsSpan(4), body.Length); body.CopyTo(_hello, 8);
        }
        public override async ValueTask<int> ReadAsync(Memory<byte> into, CancellationToken stop = default)
        {
            if (_at >= _hello.Length) { await Task.Delay(-1, stop); return 0; }
            int n = Math.Min(into.Length, _hello.Length - _at);
            _hello.AsMemory(_at, n).CopyTo(into); _at += n;
            return n;
        }
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken stop = default) { if (_writes++ > 0) await Task.Delay(-1, stop); }
        public override Task FlushAsync(CancellationToken stop) => Task.CompletedTask;
        public override bool CanRead => true; public override bool CanWrite => true; public override bool CanSeek => false;
        public override long Length => 0; public override long Position { get => 0; set { } }
        public override void Flush() { }
        public override int Read(byte[] b, int o, int c) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
        public override long Seek(long o, SeekOrigin s) => 0; public override void SetLength(long v) { }
    }

    static async Task DiscordFaultsAsync()
    {
        string dir = Directory.CreateDirectory(TempDir()).FullName;
        await using (var wire = new DiscordWire(new StuckStream()))
        {
            await wire.OpenAsync("42", default);
            var ask = wire.AskAsync("X", null, default, within: TimeSpan.FromMilliseconds(150));
            bool ended = await Task.WhenAny(ask, Task.Delay(2000)) == ask;
            Check("falha: Discord travado não segura o pedido para sempre", ended && ask.Exception?.InnerException is TimeoutException);
        }

        await using var fake = new FakeDiscord { Selected = Room("900", "Lobby", Person("10001", "Eu")) };
        var vault = new DiscordVault(Path.Combine(dir, "a.bin"));
        int opens = 0;
        var s = new DiscordService(new FakeAuth(), vault, t => { Interlocked.Increment(ref opens); return fake.Open(t); }, _ => { }, _ => TimeSpan.FromMilliseconds(20));
        s.Connect();
        Until(() => s.View.InCall);

        // Dois saltos de sala seguidos, com o microfone mudando no meio: vale o último aviso, não o primeiro.
        int hop = 0;
        fake.Answer = (cmd, evt, _) =>
        {
            if (cmd != "UNSUBSCRIBE" || evt != "SPEAKING_STOP") return null;
            if (++hop == 1)
            {
                fake.Selected = Room("902", "Dois", Person("10001", "Eu"));
                fake.Push("VOICE_CHANNEL_SELECT", "{\"channel_id\":\"902\"}").Wait(); fake.Push("VOICE_SETTINGS_UPDATE", "{\"mute\":true}").Wait();
            }
            else if (hop == 2) fake.Push("VOICE_SETTINGS_UPDATE", "{\"mute\":false}").Wait();
            return null;
        };
        await fake.Push("VOICE_CHANNEL_SELECT", "{\"channel_id\":\"901\"}");
        Until(() => s.View.Channel == "902");
        await Task.Delay(150);
        Check("falha: trocando de sala depressa, vale o último estado do microfone", s.View is { Channel: "902", Mute: false }, $"{s.View.Channel} {s.View.Mute}");

        // Um aviso que não deu para largar não pode manter os outros da sala velha.
        lock (fake.Got) fake.Got.Clear();
        fake.Selected = Room("903", "Tres", Person("10001", "Eu"));
        fake.Answer = (cmd, evt, _) => cmd == "UNSUBSCRIBE" && evt == "VOICE_STATE_CREATE" ? "!4000" : null;
        await fake.Push("VOICE_CHANNEL_SELECT", "{\"channel_id\":\"903\"}");
        Until(() => s.View.Channel == "903");
        Check("falha: um erro ao largar a sala velha não deixa os outros avisos ligados", fake.Cmds("UNSUBSCRIBE").Length == 5, fake.Cmds("UNSUBSCRIBE").Length.ToString());
        fake.Answer = null;

        // Silenciou pela ilha, saiu da chamada e abriu o microfone no Discord: a marca não pode sobrar.
        s.SetMute(true); Until(() => vault.MutedHere);
        s.Leave(); Until(() => !s.View.InCall);
        await fake.Push("VOICE_SETTINGS_UPDATE", "{\"mute\":false}");
        Check("falha: reaberto fora da chamada, a ilha esquece que silenciou", Until(() => !vault.MutedHere, 1500));

        // O comando recusado não pode mudar a tela.
        fake.Selected = Room("903", "Tres", Person("10001", "Eu"));
        await fake.Push("VOICE_CHANNEL_SELECT", "{\"channel_id\":\"903\"}"); Until(() => s.View.InCall);
        fake.Answer = (cmd, _, _) => cmd == "SET_VOICE_SETTINGS" ? "!4000" : null; fake.Mute = false;
        await s.SendAsync("SET_VOICE_SETTINGS", new { mute = true });
        Check("silenciar recusado pelo Discord não aparece como silenciado", !s.View.MicOff && !vault.MutedHere);
        fake.Answer = null;
        // Dois cliques antes de o Discord responder: o segundo desfaz o primeiro, em vez de repeti-lo.
        fake.Answer = (cmd, _, _) => { if (cmd == "SET_VOICE_SETTINGS") Thread.Sleep(120); return null; };
        foreach (var (name, click) in new (string, Action)[] { ("mute", s.ToggleMute), ("deaf", s.ToggleDeaf) })
        {
            int sent = fake.Cmds("SET_VOICE_SETTINGS").Length;
            click(); click();
            Until(() => fake.Cmds("SET_VOICE_SETTINGS").Length == sent + 2);
            var two = fake.Cmds("SET_VOICE_SETTINGS").Skip(sent).Select(x => x.Contains($"\"{name}\":true")).ToArray();
            Check($"falha: dois cliques seguidos se desfazem ({name})", two.Length == 2 && two.Count(x => x) == 1, string.Join(",", two));
            await Task.Delay(300);
        }
        Check("e depois deles a tela mostra o que vale", !s.View.MicOff && !vault.MutedHere, $"{s.View.Mute} {s.View.Deaf} {vault.MutedHere}");
        fake.Answer = null;

        // Uma sala que recusa os avisos ainda mostra quem está nela.
        fake.Selected = Room("904", "Fechada", Person("10001", "Eu"), Person("10002", "Ana"));
        fake.Answer = (cmd, _, _) => cmd == "SUBSCRIBE" ? "!4000" : null;
        int logins = fake.Cmds("AUTHENTICATE").Length;
        await fake.Push("VOICE_CHANNEL_SELECT", "{\"channel_id\":\"904\"}");
        Check("falha: sala que recusa os avisos não derruba a ligação", Until(() => s.View is { Channel: "904", People.Count: 2 }, 1500) && fake.Cmds("AUTHENTICATE").Length == logins);
        fake.Answer = null;
        await s.ShutdownAsync();

        // O Discord passou a recusar o StreamKit, com a conta já ligada.
        fake.Answer = (cmd, _, _) => cmd == "AUTHENTICATE" ? "!4000" : null;
        var barred = new DiscordService(new FakeAuth(), vault, fake.Open, _ => { }, _ => TimeSpan.FromSeconds(30));
        barred.Connect();
        Check("falha: recusa do Discord aparece na tela em vez de \"ligando\" sem fim", Until(() => barred.View.Phase == DiscordPhase.Broken, 1500) && barred.Linked, barred.View.Phase.ToString());
        await barred.ShutdownAsync();
        fake.Answer = null;

        // Desconectar no mesmo instante em que a marca do microfone é gravada.
        var wiped = new DiscordVault(Path.Combine(dir, "c.bin"));
        wiped.Save("chave"); wiped.Mark(true); wiped.Clear(); wiped.Mark(true); wiped.Mark(false);
        Check("falha: a marca do microfone não recria a chave apagada nem deixa arquivo", wiped.Token == "" && !File.Exists(Path.Combine(dir, "c.bin")));

        // "Cancelar" com a conta ligada: mexer num ajuste qualquer não pode retomar sozinho.
        bool ephemeral = Settings.Ephemeral; Settings.Ephemeral = true;
        var idle = new DiscordService(new FakeAuth(), vault, t => { Interlocked.Increment(ref opens); return Task.FromResult<Stream?>(null); }, _ => { }, _ => TimeSpan.FromSeconds(30));
        idle.Start(); Until(() => idle.View.Phase == DiscordPhase.Closed);
        idle.Cancel();
        int seen = opens;
        Settings.Apply();
        await Task.Delay(200);
        Check("falha: cancelar vale até a pessoa pedir de novo", opens == seen && idle.View.Phase == DiscordPhase.Off);
        idle.Connect();
        Check("e pedir de novo funciona", Until(() => opens > seen));
        await idle.ShutdownAsync();
        Settings.Ephemeral = ephemeral;
    }

    /// <summary>O aviso de fechar: só aparece mudo pela ilha e em chamada, Esc volta, e não promete nada sobre o microfone.</summary>
    static void DiscordLeaveTests()
    {
        Check("aviso: em chamada sem ter silenciado por aqui, fecha sem perguntar", IslandWindow.MayLeave());
        bool? Answer(Action<LeaveCallDialog> act)
        {
            bool shown = false;
            Application.Current!.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () =>
            {
                var w = Application.Current.Windows.OfType<LeaveCallDialog>().Single(x => x.IsVisible);
                shown = true;
                Check("aviso: um segundo pedido não abre outro", !LeaveCallDialog.Ask() && Application.Current.Windows.OfType<LeaveCallDialog>().Count() == 1);
                act(w);
                if (w.IsVisible) w.Close();
            });
            bool said = LeaveCallDialog.Ask();
            return shown ? said : null;
        }
        void Click(System.Windows.Controls.Button b) => b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        var shutdown = Application.Current!.ShutdownMode;
        Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        Check("aviso: \"Fechar ilha\" fecha", Answer(w => Click(w.Leave)) == true);
        Check("aviso: \"Voltar\" volta", Answer(w => Click(w.Back)) == false);
        Check("aviso: Esc volta", Answer(w => w.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, System.Windows.PresentationSource.FromVisual(w)!, 0, System.Windows.Input.Key.Escape) { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent })) == false);
        Application.Current.ShutdownMode = shutdown;
        Check("aviso: não diz que o microfone vai reabrir", !(LeaveCallDialog.Head + LeaveCallDialog.Text).Contains("abrir"));
    }

    static void DiscordPrivacy()
    {
        string dir = Directory.CreateDirectory(TempDir()).FullName, file = Path.Combine(dir, DiscordVault.FileName);
        var v = new DiscordVault(file);
        v.Save("chave-bem-secreta");
        Check("a chave não fica legível no disco", !Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains("secreta") && new DiscordVault(file).Token == "chave-bem-secreta");
        File.WriteAllBytes(file, [1, 2, 3]);
        Check("arquivo estragado vira desconectado", new DiscordVault(file).Token == "");
        File.WriteAllText(file + ".bak", "x");
        Settings.DeleteUserData(dir);
        Check("excluir os dados apaga a ligação", !File.Exists(file) && !File.Exists(file + ".bak"));
        string hash = new('a', 32);
        Check("foto: só o endereço público, com número e código conferidos", DiscordFaces.Address("123456", hash)?.Host == "cdn.discordapp.com" && DiscordFaces.Address("123456", "a_" + hash) != null
            && DiscordFaces.Address("123456", "") == null && DiscordFaces.Address("../x", hash) == null && DiscordFaces.Address("123456", "../../" + hash[..26]) == null);
        Check("só o programa do Discord recebe a chave", DiscordWire.IsDiscord("Discord") && DiscordWire.IsDiscord("DiscordCanary") && !DiscordWire.IsDiscord("discord-falso"));
        Check("volume: silêncio é zero, voz normal aparece, teto em 1", VoiceLevels.Loud(0) == 0 && VoiceLevels.Loud(.1) is > .3 and < .5 && VoiceLevels.Loud(1) == 1);
        var grammar = new OrbGrammar(["discord", "home"], [], ["Discord"]);
        Check("\"abre o Discord\" continua abrindo o programa, e \"a seção do Discord\" abre a seção", grammar.Understand("abre o discord") is [{ Verb: OrbVerb.App }] && grammar.Understand("abre a seção do discord") is [{ Verb: OrbVerb.Open, Arg: "discord" }]);
    }
}
