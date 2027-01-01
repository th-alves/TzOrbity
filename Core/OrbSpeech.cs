using System.Text;
using System.Text.RegularExpressions;

namespace TzOrbity;

/// <summary>
/// O que o Orb diz em voz alta. A tela tem espaço para dicas; a voz diz só a resposta. Vazio = calado: o que é andamento ("Pensando"), a contagem
/// de um envio e o texto das mensagens nunca são lidos.
/// </summary>
internal static class OrbSpeech
{
    const int Longest = 240;
    const RegexOptions Plain = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;
    static readonly HashSet<string> Silent = new() { "Pode falar", "Preparando", "Pensando", "Pesquisando", "Ouvindo", "Me chamou?", "Som desligado", "Orb" };

    /// <param name="found">O texto veio da IA ou de uma pesquisa: é ele a resposta, e o título só repete a pergunta.</param>
    public static string Spoken(string title, string text, bool found = false)
    {
        title = title.Trim(); text = text.Trim();
        if (found || title == "Orb") return Clean(Short(text));
        if (Silent.Contains(title) || title.Length == 0 || title.StartsWith("Enviando", StringComparison.Ordinal)) return "";
        if (Regex.Match(title, @"^(\d{1,2}):(\d\d)$") is { Success: true } hour) return Clock(hour, "É", "São") + ".";
        // Do timer, só o título: a hora em que termina fica na tela, e a pessoa pode emendar outro pedido logo. "Nublado", "Carregando.", "3 de 8 hoje.": curtos e parte da resposta.
        bool both = Regex.IsMatch(title, @"^(?:Bateria em|Pomodoro ligado|Meta de água|O clima ainda)|°|copos? de água|ainda está aberto$|^Qual navegador", Plain);
        string said = title;
        if (title == "Não entendi") said = text.Contains("de outro jeito") ? "Não entendi. Pode pedir de outro jeito?" : "Não entendi. Pode repetir?";
        else if (both && text.Length is > 0 and <= 110) said += (title.EndsWith('?') ? " " : ". ") + text;
        else if (title.StartsWith("Ajustar o quê", StringComparison.Ordinal)) said = "Ajustar o quê?";
        return Clean(Short(said));
    }

    static string Clock(Match m, string one, string many)
    {
        int h = int.Parse(m.Groups[1].Value), min = int.Parse(m.Groups[2].Value);
        string hours = h switch { 0 => "meia-noite", 1 => "uma hora", 2 => "duas horas", 12 => "meio-dia", 21 => "vinte e uma horas", 22 => "vinte e duas horas", _ => OrbGrammar.Words(h) + " horas" };
        string lead = h is 0 or 1 or 12 ? one : many;
        return (lead.Length > 0 ? lead + " " : "") + hours + (min == 0 ? "" : $" e {OrbGrammar.Words(min)} {(min == 1 ? "minuto" : "minutos")}");
    }

    /// <summary>Resposta comprida para no fim de uma frase; o resto fica na tela.</summary>
    static string Short(string text)
    {
        if (text.Length <= Longest) return text;
        int end = text.LastIndexOfAny(['.', '!', '?'], Longest - 1);
        if (end > 40) return text[..(end + 1)];
        // Sem frase curta, para numa vírgula ou numa palavra; um endereço comprido não tem nem espaço.
        int pause = text.LastIndexOfAny([',', ';', ':'], Longest - 1), gap = text.LastIndexOf(' ', Longest - 1);
        return pause > Longest / 2 ? text[..pause] : gap > 0 ? text[..gap] : text[..(char.IsHighSurrogate(text[Longest - 1]) ? Longest - 1 : Longest)];
    }

    static string Clean(string text)
    {
        text = Regex.Replace(text, @"https?://\S+", "");
        // "AutoCAD 2027 - English" é o AutoCAD, como a pessoa diz.
        text = Regex.Replace(text, @" - (?:English|Portugu[eê]s[^"".?]*)|(?<=[a-z]) 20\d\d\b(?= -|""|$|\?| ainda| não)", "", Plain);
        text = Regex.Replace(text, @"\bàs (\d{1,2}):(\d\d)\b", m => m.Groups[1].Value is "0" or "00" ? "à " + Clock(m, "", "") : m.Groups[1].Value == "12" ? "ao " + Clock(m, "", "") : m.Groups[1].Value is "1" or "01" ? "à " + Clock(m, "", "") : "às " + Clock(m, "", ""));
        text = Regex.Replace(text, @"(\d+)\s?°C?", m => m.Groups[1].Value + (m.Groups[1].Value == "1" ? " grau" : " graus"));
        text = Regex.Replace(text, @"(\d+)\s?min\b\.?", m => m.Groups[1].Value + (m.Groups[1].Value == "1" ? " minuto" : " minutos"));
        text = Regex.Replace(text, @"\bPC(s)?\b", m => m.Groups[1].Success ? "computadores" : "computador", RegexOptions.CultureInvariant);
        text = text.Replace("DDC/CI", "").Replace(" · ", ", ").Replace("®", "").Replace("™", "");
        // Um a noventa e nove por extenso: lido em algarismos, "20%" às vezes sai atropelado.
        text = Regex.Replace(text, @"(?<![\d.,:/])(\d{1,3})(?![\d.,:/]*\d)(%)?", m => int.Parse(m.Groups[1].Value) is <= 100 and var n ? OrbGrammar.Words(n) + (m.Groups[2].Success ? " por cento" : "") : m.Value);
        text = text.NormalizeAny(NormalizationForm.FormC);
        var sb = new StringBuilder();
        foreach (char c in text) sb.Append(c is '–' or '—' or '‑' ? '-' : c is '"' or '“' or '”' or '*' or '`' or '#' or '\\' ? "" : c is '_' or '[' or ']' or '|' or '/' or '→' or '\n' or '\r' ? ' ' : char.IsSurrogate(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.OtherSymbol ? "" : c);
        text = Regex.Replace(Regex.Replace(sb.ToString(), @"\s+", " "), @" ([,.!?;:])", "$1").Trim().Trim('-', ',').Trim();
        return text.Length == 0 || text[^1] is '.' or '!' or '?' ? text : text + ".";
    }
}
