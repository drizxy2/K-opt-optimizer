using System.Diagnostics;
using System.Runtime.Versioning;
using KOpt.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace KOpt.Api.Tests;

public sealed class WindowsProcessActionIntegrationTests
{
    [WindowsProcessActionFact]
    [SupportedOSPlatform("windows")]
    public void ProcessActions_RestorePriorityAndAffinityAfterManagerRestart()
    {
        var directory = Path.Combine(Path.GetTempPath(), "kopt-process-action-integration", Guid.NewGuid().ToString("N"));
        var journalPath = Path.Combine(directory, "process-state.json");
        Directory.CreateDirectory(directory);

        Process? child = null;
        ProcessActionManager? initialManager = null;
        ProcessActionManager? restartedManager = null;

        try
        {
            var powershellPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                "WindowsPowerShell",
                "v1.0",
                "powershell.exe");
            Assert.True(File.Exists(powershellPath), "Windows PowerShell was not found.");

            child = Process.Start(new ProcessStartInfo(powershellPath)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                ArgumentList =
                {
                    "-NoProfile",
                    "-NonInteractive",
                    "-Command",
                    "Start-Sleep -Seconds 90"
                }
            });
            Assert.NotNull(child);

            child.Refresh();
            Assert.False(child.HasExited, "The isolated child process exited before validation.");

            var originalPriority = child.PriorityClass;
            var originalAffinity = child.ProcessorAffinity;
            var journal = new JsonFileProcessStateJournal(journalPath);
            initialManager = new ProcessActionManager(NullLogger<ProcessActionManager>.Instance, journal);

            var actions = initialManager.ApplyGameSessionActions(
                child.Id,
                $"{Path.GetFileNameWithoutExtension(powershellPath)}.exe",
                "physical",
                "above");

            Assert.Equal(2, actions.Count);
            Assert.All(actions, action => Assert.True(action.Success, action.ErrorMessage));
            child.Refresh();
            Assert.Equal(ProcessPriorityClass.AboveNormal, child.PriorityClass);
            Assert.NotEqual(originalAffinity, child.ProcessorAffinity);
            Assert.Single(journal.Load());

            restartedManager = new ProcessActionManager(NullLogger<ProcessActionManager>.Instance, journal);

            child.Refresh();
            Assert.Equal(originalPriority, child.PriorityClass);
            Assert.Equal(originalAffinity, child.ProcessorAffinity);
            Assert.Empty(journal.Load());
        }
        finally
        {
            try
            {
                restartedManager?.Dispose();
                initialManager?.Dispose();
            }
            finally
            {
                if (child is not null)
                {
                    if (!child.HasExited)
                    {
                        child.Kill(entireProcessTree: true);
                        child.WaitForExit();
                    }

                    child.Dispose();
                }

                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
        }
    }

    private sealed class WindowsProcessActionFactAttribute : FactAttribute
    {
        public WindowsProcessActionFactAttribute()
        {
            if (!OperatingSystem.IsWindows())
            {
                Skip = "This integration test requires Windows.";
            }
            else if (!string.Equals(
                         Environment.GetEnvironmentVariable("KOPT_RUN_PROCESS_ACTION_INTEGRATION_TESTS"),
                         "1",
                         StringComparison.Ordinal))
            {
                Skip = "Set KOPT_RUN_PROCESS_ACTION_INTEGRATION_TESTS=1 to run the isolated Windows process test.";
            }
        }
    }
}
