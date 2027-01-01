namespace TzOrbity;

/// <summary>
/// As chaves públicas que valem para uma atualização, em pares: a do dia a dia e a reserva (docs/VELOPACK.md, seção 7).
/// Sem a chave certa aqui, o app recusa tudo, e <c>tools/verificar-publicacao.ps1</c> não deixa montar.
/// </summary>
internal static class UpdateKeys
{
    internal static readonly string[] Current = { "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEpZSpdJEuu5rZh1fGWZf/qANG5zTnmFCuYcZm3M8LUDIy17mhSssNgPBcHoyOpGFOOQ5+7UqcwhhzkN+m6BCaug==", "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEaSCsN36nIORVZ9vjJKLfTgT/FCwDyrzv2zVNrmsHxDWotJjcCdJ6Q2HNKZgE/G4ouhk5OLJsnRQN84gBmFmSMg==" };
    /// <summary>As usadas antes da 4.17.0. Valem só para voltar a uma versão que saiu com elas.</summary>
    internal static readonly string[] Old = { "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEt24OH5CyvPgQWhFoL/jO017GWGAG8niEUL2FerZXbCNeh1pvrczGaITZiJ14LtU2a4jGx5YEI1IMG3ZpfTd3og==", "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEbO6xLx7YqOqOoEyrNIx5tCXRP490UAuquyeIL8KP8o4rZcA0Vwj74JSSSk3kUc0QoL53BV2rwxCgXd6xDDHaAg==" };
    internal const string OldUntil = "4.16.0";

    /// <summary>As chaves que podem ter assinado aquela versão.</summary>
    internal static string[] For(string version) => UpdateSeal.Needed(version, OldUntil) ? Current : Old;

    /// <summary>A última versão publicada sem selo.</summary>
    internal const string LastWithout = "4.12.1";
}
