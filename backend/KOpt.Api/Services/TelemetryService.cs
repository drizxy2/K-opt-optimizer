using KOpt.Api.Models;

namespace KOpt.Api.Services;

public interface ITelemetryService
{
    TelemetryResponse GetLatestTelemetry();
    void RecordConsumerActivity();
    bool IsSamplingActive { get; }
}

public class TelemetryService : ITelemetryService, IHostedService, IDisposable
{
    private readonly ILogger<TelemetryService> _logger;
    private readonly ICpuUsageSampler _cpuUsageSampler;
    private readonly IGpuTelemetrySource _gpuTelemetrySource;
    private readonly IGpuVendorTelemetrySource _gpuVendorTelemetrySource;
    private readonly IFrameTimeTelemetrySource _frameTimeTelemetrySource;
    private readonly IGameSessionMonitor _gameSessionMonitor;
    private readonly TimeSpan _activeSampleInterval = TimeSpan.FromMilliseconds(1000);
    private readonly TimeSpan _idleCheckInterval = TimeSpan.FromSeconds(5);
    private readonly TimeSpan _consumerInactivityTimeout = TimeSpan.FromSeconds(5);
    private readonly SemaphoreSlim _wakeupSignal = new(0, 1);
    private readonly object _stateLock = new();

    private CancellationTokenSource? _cts;
    private Task? _backgroundTask;
    private DateTimeOffset _lastConsumerActivity = DateTimeOffset.MinValue;
    private TelemetryResponse _latestTelemetry;
    private bool _samplingWasActive;
    private bool _disposed;

    public bool IsSamplingActive
    {
        get
        {
            lock (_stateLock)
            {
                return IsSamplingActiveLocked(DateTimeOffset.UtcNow);
            }
        }
    }

    internal TelemetryResponse LatestTelemetrySnapshot
    {
        get
        {
            lock (_stateLock)
            {
                return _latestTelemetry;
            }
        }
    }

    public TelemetryService(
        ILogger<TelemetryService> logger,
        ICpuUsageSampler cpuUsageSampler,
        IGpuTelemetrySource gpuTelemetrySource,
        IFrameTimeTelemetrySource frameTimeTelemetrySource,
        IGameSessionMonitor gameSessionMonitor,
        IGpuVendorTelemetrySource? gpuVendorTelemetrySource = null)
    {
        _logger = logger;
        _cpuUsageSampler = cpuUsageSampler;
        _gpuTelemetrySource = gpuTelemetrySource;
        _gpuVendorTelemetrySource = gpuVendorTelemetrySource ?? NoGpuVendorTelemetrySource.Instance;
        _frameTimeTelemetrySource = frameTimeTelemetrySource;
        _gameSessionMonitor = gameSessionMonitor;
        _latestTelemetry = CreateInitialTelemetry();
    }

    public TelemetryResponse GetLatestTelemetry()
    {
        lock (_stateLock)
        {
            RecordConsumerActivityLocked();
            return _latestTelemetry;
        }
    }

    public void RecordConsumerActivity()
    {
        lock (_stateLock)
        {
            RecordConsumerActivityLocked();
        }
    }

    private void RecordConsumerActivityLocked()
    {
        var now = DateTimeOffset.UtcNow;
        var wasIdle = !IsSamplingActiveLocked(now);
        _lastConsumerActivity = now;

        if (!wasIdle || _disposed)
        {
            return;
        }

        _cpuUsageSampler.Reset();
        _gpuTelemetrySource.Reset();
        _samplingWasActive = false;
        _latestTelemetry = CreateInitialTelemetry();
        if (_wakeupSignal.CurrentCount == 0)
        {
            _wakeupSignal.Release();
        }
    }

