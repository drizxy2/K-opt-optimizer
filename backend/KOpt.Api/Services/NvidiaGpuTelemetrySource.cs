using System.Runtime.InteropServices;

namespace KOpt.Api.Services;

public sealed record GpuVendorTelemetryReading(
    double? TemperatureCelsius,
    string TemperatureStatus,
    bool? ThermalThrottlingDetected,
    string ThermalThrottlingStatus,
    string TemperatureSource,
    string ThermalThrottlingSource,
    string Source)
{
    public static GpuVendorTelemetryReading Unavailable { get; } =
        new(null, "unavailable", null, "unavailable", "none", "none", "none");

    public static GpuVendorTelemetryReading WarmingUp { get; } =
        new(null, "warming_up", null, "warming_up", "none", "none", "none");

    public static GpuVendorTelemetryReading Unsupported { get; } =
        new(null, "unsupported", null, "unsupported", "none", "none", "none");
}

public interface IGpuVendorTelemetrySource
{
    GpuVendorTelemetryReading Read();
}

internal sealed class NoGpuVendorTelemetrySource : IGpuVendorTelemetrySource
{
    public static NoGpuVendorTelemetrySource Instance { get; } = new();

    public GpuVendorTelemetryReading Read() => GpuVendorTelemetryReading.Unavailable;
}

public sealed record NvidiaGpuAdapterTelemetry(
    int? CoreTemperatureCelsius,
    uint? PerformanceDecreaseReasons);

public sealed record NvidiaGpuApiReading(
    string Status,
    IReadOnlyList<NvidiaGpuAdapterTelemetry> Adapters);

public interface INvidiaGpuTelemetryApi
{
    NvidiaGpuApiReading Read();
}

public sealed class NvidiaGpuTelemetrySource : IGpuVendorTelemetrySource
{
    private const uint ThermalProtectionReason = 0x00000001;
    private readonly INvidiaGpuTelemetryApi _api;

    public NvidiaGpuTelemetrySource(INvidiaGpuTelemetryApi api)
    {
        _api = api;
    }

    public GpuVendorTelemetryReading Read()
    {
        var reading = _api.Read();
        if (reading.Status is "unsupported" or "unavailable")
        {
            return reading.Status == "unsupported"
                ? GpuVendorTelemetryReading.Unsupported
                : GpuVendorTelemetryReading.Unavailable;
        }

        if (reading.Status != "available" || reading.Adapters.Count == 0)
        {
            return GpuVendorTelemetryReading.Unavailable;
        }

        var hasTemperatureForEveryAdapter = reading.Adapters.All(
            adapter => adapter.CoreTemperatureCelsius is >= -40 and <= 150);
        var temperature = hasTemperatureForEveryAdapter
            ? reading.Adapters.Max(adapter => adapter.CoreTemperatureCelsius!.Value)
            : (int?)null;
        var hasThermalReasonForEveryAdapter = reading.Adapters.All(
            adapter => adapter.PerformanceDecreaseReasons.HasValue);
        var thermalLimitDetected = hasThermalReasonForEveryAdapter
            ? reading.Adapters.Any(
                adapter => (adapter.PerformanceDecreaseReasons!.Value & ThermalProtectionReason) != 0)
            : (bool?)null;

        var temperatureStatus = temperature.HasValue ? "available" : "unavailable";
        var thermalStatus = thermalLimitDetected.HasValue ? "available" : "unavailable";
        var hasAvailableMetric = temperature.HasValue || thermalLimitDetected.HasValue;
        return new GpuVendorTelemetryReading(
            TemperatureCelsius: temperature,
            TemperatureStatus: temperatureStatus,
            ThermalThrottlingDetected: thermalLimitDetected,
            ThermalThrottlingStatus: thermalStatus,
            TemperatureSource: temperature.HasValue ? "nvapi" : "none",
            ThermalThrottlingSource: thermalLimitDetected.HasValue ? "nvapi" : "none",
            Source: hasAvailableMetric ? "nvapi" : "none");
    }
}

public sealed class WindowsNvidiaGpuTelemetryApi : INvidiaGpuTelemetryApi, IDisposable
{
    private const uint LoadLibrarySearchSystem32 = 0x00000800;
    private const uint NvApiInitializeId = 0x0150E828;
    private const uint NvApiUnloadId = 0xD22BDD7E;
    private const uint NvApiEnumPhysicalGpusId = 0xE5AC921F;
    private const uint NvApiGetThermalSettingsId = 0xE3640A56;
    private const uint NvApiGetPerfDecreaseInfoId = 0x7F7F4600;
    private const uint NvApiThermalTargetAll = 15;
    private const int NvApiMaximumPhysicalGpus = 64;
    private const int NvApiMaximumThermalSensors = 3;
    private const int ThermalSettingsSize = 8 + NvApiMaximumThermalSensors * 20;
    private const uint ThermalSettingsVersion2 = 0x00020044;
    private const int NvApiSuccess = 0;
    private const int ThermalSensorStride = 20;
    private const int ThermalSensorTemperatureOffset = 12;
    private const int ThermalSensorTargetOffset = 16;
    private const int NvApiThermalTargetGpu = 1;

