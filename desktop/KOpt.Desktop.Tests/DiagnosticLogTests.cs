using KOpt.Desktop;
using Xunit;

namespace KOpt.Desktop.Tests;

public sealed class DiagnosticLogTests
{
    [Fact]
    public void StartSession_DoesNotCreateFileUntilAnErrorIsReported()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"kopt-diagnostic-test-{Guid.NewGuid():N}");
        try
        {
            DiagnosticLog.StartSession();
            DiagnosticLog.Write("Host", "Application startup.");

            Assert.Null(DiagnosticLog.FilePath);
            Assert.False(Directory.Exists(directory));
            Assert.True(
                DiagnosticLog.TryActivateDetailedMode(directory, "Frontend", "Diagnostic error detected.", out var failureReason),
                failureReason);
            var logPath = Assert.IsType<string>(DiagnosticLog.FilePath);
            Assert.True(File.Exists(logPath));
            DiagnosticLog.Close();

            var content = File.ReadAllText(logPath);
            Assert.Contains("Application startup.", content, StringComparison.Ordinal);
            Assert.Contains("Diagnostic error detected.", content, StringComparison.Ordinal);

            DiagnosticLog.StartSession();
            Assert.Null(DiagnosticLog.FilePath);
            Assert.Single(Directory.GetFiles(directory));
        }
        finally
        {
            DiagnosticLog.Close();
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void Write_CreatesUtf8LogAndKeepsMessagesOnOneLine()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"kopt-diagnostic-test-{Guid.NewGuid():N}");
        try
        {
            Assert.True(DiagnosticLog.TryInitialize(directory, out var failureReason), failureReason);
            var logPath = Assert.IsType<string>(DiagnosticLog.FilePath);

            DiagnosticLog.Write("Test", "first line\r\nsecond line");
            DiagnosticLog.Close();

            var lines = File.ReadAllLines(logPath);
            Assert.Contains(lines, line => line.Contains("first line\\r\\nsecond line", StringComparison.Ordinal));
        }
        finally
        {
            DiagnosticLog.Close();
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void FrontendDiagnostic_StoresOnlyValidatedTechnicalMetadata()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"kopt-diagnostic-test-{Guid.NewGuid():N}");
        try
        {
            DiagnosticLog.StartSession();
            DiagnosticLog.Write("Host", "Application startup.");
            Assert.True(
                DiagnosticLog.TryActivateDetailedMode(directory, "Frontend", "Diagnostic error detected.", out var failureReason),
                failureReason);
            var logPath = Assert.IsType<string>(DiagnosticLog.FilePath);
            DiagnosticLog.RecordFrontendDiagnostic(
                "Frontend",
                "TypeError",
                "none",
                null,
                ["script.js:42:3", "C:\\Users\\Private\\script.js"]);
            Assert.Equal(logPath, DiagnosticLog.FilePath);
            DiagnosticLog.Close();

            var content = File.ReadAllText(logPath);
            Assert.Contains("Frontend error; type=TypeError", content, StringComparison.Ordinal);
            Assert.DoesNotContain("C:\\Users\\Private", content, StringComparison.Ordinal);
            Assert.DoesNotContain("private executable", content, StringComparison.Ordinal);
        }
        finally
        {
            DiagnosticLog.Close();
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void BackendDiagnostic_DoesNotPersistLoggerMessageOrUserPath()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"kopt-diagnostic-test-{Guid.NewGuid():N}");
        try
        {
            DiagnosticLog.StartSession();
            Assert.True(
                DiagnosticLog.TryActivateDetailedMode(directory, "Backend", "Diagnostic error detected.", out var failureReason),
                failureReason);
            var logPath = Assert.IsType<string>(DiagnosticLog.FilePath);
            DiagnosticLog.RecordBackendDiagnostic(
                """{"level":"Error","category":"KOpt.Api.Services.Test","eventId":42,"messageTemplate":"Failure for {Executable}","exceptionType":"System.InvalidOperationException","frames":["KOpt.Api.Services.Test.Run"],"message":"C:\\Users\\Private\\game.exe"}""");
            DiagnosticLog.Close();

            var content = File.ReadAllText(logPath);
            Assert.Contains("KOpt.Api.Services.Test", content, StringComparison.Ordinal);
            Assert.Contains("Failure for {Executable}", content, StringComparison.Ordinal);
            Assert.Contains("System.InvalidOperationException", content, StringComparison.Ordinal);
            Assert.DoesNotContain("C:\\Users\\Private", content, StringComparison.Ordinal);
            Assert.DoesNotContain("game.exe", content, StringComparison.Ordinal);
            Assert.DoesNotContain("\"message\"", content, StringComparison.Ordinal);
        }
        finally
        {
            DiagnosticLog.Close();
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
