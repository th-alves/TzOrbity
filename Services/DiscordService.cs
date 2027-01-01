namespace TzOrbity;

/// <summary>
/// A chamada de voz do Discord na ilha. Só se liga quando a pessoa pede, e depois sozinho enquanto a permissão valer. Tudo o que
/// espera (canal, rede, a pessoa no Discord) roda fora da interface; a interface recebe uma foto pronta (<see cref="View"/>).
/// </summary>
public sealed class DiscordService
{
    readonly IDiscordAuth _auth;
    readonly DiscordVault _vault;
    readonly Func<CancellationToken, Task<Stream?>> _open;
    readonly Action<Action> _post;
    readonly Func<int, TimeSpan> _wait;
    readonly object _gate = new();
    CancellationTokenSource? _run;
    Task _running = Task.CompletedTask;
    DiscordWire? _wire;
    volatile CallView _view = CallView.Idle;
    bool _started, _stopped, _quit;
    bool? _micAsked, _deafAsked;       // o último pedido, até o Discord contar como ficou: o clique seguinte parte dele

    public DiscordService() : this(new StreamKitAuth(), new DiscordVault(), DiscordWire.OpenLocalAsync,
        a => Application.Current?.Dispatcher.InvokeAsync(a), Backoff) { }

    internal DiscordService(IDiscordAuth auth, DiscordVault vault, Func<CancellationToken, Task<Stream?>> open, Action<Action> post, Func<int, TimeSpan> wait) =>
        (_auth, _vault, _open, _post, _wait) = (auth, vault, open, post, wait);

    public CallView View => _view;
    /// <summary>Algo mudou em <see cref="View"/>. Chega na interface.</summary>
    public event Action? Changed;
    /// <summary>A pessoa já conectou e a ilha guarda a permissão.</summary>
    public bool Linked => _vault.Token.Length > 0;
    /// <summary>Silenciado pela ilha e numa chamada: ao fechar a ilha, só o Discord decide como o microfone fica.</summary>
    public bool MuteDependsOnUs => _view is { InCall: true, MicOff: true } && _vault.MutedHere;

    /// <summary>Quanto esperar para tentar de novo: 2, 4, 8… até 60 segundos.</summary>
    internal static TimeSpan Backoff(int fails) => TimeSpan.FromSeconds(Math.Min(60, Math.Pow(2, Math.Clamp(fails, 1, 6))));

    static bool Wanted => Settings.Current.IsOn("discord");

    /// <summary>Na abertura da ilha: retoma a ligação, se a pessoa já a fez. Sem isso, não toca no Discord.</summary>
    public void Start()
    {
        if (_started || _stopped) return;
        _started = true;
        Settings.Changed += Follow;
        Follow();
    }

    // Desligar a seção encerra a conversa; ligar de novo a retoma.
    void Follow()
    {
        if (!Wanted) { _quit = false; if (_run != null) Halt(); }
        else if (Linked && _run == null && !_quit) Run(false);
    }

    /// <summary>A pessoa pediu para conectar. O pedido de autorização aparece no Discord, e só ela o responde.</summary>
    public void Connect() { _quit = false; Run(true); }

    /// <summary>Desiste de ligar, até a pessoa pedir de novo.</summary>
    public void Cancel() { _quit = true; Halt(); }

    /// <summary>Esquece a conta: encerra a conversa e apaga a permissão deste computador.</summary>
    public void Disconnect() { Halt(); _vault.Clear(); Raise(); }

    void Run(bool asked)
    {
        lock (_gate)
        {
            if (_stopped) return;
            _run?.Cancel();
            var run = _run = new CancellationTokenSource();
            var before = _running;
            _running = Task.Run(async () =>
            {
                try { await before.ConfigureAwait(false); } catch (OperationCanceledException) { }
                await LoopAsync(asked, run.Token).ConfigureAwait(false);
            });
        }
    }

    void Halt()
    {
        if (MuteDependsOnUs) Beware();
        lock (_gate) { _run?.Cancel(); _run = null; _wire = null; }
        Show(CallView.Idle, CancellationToken.None);
    }

    public void Stop()
    {
        _stopped = true;
        Settings.Changed -= Follow;
        lock (_gate) { _run?.Cancel(); _run = null; _wire = null; }
    }

