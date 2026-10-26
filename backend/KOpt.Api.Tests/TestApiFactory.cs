using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using KOpt.Api.Models;
using KOpt.Api.Services;

namespace KOpt.Api.Tests;

/// <summary>
/// Fábrica de API que isola o arquivo de preferências em um diretório temporário,
/// evitando que os testes leiam ou escrevam no perfil do usuário e garantindo
/// estado inicial limpo para cada teste.
/// </summary>
public class TestApiFactory : WebApplicationFactory<Program>
{
    public const string TestHostShutdownToken = "test-host-token";
    private readonly bool _ownsDirectory;

    private readonly bool _eulaConsentAccepted;
    private readonly bool _processSnapshotAvailable;

    public TestApiFactory(bool eulaConsentAccepted = true)
        : this(
            Path.Combine(Path.GetTempPath(), "kopt-tests", Guid.NewGuid().ToString("n"), "preferences.json"),
            ownsDirectory: true,
            eulaConsentAccepted,
            processSnapshotAvailable: true)
    {
    }

    public TestApiFactory(
        string preferencesFilePath,
        bool ownsDirectory,
        bool eulaConsentAccepted = true,
        bool processSnapshotAvailable = true)
    {
        PreferencesFilePath = preferencesFilePath;
        _ownsDirectory = ownsDirectory;
        _eulaConsentAccepted = eulaConsentAccepted;
        _processSnapshotAvailable = processSnapshotAvailable;

        if (!ownsDirectory)
        {
            return;
        }

        var directory = Path.GetDirectoryName(preferencesFilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }

    public string PreferencesFilePath { get; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("KOpt:PreferencesFilePath", PreferencesFilePath);
        builder.ConfigureAppConfiguration(configuration =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["KOpt:PreferencesFilePath"] = PreferencesFilePath,
                ["KOpt:HostShutdownToken"] = TestHostShutdownToken
            }));
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IProcessStateJournal>();
            services.AddSingleton<IProcessStateJournal>(
                _ => new JsonFileProcessStateJournal($"{PreferencesFilePath}.process-state.json"));
            services.RemoveAll<IProcessSnapshotProvider>();
            services.AddSingleton<IProcessSnapshotProvider>(
                _ => new TestProcessSnapshotProvider(_processSnapshotAvailable));
            services.RemoveAll<IWindowsTweakJournal>();
            services.AddSingleton<IWindowsTweakJournal>(
                _ => new JsonFileWindowsTweakJournal($"{PreferencesFilePath}.tweak-state.json"));
            services.RemoveAll<IOriginalTweakSnapshotStore>();
            services.AddSingleton<IOriginalTweakSnapshotStore>(
                _ => new JsonFileOriginalTweakSnapshotStore($"{PreferencesFilePath}.original-settings.json"));
            services.RemoveAll<IExperimentalTweakRunStateStore>();
            services.AddSingleton<IExperimentalTweakRunStateStore>(
                _ => new JsonFileExperimentalTweakRunStateStore($"{PreferencesFilePath}.experimental-run-state.json"));
            services.RemoveAll<IWindowsTweakAdapter>();
            services.AddSingleton<IWindowsTweakAdapter, TestWindowsTweakAdapter>();
            services.RemoveAll<IEulaConsentStore>();
            services.AddSingleton<IEulaConsentStore>(_ => new TestEulaConsentStore(_eulaConsentAccepted));
            services.RemoveAll<IGlobalTimerResolutionService>();
            services.AddSingleton<TestGlobalTimerResolutionService>();
            services.AddSingleton<IGlobalTimerResolutionService>(provider =>
                provider.GetRequiredService<TestGlobalTimerResolutionService>());
        });
    }

    public sealed class TestWindowsTweakAdapter : IWindowsTweakAdapter
    {
        private bool _diagTrackPaused;

        public string GetObservedState(string id) =>
            id switch
            {
                "hags" or "windows-game-mode" or "high-performance-power-plan" => "enabled",
                "telemetry-service-pause" => _diagTrackPaused ? "enabled" : "disabled",
                "advanced-registry-tuning" => "pending_validation",
                _ => "unavailable"
            };

        public bool IsAvailable(string id, out string? limitation)
        {
            var allowed = id is "windows-game-mode" or "high-performance-power-plan" or "telemetry-service-pause";
            limitation = allowed ? null : "test helper unavailable";
            return allowed;
        }

        public string CaptureOriginalState(string id) =>
            id == "telemetry-service-pause"
                ? System.Text.Json.JsonSerializer.Serialize(new DiagTrackServiceSnapshot(2, true))
                : "mock-original";

        public bool IsOriginalState(string id, string snapshotJson) =>
            id == "telemetry-service-pause" && !_diagTrackPaused &&
            System.Text.Json.JsonSerializer.Deserialize<DiagTrackServiceSnapshot>(snapshotJson) ==
            new DiagTrackServiceSnapshot(2, true);

        public bool IsSnapshotDesiredState(string id, string snapshotJson, bool enabled) =>
            id == "telemetry-service-pause" &&
            (System.Text.Json.JsonSerializer.Deserialize<DiagTrackServiceSnapshot>(snapshotJson) ==
                new DiagTrackServiceSnapshot(4, false)) == enabled;

        public void Enable(string id)
        {
            if (id == "telemetry-service-pause")
                _diagTrackPaused = true;
        }

        public void EnableWithSnapshot(string id, string snapshotJson) => Enable(id);

        public void Restore(string id, string snapshotJson)
        {
            if (id == "telemetry-service-pause")
                _diagTrackPaused = false;
        }
    }

    public sealed class TestProcessSnapshotProvider(bool available) : IProcessSnapshotProvider
    {
        public ProcessSnapshot Read() => available
            ? new ProcessSnapshot(
                [
                    new ProcessSnapshotEntry(1234, "test-process", 1024 * 1024, "Normal", 12.5),
                    new ProcessSnapshotEntry(2345, "warming-process", 2 * 1024 * 1024, "BelowNormal")
                ],
                SkippedCount: 2,
                Status: ProcessSnapshotStatuses.Available,
                FailureReason: null,
                DurationMs: 1.25)
            : new ProcessSnapshot(
                Array.Empty<ProcessSnapshotEntry>(),
                SkippedCount: 0,
                Status: ProcessSnapshotStatuses.Unavailable,
                FailureReason: "test_unavailable",
                DurationMs: 1.25);
    }

    public sealed class TestGlobalTimerResolutionService : IGlobalTimerResolutionService
    {
        public bool Enabled { get; private set; }
        public bool Unavailable { get; set; }

        public Task<TimerResolutionResponse> GetStatusAsync(CancellationToken cancellationToken)
        {
            if (Unavailable)
                throw new TimerResolutionServiceUnavailableException("Timer service test failure.", new IOException());
            return Task.FromResult(new TimerResolutionResponse(Enabled, Enabled, null));
        }

        public Task<TimerResolutionResponse> SetEnabledAsync(bool enabled, CancellationToken cancellationToken)
        {
            if (Unavailable)
                throw new TimerResolutionServiceUnavailableException("Timer service test failure.", new IOException());
            Enabled = enabled;
            return Task.FromResult(new TimerResolutionResponse(Enabled, Enabled, null));
        }
    }

    private sealed class TestEulaConsentStore(bool accepted) : IEulaConsentStore
    {
        private bool _accepted = accepted;
        private DateTimeOffset? _acceptedAt = accepted ? DateTimeOffset.UtcNow : null;

        public EulaConsentStatus GetStatus() =>
            new(_accepted, JsonFileEulaConsentStore.CurrentVersion,
                _accepted ? JsonFileEulaConsentStore.CurrentVersion : null, _acceptedAt);

        public EulaConsentStatus Accept(string? version)
        {
            if (!string.Equals(version, JsonFileEulaConsentStore.CurrentVersion, StringComparison.Ordinal))
            {
                throw KOpt.Api.Models.ApiException.Validation("Versão do termo inválida.");
            }

            _accepted = true;
            _acceptedAt = DateTimeOffset.UtcNow;
            return GetStatus();
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing || !_ownsDirectory)
        {
            return;
        }

        try
        {
            var directory = Path.GetDirectoryName(PreferencesFilePath);
            if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (IOException)
        {
            // Limpeza best-effort: algum handle do host pode ainda estar sendo liberado.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
