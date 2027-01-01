namespace TzOrbity;

/// <summary>
/// A ordem dos cartões do Início guardada em Settings.CardOrder. Os cartões já não são arrastados entre as seções, mas os
/// arquivos de versões anteriores trazem essas listas: elas continuam lidas e coerentes com a lista do Início.
/// </summary>
public static class CardCatalog
{
    /// <summary>Seção onde o cartão está anotado.</summary>
    static string HostOf(Dictionary<string, List<string>> order, string id)
    {
        // A seção de origem responde primeiro: com o mesmo id em duas listas (arquivo escrito por uma versão
        // anterior), a resposta não pode depender da ordem em que o dicionário é lido.
        string owner = IdOwner(id);
        if (order.TryGetValue(owner, out var own) && own.Contains(id)) return owner;
        foreach (var kv in order)
            if (kv.Value.Contains(id)) return kv.Key;
        return owner;
    }

    /// <summary>Seção de origem do cartão, lida do próprio id ("home.clock" → "home").</summary>
    static string IdOwner(string id) => id[..id.IndexOf('.')];

    /// <summary>Depois de reordenar em Configurações > Módulos: a lista arrastável do Início acompanha.</summary>
    public static void SyncHomeNatives() => ReconcileHome(Settings.Current.CardOrder, HomeWidgets.Order().Select(x => "home." + x).ToList());

    /// <summary>
    /// A ordem do Início vive em dois lugares — `HomeWidgets.Order()` (a lista de Módulos) e `CardOrder["home"]`
    /// (a grade). Este método é o único que escreve a grade a partir da lista: nativos na ordem da lista, visitantes
    /// (cartões trazidos de outras seções) onde o usuário os deixou, e nenhum vão para quem mora em outra seção.
    /// </summary>
    public static void ReconcileHome(Dictionary<string, List<string>> order, IReadOnlyList<string> natives)
    {
        if (!order.TryGetValue("home", out var home)) order["home"] = home = new List<string>();
        var here = new List<string>(natives.Count);
        foreach (var n in natives)
            if (HostOf(order, n) == "home" && !here.Contains(n)) here.Add(n);

        var res = new List<string>(home.Count + here.Count);
        int k = 0;
        foreach (var id in home)
        {
            if (!id.StartsWith("home.", StringComparison.Ordinal)) { res.Add(id); continue; }   // visitante: fica onde estava
            if (k < here.Count) res.Add(here[k++]);                     // vão de nativo: preenche na ordem nova
        }
        for (; k < here.Count; k++) res.Add(here[k]);

        home.Clear();
        home.AddRange(res);                                             // no lugar: quem já pegou a lista vê a mudança
    }
}
