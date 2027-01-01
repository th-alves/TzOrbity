namespace TzOrbity;

/// <summary>Em que pé está a ligação com o Discord.</summary>
public enum DiscordPhase
{
    /// <summary>Ninguém pediu para conectar: a ilha não toca no Discord.</summary>
    Off,
    Connecting,
    /// <summary>O pedido está na tela do Discord, à espera da pessoa.</summary>
    Asking,
    /// <summary>O Discord está fechado.</summary>
    Closed,
    /// <summary>O Discord está aberto como administrador e o Windows não deixa a ilha falar com ele.</summary>
    Blocked,
    /// <summary>A autorização venceu ou foi retirada.</summary>
    Expired,
    /// <summary>A pessoa disse não no Discord.</summary>
    Refused,
    /// <summary>O Discord ou o serviço de ligação não aceitou.</summary>
    Broken,
    Ready
}

/// <summary>O caminho da voz entre o PC e o Discord.</summary>
public enum VoiceRoute { Unknown, Connecting, Ok, Lost }

/// <summary>Alguém na chamada.</summary>
/// <param name="Avatar">Código da foto no Discord; vazio = sem foto.</param>
/// <param name="Hushed">A pessoa deste PC silenciou este participante só para si.</param>
public sealed record CallPerson(string Id, string Name, string Avatar, bool Me = false, bool Muted = false, bool Deaf = false,
    bool Hushed = false, int Volume = 100, bool Speaking = false, DateTime SpokeAt = default);

/// <summary>Uma foto da chamada: não muda depois de pronta, e a interface lê sem trava.</summary>
/// <param name="Since">Quando a ilha viu a pessoa entrar; vazio = já estava na chamada quando a ilha conectou, e o tempo real não se sabe.</param>
/// <param name="Ping">Média da demora da voz, em ms.</param>
public sealed record CallView(DiscordPhase Phase, string Channel, string Room, DateTime? Since, VoiceRoute Route, double? Ping,
    IReadOnlyList<CallPerson> People, bool Mute, bool Deaf)
{
    public static readonly CallView Idle = new(DiscordPhase.Off, "", "", null, VoiceRoute.Unknown, null, Array.Empty<CallPerson>(), false, false);
    public bool InCall => Phase == DiscordPhase.Ready && Channel.Length > 0;
    /// <summary>O microfone da pessoa não chega à sala.</summary>
    public bool MicOff => Mute || Deaf;
    public bool AnyoneSpeaking => People.Any(p => p.Speaking);

    /// <summary>Quantas barras de sinal acender: 3 bom, 2 razoável, 1 ruim, 0 sem notícia ou sem voz.</summary>
    public int Bars => Route != VoiceRoute.Ok ? 0 : Ping switch { null => 3, < 110 => 3, < 220 => 2, _ => 1 };

    /// <summary>O tempo desde a entrada, quando a ilha a viu.</summary>
    public string? Elapsed(DateTime now)
    {
        if (Since is not { } from) return null;
        var t = now > from ? now - from : TimeSpan.Zero;
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";
    }
}

/// <summary>
/// O estado da chamada, montado a partir do que o Discord conta. Só lê e guarda: quem conversa é o <see cref="DiscordService"/>.
/// Qualquer campo pode faltar ou vir de outro tipo; o que não dá para ler fica como estava.
/// </summary>
internal sealed class DiscordCall
{
    readonly List<CallPerson> _people = new();
    string _me = "", _channel = "", _room = "";
    DateTime? _since;
    VoiceRoute _route;
    double? _ping;
    bool _mute, _deaf;

    public string Channel => _channel;
    public bool Mute => _mute;
    public bool Deaf => _deaf;
    public CallView View(DiscordPhase phase) => new(phase, _channel, _room, _since, _route, _ping, _people.ToArray(), _mute, _deaf);

    public void Iam(string id) => _me = id;

    /// <summary>Entrou numa sala. <paramref name="seen"/>: a ilha viu a entrada, e o tempo pode ser contado.</summary>
    public void Enter(string channel, bool seen, DateTime now)
    {
        _people.Clear();
        _channel = channel; _room = "";
        _since = seen ? now : null;
        if (channel.Length == 0) _since = null;
        // A queda era da sala que ficou para trás.
        if (channel.Length == 0 || _route == VoiceRoute.Lost) { _route = VoiceRoute.Unknown; _ping = null; }
    }

    /// <summary>Quem está na sala e o nome dela, como o Discord respondeu.</summary>
    public void Fill(JsonElement channel)
    {
        if (channel.ValueKind != JsonValueKind.Object || Text(channel, "id") != _channel) return;
        _room = Text(channel, "name");
        if (channel.TryGetProperty("voice_states", out var states) && states.ValueKind == JsonValueKind.Array)
        {
            _people.Clear();
            foreach (var s in states.EnumerateArray()) Put(s);
        }
        if (_room.Length == 0) _room = Named();
    }

    string Named()
    {
        var others = _people.Where(p => !p.Me).Select(p => p.Name).Take(3).ToList();
        return others.Count > 0 ? string.Join(", ", others) : "Chamada particular";
    }

