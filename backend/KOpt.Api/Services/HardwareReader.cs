using System.Management;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using KOpt.Api.Models;
using Microsoft.Win32;

namespace KOpt.Api.Services;

public interface IHardwareReader
{
    HardwareResponse ReadHardwareInfo();
}

public class HardwareReader : IHardwareReader
{
    private const string DisplayAdapterClassGuid = "{4d36e968-e325-11ce-bfc1-08002be10318}";
    private const string DisplayAdapterClassPath = @"SYSTEM\CurrentControlSet\Control\Class\" + DisplayAdapterClassGuid;

    private readonly ILogger<HardwareReader> _logger;

    public HardwareReader(ILogger<HardwareReader> logger)
    {
        _logger = logger;
    }

    public HardwareResponse ReadHardwareInfo()
    {
        var cpu = GetCpuInfo();
        var memory = GetMemoryInfo();
        var (gpus, gpuStatus) = GetGpuInfo();

        return new HardwareResponse(
            Cpu: cpu,
            Memory: memory,
            Gpu: gpus.FirstOrDefault(),
            GpuStatus: gpuStatus,
            Gpus: gpus
        );
    }

    private CpuHardwareInfo GetCpuInfo()
    {
        string model = "Unknown CPU";
        int? physicalCores = null;
        string physicalCoresStatus = "unavailable";
        int logicalCores = Environment.ProcessorCount;
        long? l3CacheBytes = null;
        string l3CacheStatus = "unavailable";

        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
                if (key?.GetValue("ProcessorNameString") is string regName)
                {
                    model = regName.Trim();
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Failed to read CPU model from Registry.");
            }

            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT Name, NumberOfCores, NumberOfLogicalProcessors, L3CacheSize FROM Win32_Processor");
                foreach (ManagementObject obj in searcher.Get())
                {
                    if (model == "Unknown CPU" && obj["Name"] is string wmiName)
                    {
                        model = wmiName.Trim();
                    }

                    if (obj["NumberOfCores"] is uint cores && cores > 0)
                    {
                        physicalCores = (int)cores;
                        physicalCoresStatus = "available";
                    }

                    if (obj["NumberOfLogicalProcessors"] is uint logProc && logProc > 0)
                    {
                        logicalCores = (int)logProc;
                    }

                    if (obj["L3CacheSize"] is uint l3Kb && l3Kb > 0)
                    {
                        l3CacheBytes = (long)l3Kb * 1024;
                        l3CacheStatus = "available";
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to query Win32_Processor via WMI.");
            }
        }
        else
        {
            physicalCoresStatus = "unsupported";
            l3CacheStatus = "unsupported";
        }

        return new CpuHardwareInfo(
            Model: model,
            PhysicalCores: physicalCores,
            PhysicalCoresStatus: physicalCoresStatus,
            LogicalCores: logicalCores,
            L3CacheBytes: l3CacheBytes,
            L3CacheStatus: l3CacheStatus
        );
    }

