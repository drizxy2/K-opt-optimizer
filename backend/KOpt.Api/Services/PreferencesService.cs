using KOpt.Api.Models;

namespace KOpt.Api.Services;

public interface IPreferencesService
{
    PreferencesResponse GetPreferences();
    PreferencesResponse UpdatePreferences(UpdatePreferencesRequest? request);
    PreferencesResponse SetTweakPreference(string id, bool enabled);
    GamesResponse GetGames();
    GamesResponse AddGame(ExecutableRequest? request);
    GamesResponse RemoveGame(string? executable);
    GamesResponse SetGameExecutablePath(string? executable, ExecutablePathRequest? request);
    WhitelistResponse GetWhitelist();
    WhitelistResponse AddWhitelistEntry(ExecutableRequest? request);
    WhitelistResponse RemoveWhitelistEntry(string? executable);
}

/// <summary>
/// Regras de negócio das preferências: valida o que a interface envia e delega a
/// persistência ao <see cref="IPreferencesStore"/>. Jogos e whitelist são visões
/// do mesmo documento, para não divergirem de PUT /preferences.
/// </summary>
public sealed class PreferencesService : IPreferencesService
{
    private readonly IPreferencesStore _store;

    public PreferencesService(IPreferencesStore store)
    {
        _store = store;
    }

    public PreferencesResponse GetPreferences() => ToPreferencesResponse(_store.Read());

    public PreferencesResponse UpdatePreferences(UpdatePreferencesRequest? request)
    {
        if (request is null)
        {
            throw ApiException.Validation(
                "O corpo da requisição não pode ser nulo.",
                new { field = "preferences", reason = "empty_body" });
        }

        var snapshot = _store.Mutate(current => ApplyRequest(current, request));
        return ToPreferencesResponse(snapshot);
    }

    public PreferencesResponse SetTweakPreference(string id, bool enabled)
    {
        if (id != "system-timer-resolution")
            throw ApiException.Validation("Somente a preferência do temporizador pode ser atualizada por este fluxo.");

        var snapshot = _store.Mutate(current =>
        {
            var tweaks = (current.Tweaks ?? TweakCatalog.CreateDefaultStates())
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            tweaks[id] = enabled;
            return current with { Tweaks = tweaks };
        });
        return ToPreferencesResponse(snapshot);
    }

    private static PreferencesDocument ApplyRequest(PreferencesDocument current, UpdatePreferencesRequest request)
    {
        var games = request.Games is null
            ? current.Games ?? Array.Empty<string>()
            : PreferencesValidator.NormalizeExecutableList(request.Games, "games");
        var gamePaths = request.GameExecutablePaths is null
            ? (current.GameExecutablePaths ?? new Dictionary<string, string>())
                .Where(pair => games.Contains(pair.Key, StringComparer.OrdinalIgnoreCase))
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase)
            : PreferencesValidator.NormalizeGameExecutablePaths(request.GameExecutablePaths, games, "gameExecutablePaths");

