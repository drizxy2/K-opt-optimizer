namespace KOpt.Api.Models;

/// <summary>
/// Documento persistido em disco. Os campos de lista/objeto são anuláveis de
/// propósito: um arquivo editado manualmente pode omiti-los, e a sanitização
/// (ver <c>PreferencesValidator.Sanitize</c>) decide o que permanece válido.
/// </summary>
public sealed record PreferencesDocument(
    int SchemaVersion,
    IReadOnlyList<string>? Whitelist,
    IReadOnlyList<string>? Games,
    bool MonitorEnabled,
    string? AffinityProfile,
    string? GamePriority,
    IReadOnlyDictionary<string, bool>? Tweaks,
    DateTimeOffset? UpdatedAt,
    IReadOnlyDictionary<string, string>? GameExecutablePaths = null
);

/// <summary>
/// Documento + estado real da leitura do armazenamento:
/// <c>ok</c> (arquivo legível ou ausente, padrões válidos) ou
/// <c>recovered</c> (arquivo inválido colocado em quarentena, padrões devolvidos).
/// </summary>
public sealed record PreferencesSnapshot(PreferencesDocument Document, string StorageStatus);

public static class PreferencesDefaults
{
    public const int SchemaVersion = 1;

    public const string StorageStatusOk = "ok";
    public const string StorageStatusRecovered = "recovered";

    public static PreferencesDocument Create() => new(
        SchemaVersion: SchemaVersion,
        Whitelist: Array.Empty<string>(),
        Games: Array.Empty<string>(),
        MonitorEnabled: false,
        AffinityProfile: "all",
        GamePriority: "normal",
        Tweaks: TweakCatalog.CreateDefaultStates(),
        UpdatedAt: null,
        GameExecutablePaths: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
}
