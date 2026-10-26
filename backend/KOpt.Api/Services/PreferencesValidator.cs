using System.Text.RegularExpressions;
using KOpt.Api.Models;

namespace KOpt.Api.Services;

/// <summary>
/// Validação e normalização das preferências. O backend nunca confia no que a
/// interface envia: nomes de executáveis, perfis de afinidade, prioridades e IDs
/// de tweak são revalidados aqui antes de qualquer persistência.
/// </summary>
public static class PreferencesValidator
{
    public const int MaxExecutableNameLength = 255;
    public const int MaxListEntries = 10_000;
    public const int MaxExecutablePathLength = 32_767;

    public static readonly IReadOnlyList<string> AllowedAffinityProfiles = new[] { "all", "physical", "smt" };
    public static readonly IReadOnlyList<string> AllowedGamePriorities = new[] { "normal", "above", "high" };

    private static readonly Regex ExecutableNamePattern =
        new(@"^[A-Za-z0-9][A-Za-z0-9 ._-]*\.exe$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public static bool IsValidExecutableName(string? value) =>
        TryNormalizeExecutableName(value, out _, out _);

    public static bool TryNormalizeExecutableName(string? value, out string normalized, out string reason)
    {
        normalized = string.Empty;
        var candidate = value?.Trim() ?? string.Empty;

        if (candidate.Length == 0)
        {
            reason = "empty";
            return false;
        }

        if (candidate.Length > MaxExecutableNameLength)
        {
            reason = "too_long";
            return false;
        }

        if (candidate.Contains("..", StringComparison.Ordinal))
        {
            reason = "path_traversal";
            return false;
        }

        if (candidate.Contains(':') || candidate.Contains('\\') || candidate.Contains('/'))
        {
            reason = "path_not_allowed";
            return false;
        }

        if (!ExecutableNamePattern.IsMatch(candidate))
        {
            reason = "invalid_format";
            return false;
        }

        reason = string.Empty;
        normalized = candidate.ToLowerInvariant();
        return true;
    }

    /// <summary>Devolve o nome normalizado ou lança VALIDATION_ERROR (400).</summary>
    public static string RequireExecutableName(string? value, string field)
    {
        if (TryNormalizeExecutableName(value, out var normalized, out var reason))
        {
            return normalized;
        }

        throw ApiException.Validation(
            $"Nome de executável inválido em {FieldLabel(field)}: '{value}'.",
            new { field, invalidValue = value, reason });
    }

    /// <summary>Normaliza a lista inteira (minúsculas, sem duplicatas) ou lança VALIDATION_ERROR.</summary>
    public static IReadOnlyList<string> NormalizeExecutableList(IReadOnlyList<string>? values, string field)
    {
        ArgumentNullException.ThrowIfNull(values);

        var normalizedEntries = new List<string>();
        var invalidEntries = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var value in values)
        {
            if (!TryNormalizeExecutableName(value, out var normalized, out _))
            {
                invalidEntries.Add(value ?? string.Empty);
                continue;
            }

            if (seen.Add(normalized))
            {
                normalizedEntries.Add(normalized);
            }
        }

        if (invalidEntries.Count > 0)
        {
            throw ApiException.Validation(
                InvalidEntriesMessage(field, invalidEntries),
                new { field, invalidValues = invalidEntries, reason = "invalid_executable_name" });
        }

        if (normalizedEntries.Count > MaxListEntries)
        {
            throw ApiException.Validation(
                $"A lista ({FieldLabel(field)}) excede o limite de {MaxListEntries} entradas.",
                new { field, reason = "too_many_entries", maxEntries = MaxListEntries, count = normalizedEntries.Count });
        }

        return normalizedEntries;
    }