    private readonly ILogger<WindowsNvidiaGpuTelemetryApi> _logger;
    private readonly object _gate = new();
    private IntPtr _module;
    private NvApiStatusDelegate? _unload;
    private NvApiEnumPhysicalGpusDelegate? _enumeratePhysicalGpus;
    private NvApiGetThermalSettingsDelegate? _getThermalSettings;
    private NvApiGetPerformanceDecreaseInfoDelegate? _getPerformanceDecreaseInfo;
    private string _status = "unsupported";
    private bool _initialized;
    private bool _disposed;

    public WindowsNvidiaGpuTelemetryApi(ILogger<WindowsNvidiaGpuTelemetryApi> logger)
    {
        _logger = logger;
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
        {
            return;
        }

        _module = LoadLibraryEx("nvapi64.dll", IntPtr.Zero, LoadLibrarySearchSystem32);
        if (_module == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            _status = error is 2 or 126 ? "unsupported" : "unavailable";
            _logger.LogInformation(
                "NVIDIA NVAPI is unavailable; LoadLibraryEx returned Win32 error {ErrorCode}.",
                error);
            return;
        }

        var queryPointer = GetProcAddress(_module, "nvapi_QueryInterface");
        if (queryPointer == IntPtr.Zero)
        {
            _status = "unavailable";
            _logger.LogWarning("The installed NVIDIA driver does not expose the NVAPI query entry point.");
            return;
        }

        var queryInterface = Marshal.GetDelegateForFunctionPointer<NvApiQueryInterfaceDelegate>(queryPointer);
        var initialize = GetFunction<NvApiStatusDelegate>(queryInterface, NvApiInitializeId);
        _unload = GetFunction<NvApiStatusDelegate>(queryInterface, NvApiUnloadId);
        _enumeratePhysicalGpus = GetFunction<NvApiEnumPhysicalGpusDelegate>(queryInterface, NvApiEnumPhysicalGpusId);
        _getThermalSettings = GetFunction<NvApiGetThermalSettingsDelegate>(queryInterface, NvApiGetThermalSettingsId);
        _getPerformanceDecreaseInfo = GetFunction<NvApiGetPerformanceDecreaseInfoDelegate>(
            queryInterface,
            NvApiGetPerfDecreaseInfoId);

        if (initialize is null || _unload is null || _enumeratePhysicalGpus is null)
        {
            _status = "unavailable";
            _logger.LogWarning("The installed NVIDIA driver does not expose the required NVAPI initialization functions.");
            return;
        }

        if (_getThermalSettings is null)
        {
            _logger.LogInformation("The installed NVIDIA driver does not expose NVAPI thermal sensor readings.");
        }

        if (_getPerformanceDecreaseInfo is null)
        {
            _logger.LogInformation("The installed NVIDIA driver does not expose NVAPI performance-decrease readings.");
        }

        var status = initialize();
        if (status != NvApiSuccess)
        {
            _status = "unavailable";
            _logger.LogWarning("NvAPI_Initialize failed with status {NvApiStatus}.", status);
            return;
        }

        _initialized = true;
        _status = "available";
    }

