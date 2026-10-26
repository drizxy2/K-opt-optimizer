using KOpt.Api.Models;
using KOpt.Api.Services;
using Xunit;

namespace KOpt.Api.Tests;

public sealed class OriginalTweakSnapshotStoreTests
{
    [Fact]
    public void SaveIfAbsentPersistsTheFirstSnapshotWithoutOverwritingIt()
    {
        var directory = Path.Combine(Path.GetTempPath(), "kopt-original-snapshot-tests", Guid.NewGuid().ToString("N"));
        var filePath = Path.Combine(directory, "OriginalSettings", "original-settings.json");
        try
        {
            var firstStore = new JsonFileOriginalTweakSnapshotStore(filePath);
            var first = new WindowsTweakOriginalState("test-tweak", "{\"exists\":false}", DateTimeOffset.UtcNow);
            var second = new WindowsTweakOriginalState("test-tweak", "{\"exists\":true}", DateTimeOffset.UtcNow.AddMinutes(1));

            Assert.Equal(first, firstStore.SaveIfAbsent(first));
            Assert.Equal(first, new JsonFileOriginalTweakSnapshotStore(filePath).SaveIfAbsent(second));
            Assert.Equal(first, new JsonFileOriginalTweakSnapshotStore(filePath).Read()["test-tweak"]);

            var persistedText = File.ReadAllText(filePath);
            Assert.Contains("{\\u0022exists\\u0022:false}", persistedText, StringComparison.Ordinal);
            Assert.DoesNotContain("logs", persistedText, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void StoreRejectsAnInvalidExistingFileInsteadOfReplacingIt()
    {
        var directory = Path.Combine(Path.GetTempPath(), "kopt-original-snapshot-tests", Guid.NewGuid().ToString("N"));
        var filePath = Path.Combine(directory, "original-settings.json");
        Directory.CreateDirectory(directory);
        File.WriteAllText(filePath, "{");

        try
        {
            var store = new JsonFileOriginalTweakSnapshotStore(filePath);
            Assert.Throws<System.Text.Json.JsonException>(() =>
                store.SaveIfAbsent(new WindowsTweakOriginalState("test-tweak", "{}", DateTimeOffset.UtcNow)));
            Assert.Equal("{", File.ReadAllText(filePath));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
