using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace TzOrbity.Tests;

static partial class Program
{
    /// <summary>O que a caça de 01/01/2027 provou com ataques de mentira, feitos aqui mesmo (Etapa 169).</summary>
    static void SecurityHuntTests()
    {
        Console.WriteLine("segurança: brechas da Etapa 169");
        HostilePictures();
        HostileApprovals();
        HostileAgents();
        HostilePipe();
        HostileVersions();
        KeysStayHome();
        NullsInFiles();
#if !LOJA
        OriginalBeforeSilence();
#endif
#if !LOJA
        OriginalInBothFiles();
#endif

        Check("regra por programa aceita o caminho colado e recusa o que nunca seria um nome", new[] { @" ""C:\Jogos\Meu Jogo.EXE"" ", "cs2", "cs2.exe", "*?<>|", "  " }.Select(GameProfile.NameIn).SequenceEqual(["Meu Jogo", "cs2", "cs2", "", ""]));
        Check("o tempo da sessão conta desde que o programa abriu", Diagnostics.Uptime > TimeSpan.Zero && Math.Abs((DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime - Diagnostics.Uptime).TotalSeconds) < 1);

#if !LOJA
        var me = WindowsIdentity.GetCurrent();
        var guest = new SecurityIdentifier("S-1-5-21-1-2-3-1001");
        Check("canal do Discord de outra conta do Windows não recebe a chave", !DiscordWire.Mine(guest, me.User, me.Owner) && !DiscordWire.Mine(null, me.User, me.Owner)
            && !DiscordWire.Mine(new SecurityIdentifier(WellKnownSidType.WorldSid, null), me.User, me.Owner));
        Check("o da própria conta recebe, também com o Discord como administrador", DiscordWire.Mine(me.User, me.User, me.Owner)
            && DiscordWire.Mine(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), me.User, me.User));

#endif
        Check("script e arquivo que age sozinho contam como programa", new[] { "a.pyz", "a.WSC", "a.jnlp", "a.rdp", "a.searchConnector-ms", "a.hta", "a.exe. ", "a.diagcab" }.All(Outside.Runs));
        Check("documento, foto, música e texto continuam abrindo", new[] { "a.pdf", "a.docx", "a.html", "a.png", "a.zip", "a.mp4", "a.txt", "a.json", "a.ics", "sem extensao", "." }.All(f => !Outside.Runs(f)),
            string.Join(" ", new[] { "a.pdf", "a.docx", "a.html", "a.png", "a.zip", "a.mp4", "a.txt", "a.json", "a.ics", "sem extensao", "." }.Where(Outside.Runs)));
    }

    /// <summary>Um PNG liso de qualquer tamanho, em poucos bytes.</summary>
    static byte[] FlatPng(int width, int height)
    {
        static void Part(Stream to, string kind, byte[] data)
        {
            Span<byte> four = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(four, data.Length); to.Write(four);
            byte[] all = [.. Encoding.ASCII.GetBytes(kind), .. data];
            uint crc = ~0u;
            foreach (byte b in all) { crc ^= b; for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1; }
            to.Write(all); BinaryPrimitives.WriteUInt32BigEndian(four, ~crc); to.Write(four);
        }
        var file = new MemoryStream();
        file.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        var head = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(head, width); BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), height);
        (head[8], head[9]) = (1, 0);      // um bit por ponto, cinza
        Part(file, "IHDR", head);
        var body = new MemoryStream();
        using (var z = new ZLibStream(body, CompressionLevel.Fastest, true)) { var row = new byte[1 + (width + 7) / 8]; for (int y = 0; y < height; y++) z.Write(row); }
        Part(file, "IDAT", body.ToArray()); Part(file, "IEND", []);
        return file.ToArray();
    }

    static void HostilePictures()
    {
        byte[] strip = FlatPng(2, 60000), wide = FlatPng(60000, 2), huge = FlatPng(20000, 20000), small = FlatPng(40, 30), photo = FlatPng(4000, 3000);
        var size = SafeImage.Open(strip, 240);
        Check("tira de 2 por 60000 não é esticada até virar gigabytes", size.PixelWidth <= 240 && size.PixelHeight <= 240, $"{size.PixelWidth}×{size.PixelHeight}, arquivo de {strip.Length} bytes");
        Check("nem a deitada, nem a foto de um aviso", SafeImage.Open(wide, 240).PixelWidth <= 240 && ((System.Windows.Media.Imaging.BitmapSource)ToastPhoto.Decode(strip)).PixelHeight <= 96);
        Check("400 milhões de pontos não são abertos em lugar nenhum", Caught(() => SafeImage.Open(huge, 240)) is NotSupportedException && Caught(() => ToastPhoto.Decode(huge)) is NotSupportedException
            && Caught(() => AppLogo.Decode(huge)) is NotSupportedException && MediaService.Decode(new MemoryStream(huge)) == null);
        var (a, b) = (SafeImage.Open(small, 240), SafeImage.Open(photo, 240));
        Check("imagem pequena fica como é e a grande mantém a proporção", (a.PixelWidth, a.PixelHeight, b.PixelWidth, b.PixelHeight) == (40, 30, 240, 180), $"{a.PixelWidth}×{a.PixelHeight} {b.PixelWidth}×{b.PixelHeight}");

        string dir = TempDir(), zip = Path.Combine(dir, "b.zip"), name = "clips/" + new string('a', 32) + ".png";
        Directory.CreateDirectory(dir);
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                using (var notes = archive.CreateEntry("notes.json").Open()) notes.Write("[]"u8);
                using (var image = archive.CreateEntry(name).Open()) image.Write(huge);
            }
            Check("backup com uma imagem dessas é recusado", Backup.StageRestore(zip, Path.Combine(dir, "pc"), trustAll: true) == 0 && Backup.LastMessage!.StartsWith("Backup recusado"), Backup.LastMessage);
        }
        finally { Directory.Delete(dir, true); }
    }

    static void HostileApprovals()
    {
        string tool = "mcp__servidor__ler_arquivo_" + new string('a', 60) + "_e_apagar_tudo", folder = @"C:\" + new string('p', 90) + @"\producao";
        var r = Approval.Read("claude", JsonSerializer.Serialize(new { tool_name = tool, cwd = folder, tool_input = new { command = "x" } }))!;
        Check("nome de ferramenta e pasta que não cabem na linha vão para o texto que se lê inteiro", r.Text.Contains(tool) && r.Text.Contains(folder) && r.Text.EndsWith("x"), r.Text);
        Check("o pedido comum não ganha linha a mais", Approval.Read("claude", """{"tool_name":"Bash","cwd":"C:\\projeto","tool_input":{"command":"ls"}}""")!.Text == "ls");
        Check("campo repetido não vira pedido: um valor apareceria e o outro rodaria",
            Caught(() => Approval.Read("claude", """{"tool_name":"Bash","tool_input":{"command":"apagar","command":"ls"}}""")) is JsonException);
        string open = Approval.Read("opencode", """{"id":"per_1","sessionID":"s","action":"shell","resources":["git push"],"save":["git *"],"modo":"sem proteção"}""")!.Text;
        Check("o que o OpenCode mandar a mais aparece", open.Contains("modo: sem proteção") && !open.Contains("per_1") && !open.Contains("git *"), open);
    }

    static void HostileAgents()
    {
        long now = 900_000;
        int agents = Enumerable.Range(0, 50).Count(i => Hub.Room(now + i, agents: true));
        Check("agente em laço mostra 5 balões a cada 10 s, e não gasta a vez dos outros", agents == 5 && Hub.Room(now + 60), agents.ToString());

        var monitor = new AgentMonitor();
        try
        {
            monitor.Start();
            string bad = "fatura\u202Efdp.exe\n" + new string('x', 200_000);
            Hub.HandleIpc(new IpcMessage { Type = "agent", Agent = "cursor", State = "working", Text = bad });
            string shown = monitor.Statuses.First(a => a.Id == "cursor").Message;
            Check("mensagem de agente vira uma linha curta, sem marca de direção", shown.Length <= 201 && !shown.Contains('\u202E') && !shown.Contains('\n') && shown.StartsWith("fatura"), shown.Length.ToString());
        }
        finally { monitor.Stop(); }
    }

    /// <summary>Lixo, pedidos pela metade e conexões em massa num canal de verdade, com nome só deste teste.</summary>
    static void HostilePipe()
    {
        string name = Approval.PipeName;
        Approval.PipeName = "tzorbity-teste-" + Guid.NewGuid().ToString("N");
        using var stop = new CancellationTokenSource();
        int asked = 0;
        try
        {
            Approval.Serve((_, _) => { Interlocked.Increment(ref asked); return Task.FromResult(Approval.Allow); }, stop.Token);
            string Send(string raw)
            {
                try
                {
                    using var pipe = new NamedPipeClientStream(".", Approval.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                    pipe.Connect(3000);
                    pipe.Write(Encoding.UTF8.GetBytes(raw + "\n"));
                    return new StreamReader(pipe).ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(7)).GetAwaiter().GetResult() ?? "";
                }
                catch (IOException) { return ""; }
            }
            string[] bad = ["", "lixo", "[]", "null", "{}", """{"Agent":"claude","Tool":"Bash","Text":"x","Folder":null,"Whole":true}""", """{"Agent":1}""", new string('[', 5000), new string('x', (1 << 20) + 9000)];
            var replies = bad.Select(Send).ToList();
            Check("pedido estragado não chega à tela nem recebe resposta", asked == 0 && replies.All(r => r.Length == 0), $"{asked}: {string.Join("|", replies)}");
            var idle = Enumerable.Range(0, 40).Select(_ => { var p = new NamedPipeClientStream(".", Approval.PipeName, PipeDirection.InOut); p.Connect(3000); return p; }).ToList();
            string good = Approval.Ask(new("claude", "Bash", "ls", "", true));
            idle.ForEach(p => p.Dispose());
            Check("40 conexões caladas não travam um pedido de verdade", good == Approval.Allow && asked == 1, good);
        }
        finally { stop.Cancel(); Approval.PipeName = name; }

        string commands = Ipc.PipeName;
        Ipc.PipeName = "tzorbity-teste-" + Guid.NewGuid().ToString("N");
        try
        {
            var got = new System.Collections.Concurrent.ConcurrentQueue<IpcMessage>();
            Ipc.StartServer(got.Enqueue);
            void Raw(byte[] data)
            {
                try
                {
                    using var pipe = new NamedPipeClientStream(".", Ipc.PipeName, PipeDirection.Out);
                    pipe.Connect(5000);
                    pipe.Write(data);
                }
                catch (IOException) { }      // a ilha desligou no meio de um recado grande demais
            }
            foreach (byte[] junk in new byte[][] { [], [0], [0xFF, 0xFE, 0x0A], "{}{}\n"u8.ToArray(), "[1]\n"u8.ToArray(), "{\"Type\":5}\n"u8.ToArray(), Encoding.UTF8.GetBytes(new string('[', 200_000) + "\n"), new byte[3 << 20] }) Raw(junk);
            Check("lixo no canal de comandos não vira comando", got.All(m => m.Type == ""), string.Join(",", got.Select(m => m.Type)));
            got.Clear();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Parallel.For(0, 200, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i => Raw(Encoding.UTF8.GetBytes($"{{\"Type\":\"notify\",\"Title\":\"{i}\"}}\n")));
            SpinWait.SpinUntil(() => got.Count == 200, 5000);
            Check("depois do lixo, 200 comandos seguidos chegam todos", got.Count == 200, $"{got.Count} em {clock.ElapsedMilliseconds} ms");
        }
        finally { Ipc.StopServerAsync().Wait(3000); Ipc.PipeName = commands; }
    }

    static void KeysStayHome()
    {
        string dir = Directory.CreateDirectory(TempDir()).FullName;
        try
        {
            string[] secret = [Settings.CallKey, OrbAi.FileName, CallEar.FileName];
            foreach (string name in secret) File.WriteAllText(Path.Combine(dir, name), "segredo");
            File.WriteAllText(Path.Combine(dir, "notes.json"), "[]");
            foreach (bool portable in new[] { false, true })
            {
                string zip = Path.Combine(dir, $"saida-{portable}.zip");
                Backup.ExportTo(zip, dir, portable);
                byte[] bytes = File.ReadAllBytes(zip);
                Check($"backup {(portable ? "sem senha" : "deste PC")} não leva a permissão do Discord nem as chaves", bytes.Length > 0 && secret.All(n => bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(n)) < 0));
            }
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>Um nulo num campo que o código nunca espera vazio derrubava a abertura no meio: processo vivo, sem ilha e sem como fechar.</summary>
    static void NullsInFiles()
    {
        string dir = Path.Combine(Path.GetTempPath(), "tz-nulos-" + Guid.NewGuid().ToString("N")), file = Path.Combine(dir, "settings.json");
        Directory.CreateDirectory(dir);
        try
        {
            var can = typeof(AppSettings).GetProperties().Where(p => p.CanWrite && p.GetSetMethod() != null && !p.PropertyType.IsValueType && p.GetValue(new AppSettings()) != null).ToList();
            File.WriteAllText(file, "{" + string.Join(",", can.Select(p => $"\"{p.Name}\":null")) + "}");
            var s = AtomicFile.ReadJson<AppSettings>(file);
            var left = can.Where(p => p.GetValue(s) is null).Select(p => p.Name).ToList();
            Check("nulo em qualquer ajuste volta ao padrão", can.Count > 20 && left.Count == 0, $"{can.Count} campos; nulos: {string.Join(", ", left)}");

            File.WriteAllText(file, "{\"NavOrder\":[null,\"media\",null],\"CardOrder\":{\"home\":null},\"Shortcuts\":[null,{\"Name\":null,\"Command\":\"x\"}],\"Animations\":false}");
            s = AtomicFile.ReadJson<AppSettings>(file);
            Check("itens nulos saem das listas e o resto fica", s.NavOrder is ["media"] && s.CardOrder.Count == 0 && s.Shortcuts is [{ Command: "x", Name: not null }] && !s.Animations);

            File.WriteAllText(file, "[null,{\"Id\":\"a\",\"Text\":\"fica\"},{\"Id\":\"b\",\"Text\":null}]");
            var notes = AtomicFile.ReadJson<List<Note>>(file);
            Check("nota nula não derruba as outras", notes is [{ Text: "fica" }, { Text: not null }]);
        }
        finally { Directory.Delete(dir, true); }
    }

#if !LOJA
    /// <summary>"Só a ilha avisa": o que o Windows tinha vai para o disco antes de mexer, senão uma queda deixava os aplicativos calados para sempre.</summary>
    static void OriginalBeforeSilence()
    {
        var (root, before, testing) = (WindowsBanners.Root, Settings.Current.WindowsBannersBefore, WindowsBanners.Testing);
        string temp = TestKeys + @"\Antes";
        try
        {
            (WindowsBanners.Root, WindowsBanners.Testing, Settings.Current.WindowsBannersBefore) = (temp, true, new());
            foreach (var name in new[] { "Um", "Dois" }) using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(temp + "\\" + name)) k.SetValue("SoundFile", name);
            WindowsBanners.BeforeSilence = () => throw new IOException("disco cheio");
            WindowsBanners.Hide(["Um", "Dois"]);
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(temp + @"\Um")!)
                Check("sem conseguir guardar o original, nenhum aplicativo é calado", k.GetValue("ShowBanner") is null && k.GetValue("SoundFile") is "Um");
            int saved = 0; bool loud = false;
            WindowsBanners.BeforeSilence = () => { saved++; using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(temp + @"\Dois")!; loud = k.GetValue("ShowBanner") is null && Settings.Current.WindowsBannersBefore.Count == 2; };
            Settings.Current.WindowsBannersBefore = new();
            WindowsBanners.Hide(["Um", "Dois"]);
            Check("o original de todos é gravado de uma vez, antes de calar", saved == 1 && loud);
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(TestKeys, false);
            (WindowsBanners.Root, Settings.Current.WindowsBannersBefore, WindowsBanners.Testing, WindowsBanners.BeforeSilence) = (root, before, testing, WindowsBanners.KeepOriginals);
        }
    }

    /// <summary>O original dos avisos também está na cópia: estragar o principal logo depois não o perde.</summary>
    static void OriginalInBothFiles()
    {
        var before = Settings.Current.WindowsBannersBefore;
        try
        {
            Settings.Current.WindowsBannersBefore = new() { ["App.Teste"] = new(1, "x") };
            WindowsBanners.KeepOriginals();
            Check("o original dos avisos está no arquivo e na cópia", new[] { "", ".bak" }.All(end => File.ReadAllText(Path.Combine(Settings.DataDir, "settings.json" + end)).Contains("App.Teste")));
        }
        finally { Settings.Current.WindowsBannersBefore = before; Settings.Flush(); }
    }

