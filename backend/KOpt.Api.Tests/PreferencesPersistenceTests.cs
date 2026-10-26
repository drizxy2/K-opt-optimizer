using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using KOpt.Api.Models;
using Xunit;

namespace KOpt.Api.Tests;

/// <summary>
/// Critério da etapa 6: as preferências permanecem após reiniciar o backend.
/// Duas instâncias de API sobre o mesmo arquivo simulam o ciclo desligar/ligar.
/// </summary>
public sealed class PreferencesPersistenceTests : IDisposable
{
    private readonly string _directory;
    private readonly string _filePath;
    private readonly JsonSerializerOptions _jsonOptions = new() { PropertyNameCaseInsensitive = true };

    public PreferencesPersistenceTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "kopt-persistence-tests", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(_directory);
        _filePath = Path.Combine(_directory, "preferences.json");
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    [Fact]
    public async Task PreferencesSurviveABackendRestart()
    {
        using (var firstRun = new TestApiFactory(_filePath, ownsDirectory: false))
        using (var client = firstRun.CreateClient())
        {
            var update = new UpdatePreferencesRequest(
                Whitelist: new[] { "obs.exe" },
                Games: new[] { "cs2.exe" },
                MonitorEnabled: true,
                AffinityProfile: "physical",
                GamePriority: "high",
                Tweaks: new Dictionary<string, bool> { ["hags"] = true },
                GameExecutablePaths: new Dictionary<string, string>
                {
                    ["cs2.exe"] = Path.Combine(_directory, "cs2.exe")
                });

            var response = await client.PutAsJsonAsync("/api/v1/preferences", update);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        Assert.True(File.Exists(_filePath));

        using (var secondRun = new TestApiFactory(_filePath, ownsDirectory: false))
        using (var client = secondRun.CreateClient())
        {
            var reloaded = await client.GetFromJsonAsync<PreferencesResponse>("/api/v1/preferences", _jsonOptions);

            Assert.NotNull(reloaded);
            Assert.Equal(new[] { "obs.exe" }, reloaded.Whitelist);
            Assert.Equal(new[] { "cs2.exe" }, reloaded.Games);
            Assert.True(reloaded.MonitorEnabled);
            Assert.Equal("physical", reloaded.AffinityProfile);
            Assert.Equal("high", reloaded.GamePriority);
            Assert.True(reloaded.Tweaks["hags"]);
            Assert.Equal(Path.GetFullPath(Path.Combine(_directory, "cs2.exe")), reloaded.GameExecutablePaths!["cs2.exe"]);
            Assert.Equal(PreferencesDefaults.StorageStatusOk, reloaded.StorageStatus);
            Assert.NotNull(reloaded.UpdatedAt);
        }
    }

    [Fact]
    public async Task GameExecutablePathMustMatchRegisteredGameAndIsRemovedWithGame()
    {
        using var factory = new TestApiFactory(_filePath, ownsDirectory: false);
        using var client = factory.CreateClient();
        var update = new UpdatePreferencesRequest(
            Whitelist: null,
            Games: ["cs2.exe"],
            MonitorEnabled: null,
            AffinityProfile: null,
            GamePriority: null,
            Tweaks: null);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/v1/preferences", update)).StatusCode);

        var mismatched = await client.PutAsJsonAsync(
            "/api/v1/games/cs2.exe/path",
            new ExecutablePathRequest(Path.Combine(_directory, "other.exe")));
        Assert.Equal(HttpStatusCode.BadRequest, mismatched.StatusCode);

        var associatedPath = Path.Combine(_directory, "cs2.exe");
        var associated = await client.PutAsJsonAsync(
            "/api/v1/games/cs2.exe/path",
            new ExecutablePathRequest(associatedPath));
        Assert.Equal(HttpStatusCode.OK, associated.StatusCode);

        var removed = await client.DeleteAsync("/api/v1/games/cs2.exe");
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        var preferences = await client.GetFromJsonAsync<PreferencesResponse>("/api/v1/preferences", _jsonOptions);

        Assert.NotNull(preferences);
        Assert.Empty(preferences.Games);
        Assert.Empty(preferences.GameExecutablePaths!);
    }

    [Fact]
    public async Task CorruptFileIsReportedAsRecoveredAfterRestart()
    {
        await File.WriteAllTextAsync(_filePath, "{ \"schemaVersion\": 1, broken");

        using var factory = new TestApiFactory(_filePath, ownsDirectory: false);
        using var client = factory.CreateClient();

        var recovered = await client.GetFromJsonAsync<PreferencesResponse>("/api/v1/preferences", _jsonOptions);

        Assert.NotNull(recovered);
        Assert.Equal(PreferencesDefaults.StorageStatusRecovered, recovered.StorageStatus);
        Assert.Empty(recovered.Games);
        Assert.Single(Directory.GetFiles(_directory, "preferences.corrupt-*.json"));
    }
}
