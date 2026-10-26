using KOpt.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace KOpt.Api.Tests;

public sealed class WindowsGpuTelemetrySourceTests
{
    [Fact]
    public void AggregatesProcessUsageByEngineAndReturnsTheBusiestEngine()
    {
        var usage = WindowsGpuTelemetrySource.AggregateMaximumEngineUsage(
        [
            ("pid_100_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 31.5),
            ("pid_200_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 28.0),
            ("pid_100_luid_0x0_0x1_phys_0_eng_1_engtype_Copy", 76.0),
            ("pid_200_luid_0x0_0x1_phys_0_eng_1_engtype_Copy", 20.0),
        ]);

        Assert.Equal(96.0, usage);
    }

    [Fact]
    public void IgnoresInvalidGpuEngineCounterValues()
    {
        var usage = WindowsGpuTelemetrySource.AggregateMaximumEngineUsage(
        [
            ("pid_100_luid_0x0_0x1_phys_0_eng_0_engtype_3D", double.NaN),
            ("pid_200_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 101.0),
            ("pid_300_luid_0x0_0x1_phys_0_eng_1_engtype_Copy", 22.5),
        ]);

        Assert.Equal(22.5, usage);
    }

    [Fact]
    public void RejectsInconsistentAggregateAboveOneHundredPercent()
    {
        var usage = WindowsGpuTelemetrySource.AggregateMaximumEngineUsage(
        [
            ("pid_100_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 55.0),
            ("pid_200_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 46.0),
        ]);

        Assert.Null(usage);
    }

    [Fact]
    public void SumsDedicatedMemoryAcrossAdaptersWithoutInventingAnEmptyValue()
    {
        var bytes = WindowsGpuTelemetrySource.SumDedicatedMemory(
        [
            ("luid_0x0_0x1_phys_0", 2L * 1024 * 1024 * 1024),
            ("luid_0x0_0x2_phys_0", 512L * 1024 * 1024),
        ]);
        var empty = WindowsGpuTelemetrySource.SumDedicatedMemory([]);

        Assert.Equal(2L * 1024 * 1024 * 1024 + 512L * 1024 * 1024, bytes);
        Assert.Null(empty);
    }

    [Fact]
    public async Task WindowsSourceReturnsOnlyValidatedCounterSamples()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var source = new WindowsGpuTelemetrySource(
            NullLogger<WindowsGpuTelemetrySource>.Instance);
        var firstSample = source.Read();
        await Task.Delay(TimeSpan.FromMilliseconds(1100));
        var nextSample = source.Read();

        Assert.Contains(firstSample.UsageStatus, new[] { "warming_up", "available", "unavailable" });
        Assert.Contains(nextSample.UsageStatus, new[] { "warming_up", "available", "unavailable" });
        Assert.Contains(nextSample.VramStatus, new[] { "available", "unavailable" });
        if (nextSample.UsageStatus == "available")
        {
            Assert.InRange(nextSample.UsagePercent!.Value, 0, 100);
        }
        else
        {
            Assert.Null(nextSample.UsagePercent);
        }

        if (nextSample.VramStatus != "available")
        {
            Assert.Null(nextSample.VramUsedBytes);
        }

        Assert.Equal(
            nextSample.UsageStatus == "available" || nextSample.VramStatus == "available"
                ? "windows_gpu_performance_counters"
                : "none",
            nextSample.Source);
    }
}