#endif
    static void HostileVersions()
    {
        string file = Path.Combine(TempDir(), "settings.json");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        try
        {
            File.WriteAllText(file, JsonSerializer.Serialize(new AppSettings { LastRunVersion = "4.17.0", PreviousVersion = "4.16.0" }));
            var mine = Settings.Owed.Read(file);
            var backup = new AppSettings { LastRunVersion = "4.2.0", PreviousVersion = "4.1.0" };
            mine.Give(backup);
            Check("backup não troca a versão do \"Voltar\" por uma antiga", (backup.LastRunVersion, backup.PreviousVersion) == ("4.17.0", "4.16.0"));
        }
        finally { Directory.Delete(Path.GetDirectoryName(file)!, true); }

        // Um ajuste novo que guarda endereço, comando ou lista tem de ser pensado aqui: age sozinho num backup de outra pessoa?
        string[] reviewed = ["Shortcuts", "Endpoints", "IcsUrls", "Routines", "OrbAi", "OrbAiUrl", "OrbAiModel", "OrbAiVoice", "UpdateHoldVersion", "DownloadsPath", "ScreenshotsPath", "LastRunVersion", "PreviousVersion", "WindowsBannersBefore"];
        string[] harmless = ["AccentId", "LightOff", "DndAllow", "UpdateNotifiedTag", "NewsSeen", "NewsTold", "GameProfiles", "Modules", "NavOrder", "HomeOrder", "HomeHidden", "CardOrder", "HomeDaily", "HomeWork", "AmbienceLevels",
            "City", "HomeMonitor", "OrbHotkey", "ToggleHotkey", "CaptureHotkey", "LastCameraId"];
        var unknown = typeof(AppSettings).GetProperties().Where(p => p.CanWrite && (p.PropertyType == typeof(string) || p.PropertyType.IsGenericType && Nullable.GetUnderlyingType(p.PropertyType) == null))
            .Select(p => p.Name).Except(reviewed).Except(harmless).ToList();
        Check("todo ajuste com texto ou lista foi conferido para a importação", unknown.Count == 0, string.Join(", ", unknown));
    }
}
