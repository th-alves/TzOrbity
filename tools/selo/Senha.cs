using System.Security.Cryptography;
using System.Text;

namespace TzOrbity.Selo;

static class Senha
{
    /// <summary>
    /// A mesma senha nas formas em que ela pode ter sido guardada: como veio, sem espaços nas pontas, como o console a lia ao criar a chave
    /// (só até a primeira quebra de linha e sem caracteres de controle) e com os acentos inteiros ou em duas partes.
    /// </summary>
    public static IEnumerable<string> Formas(string dita)
    {
        string linha = dita.TrimStart('\r', '\n').Split('\r', '\n')[0], console = string.Concat(linha.Where(c => !char.IsControl(c)));
        return new[] { dita, dita.Trim(), console, console.Trim() }.SelectMany(s => new[] { s, s.Normalize(NormalizationForm.FormC), s.Normalize(NormalizationForm.FormD) }).Where(s => s.Length > 0).Distinct();
    }

    /// <summary>A chave aberta, ou null se nenhuma das formas a abre.</summary>
    public static ECDsa? Abre(string pem, string dita)
    {
        foreach (string senha in Formas(dita))
        {
            var key = ECDsa.Create();
            try { key.ImportFromEncryptedPem(pem, senha); return key; }
            catch (CryptographicException) { key.Dispose(); }
        }
        return null;
    }
}
