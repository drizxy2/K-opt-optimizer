using KOpt.Api.Models;
using KOpt.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace KOpt.Api.Tests;

public class TelemetryServiceTests
{
    [Fact]
    public async Task SamplingReallyStopsWhileIdle()
    {
        var sampler = new SequencedCpuUsageSampler();
        using var service = CreateService(sampler);
        await service.StartAsync(CancellationToken.None);

        try
        {
            var initialTelemetry = service.LatestTelemetrySnapshot;
            service.GetLatestTelemetry();
            await WaitUntilAsync(
                () => service.LatestTelemetrySnapshot.Cpu.UsageStatus == "available",
                TimeSpan.FromSeconds(2));

            await Task.Delay(TimeSpan.FromSeconds(7));
            Assert.False(service.IsSamplingActive);

            var idleSampleCount = sampler.ReadCount;
            var idleTelemetry = service.LatestTelemetrySnapshot;
            await Task.Delay(TimeSpan.FromSeconds(1.2));

            Assert.Equal(idleSampleCount, sampler.ReadCount);
            Assert.Equal(idleTelemetry.CapturedAt, service.LatestTelemetrySnapshot.CapturedAt);
            Assert.True(idleTelemetry.CapturedAt > initialTelemetry.CapturedAt);
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task ResumeDoesNotReportFictitiousZero()
    {
        var sampler = new SequencedCpuUsageSampler();
        using var service = CreateService(sampler);
        await service.StartAsync(CancellationToken.None);

        try
        {
            service.GetLatestTelemetry();
            await WaitUntilAsync(
                () => service.LatestTelemetrySnapshot.Cpu.UsageStatus == "available",
                TimeSpan.FromSeconds(2));

            await Task.Delay(TimeSpan.FromSeconds(7));
            Assert.False(service.IsSamplingActive);

            var readsBeforeResume = sampler.ReadCount;
            var resumedResponse = service.GetLatestTelemetry();
            Assert.Equal("warming_up", resumedResponse.Cpu.UsageStatus);
            Assert.Null(resumedResponse.Cpu.UsagePercent);

            await WaitUntilAsync(
                () => sampler.ReadCount > readsBeforeResume,
                TimeSpan.FromSeconds(1.5));
            var firstResumedSample = service.LatestTelemetrySnapshot;
            Assert.Equal("warming_up", firstResumedSample.Cpu.UsageStatus);
            Assert.Null(firstResumedSample.Cpu.UsagePercent);

            var readsAfterWarmup = sampler.ReadCount;
            await WaitUntilAsync(
                () => sampler.ReadCount > readsAfterWarmup,
                TimeSpan.FromSeconds(1.5));
            var availableSample = service.LatestTelemetrySnapshot;
            Assert.Equal("available", availableSample.Cpu.UsageStatus);
            Assert.NotNull(availableSample.Cpu.UsagePercent);
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task SamplerFailureReportsUnavailableWithoutSpinning()
    {
        var sampler = new FailingCpuUsageSampler();
        using var service = CreateService(sampler);
        await service.StartAsync(CancellationToken.None);

        try
        {
            service.GetLatestTelemetry();
            await WaitUntilAsync(
                () => service.LatestTelemetrySnapshot.Cpu.UsageStatus == "unavailable",
                TimeSpan.FromSeconds(1.5));
            Assert.Null(service.LatestTelemetrySnapshot.Cpu.UsagePercent);

            await WaitUntilAsync(
                () => sampler.ReadCount >= 2,
                TimeSpan.FromSeconds(1.5));

            var readTimes = sampler.ReadTimes;
            Assert.True(readTimes.Count >= 2);
            Assert.True(
                (readTimes[1] - readTimes[0]).TotalMilliseconds >= 800,
                $"Samples were only { (readTimes[1] - readTimes[0]).TotalMilliseconds } ms apart.");
            Assert.True(sampler.ReadCount <= 3);
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task SamplingPublishesAvailableGpuUsageAndMemory()
    {
        var gpuSource = new AvailableGpuTelemetrySource();
        using var service = CreateService(new SequencedCpuUsageSampler(), gpuSource);
        await service.StartAsync(CancellationToken.None);

        try
        {
            service.GetLatestTelemetry();
            await WaitUntilAsync(
                () => service.LatestTelemetrySnapshot.Gpu.UsageStatus == "available",
                TimeSpan.FromSeconds(1.5));

            var gpu = service.LatestTelemetrySnapshot.Gpu;
            Assert.Equal(46.2, gpu.UsagePercent);
            Assert.Equal(2L * 1024 * 1024 * 1024, gpu.VramUsedBytes);
            Assert.Equal("available", gpu.VramStatus);
            Assert.Equal("windows_gpu_performance_counters", gpu.Source);
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task UnavailableGpuSourceKeepsMetricsNull()
    {
        using var service = CreateService(new SequencedCpuUsageSampler(), new NoGpuTelemetrySource());
        await service.StartAsync(CancellationToken.None);

        try
        {
            service.GetLatestTelemetry();
            await WaitUntilAsync(
                () => service.LatestTelemetrySnapshot.Gpu.Status == "unavailable",
                TimeSpan.FromSeconds(1.5));

            var gpu = service.LatestTelemetrySnapshot.Gpu;
            Assert.Null(gpu.UsagePercent);
            Assert.Null(gpu.VramUsedBytes);
            Assert.Null(gpu.TemperatureCelsius);
            Assert.Equal("unavailable", gpu.UsageStatus);
            Assert.Equal("unavailable", gpu.VramStatus);
            Assert.Equal("unavailable", gpu.TemperatureStatus);
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task UnsupportedGpuSourceIsReportedWithoutMetrics()
    {
        using var service = CreateService(new SequencedCpuUsageSampler(), new UnsupportedGpuTelemetrySource());
        await service.StartAsync(CancellationToken.None);

        try
        {
            service.GetLatestTelemetry();
            await WaitUntilAsync(
                () => service.LatestTelemetrySnapshot.Gpu.Status == "unsupported",
                TimeSpan.FromSeconds(1.5));

            var gpu = service.LatestTelemetrySnapshot.Gpu;
            Assert.Null(gpu.UsagePercent);
            Assert.Null(gpu.VramUsedBytes);
            Assert.Equal("unsupported", gpu.UsageStatus);
            Assert.Equal("unsupported", gpu.VramStatus);
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task SamplingPublishesNvidiaTemperatureAndThermalLimitSeparately()
    {
        using var service = CreateService(
            new SequencedCpuUsageSampler(),
            new NoGpuTelemetrySource(),
            new AvailableGpuVendorTelemetrySource());
        await service.StartAsync(CancellationToken.None);

        try
        {
            service.GetLatestTelemetry();
            await WaitUntilAsync(
                () => service.LatestTelemetrySnapshot.Gpu.ThermalThrottlingStatus == "available",
                TimeSpan.FromSeconds(1.5));

            var gpu = service.LatestTelemetrySnapshot.Gpu;
            Assert.Equal(74, gpu.TemperatureCelsius);
            Assert.Equal("available", gpu.TemperatureStatus);
            Assert.Equal("nvapi", gpu.TemperatureSource);
            Assert.True(gpu.ThermalThrottlingDetected);
            Assert.Equal("available", gpu.ThermalThrottlingStatus);
            Assert.Equal("nvapi", gpu.ThermalThrottlingSource);
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }
    }

    private static TelemetryService CreateService(
        ICpuUsageSampler sampler,
        IGpuTelemetrySource? gpuTelemetrySource = null,
        IGpuVendorTelemetrySource? gpuVendorTelemetrySource = null) =>
        new(
            NullLogger<TelemetryService>.Instance,
            sampler,
            gpuTelemetrySource ?? new NoGpuTelemetrySource(),
            new NoSessionFrameTimeSource(),
            new NoSessionMonitor(),
            gpuVendorTelemetrySource);

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(20));
        }

        Assert.Fail($"Condition was not met within {timeout}.");
    }

    private sealed class SequencedCpuUsageSampler : ICpuUsageSampler
    {
        private int _readCount;
        private int _readsSinceReset;

        public int ReadCount => Volatile.Read(ref _readCount);

        public CpuUsageReading Read()
        {
            Interlocked.Increment(ref _readCount);
            return Interlocked.Increment(ref _readsSinceReset) == 1
                ? new CpuUsageReading(null, "warming_up")
                : new CpuUsageReading(23.4, "available");
        }

        public void Reset() => Interlocked.Exchange(ref _readsSinceReset, 0);
    }

    private sealed class FailingCpuUsageSampler : ICpuUsageSampler
    {
        private int _readCount;
        private readonly List<DateTimeOffset> _readTimes = [];
        private readonly object _readTimesLock = new();

        public int ReadCount => Volatile.Read(ref _readCount);

        public IReadOnlyList<DateTimeOffset> ReadTimes
        {
            get
            {
                lock (_readTimesLock)
                {
                    return _readTimes.ToArray();
                }
            }
        }

        public CpuUsageReading Read()
        {
            Interlocked.Increment(ref _readCount);
            lock (_readTimesLock)
            {
                _readTimes.Add(DateTimeOffset.UtcNow);
            }
            throw new InvalidOperationException("Test sampler failure.");
        }

        public void Reset()
        {
        }
    }

    private sealed class NoSessionFrameTimeSource : IFrameTimeTelemetrySource
    {
        public FrametimeTelemetry Read(int? processId) =>
            new(null, null, "ms", Array.Empty<double>(), "no_active_session");
    }

    private sealed class NoGpuTelemetrySource : IGpuTelemetrySource
    {
        public GpuTelemetryReading Read() => GpuTelemetryReading.Unavailable;
        public void Reset() { }
    }

    private sealed class AvailableGpuTelemetrySource : IGpuTelemetrySource
    {
        public GpuTelemetryReading Read() =>
            new(46.2, "available", 2L * 1024 * 1024 * 1024, "available", "windows_gpu_performance_counters");

        public void Reset() { }
    }

    private sealed class UnsupportedGpuTelemetrySource : IGpuTelemetrySource
    {
        public GpuTelemetryReading Read() => GpuTelemetryReading.Unsupported;
        public void Reset() { }
    }

    private sealed class AvailableGpuVendorTelemetrySource : IGpuVendorTelemetrySource
    {
        public GpuVendorTelemetryReading Read() =>
            new(74, "available", true, "available", "nvapi", "nvapi", "nvapi");
    }

    private sealed class NoSessionMonitor : IGameSessionMonitor
    {
        public GameSessionResponse GetState() => GetStateSnapshot();
        public GameSessionResponse GetStateSnapshot() => new(
            "idle",
            false,
            true,
            10_000,
            null,
            0,
            null,
            null,
            Array.Empty<string>(),
            Array.Empty<string>(),
            Array.Empty<ProcessActionDetail>(),
            null,
            DateTimeOffset.UtcNow);
        public GameSessionResponse StartSession(StartGameSessionRequest request) => throw new NotSupportedException();
        public GameSessionResponse EndSession() => throw new NotSupportedException();
        public void RecordConsumerActivity() { }
    }
}