    private MemoryHardwareInfo GetMemoryInfo()
    {
        long? totalBytes = null;
        string totalBytesStatus = "unavailable";
        string memoryType = "Unknown";

        if (OperatingSystem.IsWindows())
        {
            var memStatus = new MEMORYSTATUSEX();
            memStatus.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            if (GlobalMemoryStatusEx(ref memStatus) && memStatus.ullTotalPhys > 0)
            {
                totalBytes = (long)memStatus.ullTotalPhys;
                totalBytesStatus = "available";
            }

            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT SMBIOSMemoryType, MemoryType FROM Win32_PhysicalMemory");
                foreach (ManagementObject obj in searcher.Get())
                {
                    uint typeCode = 0;
                    if (obj["SMBIOSMemoryType"] is uint smbiosType && smbiosType > 0)
                    {
                        typeCode = smbiosType;
                    }
                    else if (obj["MemoryType"] is uint memType && memType > 0)
                    {
                        typeCode = memType;
                    }

                    if (typeCode > 0)
                    {
                        var mapped = MapSmbiosMemoryType(typeCode);
                        if (mapped != "Unknown")
                        {
                            memoryType = mapped;
                            break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Failed to query Win32_PhysicalMemory via WMI.");
            }
        }
        else
        {
            totalBytesStatus = "unsupported";
        }

        return new MemoryHardwareInfo(
            TotalBytes: totalBytes,
            TotalBytesStatus: totalBytesStatus,
            MemoryType: memoryType
        );
    }

    private (IReadOnlyList<GpuHardwareInfo> Gpus, string GpuStatus) GetGpuInfo()
    {
        if (!OperatingSystem.IsWindows())
        {
            return (Array.Empty<GpuHardwareInfo>(), "unsupported");
        }

        var gpus = new List<GpuHardwareInfo>();
        var seenAdapters = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, AdapterRAM, PNPDeviceID FROM Win32_VideoController");
            foreach (ManagementObject obj in searcher.Get())
            {
                string? name = obj["Name"]?.ToString()?.Trim();
                if (string.IsNullOrEmpty(name) || name.Contains("Basic Render Driver", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var pnpDeviceId = obj["PNPDeviceID"]?.ToString();
                var adapterKey = string.IsNullOrWhiteSpace(pnpDeviceId)
                    ? $"name:{name}"
                    : $"pnp:{pnpDeviceId}";
                if (!seenAdapters.Add(adapterKey))
                    continue;

                var registryReading = ReadVramFromRegistry(name, pnpDeviceId);
                var vramReading = ResolveVramReading(
                    registryReading.Bytes,
                    registryReading.Ambiguous,
                    obj["AdapterRAM"],
                    registryReading.Source);

                gpus.Add(new GpuHardwareInfo(
                    Model: name,
                    VramTotalBytes: vramReading.Bytes,
                    VramStatus: vramReading.Status,
                    VramSource: vramReading.Source
                ));
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to query Win32_VideoController via WMI.");
        }

        return gpus.Count > 0
            ? (gpus, "available")
            : (Array.Empty<GpuHardwareInfo>(), "unavailable");
    }

    [SupportedOSPlatform("windows")]
    private (long? Bytes, bool Ambiguous, string Source) ReadVramFromRegistry(
        string gpuName,
        string? pnpDeviceId)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var classKey = baseKey.OpenSubKey(DisplayAdapterClassPath);
            if (classKey is null)
                return (null, false, "unavailable");

            if (TryGetDisplayDriverInstanceKey(baseKey, pnpDeviceId, out var instanceKeyName))
            {
                using var instanceKey = classKey.OpenSubKey(instanceKeyName);
                var instanceDescription = instanceKey?.GetValue("DriverDesc")?.ToString()?.Trim();
                var instanceMemory = instanceKey is not null &&
                    instanceDescription?.Equals(gpuName, StringComparison.OrdinalIgnoreCase) == true
                        ? ReadRegistryVram(instanceKey)
                        : null;
                if (instanceMemory is > 0)
                    return (instanceMemory, false, "windows_display_driver_registry");
            }

            var matches = new List<long>();

            foreach (var subKeyName in classKey.GetSubKeyNames())
            {
                if (subKeyName.Length != 4) continue;
                using var gpuSubKey = classKey.OpenSubKey(subKeyName);
                if (gpuSubKey == null) continue;

                var driverDesc = gpuSubKey.GetValue("DriverDesc")?.ToString()?.Trim();
                if (string.IsNullOrEmpty(driverDesc)) continue;

                if (!driverDesc.Equals(gpuName, StringComparison.OrdinalIgnoreCase))
                    continue;
                var bytes = ReadRegistryVram(gpuSubKey);
                if (bytes is > 0)
                    matches.Add(bytes.Value);
            }

            if (matches.Count == 1)
            {
                return (matches[0], false, "windows_display_driver_registry");
            }
            if (matches.Count > 1)
            {
                var distinctValues = matches.Distinct().ToArray();
                if (distinctValues.Length == 1)
                    return (distinctValues[0], false, "windows_display_driver_registry");

                _logger.LogWarning(
                    "Multiple display driver entries for '{GpuName}' report different VRAM capacities; VRAM is left unavailable.",
                    gpuName);
                return (null, true, "ambiguous_registry");
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to read GPU VRAM from Registry key.");
        }

        return (null, false, "unavailable");
    }

    [SupportedOSPlatform("windows")]
    private static bool TryGetDisplayDriverInstanceKey(
        RegistryKey localMachine,
        string? pnpDeviceId,
        out string instanceKeyName)
    {
        instanceKeyName = string.Empty;
        if (string.IsNullOrWhiteSpace(pnpDeviceId))
            return false;

        var parts = pnpDeviceId.Split('\\');
        if (parts.Length != 3 ||
            !parts[0].Equals("PCI", StringComparison.OrdinalIgnoreCase) ||
            parts.Skip(1).Any(part =>
                part.Length == 0 ||
                part is "." or ".." ||
                part.Any(character =>
                    !char.IsAsciiLetterOrDigit(character) &&
                    character is not ('_' or '&' or '-' or '.'))))
            return false;

        using var deviceKey = localMachine.OpenSubKey(
            $@"SYSTEM\CurrentControlSet\Enum\{string.Join('\\', parts)}",
            writable: false);
        var driver = deviceKey?.GetValue("Driver") as string;
        if (string.IsNullOrWhiteSpace(driver))
            return false;

        var driverParts = driver.Split('\\');
        if (driverParts.Length != 2 ||
            !driverParts[0].Equals(DisplayAdapterClassGuid, StringComparison.OrdinalIgnoreCase) ||
            driverParts[1].Length != 4 ||
            !driverParts[1].All(char.IsAsciiDigit))
            return false;

        instanceKeyName = driverParts[1];
        return true;
    }

    [SupportedOSPlatform("windows")]
    private static long? ReadRegistryVram(RegistryKey adapterKey)
    {
        var raw = adapterKey.GetValue("HardwareInformation.qwMemorySize") ??
            adapterKey.GetValue("HardwareInformation.MemorySize");
        return ParseRegistryVram(raw);
    }

    internal static long? ParseRegistryVram(object? value) =>
        value switch
        {
            long bytes when bytes > 0 => bytes,
            ulong bytes when bytes is > 0 and <= long.MaxValue => (long)bytes,
            int bytes when bytes > 0 => bytes,
            uint bytes when bytes > 0 => bytes,
            byte[] bytes when bytes.Length >= sizeof(ulong) =>
                ParseUnsignedVram(BinaryPrimitives.ReadUInt64LittleEndian(bytes)),
            byte[] bytes when bytes.Length >= sizeof(uint) =>
                BinaryPrimitives.ReadUInt32LittleEndian(bytes) is var size && size > 0 ? size : null,
            _ => null
        };

    private static long? ParseUnsignedVram(ulong bytes) =>
        bytes is > 0 and <= long.MaxValue ? (long)bytes : null;

    internal static (long? Bytes, string Status, string Source) ResolveVramReading(
        long? registryBytes,
        bool registryAmbiguous,
        object? wmiAdapterRam,
        string registrySource = "windows_display_driver_registry")
    {
        if (registryBytes is > 0)
            return (registryBytes, "available", registrySource);
        if (registryAmbiguous)
            return (null, "ambiguous", "ambiguous_registry");

        var wmiBytes = wmiAdapterRam switch
        {
            uint value when value is > 0 and < uint.MaxValue => (long?)value,
            int value when value is > 0 => value,
            ulong value when value is > 0 and < uint.MaxValue => (long?)value,
            _ => null
        };
        return wmiBytes is > 0
            ? (wmiBytes, "available", "windows_wmi_adapter_ram")
            : (null, "unavailable", "unavailable");
    }

    private static string MapSmbiosMemoryType(uint type) => type switch
    {
        20 => "DDR",
        21 => "DDR2",
        24 => "DDR3",
        26 => "DDR4",
        34 => "DDR5",
        _ => "Unknown"
    };

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
}
