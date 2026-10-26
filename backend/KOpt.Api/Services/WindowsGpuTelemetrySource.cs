using System.Runtime.InteropServices;

namespace KOpt.Api.Services;

public sealed record GpuTelemetryReading(
    double? UsagePercent,
    string UsageStatus,
    long? VramUsedBytes,
    string VramStatus,
    string Source)
{
    public static GpuTelemetryReading Unavailable { get; } =
        new(null, "unavailable", null, "unavailable", "none");

    public static GpuTelemetryReading WarmingUp { get; } =
        new(null, "warming_up", null, "warming_up", "none");

    public static GpuTelemetryReading Unsupported { get; } =
        new(null, "unsupported", null, "unsupported", "none");
}

public interface IGpuTelemetrySource
{
    GpuTelemetryReading Read();
    void Reset();
}

public sealed class WindowsGpuTelemetrySource : IGpuTelemetrySource, IDisposable
{
    private const uint ErrorSuccess = 0;
    private const uint PdhMoreData = 0x800007D2;
    private const uint PdhNoData = 0x800007D5;
    private const uint PdhFormatDouble = 0x00000200;
    private const uint PdhFormatLarge = 0x00000400;
    private const int MaximumCounterItems = 10_000;
    private const string EngineCounterPath = @"\GPU Engine(*)\Utilization Percentage";
    private const string DedicatedMemoryCounterPath = @"\GPU Adapter Memory(*)\Dedicated Usage";

    private readonly ILogger<WindowsGpuTelemetrySource> _logger;
    private readonly object _gate = new();
    private IntPtr _query;
    private IntPtr _engineCounter;
    private IntPtr _dedicatedMemoryCounter;
    private bool _usageNeedsWarmup = true;
    private bool _disposed;