    /// <summary>Espera a conversa terminar de fechar. Só os testes precisam.</summary>
    internal Task ShutdownAsync() { Stop(); return _running.ContinueWith(_ => { }, TaskScheduler.Default); }

    void Show(CallView view, CancellationToken run)
    {
        // Uma conversa encerrada não escreve por cima da nova.
        lock (_gate) { if (run.IsCancellationRequested) return; _view = view; }
        Raise();
    }
    void Raise() => _post(() => Changed?.Invoke());

    // ---------------- A conversa ----------------

    enum End { Closed, Blocked, Dropped, Refused, Expired, Broken }

    async Task LoopAsync(bool asked, CancellationToken stop)
    {
        int fails = 0;
        while (!stop.IsCancellationRequested)
        {
            string token = _vault.Token;
            if (token.Length == 0 && !asked) { Show(CallView.Idle, stop); return; }
            // Tentando de novo em silêncio, a tela continua dizendo o motivo em vez de piscar "conectando".
            if (fails == 0) Show(CallView.Idle with { Phase = DiscordPhase.Connecting }, stop);
            long from = Environment.TickCount64;
            End end;
            try { end = await SessionAsync(token, stop).ConfigureAwait(false); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (UnauthorizedAccessException) { end = End.Blocked; }
            catch (DiscordAuthException e) { Log.Write("discord: " + e.Message); end = End.Broken; }
            catch (DiscordRpcException e) { Log.Write($"discord: erro {e.Code}"); end = End.Broken; }
            catch (HttpRequestException e) { Log.Write("discord: a rede não respondeu (" + e.HttpRequestError + ")"); end = End.Broken; }
            catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or InvalidDataException)
            { Log.Write("discord: a ligação caiu (" + e.GetType().Name + ")"); end = End.Dropped; }
            catch (Exception e) { Log.Write(e); end = End.Dropped; }
            if (end is End.Expired) _vault.Save("");
            Show(CallView.Idle with
            {
                Phase = end switch
                {
                    End.Closed => DiscordPhase.Closed, End.Dropped when _vault.Token.Length > 0 && fails < 3 => DiscordPhase.Connecting, End.Blocked => DiscordPhase.Blocked, End.Expired => DiscordPhase.Expired,
                    End.Refused => DiscordPhase.Refused, _ => DiscordPhase.Broken
                }
            }, stop);
            // Sem permissão guardada não insiste: um pedido na tela do Discord só nasce de um clique da pessoa.
            if (end is End.Expired or End.Refused || _vault.Token.Length == 0) { lock (_gate) if (_run?.Token == stop) _run = null; return; }
            asked = false;
            fails = Environment.TickCount64 - from > 30_000 && end == End.Dropped ? 1 : fails + 1;
            try { await Task.Delay(_wait(fails), stop).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
        }
    }

    async Task<End> SessionAsync(string token, CancellationToken stop)
    {
        if (await _open(stop).ConfigureAwait(false) is not { } stream) return End.Closed;
        await using var wire = new DiscordWire(stream);
        await wire.OpenAsync(_auth.ClientId, stop).ConfigureAwait(false);

        bool fresh = token.Length == 0;
        if (fresh)
        {
            Show(CallView.Idle with { Phase = DiscordPhase.Asking }, stop);
            JsonElement yes;
            try
            {
                yes = await wire.AskAsync("AUTHORIZE", new { client_id = _auth.ClientId, scopes = _auth.Scopes, prompt = "none" },
                    stop, within: TimeSpan.FromMinutes(5)).ConfigureAwait(false);
            }
            catch (DiscordRpcException e) { Log.Write($"discord: autorização negada ({e.Code})"); return End.Refused; }
            catch (TimeoutException) { return End.Refused; }
            Show(CallView.Idle with { Phase = DiscordPhase.Connecting }, stop);
            token = await _auth.ExchangeAsync(DiscordCall.Text(yes, "code"), stop).ConfigureAwait(false);
        }

        var call = new DiscordCall();
        try
        {
            var who = await wire.AskAsync("AUTHENTICATE", new { access_token = token }, stop).ConfigureAwait(false);
            if (who.ValueKind == JsonValueKind.Object && who.TryGetProperty("user", out var me)) call.Iam(DiscordCall.Text(me, "id"));
        }
        catch (DiscordRpcException e) when (e.BadKey) { Log.Write($"discord: a permissão não vale mais ({e.Code})"); return fresh ? End.Broken : End.Expired; }
        // Quem desistiu ou desconectou neste instante não pode ficar com a chave guardada.
        if (fresh) lock (_gate) { stop.ThrowIfCancellationRequested(); _vault.Save(token); }

        foreach (string evt in new[] { "VOICE_CHANNEL_SELECT", "VOICE_SETTINGS_UPDATE", "VOICE_CONNECTION_STATUS" })
            await wire.AskAsync("SUBSCRIBE", null, stop, evt).ConfigureAwait(false);
        call.Settings(await wire.AskAsync("GET_VOICE_SETTINGS", null, stop).ConfigureAwait(false));
        lock (_gate) { if (stop.IsCancellationRequested) return End.Dropped; _wire = wire; }
        try
        {
            var room = await wire.AskAsync("GET_SELECTED_VOICE_CHANNEL", null, stop).ConfigureAwait(false);
            // Já estava na sala: a hora da entrada não se sabe.
            var pending = DiscordCall.Text(room, "id") is { Length: > 0 } id ? await EnterAsync(wire, call, id, room, false, stop).ConfigureAwait(false) : new();
            Warn(call);
            _micAsked = _deafAsked = null;
            Show(call.View(DiscordPhase.Ready), stop);
            while (true)
            {
                (string Evt, JsonElement Data) e;
                if (pending.Count > 0) { e = pending[0]; pending.RemoveAt(0); }
                else e = await wire.Events.ReadAsync(stop).ConfigureAwait(false);
                if (e.Evt == "VOICE_CHANNEL_SELECT")
                {
                    string to = DiscordCall.Text(e.Data, "channel_id");
                    if (to == call.Channel) continue;
                    pending.AddRange(await EnterAsync(wire, call, to, null, true, stop).ConfigureAwait(false));
                }
                else if (!call.Take(e.Evt, e.Data, DateTime.UtcNow)) continue;
                Show(call.View(DiscordPhase.Ready), stop);
                if (e.Evt == "VOICE_SETTINGS_UPDATE") { Told(call); _micAsked = _deafAsked = null; }
            }
        }
        catch (System.Threading.Channels.ChannelClosedException e) { throw new IOException("ligação encerrada", e); }
        finally { lock (_gate) if (_wire == wire) _wire = null; }
    }

    /// <summary>
    /// Troca de sala: larga a anterior, assina a nova e só então pede quem está nela. Quem entrar no meio do caminho fica na fila e
    /// entra depois, sem faltar nem repetir. Devolve os avisos que esperavam a vez.
    /// </summary>
    static async Task<List<(string Evt, JsonElement Data)>> EnterAsync(DiscordWire wire, DiscordCall call, string to, JsonElement? known, bool seen, CancellationToken stop)
    {
        // Um aviso recusado não derruba a conversa nem impede os outros.
        async Task Each(string cmd, string channel)
        {
            foreach (string evt in DiscordWire.RoomEvents)
                try { await wire.AskAsync(cmd, new { channel_id = channel }, stop, evt).ConfigureAwait(false); }
                catch (DiscordRpcException e) { Log.Write($"discord: {cmd} {evt} não passou ({e.Code})"); }
        }
        string old = call.Channel;
        var entered = DateTime.UtcNow;
        if (old.Length > 0) await Each("UNSUBSCRIBE", old).ConfigureAwait(false);
        var pending = wire.DropRoomEvents();
        call.Enter(to, seen, entered);
        if (to.Length == 0) return pending;
        await Each("SUBSCRIBE", to).ConfigureAwait(false);
        // Numa chamada particular o Discord pode não dizer qual é a sala atual: aí pergunta pela sala do aviso.
        var room = await wire.AskAsync("GET_SELECTED_VOICE_CHANNEL", null, stop).ConfigureAwait(false);
        if (DiscordCall.Text(room, "id") != to)
        {
            try { room = await wire.AskAsync("GET_CHANNEL", new { channel_id = to }, stop).ConfigureAwait(false); }
            catch (DiscordRpcException e) { Log.Write($"discord: a sala não se apresentou ({e.Code})"); room = known ?? default; }
        }
        call.Fill(room);
        return pending;
    }

    // ---------------- O microfone silenciado por aqui ----------------

    // Reaberto por onde for, a ilha deixa de responder por ele.
    void Told(DiscordCall call) { if (!call.Mute && !call.Deaf) _vault.Mark(false); }

    // A documentação do Discord diz que o microfone volta ao que era quando quem o silenciou some; na prática nem sempre. Se a ilha
    // volta e o encontra aberto no meio de uma chamada, avisa.
    void Warn(DiscordCall call)
    {
        if (!_vault.MutedHere || call.Mute || call.Deaf) return;
        _vault.Mark(false);
        if (call.Channel.Length == 0) return;
        _post(() => Hub.Notify("Discord", "Seu microfone está aberto", "Você o tinha silenciado pela ilha.", important: true, bypassDnd: true));
    }

    static void Beware() => Hub.Notify("Discord", LeaveCallDialog.Head, "Confira o microfone no Discord antes de falar.", important: true, bypassDnd: true);

    // ---------------- O que a pessoa manda ----------------

    /// <summary>Silencia ou abre o microfone. Com o som desligado, abrir o microfone religa os dois, como no Discord.</summary>
    public void SetMute(bool mute)
    {
        object args = !mute && (_deafAsked ?? _view.Deaf) ? new { mute, deaf = false } : new { mute };
        bool opened = !_view.MicOff;
        _micAsked = mute;
        if (!mute) _deafAsked = false;
        _ = SendAsync("SET_VOICE_SETTINGS", args, () => { if (mute && opened) _vault.Mark(true); else if (!mute) _vault.Mark(false); });
    }

    /// <summary>Desliga ou religa o som da chamada. Desligar também silencia o microfone.</summary>
    public void SetDeaf(bool deaf)
    {
        bool opened = !_view.MicOff;
        _deafAsked = deaf;
        _ = SendAsync("SET_VOICE_SETTINGS", new { deaf }, () => { if (deaf && opened) _vault.Mark(true); });
    }

    public void ToggleMute() => SetMute(!(_micAsked ?? _view.MicOff));
    public void ToggleDeaf() => SetDeaf(!(_deafAsked ?? _view.Deaf));

    /// <summary>Sai da chamada.</summary>
    public void Leave() => _ = SendAsync("SELECT_VOICE_CHANNEL", new { channel_id = (string?)null });

    /// <summary>Volume de um participante, só para quem ouve neste PC (0 a 200).</summary>
    public void SetVolume(string user, int volume) => _ = SendAsync("SET_USER_VOICE_SETTINGS", new { user_id = user, volume = Math.Clamp(volume, 0, 200) });
    public void Hush(string user, bool quiet) => _ = SendAsync("SET_USER_VOICE_SETTINGS", new { user_id = user, mute = quiet });

    internal async Task<bool> SendAsync(string cmd, object args, Action? done = null)
    {
        DiscordWire? wire;
        lock (_gate) wire = _wire;
        if (wire == null) { _micAsked = _deafAsked = null; return false; }
        try
        {
            await wire.AskAsync(cmd, args, CancellationToken.None).ConfigureAwait(false);
            // A tela só muda com o aviso do Discord: ela mostra o que está valendo, não o que foi pedido.
            done?.Invoke();
            return true;
        }
        catch (Exception e) when (e is DiscordRpcException or IOException or TimeoutException or OperationCanceledException)
        {
            _micAsked = _deafAsked = null;
            Log.Write($"discord: {cmd} não passou ({(e is DiscordRpcException r ? "erro " + r.Code : e.GetType().Name)})");
            _post(() => Hub.Notify("Discord", "O Discord não respondeu", "O pedido não foi feito. Tente pelo próprio Discord.", important: true, bypassDnd: true));
            return false;
        }
    }

    /// <summary>Uma chamada de mentira, para as fotos e os testes da tela.</summary>
    internal void Fixture(CallView view) { _view = view; Changed?.Invoke(); }
}
