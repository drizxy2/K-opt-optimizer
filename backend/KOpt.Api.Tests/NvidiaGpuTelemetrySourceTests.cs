using KOpt.Api.Services;
using Xunit;

namespace KOpt.Api.Tests;

public sealed class NvidiaGpuTelemetrySourceTests
{
    [Fact]
    public void ReadUsesHottestGpuAndReportsThermalProtectionFlag()
    {
        var api = new FakeNvidiaGpuTelemetryApi(
            "available",
            [
                new NvidiaGpuAdapterTelemetry(61, 0),
                new NvidiaGpuAdapterTelemetry(73, 1)
            ]);
        var source = new NvidiaGpuTelemetrySource(api);

        var reading = source.Read();

        Assert.Equal(73, reading.TemperatureCelsius);
        Assert.Equal("available", reading.TemperatureStatus);
        Assert.True(reading.ThermalThrottlingDetected);
        Assert.Equal("available", reading.ThermalThrottlingStatus);
        Assert.Equal("nvapi", reading.Source);
    }

    [Fact]
    public void ReadReportsNoThermalLimitWhenNvApiReturnsNoReasonFlags()
    {
        var api = new FakeNvidiaGpuTelemetryApi(
            "available",
            [new NvidiaGpuAdapterTelemetry(58, 0)]);
        var source = new NvidiaGpuTelemetrySource(api);

        var reading = source.Read();

        Assert.Equal(58, reading.TemperatureCelsius);
        Assert.False(reading.ThermalThrottlingDetected);
        Assert.Equal("available", reading.ThermalThrottlingStatus);
    }

    [Fact]
    public void ReadKeepsMetricsIndependentWhenOneAdapterLacksTemperature()
    {
        var api = new FakeNvidiaGpuTelemetryApi(
            "available",
            [
                new NvidiaGpuAdapterTelemetry(62, 0),
                new NvidiaGpuAdapterTelemetry(null, 0)
            ]);
        var source = new NvidiaGpuTelemetrySource(api);

        var reading = source.Read();

        Assert.Null(reading.TemperatureCelsius);
        Assert.Equal("unavailable", reading.TemperatureStatus);
        Assert.True(reading.ThermalThrottlingDetected.HasValue);
        Assert.False(reading.ThermalThrottlingDetected);
        Assert.Equal("available", reading.ThermalThrottlingStatus);
    }

    [Fact]
    public void ReadReportsUnsupportedWhenNvApiIsNotPresent()
    {
        var source = new NvidiaGpuTelemetrySource(
            new FakeNvidiaGpuTelemetryApi("unsupported", []));

        var reading = source.Read();

        Assert.Null(reading.TemperatureCelsius);
        Assert.Equal("unsupported", reading.TemperatureStatus);
        Assert.Null(reading.ThermalThrottlingDetected);
        Assert.Equal("unsupported", reading.ThermalThrottlingStatus);
    }

    [Fact]
    public void ReadRejectsAnImplausibleTemperatureWithoutDiscardingOtherMetrics()
    {
        var source = new NvidiaGpuTelemetrySource(
            new FakeNvidiaGpuTelemetryApi(
                "available",
                [new NvidiaGpuAdapterTelemetry(250, 0)]));

        var reading = source.Read();

        Assert.Null(reading.TemperatureCelsius);
        Assert.Equal("unavailable", reading.TemperatureStatus);
        Assert.False(reading.ThermalThrottlingDetected);
        Assert.Equal("available", reading.ThermalThrottlingStatus);
    }

    private sealed class FakeNvidiaGpuTelemetryApi(
        string status,
        IReadOnlyList<NvidiaGpuAdapterTelemetry> adapters) : INvidiaGpuTelemetryApi
    {
        public NvidiaGpuApiReading Read() => new(status, adapters);
    }
}