    public WindowsGpuTelemetrySource(ILogger<WindowsGpuTelemetrySource> logger)
    {
        _logger = logger;
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            var status = PdhOpenQuery(null, IntPtr.Zero, out _query);
            if (status != ErrorSuccess)
            {
                LogPdhFailure("open query", status);
                return;
            }

            _engineCounter = AddCounter(EngineCounterPath);
            _dedicatedMemoryCounter = AddCounter(DedicatedMemoryCounterPath);
            if (_engineCounter == IntPtr.Zero && _dedicatedMemoryCounter == IntPtr.Zero)
            {
                PdhCloseQuery(_query);
                _query = IntPtr.Zero;
            }
        }
        catch (DllNotFoundException ex)
        {
            _logger.LogWarning(ex, "Windows GPU performance counters are unavailable because PDH could not be loaded.");
        }
    }

    public GpuTelemetryReading Read()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!OperatingSystem.IsWindows())
            {
                return GpuTelemetryReading.Unsupported;
            }

            if (_query == IntPtr.Zero)
            {
                return GpuTelemetryReading.Unavailable;
            }

            var collectStatus = PdhCollectQueryData(_query);
            if (collectStatus != ErrorSuccess)
            {
                LogPdhFailure("collect GPU counters", collectStatus);
                _usageNeedsWarmup = true;
                return GpuTelemetryReading.Unavailable;
            }

            var usageNeedsWarmup = _usageNeedsWarmup;
            _usageNeedsWarmup = false;

            var usageValues = ReadDoubleCounter(_engineCounter);
            double? usage = usageNeedsWarmup || !usageValues.IsComplete
                ? null
                : AggregateMaximumEngineUsage(usageValues.Values);
            var usageStatus = usage is not null
                ? "available"
                : usageNeedsWarmup && usageValues.HasInstances
                    ? "warming_up"
                    : "unavailable";

            var memoryValues = ReadLargeCounter(_dedicatedMemoryCounter);
            var memory = memoryValues.IsComplete
                ? SumDedicatedMemory(memoryValues.Values)
                : null;
            var memoryStatus = memory is null ? "unavailable" : "available";

            return new GpuTelemetryReading(
                usage,
                usageStatus,
                memory,
                memoryStatus,
                usage is not null || memory is not null
                    ? "windows_gpu_performance_counters"
                    : "none");
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            if (_disposed || _query == IntPtr.Zero)
            {
                return;
            }

            _usageNeedsWarmup = true;
            var status = PdhCollectQueryData(_query);
            if (status != ErrorSuccess)
            {
                LogPdhFailure("reset GPU counter baseline", status);
            }
        }
    }

    internal static double? AggregateMaximumEngineUsage(
        IEnumerable<(string InstanceName, double UsagePercent)> samples)
    {
        var usageByEngine = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (instanceName, usagePercent) in samples)
        {
            if (string.IsNullOrWhiteSpace(instanceName) ||
                !double.IsFinite(usagePercent) ||
                usagePercent < 0 ||
                usagePercent > 100)
            {
                continue;
            }

            var engine = GetEngineIdentity(instanceName);
            usageByEngine.TryGetValue(engine, out var currentUsage);
            usageByEngine[engine] = currentUsage + usagePercent;
        }

        return usageByEngine.Count == 0 || usageByEngine.Values.Any(value => value > 100)
            ? null
            : usageByEngine.Values.Max();
    }

    internal static long? SumDedicatedMemory(
        IEnumerable<(string InstanceName, long Bytes)> samples)
    {
        long totalBytes = 0;
        var found = false;
        foreach (var (instanceName, bytes) in samples)
        {
            if (string.IsNullOrWhiteSpace(instanceName) || bytes < 0)
            {
                continue;
            }

            if (bytes > long.MaxValue - totalBytes)
            {
                return null;
            }

            found = true;
            totalBytes += bytes;
        }

        return found ? totalBytes : null;
    }

    private IntPtr AddCounter(string path)
    {
        var status = PdhAddEnglishCounter(_query, path, IntPtr.Zero, out var counter);
        if (status != ErrorSuccess)
        {
            LogPdhFailure($"add counter {path}", status);
            return IntPtr.Zero;
        }

        return counter;
    }

    private CounterArrayResult<double> ReadDoubleCounter(IntPtr counter) =>
        ReadCounterArray(counter, PdhFormatDouble, static value => value.DoubleValue);

    private CounterArrayResult<long> ReadLargeCounter(IntPtr counter) =>
        ReadCounterArray(counter, PdhFormatLarge, static value => value.LargeValue);

    private CounterArrayResult<T> ReadCounterArray<T>(
        IntPtr counter,
        uint format,
        Func<PdhFormattedCounterValue, T> selectValue)
    {
        if (counter == IntPtr.Zero)
        {
            return CounterArrayResult<T>.Unavailable;
        }

        uint bufferSize = 0;
        var status = PdhGetFormattedCounterArray(
            counter,
            format,
            ref bufferSize,
            out var itemCount,
            IntPtr.Zero);
        if (status == PdhNoData)
        {
            return CounterArrayResult<T>.Empty;
        }

        if (status != PdhMoreData && status != ErrorSuccess)
        {
            LogPdhFailure("size counter values", status);
            return CounterArrayResult<T>.Unavailable;
        }

        if (itemCount == 0 || bufferSize == 0)
        {
            return CounterArrayResult<T>.Empty;
        }

        if (itemCount > MaximumCounterItems)
        {
            _logger.LogWarning(
                "GPU performance counter returned {CounterItemCount} instances; the configured limit is {MaximumCounterItems}.",
                itemCount,
                MaximumCounterItems);
            return CounterArrayResult<T>.Unavailable;
        }

        var buffer = Marshal.AllocHGlobal(checked((int)bufferSize));
        try
        {
            status = PdhGetFormattedCounterArray(
                counter,
                format,
                ref bufferSize,
                out itemCount,
                buffer);
            if (status != ErrorSuccess || itemCount > MaximumCounterItems)
            {
                LogPdhFailure("read counter values", status);
                return CounterArrayResult<T>.Unavailable;
            }

            var values = new List<(string InstanceName, T Value)>((int)itemCount);
            var isComplete = true;
            var itemSize = Marshal.SizeOf<PdhFormattedCounterValueItem>();
            for (var index = 0; index < itemCount; index++)
            {
                var itemPointer = IntPtr.Add(buffer, checked((int)index * itemSize));
                var item = Marshal.PtrToStructure<PdhFormattedCounterValueItem>(itemPointer);
                if (item.Value.CStatus is not (0 or 1) || item.Name == IntPtr.Zero)
                {
                    isComplete = false;
                    continue;
                }

                var instanceName = Marshal.PtrToStringUni(item.Name);
                if (!string.IsNullOrWhiteSpace(instanceName))
                {
                    values.Add((instanceName, selectValue(item.Value)));
                }
                else
                {
                    isComplete = false;
                }
            }

            return new CounterArrayResult<T>(values, isComplete, itemCount > 0);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static string GetEngineIdentity(string instanceName)
    {
        if (!instanceName.StartsWith("pid_", StringComparison.OrdinalIgnoreCase))
        {
            return instanceName;
        }

        var processSeparator = instanceName.IndexOf('_', 4);
        return processSeparator < 0
            ? instanceName
            : instanceName[(processSeparator + 1)..];
    }

    private void LogPdhFailure(string operation, uint status) =>
        _logger.LogWarning(
            "Windows GPU performance counter operation '{Operation}' failed with PDH status 0x{Status:X8}.",
            operation,
            status);

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_query != IntPtr.Zero)
            {
                PdhCloseQuery(_query);
                _query = IntPtr.Zero;
                _engineCounter = IntPtr.Zero;
                _dedicatedMemoryCounter = IntPtr.Zero;
            }
        }
    }

    private sealed record CounterArrayResult<T>(
        IReadOnlyList<(string InstanceName, T Value)> Values,
        bool IsComplete,
        bool HasInstances)
    {
        public static CounterArrayResult<T> Empty { get; } = new(Array.Empty<(string, T)>(), true, false);
        public static CounterArrayResult<T> Unavailable { get; } = new(Array.Empty<(string, T)>(), false, false);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PdhFormattedCounterValueItem
    {
        public IntPtr Name;
        public PdhFormattedCounterValue Value;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct PdhFormattedCounterValue
    {
        [FieldOffset(0)]
        public uint CStatus;

        [FieldOffset(8)]
        public double DoubleValue;

        [FieldOffset(8)]
        public long LargeValue;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhOpenQueryW")]
    private static extern uint PdhOpenQuery(
        string? dataSource,
        IntPtr userData,
        out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhAddEnglishCounterW")]
    private static extern uint PdhAddEnglishCounter(
        IntPtr query,
        string counterPath,
        IntPtr userData,
        out IntPtr counter);

    [DllImport("pdh.dll", EntryPoint = "PdhCollectQueryData")]
    private static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhGetFormattedCounterArrayW")]
    private static extern uint PdhGetFormattedCounterArray(
        IntPtr counter,
        uint format,
        ref uint bufferSize,
        out uint itemCount,
        IntPtr values);

    [DllImport("pdh.dll", EntryPoint = "PdhCloseQuery")]
    private static extern uint PdhCloseQuery(IntPtr query);
}