    /// <summary>Um aviso do Discord. Verdadeiro = algo mudou.</summary>
    public bool Take(string evt, JsonElement data, DateTime now)
    {
        if (data.ValueKind != JsonValueKind.Object) return false;
        switch (evt)
        {
            case "VOICE_STATE_CREATE" or "VOICE_STATE_UPDATE":
                return _channel.Length > 0 && Put(data);
            case "VOICE_STATE_DELETE":
                return data.TryGetProperty("user", out var gone) && _people.RemoveAll(p => p.Id == Text(gone, "id")) > 0;
            case "SPEAKING_START" or "SPEAKING_STOP":
            {
                if (Text(data, "channel_id") is { Length: > 0 } where && where != _channel) return false;
                int at = _people.FindIndex(p => p.Id == Text(data, "user_id"));
                bool speaking = evt == "SPEAKING_START";
                if (at < 0 || _people[at].Speaking == speaking) return false;
                _people[at] = _people[at] with { Speaking = speaking, SpokeAt = now };
                return true;
            }
            case "VOICE_SETTINGS_UPDATE":
                return Settings(data);
            case "VOICE_CONNECTION_STATUS":
            {
                var (route, ping) = (_route, _ping);
                _route = Text(data, "state") switch
                {
                    "VOICE_CONNECTED" or "CONNECTED" => VoiceRoute.Ok,
                    "NO_ROUTE" or "VOICE_DISCONNECTED" or "DISCONNECTED" => VoiceRoute.Lost,
                    "" => _route,
                    _ => VoiceRoute.Connecting
                };
                if (_route == VoiceRoute.Lost) Hush(_ => true);
                if (Number(data, "average_ping") is { } ms && ms > 0) _ping = ms;
                return route != _route || ping != _ping;
            }
            default: return false;
        }
    }

    /// <summary>Microfone e som da pessoa. O que não veio fica como estava.</summary>
    public bool Settings(JsonElement data)
    {
        var before = (_mute, _deaf);
        if (Flag(data, "mute") is { } m) _mute = m;
        if (Flag(data, "deaf") is { } d) _deaf = d;
        if (_mute || _deaf) Hush(p => p.Me);
        return before != (_mute, _deaf);
    }

    // Com o microfone fechado ou sem conexão, o aviso de que a fala acabou pode nunca chegar.
    void Hush(Func<CallPerson, bool> who)
    {
        for (int i = 0; i < _people.Count; i++) if (_people[i].Speaking && who(_people[i])) _people[i] = _people[i] with { Speaking = false };
    }

    bool Put(JsonElement s)
    {
        if (s.ValueKind != JsonValueKind.Object || !s.TryGetProperty("user", out var user) || Text(user, "id") is not { Length: > 0 } id) return false;
        s.TryGetProperty("voice_state", out var voice);
        string name = Text(s, "nick");
        if (name.Length == 0) name = Text(user, "global_name");
        if (name.Length == 0) name = Text(user, "username");
        int at = _people.FindIndex(p => p.Id == id);
        var old = at >= 0 ? _people[at] : null;
        bool deaf = Flag(voice, "deaf") == true || Flag(voice, "self_deaf") == true;
        bool muted = deaf || Flag(voice, "mute") == true || Flag(voice, "self_mute") == true || Flag(voice, "suppress") == true;
        var next = new CallPerson(id, name.Length > 0 ? name : "Alguém", Text(user, "avatar"), id == _me, muted, deaf,
            Flag(s, "mute") ?? old?.Hushed ?? false, (int)Math.Clamp(Number(s, "volume") ?? old?.Volume ?? 100, 0, 200),
            !muted && old is { Speaking: true }, old?.SpokeAt ?? default);
        if (next == old) return false;
        if (at >= 0) _people[at] = next; else _people.Add(next);
        return true;
    }

    internal static string Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    internal static bool? Flag(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null } : null;
    internal static double? Number(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) && double.IsFinite(d) ? d : null;
}

/// <summary>
/// Quem aparece com a ilha fechada. A fala liga e desliga várias vezes por segundo: quem acabou de falar continua em cena por um
/// instante, e quem já está em cena não troca de lugar.
/// </summary>
internal sealed class CallCast
{
    /// <summary>Quanto tempo o nome fica depois da última palavra.</summary>
    internal static readonly TimeSpan Linger = TimeSpan.FromSeconds(1.4);
    internal const int Most = 2;
    readonly List<string> _on = new();

    /// <summary>Quem está em cena, quantos mais falam e quando olhar de novo (vazio = só quando algo mudar).</summary>
    public (IReadOnlyList<CallPerson> People, int More, DateTime? Next) Look(CallView view, DateTime now)
    {
        if (!view.InCall) { _on.Clear(); return (Array.Empty<CallPerson>(), 0, null); }
        var talking = view.People.Where(p => p.Speaking || p.SpokeAt != default && now - p.SpokeAt < Linger).ToDictionary(p => p.Id);
        _on.RemoveAll(id => !talking.ContainsKey(id));
        // Sem lugar, quem só está saindo de cena cede a vez a quem está falando.
        foreach (var p in talking.Values.Where(p => p.Speaking && !_on.Contains(p.Id)))
        {
            if (_on.Count >= Most && _on.FindIndex(id => !talking[id].Speaking) is >= 0 and var tired) _on.RemoveAt(tired);
            if (_on.Count < Most) _on.Add(p.Id);
        }
        foreach (var p in talking.Values.Where(p => !p.Speaking && !_on.Contains(p.Id)))
            if (_on.Count < Most) _on.Add(p.Id);
        var fading = talking.Values.Where(p => !p.Speaking).Select(p => p.SpokeAt + Linger).ToList();
        return (_on.Select(id => talking[id]).ToList(), talking.Values.Count(p => p.Speaking && !_on.Contains(p.Id)), fading.Count > 0 ? fading.Min() : null);
    }
}
