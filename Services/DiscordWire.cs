using System.Buffers.Binary;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading.Channels;
using System.Collections.Concurrent;

namespace TzOrbity;

/// <summary>O Discord respondeu com um erro.</summary>
internal sealed class DiscordRpcException(int code, string message) : Exception(message)
{
    public int Code { get; } = code;
    /// <summary>A chave não vale mais (vencida, retirada ou de outro aplicativo). O resto pode ser passageiro.</summary>
    public bool BadKey => Code is 4006 or 4007 or 4008 or 4009 or 5000;
}

/// <summary>
/// A conversa com o Discord deste PC, pelo canal local que ele mesmo abre (discord-ipc). Cada recado leva um tipo, o tamanho e um
/// texto JSON. Um único leitor; as escritas entram em fila; cada pedido espera a resposta com o mesmo número.
/// </summary>
internal sealed class DiscordWire : IAsyncDisposable
{
    internal const int Handshake = 0, Frame = 1, Close = 2, Ping = 3, Pong = 4;
    /// <summary>Uma chamada cheia cabe em poucas centenas de KB: mais que isto é defeito, não recado.</summary>
    internal const int MaxFrame = 8 << 20;

    readonly Stream _stream;
    readonly SemaphoreSlim _writing = new(1, 1);
    readonly CancellationTokenSource _over = new();
    readonly ConcurrentDictionary<string, TaskCompletionSource<JsonElement>> _waiting = new();
    readonly Channel<(string Evt, JsonElement Data)> _events = Channel.CreateUnbounded<(string, JsonElement)>();
    readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    Task _reading = Task.CompletedTask;
    int _number;

    public DiscordWire(Stream stream) => _stream = stream;

    /// <summary>Os avisos do Discord, na ordem em que chegaram. Acaba quando a ligação cai.</summary>
    public ChannelReader<(string Evt, JsonElement Data)> Events => _events.Reader;

    public async Task OpenAsync(string clientId, CancellationToken stop)
    {
        await WriteAsync(Handshake, JsonSerializer.SerializeToUtf8Bytes(new { v = 1, client_id = clientId }), stop).WaitAsync(TimeSpan.FromSeconds(15), stop).ConfigureAwait(false);
        _reading = Task.Run(ReadAsync, CancellationToken.None);
        await _ready.Task.WaitAsync(TimeSpan.FromSeconds(15), stop).ConfigureAwait(false);
    }

    /// <summary>Pede e espera a resposta, por até 12 segundos. O prazo vale também para o envio: um Discord travado não lê.</summary>
    public async Task<JsonElement> AskAsync(string cmd, object? args, CancellationToken stop, string? evt = null, TimeSpan? within = null)
    {
        var limit = within ?? TimeSpan.FromSeconds(12);
        string nonce = Interlocked.Increment(ref _number).ToString(CultureInfo.InvariantCulture);
        var answer = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting[nonce] = answer;
        try
        {
            if (_over.IsCancellationRequested) throw new IOException("ligação encerrada");
            var ask = new Dictionary<string, object?> { ["cmd"] = cmd, ["nonce"] = nonce, ["args"] = args ?? new Dictionary<string, object?>() };
            if (evt != null) ask["evt"] = evt;
            await WriteAsync(Frame, JsonSerializer.SerializeToUtf8Bytes(ask), stop).WaitAsync(limit, stop).ConfigureAwait(false);
            return await answer.Task.WaitAsync(limit, stop).ConfigureAwait(false);
        }
        finally { _waiting.TryRemove(nonce, out _); }
    }

    /// <summary>
    /// Tira da fila o que chegou da sala anterior: os avisos de quem entra e sai não dizem de que sala são. Devolve os outros, na
    /// ordem, para quem lê atender antes dos próximos.
    /// </summary>
    public List<(string Evt, JsonElement Data)> DropRoomEvents()
    {
        var keep = new List<(string Evt, JsonElement Data)>();
        while (_events.Reader.TryRead(out var e))
            if (!RoomEvents.Contains(e.Evt)) keep.Add(e);
        return keep;
    }

    /// <summary>Os avisos que valem para uma sala só.</summary>
    internal static readonly string[] RoomEvents = ["VOICE_STATE_CREATE", "VOICE_STATE_UPDATE", "VOICE_STATE_DELETE", "SPEAKING_START", "SPEAKING_STOP"];

