using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using KOpt.Api.Models;
using Xunit;

namespace KOpt.Api.Tests;

public sealed class GamesWhitelistEndpointTests : IDisposable
{
    private readonly TestApiFactory _factory = new();
    private readonly HttpClient _client;
    private readonly JsonSerializerOptions _jsonOptions = new() { PropertyNameCaseInsensitive = true };

    public GamesWhitelistEndpointTests()
    {
        _client = _factory.CreateClient();
    }

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task AddGame_NewEntry_ReturnsCreatedAndPersists()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/games", new { executable = "CS2.EXE" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var payload = await response.Content.ReadFromJsonAsync<GamesResponse>(_jsonOptions);
        Assert.NotNull(payload);
        Assert.Contains("cs2.exe", payload.Games);
        Assert.NotNull(payload.UpdatedAt);

        var listed = await _client.GetFromJsonAsync<GamesResponse>("/api/v1/games", _jsonOptions);
        Assert.NotNull(listed);
        Assert.Contains("cs2.exe", listed.Games);

        var preferences = await _client.GetFromJsonAsync<PreferencesResponse>("/api/v1/preferences", _jsonOptions);
        Assert.NotNull(preferences);
        Assert.Contains("cs2.exe", preferences.Games);
    }

    [Fact]
    public async Task AddGame_Duplicate_ReturnsConflict()
    {
        var firstResponse = await _client.PostAsJsonAsync("/api/v1/games", new { executable = "valorant.exe" });
        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);

        var response = await _client.PostAsJsonAsync("/api/v1/games", new { executable = "VALORANT.EXE" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorResponse>(_jsonOptions);
        Assert.NotNull(error);
        Assert.Equal(ErrorCodes.AlreadyExists, error.Code);
    }

    [Fact]
    public async Task AddGame_InvalidName_ReturnsValidationErrorWithDetails()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/games", new { executable = "..\\evil.exe" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(ErrorCodes.ValidationError, json.RootElement.GetProperty("code").GetString());
        Assert.Equal("games", json.RootElement.GetProperty("details").GetProperty("field").GetString());
        Assert.Equal("path_traversal", json.RootElement.GetProperty("details").GetProperty("reason").GetString());
    }

    [Fact]
    public async Task RemoveGame_KnownEntry_IsCaseInsensitiveAndRemovesIt()
    {
        var addResponse = await _client.PostAsJsonAsync("/api/v1/games", new { executable = "Cyberpunk2077.exe" });
        Assert.Equal(HttpStatusCode.Created, addResponse.StatusCode);

        var response = await _client.DeleteAsync("/api/v1/games/Cyberpunk2077.exe");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var payload = await response.Content.ReadFromJsonAsync<GamesResponse>(_jsonOptions);
        Assert.NotNull(payload);
        Assert.DoesNotContain("cyberpunk2077.exe", payload.Games);
        Assert.Empty(payload.Games);
    }

    [Fact]
    public async Task RemoveGame_UnknownEntry_ReturnsNotFound()
    {
        var response = await _client.DeleteAsync("/api/v1/games/unknown.exe");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorResponse>(_jsonOptions);
        Assert.NotNull(error);
        Assert.Equal(ErrorCodes.NotFound, error.Code);
    }

    [Fact]
    public async Task RemoveGame_InvalidName_ReturnsValidationError()
    {
        var response = await _client.DeleteAsync("/api/v1/games/not-an-executable");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorResponse>(_jsonOptions);
        Assert.NotNull(error);
        Assert.Equal(ErrorCodes.ValidationError, error.Code);
    }

    [Fact]
    public async Task Whitelist_AddAndRemove_RoundTrips()
    {
        var created = await _client.PostAsJsonAsync("/api/v1/whitelist", new { executable = "OBS.exe" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var added = await created.Content.ReadFromJsonAsync<WhitelistResponse>(_jsonOptions);
        Assert.NotNull(added);
        Assert.Contains("obs.exe", added.Entries);

        var removed = await _client.DeleteAsync("/api/v1/whitelist/obs.exe");
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        var afterRemoval = await removed.Content.ReadFromJsonAsync<WhitelistResponse>(_jsonOptions);
        Assert.NotNull(afterRemoval);
        Assert.DoesNotContain("obs.exe", afterRemoval.Entries);
    }

    [Fact]
    public async Task Whitelist_DuplicateAndUnknownEntries_ReturnExpectedErrors()
    {
        var first = await _client.PostAsJsonAsync("/api/v1/whitelist", new { executable = "discord.exe" });
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        var duplicate = await _client.PostAsJsonAsync("/api/v1/whitelist", new { executable = "discord.exe" });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        var missing = await _client.DeleteAsync("/api/v1/whitelist/unknown.exe");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task AddGame_WithoutExecutable_ReturnsValidationError()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/games", new { executable = (string?)null });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorResponse>(_jsonOptions);
        Assert.NotNull(error);
        Assert.Equal(ErrorCodes.ValidationError, error.Code);
    }

    [Fact]
    public async Task SetGameExecutablePath_PersistsPathAndSupportsCaseInsensitiveRoutes()
    {
        var path = CreateTemporaryExecutable();
        try
        {
            var created = await _client.PostAsJsonAsync("/api/v1/games", new { executable = "sample.exe" });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);

            var setPath = await _client.PutAsJsonAsync(
                "/api/v1/games/sample.exe/path",
                new { path });

            Assert.Equal(HttpStatusCode.OK, setPath.StatusCode);
            var games = await setPath.Content.ReadFromJsonAsync<GamesResponse>(_jsonOptions);
            Assert.NotNull(games);
            Assert.Equal(Path.GetFullPath(path), games.GameExecutablePaths!["sample.exe"]);

            var status = await _client.GetFromJsonAsync<GameExecutableTweaksResponse>(
                "/api/v1/games/SAMPLE.EXE/tweaks",
                _jsonOptions);
            Assert.NotNull(status);
            Assert.True(status.PathConfigured);
            Assert.True(status.FileExists);
            Assert.Equal("sample.exe", status.Executable);
            Assert.Equal(2, status.Tweaks.Count);

            DeleteTemporaryExecutable(path);
            var missingStatus = await _client.GetFromJsonAsync<GameExecutableTweaksResponse>(
                "/api/v1/games/sample.exe/tweaks",
                _jsonOptions);
            Assert.NotNull(missingStatus);
            Assert.False(missingStatus.FileExists);
        }
        finally
        {
            DeleteTemporaryExecutable(path);
        }
    }

    [Fact]
    public async Task GameExecutableTweakRouteRequiresExplicitConfirmation()
    {
        var path = CreateTemporaryExecutable();
        try
        {
            await _client.PostAsJsonAsync("/api/v1/games", new { executable = "sample.exe" });
            await _client.PutAsJsonAsync("/api/v1/games/sample.exe/path", new { path });

            var response = await _client.PostAsJsonAsync(
                "/api/v1/games/SAMPLE.EXE/tweaks/high-performance-gpu",
                new { enabled = true, informedConfirmation = false, rollbackBackupAcknowledged = true });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var error = await response.Content.ReadFromJsonAsync<ErrorResponse>(_jsonOptions);
            Assert.NotNull(error);
            Assert.Equal(ErrorCodes.ValidationError, error.Code);
        }
        finally
        {
            DeleteTemporaryExecutable(path);
        }
    }

    private static string CreateTemporaryExecutable()
    {
        var directory = Path.Combine(Path.GetTempPath(), "kopt-game-path-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "sample.exe");
        File.WriteAllText(path, string.Empty);
        return path;
    }

    private static void DeleteTemporaryExecutable(string path)
    {
        if (File.Exists(path))
            File.Delete(path);
        var directory = Path.GetDirectoryName(path)!;
        if (Directory.Exists(directory))
            Directory.Delete(directory);
    }
}
