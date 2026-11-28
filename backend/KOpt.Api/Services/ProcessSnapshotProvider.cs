using System.ComponentModel;
using System.Diagnostics;
using KOpt.Api.Models;

namespace KOpt.Api.Services;

public sealed record ProcessSnapshotEntry(
    int Pid,
    string Name,
    long WorkingSetBytes,
    string PriorityClass,
    double? CpuUsagePercent = null,
    DateTimeOffset? StartTimeUtc = null
);

public sealed record ProcessSnapshot(
    IReadOnlyList<ProcessSnapshotEntry> Processes,
    int SkippedCount,
    string Status,
    string? FailureReason,
    double DurationMs
);

/// <summary>
/// Captures process information without mutating processes. Process actions, when
/// enabled by the game-session service, are handled by a separate service.
/// </summary>
public interface IProcessSnapshotProvider
{
    ProcessSnapshot Read();
}

public sealed class WindowsProcessSnapshotProvider : IProcessSnapshotProvider
{
    private readonly ILogger<WindowsProcessSnapshotProvider> _logger;
    private readonly object _cpuSampleLock = new();
    private readonly Dictionary<int, ProcessCpuSample> _previousCpuSamples = [];

    private sealed record ProcessCpuSample(TimeSpan CpuTime, DateTime StartTimeUtc, DateTimeOffset CapturedAt);

    public WindowsProcessSnapshotProvider(ILogger<WindowsProcessSnapshotProvider> logger)
    {
        _logger = logger;
    }

    public ProcessSnapshot Read()
    {
        var stopwatch = Stopwatch.StartNew();

        if (!OperatingSystem.IsWindows())
        {
            return new ProcessSnapshot(
                Array.Empty<ProcessSnapshotEntry>(),
                SkippedCount: 0,
                Status: ProcessSnapshotStatuses.Unsupported,
                FailureReason: "not_windows",
                DurationMs: stopwatch.Elapsed.TotalMilliseconds);
        }

        Process[] processes;
        try
        {
            processes = Process.GetProcesses();
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            _logger.LogWarning(ex, "Failed to enumerate system processes.");
            return new ProcessSnapshot(
                Array.Empty<ProcessSnapshotEntry>(),
                SkippedCount: 0,
                Status: ProcessSnapshotStatuses.Unavailable,
                FailureReason: ex.GetType().Name,
                DurationMs: stopwatch.Elapsed.TotalMilliseconds);
        }

        var entries = new List<ProcessSnapshotEntry>(processes.Length);
        var skipped = 0;
        var presentPids = new HashSet<int>();

        foreach (var process in processes)
        {
            try
            {
                presentPids.Add(process.Id);
                var capturedAt = DateTimeOffset.UtcNow;
                double? cpuUsagePercent = null;
                DateTime? startTimeUtc = null;
                try
                {
                    startTimeUtc = process.StartTime.ToUniversalTime();
                    var cpuTime = process.TotalProcessorTime;
                    lock (_cpuSampleLock)
                    {
                        if (_previousCpuSamples.TryGetValue(process.Id, out var previous) &&
                            previous.StartTimeUtc == startTimeUtc)
                        {
                            var elapsedMilliseconds = (capturedAt - previous.CapturedAt).TotalMilliseconds;
                            var cpuMilliseconds = (cpuTime - previous.CpuTime).TotalMilliseconds;
                            if (elapsedMilliseconds > 0 && cpuMilliseconds >= 0)
                            {
                                cpuUsagePercent = Math.Clamp(
                                    cpuMilliseconds / elapsedMilliseconds / Math.Max(Environment.ProcessorCount, 1) * 100,
                                    0,
                                    100);
                            }
                        }

                        if (startTimeUtc.HasValue)
                        {
                            _previousCpuSamples[process.Id] = new ProcessCpuSample(
                                cpuTime,
                                startTimeUtc.Value,
                                capturedAt);
                        }
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
                {
                    lock (_cpuSampleLock)
                    {
                        _previousCpuSamples.Remove(process.Id);
                    }
                }

                entries.Add(new ProcessSnapshotEntry(
                    Pid: process.Id,
                    Name: process.ProcessName,
                    WorkingSetBytes: process.WorkingSet64,
                    PriorityClass: MapPriorityClass(process),
                    CpuUsagePercent: cpuUsagePercent,
                    StartTimeUtc: startTimeUtc is null
                        ? null
                        : new DateTimeOffset(startTimeUtc.Value)));
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
            {
                // Processos protegidos/saídos podem negar leitura; são contados, não inventados.
                skipped++;
            }
            finally
            {
                process.Dispose();
            }
        }

        lock (_cpuSampleLock)
        {
            foreach (var stalePid in _previousCpuSamples.Keys.Where(pid => !presentPids.Contains(pid)).ToArray())
            {
                _previousCpuSamples.Remove(stalePid);
            }
        }

        return new ProcessSnapshot(
            entries,
            SkippedCount: skipped,
            Status: ProcessSnapshotStatuses.Available,
            FailureReason: null,
            DurationMs: stopwatch.Elapsed.TotalMilliseconds);
    }

    private static string MapPriorityClass(Process process)
    {
        try
        {
            return process.PriorityClass switch
            {
                ProcessPriorityClass.Idle => "Idle",
                ProcessPriorityClass.BelowNormal => "BelowNormal",
                ProcessPriorityClass.Normal => "Normal",
                ProcessPriorityClass.AboveNormal => "AboveNormal",
                ProcessPriorityClass.High => "High",
                ProcessPriorityClass.RealTime => "RealTime",
                _ => "Unknown"
            };
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return "unavailable";
        }
    }
}
