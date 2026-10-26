using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using KOpt.Api.Models;
using Xunit;

namespace KOpt.Api.Tests;

public class ContractTests : IDisposable
{
    private readonly TestApiFactory _factory = new();
    private readonly HttpClient _client;
    private readonly JsonSerializerOptions _jsonOptions = new() { PropertyNameCaseInsensitive = true };

    public ContractTests()
    {
        _client = _factory.CreateClient();
    }

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task GetHardware_ReturnsValidHardwareStructure()
    {
        var response = await _client.GetAsync("/api/v1/system/hardware");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await response.Content.ReadFromJsonAsync<HardwareResponse>(_jsonOptions);

        Assert.NotNull(data);

        // CPU Invariants
        Assert.False(string.IsNullOrWhiteSpace(data.Cpu.Model));
        Assert.True(data.Cpu.LogicalCores > 0);
        Assert.Contains(data.Cpu.PhysicalCoresStatus, new[] { "available", "unavailable", "unsupported" });
        if (data.Cpu.PhysicalCoresStatus == "available")
        {
            Assert.NotNull(data.Cpu.PhysicalCores);
            Assert.True(data.Cpu.PhysicalCores > 0);
        }
        Assert.Contains(data.Cpu.L3CacheStatus, new[] { "available", "unavailable", "unsupported" });
        if (data.Cpu.L3CacheStatus == "available")
        {
            Assert.NotNull(data.Cpu.L3CacheBytes);
            Assert.True(data.Cpu.L3CacheBytes > 0);
        }

        // Memory Invariants
        Assert.Contains(data.Memory.TotalBytesStatus, new[] { "available", "unavailable", "unsupported" });
        if (data.Memory.TotalBytesStatus == "available")
        {
            Assert.NotNull(data.Memory.TotalBytes);
            Assert.True(data.Memory.TotalBytes > 0);
        }
        Assert.False(string.IsNullOrWhiteSpace(data.Memory.MemoryType));

        // GPU Invariants
        Assert.Contains(data.GpuStatus, new[] { "available", "unavailable", "unsupported" });
        Assert.NotNull(data.Gpus);
        if (data.GpuStatus == "available")
        {
            Assert.NotNull(data.Gpu);
            Assert.NotEmpty(data.Gpus);
            Assert.False(string.IsNullOrWhiteSpace(data.Gpu.Model));
            Assert.All(data.Gpus, gpu => Assert.False(string.IsNullOrWhiteSpace(gpu.Model)));
            Assert.Contains(data.Gpu.VramStatus, new[] { "available", "ambiguous", "unavailable", "unsupported" });
            Assert.Contains(data.Gpu.VramSource, new[]
            {
                "windows_display_driver_registry",
                "windows_wmi_adapter_ram",
                "ambiguous_registry",
                "unavailable"
            });
        }
    }

    [Fact]
    public async Task GetHardware_SimulateUnavailable_ReturnsStandardizedError()
    {
        var response = await _client.GetAsync("/api/v1/system/hardware?simulateUnavailable=true");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorResponse>(_jsonOptions);

        Assert.NotNull(error);
        Assert.Equal("HARDWARE_UNAVAILABLE", error.Code);
        Assert.False(string.IsNullOrWhiteSpace(error.Message));
    }

    [Fact]
    public async Task GetTelemetry_ReturnsSuccessResponseWithUnitsAndTimestamps()
    {
        var response = await _client.GetAsync("/api/v1/system/telemetry");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await response.Content.ReadFromJsonAsync<TelemetryResponse>(_jsonOptions);

        Assert.NotNull(data);
        Assert.True(data.CapturedAt <= DateTimeOffset.UtcNow);

        // CPU Telemetry
        Assert.Equal("%", data.Cpu.UsageUnit);
        Assert.Equal("°C", data.Cpu.TemperatureUnit);
        Assert.Contains(data.Cpu.UsageStatus, new[] { "available", "warming_up", "unavailable", "unsupported" });
        if (data.Cpu.UsageStatus == "available")
        {
            Assert.NotNull(data.Cpu.UsagePercent);
            Assert.True(data.Cpu.UsagePercent >= 0.0 && data.Cpu.UsagePercent <= 100.0);
        }
        else
        {
            Assert.Null(data.Cpu.UsagePercent);
        }

        Assert.Contains(data.Cpu.TemperatureStatus, new[] { "available", "unavailable", "unsupported" });
        if (data.Cpu.TemperatureStatus != "available")
        {
            Assert.Null(data.Cpu.TemperatureCelsius);
        }

        // GPU Telemetry
        Assert.Equal("%", data.Gpu.UsageUnit);
        Assert.Equal("°C", data.Gpu.TemperatureUnit);
        Assert.Equal("bytes", data.Gpu.VramUnit);
        Assert.Contains(data.Gpu.Status, new[] { "available", "warming_up", "unavailable", "unsupported" });
        Assert.Contains(data.Gpu.UsageStatus, new[] { "available", "warming_up", "unavailable", "unsupported" });
        Assert.Contains(data.Gpu.VramStatus, new[] { "available", "warming_up", "unavailable", "unsupported" });
        Assert.Contains(data.Gpu.TemperatureStatus, new[] { "available", "warming_up", "unavailable", "unsupported" });
        Assert.Contains(data.Gpu.ThermalThrottlingStatus, new[] { "available", "warming_up", "unavailable", "unsupported" });
        if (data.Gpu.UsageStatus != "available")
        {
            Assert.Null(data.Gpu.UsagePercent);
        }
        if (data.Gpu.VramStatus != "available")
        {
            Assert.Null(data.Gpu.VramUsedBytes);
        }
        if (data.Gpu.TemperatureStatus != "available")
        {
            Assert.Null(data.Gpu.TemperatureCelsius);
        }
        if (data.Gpu.ThermalThrottlingStatus != "available")
        {
            Assert.Null(data.Gpu.ThermalThrottlingDetected);
        }
        if (data.Gpu.UsageStatus == "available" || data.Gpu.VramStatus == "available")
        {
            Assert.Contains(
                "windows_gpu_performance_counters",
                data.Gpu.Source.Split('+', StringSplitOptions.RemoveEmptyEntries));
        }

        // Frametime Telemetry
        Assert.NotNull(data.Frametime);
        Assert.Equal("ms", data.Frametime.Unit);
        Assert.Equal("no_active_session", data.Frametime.Status);
        Assert.Null(data.Frametime.AverageMs);
        Assert.Null(data.Frametime.P95Ms);
        Assert.Empty(data.Frametime.SamplesMs);
    }