        return current with
        {
            Whitelist = request.Whitelist is null
                ? current.Whitelist
                : PreferencesValidator.NormalizeExecutableList(request.Whitelist, "whitelist"),
            Games = games,
            GameExecutablePaths = gamePaths,
            MonitorEnabled = request.MonitorEnabled ?? current.MonitorEnabled,
            AffinityProfile = request.AffinityProfile is null
                ? current.AffinityProfile
                : PreferencesValidator.NormalizeChoice(
                    request.AffinityProfile, PreferencesValidator.AllowedAffinityProfiles, "affinityProfile"),
            GamePriority = request.GamePriority is null
                ? current.GamePriority
                : PreferencesValidator.NormalizeChoice(
                    request.GamePriority, PreferencesValidator.AllowedGamePriorities, "gamePriority"),
            Tweaks = request.Tweaks is null
                ? current.Tweaks
                : PreferencesValidator.NormalizeTweaks(request.Tweaks, "tweaks")
        };
    }

    public GamesResponse GetGames() => ToGamesResponse(_store.Read());

    public GamesResponse AddGame(ExecutableRequest? request)
    {
        var executable = PreferencesValidator.RequireExecutableName(request?.Executable, "games");
        var snapshot = _store.Mutate(current =>
        {
            var games = current.Games ?? Array.Empty<string>();
            if (games.Contains(executable, StringComparer.OrdinalIgnoreCase))
            {
                throw ApiException.AlreadyExists(
                    $"{executable} já está cadastrado na lista de jogos.",
                    new { field = "games", executable });
            }

            EnsureListCapacity(games.Count, "games");
            return current with { Games = games.Append(executable).ToArray() };
        });

        return ToGamesResponse(snapshot);
    }

    public GamesResponse RemoveGame(string? executable)
    {
        var normalized = PreferencesValidator.RequireExecutableName(executable, "games");
        var snapshot = _store.Mutate(current =>
        {
            var games = current.Games ?? Array.Empty<string>();
            if (!games.Contains(normalized, StringComparer.OrdinalIgnoreCase))
            {
                throw ApiException.NotFound(
                    $"{normalized} não está cadastrado na lista de jogos.",
                    new { field = "games", executable = normalized });
            }

            return current with
            {
                Games = games.Where(game => !game.Equals(normalized, StringComparison.OrdinalIgnoreCase)).ToArray(),
                GameExecutablePaths = (current.GameExecutablePaths ?? new Dictionary<string, string>())
                    .Where(pair => !pair.Key.Equals(normalized, StringComparison.OrdinalIgnoreCase))
                    .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase)
            };
        });

        return ToGamesResponse(snapshot);
    }

    public GamesResponse SetGameExecutablePath(string? executable, ExecutablePathRequest? request)
    {
        var normalized = PreferencesValidator.RequireExecutableName(executable, "games");
        if (request is null)
            throw ApiException.Validation("O corpo da requisição não pode ser nulo.", new { field = "path" });

        string? normalizedPath = null;
        if (!string.IsNullOrWhiteSpace(request.Path))
        {
            if (!PreferencesValidator.TryNormalizeExecutablePath(request.Path, normalized, out var validatedPath))
            {
                throw ApiException.Validation(
                    $"O caminho associado a {normalized} precisa ser um caminho absoluto para esse executável.",
                    new { field = "path", executable = normalized, reason = "invalid_executable_path" });
            }
            normalizedPath = validatedPath;
        }

        var snapshot = _store.Mutate(current =>
        {
            var games = current.Games ?? Array.Empty<string>();
            if (!games.Contains(normalized, StringComparer.OrdinalIgnoreCase))
            {
                throw ApiException.NotFound(
                    $"{normalized} não está cadastrado na lista de jogos.",
                    new { field = "games", executable = normalized });
            }

            var paths = new Dictionary<string, string>(
                current.GameExecutablePaths ?? new Dictionary<string, string>(),
                StringComparer.OrdinalIgnoreCase);
            if (normalizedPath is null)
                paths.Remove(normalized);
            else
                paths[normalized] = normalizedPath;
            return current with { GameExecutablePaths = paths };
        });

        return ToGamesResponse(snapshot);
    }

    public WhitelistResponse GetWhitelist() => ToWhitelistResponse(_store.Read());

    public WhitelistResponse AddWhitelistEntry(ExecutableRequest? request)
    {
        var executable = PreferencesValidator.RequireExecutableName(request?.Executable, "whitelist");
        var snapshot = _store.Mutate(current =>
        {
            var whitelist = current.Whitelist ?? Array.Empty<string>();
            if (whitelist.Contains(executable, StringComparer.OrdinalIgnoreCase))
            {
                throw ApiException.AlreadyExists(
                    $"{executable} já está na whitelist.",
                    new { field = "whitelist", executable });
            }

            EnsureListCapacity(whitelist.Count, "whitelist");
            return current with { Whitelist = whitelist.Append(executable).ToArray() };
        });

        return ToWhitelistResponse(snapshot);
    }

    public WhitelistResponse RemoveWhitelistEntry(string? executable)
    {
        var normalized = PreferencesValidator.RequireExecutableName(executable, "whitelist");
        var snapshot = _store.Mutate(current =>
        {
            var whitelist = current.Whitelist ?? Array.Empty<string>();
            if (!whitelist.Contains(normalized, StringComparer.OrdinalIgnoreCase))
            {
                throw ApiException.NotFound(
                    $"{normalized} não está na whitelist.",
                    new { field = "whitelist", executable = normalized });
            }

            return current with
            {
                Whitelist = whitelist
                    .Where(entry => !entry.Equals(normalized, StringComparison.OrdinalIgnoreCase))
                    .ToArray()
            };
        });

        return ToWhitelistResponse(snapshot);
    }

    private static void EnsureListCapacity(int count, string field)
    {
        if (count >= PreferencesValidator.MaxListEntries)
        {
            throw ApiException.Validation(
                $"A lista ({field}) atingiu o limite de {PreferencesValidator.MaxListEntries} entradas.",
                new { field, reason = "too_many_entries", maxEntries = PreferencesValidator.MaxListEntries });
        }
    }

    private static PreferencesResponse ToPreferencesResponse(PreferencesSnapshot snapshot) => new(
        Whitelist: snapshot.Document.Whitelist ?? Array.Empty<string>(),
        Games: snapshot.Document.Games ?? Array.Empty<string>(),
        MonitorEnabled: snapshot.Document.MonitorEnabled,
        AffinityProfile: snapshot.Document.AffinityProfile ?? "all",
        GamePriority: snapshot.Document.GamePriority ?? "normal",
        Tweaks: snapshot.Document.Tweaks ?? TweakCatalog.CreateDefaultStates(),
        StorageStatus: snapshot.StorageStatus,
        UpdatedAt: snapshot.Document.UpdatedAt,
        GameExecutablePaths: snapshot.Document.GameExecutablePaths ?? new Dictionary<string, string>());

    private static GamesResponse ToGamesResponse(PreferencesSnapshot snapshot) => new(
        Games: snapshot.Document.Games ?? Array.Empty<string>(),
        StorageStatus: snapshot.StorageStatus,
        UpdatedAt: snapshot.Document.UpdatedAt,
        GameExecutablePaths: snapshot.Document.GameExecutablePaths ?? new Dictionary<string, string>());

    private static WhitelistResponse ToWhitelistResponse(PreferencesSnapshot snapshot) => new(
        Entries: snapshot.Document.Whitelist ?? Array.Empty<string>(),
        StorageStatus: snapshot.StorageStatus,
        UpdatedAt: snapshot.Document.UpdatedAt);
}
