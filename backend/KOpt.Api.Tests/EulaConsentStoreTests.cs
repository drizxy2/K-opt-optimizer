using KOpt.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace KOpt.Api.Tests;

public class EulaConsentStoreTests
{
    [Fact]
    public void Acceptance_PersistsAcrossStoreInstances()
    {
        var directory = Path.Combine(Path.GetTempPath(), "kopt-eula-tests", Guid.NewGuid().ToString("n"));
        var filePath = Path.Combine(directory, "eula-consent.json");

        try
        {
            var firstStore = new JsonFileEulaConsentStore(
                NullLogger<JsonFileEulaConsentStore>.Instance, filePath);
            var accepted = firstStore.Accept(JsonFileEulaConsentStore.CurrentVersion);
            var secondStore = new JsonFileEulaConsentStore(
                NullLogger<JsonFileEulaConsentStore>.Instance, filePath);

            var persisted = secondStore.GetStatus();

            Assert.True(accepted.Accepted);
            Assert.True(persisted.Accepted);
            Assert.Equal(accepted.AcceptedVersion, persisted.AcceptedVersion);
            Assert.Equal(accepted.AcceptedAt, persisted.AcceptedAt);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void AcceptanceForPreviousVersion_DoesNotSatisfyCurrentVersion()
    {
        var directory = Path.Combine(Path.GetTempPath(), "kopt-eula-tests", Guid.NewGuid().ToString("n"));
        var filePath = Path.Combine(directory, "eula-consent.json");

        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(filePath, """{"version":"1.0","acceptedAt":"2026-10-01T00:00:00Z"}""");
            var store = new JsonFileEulaConsentStore(
                NullLogger<JsonFileEulaConsentStore>.Instance, filePath);

            var status = store.GetStatus();

            Assert.False(status.Accepted);
            Assert.Equal("1.0", status.AcceptedVersion);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
