using KOpt.Api.Models;
using KOpt.Api.Services;
using Xunit;

namespace KOpt.Api.Tests;

public class UpgradeAssessmentServiceTests
{
    private readonly UpgradeAssessmentService _service = new();

    [Fact]
    public void Evaluate_WithCompleteBasicMeasurements_StillDoesNotInventValidatedUpgradeRules()
    {
        var hardware = CreateHardware();
        var telemetry = CreateTelemetry(
            cpuUsage: new CpuTelemetry(72, "%", "available", null, "°C", "unavailable"),
            gpu: new GpuTelemetry(
                98,
                "%",
                null,
                "°C",
                8L * 1024 * 1024 * 1024,
                "bytes",
                "available",
                UsageStatus: "available",
                VramStatus: "available"),
            frametime: new FrametimeTelemetry(21, 38, "ms", new[] { 16d, 20d, 38d }, "available", true, "test"));
        var session = CreateActiveSession();

        var result = _service.Evaluate(hardware, telemetry, session);

        Assert.Equal("rules_not_validated", result.Status);
        Assert.Empty(result.Recommendations);
        Assert.Contains(result.Evidence, item => item.Contains("CPU", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Evidence, item => item.Contains("frametime", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.MissingEvidence, item => item.Contains("Capturas repetidas", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.MissingEvidence, item => item.Contains("Placa-mãe", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Evaluate_WithStaleMeasurements_DoesNotCountThemAsEvidence()
    {
        var hardware = CreateHardware();
        var telemetry = new TelemetryResponse(
            DateTimeOffset.UtcNow.AddMinutes(-1),
            new CpuTelemetry(72, "%", "available", null, "°C", "unavailable"),
            new GpuTelemetry(
                98,
                "%",
                null,
                "°C",
                8L * 1024 * 1024 * 1024,
                "bytes",
                "available",
                UsageStatus: "available",
                VramStatus: "available"),
            new FrametimeTelemetry(21, 38, "ms", new[] { 16d, 20d, 38d }, "available", true, "test"));
        var session = CreateActiveSession(DateTimeOffset.UtcNow.AddMinutes(-1));

        var result = _service.Evaluate(hardware, telemetry, session);

        Assert.Equal("insufficient_evidence", result.Status);
        Assert.DoesNotContain(result.Evidence, item => item.Contains("Uso global da CPU", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(result.Evidence, item => item.Contains("GPU e da VRAM", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(result.Evidence, item => item.Contains("frametime", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.MissingEvidence, item => item.Contains("telemetria", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.MissingEvidence, item => item.Contains("sessão", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(result.Recommendations);
    }

    private static HardwareResponse CreateHardware() =>
        new(
            new CpuHardwareInfo("Test CPU", 8, "available", 16, 32L * 1024 * 1024, "available"),
            new MemoryHardwareInfo(32L * 1024 * 1024 * 1024, "available", "DDR5"),
            new GpuHardwareInfo("Test GPU", 16L * 1024 * 1024 * 1024, "available"),
            "available");

    private static TelemetryResponse CreateTelemetry(
        CpuTelemetry cpuUsage,
        GpuTelemetry gpu,
        FrametimeTelemetry frametime) =>
        new(DateTimeOffset.UtcNow, cpuUsage, gpu, frametime);

    private static GameSessionResponse CreateActiveSession(DateTimeOffset? observedAt = null)
    {
        var timestamp = observedAt ?? DateTimeOffset.UtcNow;
        return
        new(
            "active",
            true,
            true,
            2000,
            1,
            0,
            new GameProcessInfo("testgame.exe", 1234, timestamp, timestamp, true),
            null,
            Array.Empty<string>(),
            Array.Empty<string>(),
            Array.Empty<ProcessActionDetail>(),
            null,
            timestamp);
    }
}
