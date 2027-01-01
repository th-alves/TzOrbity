using System.Text;

namespace TzOrbity;

static class TextForm
{
    /// <summary>
    /// O Normalize do .NET quebra com meio emoji, e meio emoji existe: o teclado entrega as duas metades em separado, e quem corta um texto
    /// no meio (um título, um aviso) pode deixar uma só. Aqui a metade solta vira "�" e o resto segue normal.
    /// </summary>
    internal static string NormalizeAny(this string text, NormalizationForm form)
    {
        bool whole = true;
        for (int i = 0; i < text.Length && whole; i++)
        {
            char c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) i++;
            else whole = !char.IsSurrogate(c) && c != '\uFFFE';
        }
        if (!whole) text = string.Concat(text.EnumerateRunes().Select(r => r.Value == 0xFFFE ? "\uFFFD" : r.ToString()));
        return text.Normalize(form);
    }
}
