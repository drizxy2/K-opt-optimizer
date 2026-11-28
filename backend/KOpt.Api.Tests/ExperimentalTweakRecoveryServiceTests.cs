using KOpt.Api.Models;
using KOpt.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace KOpt.Api.Tests;

public sealed class ExperimentalTweakRecoveryServiceTests
{
    [Fact]
    public async Task CorruptRunStateIsTreatedAsInterruptedAndDoesNotAbortStartup()
    {
        var path = GetTemporaryPath();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, "{not-valid-json");

            var store = new JsonFileExperimentalTweakRunStateStore(path);
            var manager = new RecordingTweakManager();
            var service = new ExperimentalTweakRecoveryService(
                manager,
                store,
                NullLogger<ExperimentalTweakRecoveryService>.Instance);

            await service.StartAsync(CancellationToken.None);

            Assert.Equal(1, manager.RecoveryCount);
            Assert.True(store.WasPreviousRunInterrupted());
            Assert.Contains(
                Directory.GetFiles(Path.GetDirectoryName(path)!),
                file => Path.GetFileName(file).Contains(".corrupt-", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    [Fact]
    public void EmptyRunStateIsTreatedAsInterrupted()
    {
        var path = GetTemporaryPath();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, string.Empty);

            var store = new JsonFileExperimentalTweakRunStateStore(path);

            Assert.True(store.WasPreviousRunInterrupted());
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    [Fact]
    public async Task CleanShutdownDoesNotRestorePersistentExperimentalTweaksOnNextRun()
    {
        var path = GetTemporaryPath();
        try
        {
            var store = new JsonFileExperimentalTweakRunStateStore(path);
            var manager = new RecordingTweakManager();
            var service = new ExperimentalTweakRecoveryService(manager, store, NullLogger<ExperimentalTweakRecoveryService>.Instance);

            await service.StartAsync(CancellationToken.None);
            await service.StopAsync(CancellationToken.None);

            var nextRun = new ExperimentalTweakRecoveryService(
                manager,
                new JsonFileExperimentalTweakRunStateStore(path),
                NullLogger<ExperimentalTweakRecoveryService>.Instance);
            await nextRun.StartAsync(CancellationToken.None);

            Assert.Equal(0, manager.RecoveryCount);
            Assert.True(new JsonFileExperimentalTweakRunStateStore(path).WasPreviousRunInterrupted());
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    [Fact]
    public async Task InterruptedRunRestoresExperimentalTweaksBeforeMarkingCurrentRun()
    {
        var path = GetTemporaryPath();
        try
        {
            var store = new JsonFileExperimentalTweakRunStateStore(path);
            store.MarkRunning();
            var manager = new RecordingTweakManager();
            var service = new ExperimentalTweakRecoveryService(manager, store, NullLogger<ExperimentalTweakRecoveryService>.Instance);

            await service.StartAsync(CancellationToken.None);

            Assert.Equal(1, manager.RecoveryCount);
            Assert.True(store.WasPreviousRunInterrupted());
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    [Fact]
    public async Task FailedRecoveryKeepsInterruptedMarkerForRetry()
    {
        var path = GetTemporaryPath();
        try
        {
            var store = new JsonFileExperimentalTweakRunStateStore(path);
            store.MarkRunning();
            var manager = new RecordingTweakManager
            {
                RecoveryFailure = new InvalidOperationException("Recovery failed.")
            };
            var service = new ExperimentalTweakRecoveryService(manager, store, NullLogger<ExperimentalTweakRecoveryService>.Instance);

            await Assert.ThrowsAsync<InvalidOperationException>(() => service.StartAsync(CancellationToken.None));

            Assert.True(store.WasPreviousRunInterrupted());
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    [Fact]
    public async Task CorruptRunStateIsRetriedAfterFailedRecoveryOnNextStartup()
    {
        var path = GetTemporaryPath();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, "{not-valid-json");

            var failedManager = new RecordingTweakManager
            {
                RecoveryFailure = new InvalidOperationException("Recovery failed.")
            };
            var firstService = new ExperimentalTweakRecoveryService(
                failedManager,
                new JsonFileExperimentalTweakRunStateStore(path),
                NullLogger<ExperimentalTweakRecoveryService>.Instance);

            await Assert.ThrowsAsync<InvalidOperationException>(
                () => firstService.StartAsync(CancellationToken.None));

            var retryManager = new RecordingTweakManager();
            var retryService = new ExperimentalTweakRecoveryService(
                retryManager,
                new JsonFileExperimentalTweakRunStateStore(path),
                NullLogger<ExperimentalTweakRecoveryService>.Instance);

            await retryService.StartAsync(CancellationToken.None);

            Assert.Equal(1, failedManager.RecoveryCount);
            Assert.Equal(1, retryManager.RecoveryCount);
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    private static string GetTemporaryPath() =>
        Path.Combine(Path.GetTempPath(), "KOptTests", Guid.NewGuid().ToString("N"), "experimental-run-state.json");

    private static void DeleteTemporaryDirectory(string path)
    {
        var directory = Path.GetDirectoryName(path)!;
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }

    private sealed class RecordingTweakManager : IWindowsTweakManager
    {
        public int RecoveryCount { get; private set; }
        public Exception? RecoveryFailure { get; init; }

        public WindowsTweaksResponse GetStatus() => new([]);
        public GameExecutableTweaksResponse GetGameExecutableStatus(string executable, string? executablePath) =>
            throw new NotSupportedException();
        public void InitializeOriginalSnapshots() { }

        public WindowsTweakOperationResponse Apply(string id, ApplyWindowsTweakRequest? request) =>
            throw new NotSupportedException();
        public WindowsTweakOperationResponse ApplyToGameExecutable(
            string executable,
            string? executablePath,
            string id,
            ApplyWindowsTweakRequest? request) => throw new NotSupportedException();

        public void RestoreExperimentalTweaks()
        {
            RecoveryCount++;
            if (RecoveryFailure is not null)
                throw RecoveryFailure;
        }
    }
}