    public static IReadOnlyDictionary<string, string> NormalizeGameExecutablePaths(
        IReadOnlyDictionary<string, string>? paths,
        IReadOnlyList<string> games,
        string field)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var normalized = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (rawExecutable, rawPath) in paths)
        {
            var executable = RequireExecutableName(rawExecutable, field);
            if (!games.Contains(executable, StringComparer.OrdinalIgnoreCase))
            {
                throw ApiException.Validation(
                    $"O caminho associado a {executable} exige que o executável esteja cadastrado na lista de jogos.",
                    new { field, executable, reason = "game_not_registered" });
            }

            if (!TryNormalizeExecutablePath(rawPath, executable, out var path))
            {
                throw ApiException.Validation(
                    $"O caminho associado a {executable} precisa ser um caminho absoluto para esse executável.",
                    new { field, executable, reason = "invalid_executable_path" });
            }

            normalized[executable] = path;
        }

        return normalized;
    }

    public static bool TryNormalizeExecutablePath(string? value, string executable, out string normalized)
    {
        normalized = string.Empty;
        var candidate = value?.Trim() ?? string.Empty;
        if (candidate.Length == 0 || candidate.Length > MaxExecutablePathLength ||
            candidate.Contains('"') || candidate.Any(char.IsControl) || !Path.IsPathFullyQualified(candidate))
            return false;

        try
        {
            var fullPath = Path.GetFullPath(candidate);
            if (!string.Equals(Path.GetFileName(fullPath), executable, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetExtension(fullPath), ".exe", StringComparison.OrdinalIgnoreCase))
                return false;

            normalized = fullPath;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    public static string NormalizeChoice(string? value, IReadOnlyList<string> allowedValues, string field)
    {
        var candidate = value?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!allowedValues.Contains(candidate, StringComparer.Ordinal))
        {
            throw ApiException.Validation(
                $"Valor inválido para {field}: '{value}'. Valores aceitos: {string.Join(", ", allowedValues)}.",
                new { field, invalidValue = value, allowedValues });
        }

        return candidate;
    }

    public static IReadOnlyDictionary<string, bool> NormalizeTweaks(IReadOnlyDictionary<string, bool>? tweaks, string field)
    {
        ArgumentNullException.ThrowIfNull(tweaks);

        var unknownIds = tweaks.Keys.Where(id => !TweakCatalog.IsKnown(id)).ToArray();
        if (unknownIds.Length > 0)
        {
            throw ApiException.Validation(
                $"Identificador(es) de tweak não reconhecido(s): {string.Join(", ", unknownIds)}.",
                new { field, unknownTweakIds = unknownIds, knownTweakIds = TweakCatalog.KnownIds });
        }

        var result = TweakCatalog.CreateDefaultStates()
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        var hasCanonicalTelemetryId = tweaks.ContainsKey("telemetry-service-pause");
        foreach (var (sourceId, enabled) in tweaks)
        {
            if (sourceId == "disable-background-services" && hasCanonicalTelemetryId)
                continue;
            var id = TweakCatalog.MigrateId(sourceId);
            if (id == "advanced-registry-tuning")
            {
                result[id] = false;
                continue;
            }
            result[id] = enabled;
        }

        return result;
    }

    /// <summary>
    /// Limpa um documento lido do disco sem lançar exceção: descarta entradas
    /// inválidas, remove duplicatas e restaura padrões fora da allowlist.
    /// </summary>
    public static (PreferencesDocument Document, bool Changed) Sanitize(PreferencesDocument? source)
    {
        if (source is null)
        {
            return (PreferencesDefaults.Create(), true);
        }

        var changed = false;
        var whitelist = SanitizeList(source.Whitelist, ref changed);
        var games = SanitizeList(source.Games, ref changed);
        var gameExecutablePaths = SanitizeGameExecutablePaths(source.GameExecutablePaths, games, ref changed);

        var affinity = PreferencesDefaults.Create().AffinityProfile!;
        if (source.AffinityProfile is string rawAffinity && AllowedAffinityProfiles.Contains(rawAffinity, StringComparer.Ordinal))
        {
            affinity = rawAffinity;
        }
        else
        {
            changed = true;
        }

        var priority = PreferencesDefaults.Create().GamePriority!;
        if (source.GamePriority is string rawPriority && AllowedGamePriorities.Contains(rawPriority, StringComparer.Ordinal))
        {
            priority = rawPriority;
        }
        else
        {
            changed = true;
        }

        var tweaks = TweakCatalog.CreateDefaultStates()
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        if (source.Tweaks is null)
        {
            changed = true;
        }
        else
        {
            var hasCanonicalTelemetryId = source.Tweaks.ContainsKey("telemetry-service-pause");
            foreach (var (sourceId, enabled) in source.Tweaks)
            {
                if (!TweakCatalog.IsKnown(sourceId))
                {
                    changed = true;
                    continue;
                }

                var id = TweakCatalog.MigrateId(sourceId);
                if (sourceId != id)
                    changed = true;
                if (sourceId == "disable-background-services" && hasCanonicalTelemetryId)
                    continue;
                if (id == "advanced-registry-tuning" && enabled)
                {
                    changed = true;
                    tweaks[id] = false;
                    continue;
                }
                tweaks[id] = enabled;
            }
        }

        if (source.SchemaVersion != PreferencesDefaults.SchemaVersion)
        {
            changed = true;
        }

        var document = new PreferencesDocument(
            SchemaVersion: PreferencesDefaults.SchemaVersion,
            Whitelist: whitelist,
            Games: games,
            MonitorEnabled: source.MonitorEnabled,
            AffinityProfile: affinity,
            GamePriority: priority,
            Tweaks: tweaks,
            UpdatedAt: source.UpdatedAt,
            GameExecutablePaths: gameExecutablePaths);

        return (document, changed);
    }

    private static IReadOnlyList<string> SanitizeList(IReadOnlyList<string>? values, ref bool changed)
    {
        var result = new List<string>();
        if (values is null)
        {
            changed = true;
            return result;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in values)
        {
            if (!TryNormalizeExecutableName(value, out var normalized, out _))
            {
                changed = true;
                continue;
            }

            if (result.Count >= MaxListEntries || !seen.Add(normalized))
            {
                changed = true;
                continue;
            }

            result.Add(normalized);
        }

        return result;
    }

    private static IReadOnlyDictionary<string, string> SanitizeGameExecutablePaths(
        IReadOnlyDictionary<string, string>? paths,
        IReadOnlyList<string> games,
        ref bool changed)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (paths is null)
        {
            changed = true;
            return result;
        }

        foreach (var (rawExecutable, rawPath) in paths)
        {
            if (!TryNormalizeExecutableName(rawExecutable, out var executable, out _) ||
                !games.Contains(executable, StringComparer.OrdinalIgnoreCase) ||
                !TryNormalizeExecutablePath(rawPath, executable, out var normalizedPath))
            {
                changed = true;
                continue;
            }

            if (!string.Equals(rawExecutable, executable, StringComparison.Ordinal) ||
                !string.Equals(rawPath, normalizedPath, StringComparison.Ordinal))
                changed = true;
            result[executable] = normalizedPath;
        }

        return result;
    }

    private static string InvalidEntriesMessage(string field, IReadOnlyList<string> invalidEntries)
    {
        var joined = string.Join(", ", invalidEntries.Select(entry => $"'{entry}'"));
        return invalidEntries.Count == 1
            ? $"Nome de executável inválido em {FieldLabel(field)}: {joined}."
            : $"Nomes de executável inválidos em {FieldLabel(field)}: {joined}.";
    }

    private static string FieldLabel(string field) => field switch
    {
        "whitelist" => "a whitelist",
        "games" => "a lista de jogos",
        _ => "as preferências"
    };
}