    async Task WriteAsync(int kind, byte[] body, CancellationToken stop)
    {
        var frame = new byte[8 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, kind);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4), body.Length);
        body.CopyTo(frame, 8);
        await _writing.WaitAsync(stop).ConfigureAwait(false);
        // Um recado pela metade estragaria todos os seguintes: começou, termina.
        try { await _stream.WriteAsync(frame, _over.Token).ConfigureAwait(false); await _stream.FlushAsync(_over.Token).ConfigureAwait(false); }
        finally { _writing.Release(); }
    }

    async Task ReadAsync()
    {
        Exception end = new IOException("o Discord encerrou a ligação");
        try
        {
            var head = new byte[8];
            while (true)
            {
                await _stream.ReadExactlyAsync(head, _over.Token).ConfigureAwait(false);
                int kind = BinaryPrimitives.ReadInt32LittleEndian(head), size = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(4));
                if (size is < 0 or > MaxFrame) throw new InvalidDataException($"recado de {size} bytes");
                var body = new byte[size];
                await _stream.ReadExactlyAsync(body, _over.Token).ConfigureAwait(false);
                if (kind == Ping) { await WriteAsync(Pong, body, _over.Token).ConfigureAwait(false); continue; }
                if (kind is not (Frame or Close)) continue;
                JsonElement root;
                try { using var json = JsonDocument.Parse(body); root = json.RootElement.Clone(); }
                catch (JsonException) { if (kind == Close) break; continue; }
                if (kind == Close) { end = new DiscordRpcException((int)(DiscordCall.Number(root, "code") ?? 0), "o Discord recusou a ligação"); break; }
                Hand(root);
            }
        }
        catch (Exception e) { if (!_over.IsCancellationRequested) end = e; }
        _over.Cancel();
        _ready.TrySetException(end);
        _ = _ready.Task.Exception;      // visto: sem isto viraria erro de tarefa perdida
        foreach (var w in _waiting.Values) w.TrySetException(new IOException(end.Message, end));
        _events.Writer.TryComplete(end);
    }

    void Hand(JsonElement root)
    {
        string evt = DiscordCall.Text(root, "evt"), nonce = DiscordCall.Text(root, "nonce");
        root.TryGetProperty("data", out var data);
        if (nonce.Length > 0)
        {
            if (!_waiting.TryGetValue(nonce, out var answer)) return;
            // A mensagem do Discord pode citar o que foi enviado: fica só o número do erro.
            if (evt == "ERROR") answer.TrySetException(new DiscordRpcException((int)(DiscordCall.Number(data, "code") ?? 0), "o Discord recusou o pedido"));
            else answer.TrySetResult(data);
            return;
        }
        if (evt == "READY") _ready.TrySetResult();
        else if (evt.Length > 0) _events.Writer.TryWrite((evt, data));
    }

    public async ValueTask DisposeAsync()
    {
        _over.Cancel();
        try { await _stream.DisposeAsync().ConfigureAwait(false); } catch (IOException) { }
        try { await _reading.ConfigureAwait(false); } catch (Exception e) { Log.Write(e); }
    }

    // ---------------- O canal do Discord neste PC ----------------

    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetNamedPipeServerProcessId(IntPtr pipe, out uint pid);

    /// <summary>
    /// O canal do Discord aberto agora; vazio = Discord fechado. Lança <see cref="UnauthorizedAccessException"/> quando ele existe e
    /// o Windows não deixa entrar.
    /// </summary>
    public static async Task<Stream?> OpenLocalAsync(CancellationToken stop)
    {
        // Lista em vez de tentar os dez nomes: abrir um que não existe espera o prazo inteiro.
        string[] names;
        try { names = Directory.GetFiles(@"\\.\pipe\", "discord-ipc-*").Select(p => Path.GetFileName(p)).Order(StringComparer.Ordinal).ToArray(); }
        catch (Exception e) when (e is IOException or ArgumentException) { names = Enumerable.Range(0, 10).Select(n => "discord-ipc-" + n).ToArray(); }
        bool denied = false;
        foreach (string name in names)
        {
            var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            try
            {
                await pipe.ConnectAsync(400, stop).ConfigureAwait(false);
                // A chave de acesso passa por aqui: só para o programa do Discord, não para quem abriu um canal com o nome dele. O nome
                // do canal é do PC todo: o de outra conta do Windows também não serve, mesmo que o programa de lá se chame Discord.
                if (Mine(pipe) && GetNamedPipeServerProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out uint pid) && IsDiscord(pid)) return pipe;
                Log.Write("discord: um canal com o nome dele não é do Discord; ignorado");
            }
            catch (UnauthorizedAccessException) { denied = true; }
            catch (Exception e) when (e is TimeoutException or IOException) { }
            catch { await pipe.DisposeAsync().ConfigureAwait(false); throw; }
            await pipe.DisposeAsync().ConfigureAwait(false);
        }
        return denied ? throw new UnauthorizedAccessException() : null;
    }

    static bool Mine(PipeStream pipe)
    {
        using var me = WindowsIdentity.GetCurrent();
        return Mine(pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)), me.User, me.Owner);
    }

    /// <summary>Desta conta. Um Discord aberto como administrador põe o canal em nome do grupo Administradores, que outra conta comum não consegue.</summary>
    internal static bool Mine(IdentityReference? owner, SecurityIdentifier? user, SecurityIdentifier? group) => owner is SecurityIdentifier sid
        && (sid == user || sid == group || sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid));

    /// <summary>Discord, Discord PTB ou Discord Canary.</summary>
    internal static bool IsDiscord(uint pid)
    {
        try { using var p = Process.GetProcessById((int)pid); return IsDiscord(p.ProcessName); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }
    }
    internal static bool IsDiscord(string process) => process.ToLowerInvariant() is "discord" or "discordptb" or "discordcanary" or "discorddevelopment";
}
