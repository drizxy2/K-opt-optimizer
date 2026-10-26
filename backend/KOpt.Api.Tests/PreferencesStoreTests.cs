using System.Net;
using KOpt.Api.Models;
using KOpt.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace KOpt.Api.Tests;

public sealed class PreferencesStoreTests : IDisposable
{
    private const string ValidDocumentJson = """
        {
          "schemaVersion": 1,
          "whitelist": ["obs.exe"],
          "games": ["cs2.exe"],
          "monitorEnabled": true,
          "affinityProfile": "physical",
          "gamePriority": "high",
          "tweaks": { "hags": true },
          "updatedAt": "2026-09-29T10:00:00+00:00"
        }
        """;

    private readonly string _directory;
    private readonly string _filePath;

    public PreferencesStoreTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "kopt-store-tests", Guid.NewGuid().ToString("n"));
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
    public void Read_WithoutFile_ReturnsDefaultsAndDoesNotCreateFile()
    {
        var snapshot = CreateStore().Read();

        Assert.Equal(PreferencesDefaults.StorageStatusOk, snapshot.StorageStatus);
        Assert.NotNull(snapshot.Document.Whitelist);
        Assert.Empty(snapshot.Document.Whitelist);
        Assert.Empty(snapshot.Document.Games!);
        Assert.False(snapshot.Document.MonitorEnabled);
        Assert.Null(snapshot.Document.UpdatedAt);
        Assert.False(File.Exists(_filePath));
    }

    [Fact]
    public void Mutate_PersistsStateForANewStoreInstance()
    {
        var mutated = CreateStore().Mutate(current => current with { Games = new[] { "cs2.exe" } });
        Assert.NotNull(mutated.Document.UpdatedAt);

        var reloaded = CreateStore().Read();

        Assert.Equal(PreferencesDefaults.StorageStatusOk, reloaded.StorageStatus);
        Assert.Equal(new[] { "cs2.exe" }, reloaded.Document.Games);
        Assert.NotNull(reloaded.Document.Whitelist);
        Assert.Empty(reloaded.Document.Whitelist);
        Assert.NotNull(reloaded.Document.UpdatedAt);
    }

    [Fact]
    public void Mutate_LeavesNoTemporaryFile()
    {
        var store = CreateStore();
        store.Mutate(current => current with { MonitorEnabled = true });

        var files = Directory.GetFiles(_directory).Select(Path.GetFileName).ToArray();

        Assert.Equal(new[] { "preferences.json" }, files);
    }

    [Fact]
    public void Read_InvalidJson_QuarantinesFileAndReportsRecovered()
    {
        File.WriteAllText(_filePath, "{ \"schemaVersion\": 1, oops");

        var snapshot = CreateStore().Read();

        Assert.Equal(PreferencesDefaults.StorageStatusRecovered, snapshot.StorageStatus);
        Assert.Empty(snapshot.Document.Games!);
        Assert.False(File.Exists(_filePath));

        var quarantined = Directory.GetFiles(_directory, "preferences.corrupt-*.json");
        Assert.Single(quarantined);
        Assert.Contains("oops", File.ReadAllText(quarantined[0]));
    }

    [Fact]
    public void Read_UnsupportedSchemaVersion_QuarantinesFile()
    {
        File.WriteAllText(
            _filePath,
            """{ "schemaVersion": 99, "whitelist": ["obs.exe"], "games": [], "monitorEnabled": false, "affinityProfile": "all", "gamePriority": "normal", "tweaks": {} }""");

        var snapshot = CreateStore().Read();

        Assert.Equal(PreferencesDefaults.StorageStatusRecovered, snapshot.StorageStatus);
        Assert.Single(Directory.GetFiles(_directory, "preferences.corrupt-*.json"));
    }

    [Fact]
    public void Read_LockedFile_IsReportedAsUnavailableWithoutReplacingData()
    {
        File.WriteAllText(_filePath, ValidDocumentJson);

        using (new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var exception = Assert.Throws<ApiException>(() => CreateStore().Read());

            Assert.Equal(HttpStatusCode.ServiceUnavailable, exception.StatusCode);
            Assert.Equal(ErrorCodes.PreferencesUnavailable, exception.Code);
        }

        Assert.Equal(ValidDocumentJson, File.ReadAllText(_filePath));
        Assert.Empty(Directory.GetFiles(_directory, "preferences.corrupt-*.json"));
    }

    [Fact]
    public void Mutate_WriteFailure_ThrowsPersistenceFailure()
    {
        var blockingFile = Path.Combine(_directory, "not-a-directory");
        File.WriteAllText(blockingFile, "x");
        var store = new JsonFilePreferencesStore(
            NullLogger<JsonFilePreferencesStore>.Instance,
            Path.Combine(blockingFile, "child", "preferences.json"));

        var exception = Assert.Throws<ApiException>(
            () => store.Mutate(current => current with { MonitorEnabled = true }));

        Assert.Equal(HttpStatusCode.InternalServerError, exception.StatusCode);
        Assert.Equal(ErrorCodes.PreferencesWriteFailed, exception.Code);
    }

    [Fact]
    public async Task Mutate_ConcurrentUpdates_DoNotLoseEntries()
    {
        var store = CreateStore();

        await Task.WhenAll(Enumerable.Range(0, 20).Select(index => Task.Run(() => store.Mutate(current =>
            current with
            {
                Games = (current.Games ?? Array.Empty<string>()).Append($"game{index:D2}.exe").ToArray()
            }))));

        var snapshot = store.Read();

        Assert.Equal(20, snapshot.Document.Games!.Count);
        Assert.Equal(20, snapshot.Document.Games!.Count(game => game.StartsWith("game", StringComparison.Ordinal)));
    }

    [Fact]
    public void Read_PartiallyInvalidFile_KeepsOnlyValidEntries()
    {
        File.WriteAllText(
            _filePath,
            """
            {
              "schemaVersion": 1,
              "whitelist": ["Good.exe", "../evil.exe", "good.EXE", "*.exe"],
              "games": ["cs2.exe"],
              "monitorEnabled": true,
              "affinityProfile": "performance",
              "gamePriority": "turbo",
              "tweaks": { "hags": true, "unknown-tweak": true }
            }
            """);

        var snapshot = CreateStore().Read();

        Assert.Equal(PreferencesDefaults.StorageStatusOk, snapshot.StorageStatus);
        Assert.Equal(new[] { "good.exe" }, snapshot.Document.Whitelist);
        Assert.Equal(new[] { "cs2.exe" }, snapshot.Document.Games);
        Assert.True(snapshot.Document.MonitorEnabled);
        Assert.Equal("all", snapshot.Document.AffinityProfile);
        Assert.Equal("normal", snapshot.Document.GamePriority);
        Assert.True(snapshot.Document.Tweaks!["hags"]);
        Assert.False(snapshot.Document.Tweaks!.ContainsKey("unknown-tweak"));
        Assert.Empty(Directory.GetFiles(_directory, "preferences.corrupt-*.json"));
    }

    [Fact]
    public void Read_ValidFile_LoadsStoredValues()
    {
        File.WriteAllText(_filePath, ValidDocumentJson);

        var snapshot = CreateStore().Read();

        Assert.Equal(PreferencesDefaults.StorageStatusOk, snapshot.StorageStatus);
        Assert.Equal(new[] { "obs.exe" }, snapshot.Document.Whitelist);
        Assert.Equal(new[] { "cs2.exe" }, snapshot.Document.Games);
        Assert.Equal("physical", snapshot.Document.AffinityProfile);
        Assert.Equal("high", snapshot.Document.GamePriority);
        Assert.True(snapshot.Document.Tweaks!["hags"]);
        Assert.NotNull(snapshot.Document.UpdatedAt);
    }

    private JsonFilePreferencesStore CreateStore() =>
        new(NullLogger<JsonFilePreferencesStore>.Instance, _filePath);
}