    [Fact]
    public async Task GetTelemetry_SimulateUnavailable_ReturnsStandardizedError()
    {
        var response = await _client.GetAsync("/api/v1/system/telemetry?simulateUnavailable=true");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorResponse>(_jsonOptions);

        Assert.NotNull(error);
        Assert.Equal("TELEMETRY_UNAVAILABLE", error.Code);
    }

    [Fact]
    public async Task GetUpgradeAssessment_DoesNotRecommendFromInsufficientMeasurements()
    {
        var response = await _client.GetAsync("/api/v1/diagnostics/upgrades");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await response.Content.ReadFromJsonAsync<UpgradeAssessmentResponse>(_jsonOptions);

        Assert.NotNull(data);
        Assert.Equal("insufficient_evidence", data.Status);
        Assert.Empty(data.Recommendations);
        Assert.Contains(data.MissingEvidence, item => item.Contains("GPU", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(data.MissingEvidence, item => item.Contains("frametime", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(data.MissingEvidence, item => item.Contains("Capturas repetidas", StringComparison.OrdinalIgnoreCase));
        Assert.True(data.EvaluatedAt <= DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task GetProcesses_ReturnsProcessList()
    {
        var response = await _client.GetAsync("/api/v1/system/processes");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await response.Content.ReadFromJsonAsync<ProcessResponse>(_jsonOptions);

        Assert.NotNull(data);
        Assert.Equal(2, data.Processes.Count);
        Assert.Contains(data.Processes, p =>
            p.Pid == 1234 &&
            p.Name == "test-process" &&
            p.CpuUsagePercent == 12.5 &&
            p.MemoryWorkingSetBytes == 1024 * 1024);
        Assert.Contains(data.Processes, p => p.Pid == 2345 && p.CpuUsagePercent is null);
        Assert.Equal("windows_process_snapshot", data.DataSource);
        Assert.Equal(2, data.SkippedProcessCount);
    }

    [Fact]
    public async Task GetProcesses_SimulateUnavailable_ReturnsStandardizedError()
    {
        var response = await _client.GetAsync("/api/v1/system/processes?simulateUnavailable=true");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorResponse>(_jsonOptions);

        Assert.NotNull(error);
        Assert.Equal("PROCESSES_UNAVAILABLE", error.Code);
    }

    [Fact]
    public async Task GetProcesses_UnavailableSnapshot_ReturnsStandardizedError()
    {
        using var factory = new TestApiFactory(
            Path.Combine(Path.GetTempPath(), "kopt-tests", Guid.NewGuid().ToString("n"), "preferences.json"),
            ownsDirectory: true,
            processSnapshotAvailable: false);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/system/processes");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorResponse>(_jsonOptions);
        Assert.NotNull(error);
        Assert.Equal("PROCESSES_UNAVAILABLE", error.Code);
        Assert.Equal("test_unavailable", JsonDocument.Parse(
            JsonSerializer.Serialize(error.Details)).RootElement.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task GetPreferences_ReturnsDefaultPreferences()
    {
        var response = await _client.GetAsync("/api/v1/preferences");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await response.Content.ReadFromJsonAsync<PreferencesResponse>(_jsonOptions);

        Assert.NotNull(data);
        Assert.Empty(data.Whitelist);
        Assert.Empty(data.Games);
        Assert.False(data.MonitorEnabled);
    }

    [Fact]
    public async Task UpdatePreferences_ValidRequest_UpdatesAndReturnsNewPreferences()
    {
        var updateReq = new UpdatePreferencesRequest(
            Whitelist: new[] { "discord.exe", "obs.exe" },
            Games: new[] { "cs2.exe" },
            MonitorEnabled: true,
            AffinityProfile: "physical",
            GamePriority: "high",
            Tweaks: new Dictionary<string, bool> { ["windows-game-mode"] = true }
        );

        var response = await _client.PutAsJsonAsync("/api/v1/preferences", updateReq);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await response.Content.ReadFromJsonAsync<PreferencesResponse>(_jsonOptions);

        Assert.NotNull(data);
        Assert.Contains("obs.exe", data.Whitelist);
        Assert.Contains("cs2.exe", data.Games);
        Assert.True(data.MonitorEnabled);
        Assert.Equal("physical", data.AffinityProfile);
        Assert.Equal("high", data.GamePriority);
    }

    [Fact]
    public async Task UpdatePreferences_AcceptsLargeGameList()
    {
        var games = Enumerable.Range(0, 2_000).Select(index => $"game{index}.exe").ToArray();
        var updateReq = new UpdatePreferencesRequest(
            Whitelist: null,
            Games: games,
            MonitorEnabled: false,
            AffinityProfile: null,
            GamePriority: null,
            Tweaks: null);

        var response = await _client.PutAsJsonAsync("/api/v1/preferences", updateReq);
        var data = await response.Content.ReadFromJsonAsync<PreferencesResponse>(_jsonOptions);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(data);
        Assert.Equal(2_000, data.Games.Count);
        Assert.Equal("game1999.exe", data.Games[^1]);
    }

    [Fact]
    public async Task UpdatePreferences_InvalidExecutableName_ReturnsValidationError()
    {
        var updateReq = new UpdatePreferencesRequest(
            Whitelist: new[] { "invalid_executable_name" },
            Games: null,
            MonitorEnabled: null,
            AffinityProfile: null,
            GamePriority: null,
            Tweaks: null
        );

        var response = await _client.PutAsJsonAsync("/api/v1/preferences", updateReq);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorResponse>(_jsonOptions);

        Assert.NotNull(error);
        Assert.Equal("VALIDATION_ERROR", error.Code);
        Assert.Contains("invalid_executable_name", error.Message);
    }

    [Fact]
    public async Task GetPreferences_ReturnsStorageMetadataForDefaults()
    {
        var response = await _client.GetAsync("/api/v1/preferences");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await response.Content.ReadFromJsonAsync<PreferencesResponse>(_jsonOptions);

        Assert.NotNull(data);
        Assert.Equal("ok", data.StorageStatus);
        Assert.Null(data.UpdatedAt);
    }

    [Fact]
    public async Task UpdatePreferences_NormalizesExecutableNamesAndChoices()
    {
        var updateReq = new UpdatePreferencesRequest(
            Whitelist: new[] { "OBS.EXE", "obs.exe" },
            Games: new[] { " CS2.exe " },
            MonitorEnabled: null,
            AffinityProfile: "PHYSICAL",
            GamePriority: null,
            Tweaks: null);

        var response = await _client.PutAsJsonAsync("/api/v1/preferences", updateReq);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await response.Content.ReadFromJsonAsync<PreferencesResponse>(_jsonOptions);

        Assert.NotNull(data);
        Assert.Equal(new[] { "obs.exe" }, data.Whitelist);
        Assert.Equal(new[] { "cs2.exe" }, data.Games);
        Assert.Equal("physical", data.AffinityProfile);
        Assert.NotNull(data.UpdatedAt);
    }

    [Fact]
    public async Task UpdatePreferences_InvalidAffinityProfile_ReturnsValidationError()
    {
        var updateReq = new UpdatePreferencesRequest(null, null, null, "performance", null, null);

        var response = await _client.PutAsJsonAsync("/api/v1/preferences", updateReq);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorResponse>(_jsonOptions);

        Assert.NotNull(error);
        Assert.Equal("VALIDATION_ERROR", error.Code);
        Assert.Contains("all, physical, smt", error.Message);
    }

    [Fact]
    public async Task UpdatePreferences_UnknownTweakId_ReturnsValidationErrorWithKnownIds()
    {
        var updateReq = new UpdatePreferencesRequest(
            Whitelist: null,
            Games: null,
            MonitorEnabled: null,
            AffinityProfile: null,
            GamePriority: null,
            Tweaks: new Dictionary<string, bool> { ["unknown-tweak"] = true });

        var response = await _client.PutAsJsonAsync("/api/v1/preferences", updateReq);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("VALIDATION_ERROR", json.RootElement.GetProperty("code").GetString());

        var unknownIds = json.RootElement.GetProperty("details").GetProperty("unknownTweakIds")
            .EnumerateArray()
            .Select(item => item.GetString())
            .ToArray();
        Assert.Contains("unknown-tweak", unknownIds);
    }

    [Fact]
    public async Task UpdatePreferences_MalformedJson_ReturnsStandardizedValidationError()
    {
        using var content = new StringContent("{ \"monitorEnabled\": ", Encoding.UTF8, "application/json");

        var response = await _client.PutAsync("/api/v1/preferences", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("VALIDATION_ERROR", json.RootElement.GetProperty("code").GetString());
    }
}