    private bool IsSamplingActiveLocked(DateTimeOffset now) =>
        now - _lastConsumerActivity <= _consumerInactivityTimeout;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Starting TelemetryService background sampling loop...");
        _cts = new CancellationTokenSource();
        _backgroundTask = SamplingLoopAsync(_cts.Token);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Stopping TelemetryService background sampling loop...");
        CancellationTokenSource? cts;
        Task? backgroundTask;
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            cts = _cts;
            backgroundTask = _backgroundTask;
        }

        if (cts is null)
        {
            return;
        }

        cts.Cancel();
        if (backgroundTask is not null)
        {
            try
            {
                await backgroundTask.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                await backgroundTask;
                throw;
            }
        }
    }

    private async Task SamplingLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var delayTime = _activeSampleInterval;
            try
            {
                lock (_stateLock)
                {
                    var now = DateTimeOffset.UtcNow;
                    if (IsSamplingActiveLocked(now))
                    {
                        _samplingWasActive = true;
                        _latestTelemetry = CollectSample(now);
                        delayTime = _activeSampleInterval;
                    }
                    else
                    {
                        if (_samplingWasActive)
                        {
                            _cpuUsageSampler.Reset();
                            _gpuTelemetrySource.Reset();
                            _samplingWasActive = false;
                        }

                        delayTime = _idleCheckInterval;
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error occurred during telemetry collection sample.");
                lock (_stateLock)
                {
                    _latestTelemetry = CreateUnavailableTelemetry(DateTimeOffset.UtcNow);
                }
                delayTime = _activeSampleInterval;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                await _wakeupSignal.WaitAsync(delayTime, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private TelemetryResponse CollectSample(DateTimeOffset capturedAt)
    {
        var cpuTelemetry = _cpuUsageSampler.Read();
        var gpuTelemetry = _gpuTelemetrySource.Read();
        var gpuVendorTelemetry = _gpuVendorTelemetrySource.Read();
        return CreateTelemetry(capturedAt, cpuTelemetry, gpuTelemetry, gpuVendorTelemetry);
    }

    private TelemetryResponse CreateTelemetry(
        DateTimeOffset capturedAt,
        CpuUsageReading cpuUsage,
        GpuTelemetryReading gpuUsage,
        GpuVendorTelemetryReading gpuVendorUsage)
    {
        var cpuTelemetry = new CpuTelemetry(
            UsagePercent: cpuUsage.UsagePercent,
            UsageUnit: "%",
            UsageStatus: cpuUsage.Status,
            TemperatureCelsius: null,
            TemperatureUnit: "°C",
            TemperatureStatus: "unavailable"
        );

        var hasGpuMetric = gpuUsage.UsageStatus == "available" ||
            gpuUsage.VramStatus == "available" ||
            gpuVendorUsage.TemperatureStatus == "available" ||
            gpuVendorUsage.ThermalThrottlingStatus == "available";
        var gpuStatus = hasGpuMetric
            ? "available"
            : gpuUsage.UsageStatus == "warming_up" || gpuUsage.VramStatus == "warming_up"
                ? "warming_up"
                : gpuUsage.UsageStatus == "unsupported" && gpuUsage.VramStatus == "unsupported"
                    ? "unsupported"
                    : "unavailable";
        var gpuTelemetry = new GpuTelemetry(
            UsagePercent: gpuUsage.UsagePercent,
            UsageUnit: "%",
            TemperatureCelsius: gpuVendorUsage.TemperatureCelsius,
            TemperatureUnit: "°C",
            VramUsedBytes: gpuUsage.VramUsedBytes,
            VramUnit: "bytes",
            Status: gpuStatus,
            UsageStatus: gpuUsage.UsageStatus,
            TemperatureStatus: gpuVendorUsage.TemperatureStatus,
            VramStatus: gpuUsage.VramStatus,
            Source: CombineSources(gpuUsage.Source, gpuVendorUsage.Source),
            TemperatureSource: gpuVendorUsage.TemperatureSource,
            ThermalThrottlingDetected: gpuVendorUsage.ThermalThrottlingDetected,
            ThermalThrottlingStatus: gpuVendorUsage.ThermalThrottlingStatus,
            ThermalThrottlingSource: gpuVendorUsage.ThermalThrottlingSource
        );

        var session = _gameSessionMonitor.GetStateSnapshot();
        var processId = session.Status == GameSessionStatuses.Active ? session.Game?.Pid : null;
        var frametimeTelemetry = _frameTimeTelemetrySource.Read(processId);

        return new TelemetryResponse(capturedAt, cpuTelemetry, gpuTelemetry, frametimeTelemetry);
    }

    private TelemetryResponse CreateUnavailableTelemetry(DateTimeOffset capturedAt) =>
        CreateTelemetry(
            capturedAt,
            new CpuUsageReading(null, "unavailable"),
            GpuTelemetryReading.Unavailable,
            GpuVendorTelemetryReading.Unavailable);

    private TelemetryResponse CreateInitialTelemetry() =>
        CreateTelemetry(
            DateTimeOffset.UtcNow,
            new CpuUsageReading(null, "warming_up"),
            GpuTelemetryReading.WarmingUp,
            GpuVendorTelemetryReading.WarmingUp);

    private static string CombineSources(params string[] sources)
    {
        var availableSources = sources
            .Where(source => !string.IsNullOrWhiteSpace(source) && source != "none")
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return availableSources.Length == 0 ? "none" : string.Join("+", availableSources);
    }

    public void Dispose()
    {
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _cts?.Cancel();
        }
    }
}
