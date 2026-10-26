using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace KOpt.Api.Services;

public sealed record CpuUsageReading(double? UsagePercent, string Status);

public interface ICpuUsageSampler
{
    CpuUsageReading Read();
    void Reset();
}

public sealed class WindowsCpuUsageSampler : ICpuUsageSampler
{
    private readonly ILogger<WindowsCpuUsageSampler> _logger;
    private ulong _previousIdleTime;
    private ulong _previousKernelTime;
    private ulong _previousUserTime;
    private bool _hasPreviousSample;

    public WindowsCpuUsageSampler(ILogger<WindowsCpuUsageSampler> logger)
    {
        _logger = logger;
    }

    public CpuUsageReading Read()
    {
        if (!OperatingSystem.IsWindows())
        {
            return new CpuUsageReading(null, "unsupported");
        }

        try
        {
            if (!GetSystemTimes(out var idleTime, out var kernelTime, out var userTime))
            {
                Reset();
                return new CpuUsageReading(null, "unavailable");
            }

            var idle = FileTimeToUInt64(idleTime);
            var kernel = FileTimeToUInt64(kernelTime);
            var user = FileTimeToUInt64(userTime);

            if (!_hasPreviousSample)
            {
                SaveSample(idle, kernel, user);
                return new CpuUsageReading(null, "warming_up");
            }

            var idleDiff = idle - _previousIdleTime;
            var kernelDiff = kernel - _previousKernelTime;
            var userDiff = user - _previousUserTime;
            var totalSystemDiff = kernelDiff + userDiff;
            SaveSample(idle, kernel, user);

            if (totalSystemDiff == 0)
            {
                return new CpuUsageReading(null, "warming_up");
            }

            var percent = (1.0 - ((double)idleDiff / totalSystemDiff)) * 100.0;
            return new CpuUsageReading(Math.Clamp(Math.Round(percent, 1), 0.0, 100.0), "available");
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to read CPU system times.");
            Reset();
            return new CpuUsageReading(null, "unavailable");
        }
    }

    public void Reset()
    {
        _previousIdleTime = 0;
        _previousKernelTime = 0;
        _previousUserTime = 0;
        _hasPreviousSample = false;
    }

    private void SaveSample(ulong idle, ulong kernel, ulong user)
    {
        _previousIdleTime = idle;
        _previousKernelTime = kernel;
        _previousUserTime = user;
        _hasPreviousSample = true;
    }

    private static ulong FileTimeToUInt64(FILETIME value) =>
        ((ulong)value.dwHighDateTime << 32) | value.dwLowDateTime;

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(
        out FILETIME lpIdleTime,
        out FILETIME lpKernelTime,
        out FILETIME lpUserTime);
}
