namespace TzOrbity;

/// <summary>Quem está em cena na mini ilha dos agentes, fazendo o quê. <paramref name="Others"/>: quantos mais trabalham ou pedem junto.</summary>
internal readonly record struct AgentPart(string Id, AgentPhase Phase, string Message, int Others);

/// <summary>
/// Decide o que a mini ilha dos agentes mostra. Só contas, com a hora passada de fora: quem pede aprovação vem primeiro, a conclusão
/// fica três segundos em cartaz, e uma pausa curta entre dois passos não faz a cápsula sair e voltar.
/// </summary>
internal sealed class AgentCast
{
    /// <summary>Tempo do check em cartaz; o quanto ela espera antes dele quando nasce já no fim; e a pausa tolerada entre dois passos (s).</summary>
    internal const double Check = 3, Late = .9, Grace = 1.6;
    const double Fresh = 10;

    string _id = "", _seen = "";
    string _pick = "";                                // quem a pessoa escolheu deslizando: volta a ele depois de um pedido ou de um check
    readonly HashSet<string> _passed = new();         // pedidos que ela passou para o lado: continuam ao alcance, mas não se impõem
    DateTime _pickLost = DateTime.MaxValue;
    AgentPart _last;
    (string Id, AgentPhase Phase, string Text, DateTime From, DateTime Until)? _end;
    DateTime _lost = DateTime.MaxValue;
    bool _busy;                                       // a última coisa que se viu dele foi trabalho

    internal bool On { get; private set; }
    /// <summary>Quando olhar de novo mesmo que nenhum agente mude.</summary>
    internal DateTime? Next { get; private set; }

    /// <summary>Um aviso de conclusão ou de pedido chegou. O estado pode vir depois dele, ou nem vir.</summary>
    internal void Notice(string id, string text, bool done, DateTime now)
    {
        _seen = "";
        if (!done || _end is { } end && end.Id == id && now < end.Until) return;
        // Já em cena, o check é na hora. Se ela vai nascer agora, sai com o logo e só depois ele vira o check.
        var from = On && _id == id ? now : now.AddSeconds(Late);
        _end = (id, AgentPhase.Done, text, from, from.AddSeconds(Check));
    }

    /// <summary>A pessoa clicou: já viu o pedido, e ele não volta a aparecer até mudar. Quem trabalha volta com a ilha.</summary>
    internal void Seen()
    {
        // Fora de cena de uma vez: senão, ao fechar a ilha, o pedido já visto ainda sairia por um instante.
        if (On && _last.Phase == AgentPhase.Waiting) { _seen = _id; On = _busy = false; if (_pick == _id) _pick = ""; }
        _end = null;
    }

    static bool InTurn(AgentStatus a) => a.State is AgentState.Working or AgentState.NeedsInput;

    /// <summary>A pessoa deslizou: o próximo (1) ou o anterior (-1) de quem trabalha ou pede vem para a frente. Falso se não há outro.</summary>
    internal bool Turn(IReadOnlyList<AgentStatus> all, int way)
    {
        if (!On) return false;
        int at = 0;
        while (at < all.Count && all[at].Id != _id) at++;
        if (at == all.Count) return false;
        for (int i = 1; i < all.Count; i++)
        {
            var next = all[((at + way * i) % all.Count + all.Count) % all.Count];
            if (!InTurn(next)) continue;
            if (all[at].State == AgentState.NeedsInput) _passed.Add(_id);
            _passed.Remove(next.Id);
            if (_seen == next.Id) _seen = "";
            _id = _pick = next.Id;
            _pickLost = DateTime.MaxValue;
            _end = null; _busy = true;
            return true;
        }
        return false;
    }

    /// <summary>A escolha vale enquanto o agente trabalha ou pede, e atravessa uma pausa curta entre dois passos.</summary>
    AgentStatus? Picked(IReadOnlyList<AgentStatus> all, DateTime now)
    {
        if (_pick.Length == 0) return null;
        var mine = all.FirstOrDefault(a => a.Id == _pick);
        if (mine != null && InTurn(mine)) { _pickLost = DateTime.MaxValue; return mine; }
        if (mine?.Phase == AgentPhase.Available)
        {
            if (_pickLost == DateTime.MaxValue) _pickLost = now;
            if (now < _pickLost.AddSeconds(Grace)) return mine;
        }
        _pick = ""; _pickLost = DateTime.MaxValue;
        return null;
    }