    public NvidiaGpuApiReading Read()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_status != "available")
            {
                return new NvidiaGpuApiReading(_status, Array.Empty<NvidiaGpuAdapterTelemetry>());
            }

            var handlesBuffer = Marshal.AllocHGlobal(IntPtr.Size * NvApiMaximumPhysicalGpus);
            try
            {
                ZeroMemory(handlesBuffer, IntPtr.Size * NvApiMaximumPhysicalGpus);
                var gpuCount = 0u;
                var status = _enumeratePhysicalGpus!(handlesBuffer, ref gpuCount);
                if (status != NvApiSuccess || gpuCount > NvApiMaximumPhysicalGpus)
                {
                    _logger.LogWarning("NvAPI_EnumPhysicalGPUs failed with status {NvApiStatus}.", status);
                    return new NvidiaGpuApiReading("unavailable", Array.Empty<NvidiaGpuAdapterTelemetry>());
                }

                if (gpuCount == 0)
                {
                    return new NvidiaGpuApiReading("unsupported", Array.Empty<NvidiaGpuAdapterTelemetry>());
                }

                var adapters = new List<NvidiaGpuAdapterTelemetry>((int)gpuCount);
                for (var index = 0; index < gpuCount; index++)
                {
                    var handle = Marshal.ReadIntPtr(handlesBuffer, checked((int)index * IntPtr.Size));
                    if (handle == IntPtr.Zero)
                    {
                        adapters.Add(new NvidiaGpuAdapterTelemetry(null, null));
                        continue;
                    }

                    adapters.Add(ReadAdapter(handle));
                }

                return new NvidiaGpuApiReading("available", adapters);
            }
            finally
            {
                Marshal.FreeHGlobal(handlesBuffer);
            }
        }
    }

    private NvidiaGpuAdapterTelemetry ReadAdapter(IntPtr handle)
    {
        var temperature = ReadCoreTemperature(handle);
        var performanceDecreaseReasons = ReadPerformanceDecreaseReasons(handle);
        return new NvidiaGpuAdapterTelemetry(temperature, performanceDecreaseReasons);
    }

    private int? ReadCoreTemperature(IntPtr handle)
    {
        if (_getThermalSettings is null)
        {
            return null;
        }

        var settings = Marshal.AllocHGlobal(ThermalSettingsSize);
        try
        {
            ZeroMemory(settings, ThermalSettingsSize);
            Marshal.WriteInt32(settings, unchecked((int)ThermalSettingsVersion2));
            var status = _getThermalSettings!(handle, NvApiThermalTargetAll, settings);
            if (status != NvApiSuccess)
            {
                _logger.LogDebug("NvAPI_GPU_GetThermalSettings failed with status {NvApiStatus}.", status);
                return null;
            }

            var count = Marshal.ReadInt32(settings, sizeof(uint));
            if (count is < 0 or > NvApiMaximumThermalSensors)
            {
                _logger.LogWarning("NVAPI returned an invalid thermal sensor count.");
                return null;
            }

            for (var index = 0; index < count; index++)
            {
                var sensorOffset = sizeof(uint) * 2 + index * ThermalSensorStride;
                var target = Marshal.ReadInt32(settings, sensorOffset + ThermalSensorTargetOffset);
                if (target == NvApiThermalTargetGpu)
                {
                    return Marshal.ReadInt32(settings, sensorOffset + ThermalSensorTemperatureOffset);
                }
            }

            return null;
        }
        finally
        {
            Marshal.FreeHGlobal(settings);
        }
    }

    private uint? ReadPerformanceDecreaseReasons(IntPtr handle)
    {
        if (_getPerformanceDecreaseInfo is null)
        {
            return null;
        }

        var status = _getPerformanceDecreaseInfo!(handle, out var reasons);
        if (status != NvApiSuccess)
        {
            _logger.LogDebug("NvAPI_GPU_GetPerfDecreaseInfo failed with status {NvApiStatus}.", status);
            return null;
        }

        return reasons;
    }

    private static T? GetFunction<T>(NvApiQueryInterfaceDelegate queryInterface, uint functionId)
        where T : Delegate
    {
        var pointer = queryInterface(functionId);
        return pointer == IntPtr.Zero
            ? null
            : Marshal.GetDelegateForFunctionPointer<T>(pointer);
    }

    private static void ZeroMemory(IntPtr buffer, int length) =>
        Marshal.Copy(new byte[length], 0, buffer, length);

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_initialized)
            {
                var status = _unload?.Invoke() ?? NvApiSuccess;
                if (status != NvApiSuccess)
                {
                    _logger.LogWarning("NvAPI_Unload failed with status {NvApiStatus}.", status);
                }
            }

            if (_module != IntPtr.Zero)
            {
                FreeLibrary(_module);
                _module = IntPtr.Zero;
            }
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr NvApiQueryInterfaceDelegate(uint functionId);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvApiStatusDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvApiEnumPhysicalGpusDelegate(IntPtr handles, ref uint gpuCount);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvApiGetThermalSettingsDelegate(IntPtr gpuHandle, uint sensorIndex, IntPtr settings);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvApiGetPerformanceDecreaseInfoDelegate(IntPtr gpuHandle, out uint reasons);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "LoadLibraryExW", SetLastError = true)]
    private static extern IntPtr LoadLibraryEx(string fileName, IntPtr file, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, EntryPoint = "GetProcAddress", SetLastError = true)]
    private static extern IntPtr GetProcAddress(IntPtr module, string procedureName);

    [DllImport("kernel32.dll", EntryPoint = "FreeLibrary", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FreeLibrary(IntPtr module);
}
