using System.Runtime.Versioning;
using KOpt.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace KOpt.Api.Tests;

public sealed class WindowsNvidiaGpuTelemetryApiIntegrationTests
{
    [WindowsNvidiaGpuTelemetryFact]
    [SupportedOSPlatform("windows")]
    public void NvApiReadsGpuTemperatureAndThermalProtectionWithoutChangingSettings()
    {
        using var api = new WindowsNvidiaGpuTelemetryApi(
            NullLogger<WindowsNvidiaGpuTelemetryApi>.Instance);

        var reading = api.Read();

        Assert.Equal("available", reading.Status);
        Assert.NotEmpty(reading.Adapters);
        Assert.All(reading.Adapters, adapter =>
        {
            var temperature = Assert.IsType<int>(adapter.CoreTemperatureCelsius);
            Assert.InRange(temperature, 0, 150);
            Assert.NotNull(adapter.PerformanceDecreaseReasons);
        });
    }

    private sealed class WindowsNvidiaGpuTelemetryFactAttribute : FactAttribute
    {
        public WindowsNvidiaGpuTelemetryFactAttribute()
        {
            if (!OperatingSystem.IsWindows())
            {
                Skip = "This integration test requires Windows.";
            }
            else if (!string.Equals(
                         Environment.GetEnvironmentVariable("KOPT_RUN_NVAPI_INTEGRATION_TESTS"),
                         "1",
                         StringComparison.Ordinal))
            {
                Skip = "Set KOPT_RUN_NVAPI_INTEGRATION_TESTS=1 to query the installed NVIDIA driver.";
            }
        }
    }
}