    /// <param name="fresh">O estado deste agente mudou há pouco (e não enquanto a ilha estava aberta ou escondida).</param>
    /// <param name="quiet">Não Perturbe ou avisos desligados: um pedido não faz a cápsula nascer, só muda a que já está em cena.</param>
    internal AgentPart? Look(IReadOnlyList<AgentStatus> all, DateTime now, bool quiet, Func<AgentStatus, double>? ageOf = null)
    {
        Next = null;
        ageOf ??= a => (DateTime.Now - a.Updated).TotalSeconds;
        AgentStatus? Find(string id) => all.FirstOrDefault(a => a.Id == id);
        if (_seen.Length > 0 && Find(_seen) is not { State: AgentState.NeedsInput }) _seen = "";
        _passed.RemoveWhere(id => Find(id) is not { State: AgentState.NeedsInput });
        var pick = Picked(all, now);
        int Rest(string id) => all.Count(a => a.Id != id && InTurn(a));

        // O fim de quem estava em cena, mesmo que nenhum aviso tenha vindo.
        if (On && _busy && _end == null && Find(_id) is { } mine && mine.Phase is AgentPhase.Done or AgentPhase.Error)
        {
            _busy = false;
            if (ageOf(mine) < Fresh) _end = (_id, mine.Phase, mine.Message, now, now.AddSeconds(Check));
        }
        if (_end is { } old && now >= old.Until) _end = null;

        bool Asks(AgentStatus a) => a.State == AgentState.NeedsInput && a.Id != _seen && !_passed.Contains(a.Id) && (!quiet || On && a.Id == _id);
        var asks = Find(_id) is { } here && Asks(here) ? here : all.FirstOrDefault(Asks);
        if (asks != null) return Play(new AgentPart(asks.Id, AgentPhase.Waiting, asks.Message, Rest(asks.Id)));
        if (_end is { } end && Find(end.Id) != null)
        {
            Next = now < end.From ? end.From : end.Until;
            bool early = now < end.From;
            _busy = false;
            return Play(new AgentPart(end.Id, early ? AgentPhase.Finishing : end.Phase, early ? "Finalizando" : end.Text, Rest(end.Id)), false);
        }
        // Entre dois passos de quem a pessoa escolheu, a cápsula espera com a última frase em vez de pular para outro.
        if (pick is { State: not AgentState.Working and not AgentState.NeedsInput } && On && _last.Id == pick.Id && _last.Phase is (AgentPhase.Running or AgentPhase.Analyzing))
        {
            Next = _pickLost.AddSeconds(Grace);
            return Play(_last with { Others = Rest(pick.Id) });
        }
        var works = pick is { State: AgentState.Working } ? pick : Find(_id) is { State: AgentState.Working } same ? same : all.FirstOrDefault(a => a.State == AgentState.Working);
        if (works != null) return Play(new AgentPart(works.Id, works.Phase, works.Message, Rest(works.Id)));

        // Sobrou só um pedido que ela tinha passado para o lado: ele volta, porque ninguém o respondeu.
        if (all.FirstOrDefault(a => _passed.Contains(a.Id) && a.Id != _seen) is { } left && (!quiet || On))
        {
            _passed.Remove(left.Id);
            return Play(new AgentPart(left.Id, AgentPhase.Waiting, left.Message, Rest(left.Id)));
        }

        // Ninguém trabalhando nem pedindo: se foi agora, espera um instante antes de sair.
        if (On && _busy && Find(_id) != null)
        {
            if (_lost == DateTime.MaxValue) _lost = now;
            if (now < _lost.AddSeconds(Grace)) { Next = _lost.AddSeconds(Grace); return _last; }
        }
        On = _busy = false; _id = ""; _lost = DateTime.MaxValue;
        return null;

        AgentPart Play(AgentPart part, bool live = true)
        {
            (_id, On, _last, _lost) = (part.Id, true, part, DateTime.MaxValue);
            if (live) _busy = true;
            return part;
        }
    }
}
