using KOpt.Api.Models;
using KOpt.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace KOpt.Api.Tests;

public class ProcessSnapshotProviderTests
{
    [Fact]
    public void Read_OnWindows_ReturnsRealProcessInvariants()
    {
        var provider = new WindowsProcessSnapshotProvider(NullLogger<WindowsProcessSnapshotProvider>.Instance);

        var snapshot = provider.Read();

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(ProcessSnapshotStatuses.Unsupported, snapshot.Status);
            Assert.Empty(snapshot.Processes);
            return;
        }

        Assert.Equal(ProcessSnapshotStatuses.Available, snapshot.Status);
        Assert.Null(snapshot.FailureReason);
        Assert.True(snapshot.DurationMs >= 0);
        Assert.NotEmpty(snapshot.Processes);
        Assert.True(snapshot.SkippedCount >= 0);
        Assert.Contains(snapshot.Processes, entry => entry.Pid == Environment.ProcessId);
        Assert.All(snapshot.Processes, entry =>
        {
            // O "System Idle Process" do Windows tem PID 0 e é uma entrada legítima.
            Assert.True(entry.Pid >= 0);
            Assert.False(string.IsNullOrWhiteSpace(entry.Name));
            Assert.True(entry.WorkingSetBytes >= 0);
            Assert.False(string.IsNullOrWhiteSpace(entry.PriorityClass));
        });
        Assert.Equal(
            snapshot.Processes.Count,
            snapshot.Processes.Select(entry => entry.Pid).Distinct().Count());
    }

    [Fact]
    public void ProviderContract_ExposesOnlyReadOperations()
    {
        // Etapa 7 não altera processos: o contrato do provider precisa continuar
        // somente leitura. Se surgir kill/suspend/prioridade, este teste falha.
        var methods = typeof(IProcessSnapshotProvider).GetMethods();

        var method = Assert.Single(methods);
        Assert.Equal(nameof(IProcessSnapshotProvider.Read), method.Name);
    }
}
