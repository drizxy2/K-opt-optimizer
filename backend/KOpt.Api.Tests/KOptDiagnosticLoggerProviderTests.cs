using KOpt.Api.Diagnostics;
using Microsoft.Extensions.Logging;
using Xunit;

namespace KOpt.Api.Tests;

public sealed class KOptDiagnosticLoggerProviderTests
{
    [Fact]
    public void Log_EmitsOnlySanitizedWarningAndErrorMetadata()
    {
        var originalOutput = Console.Out;
        using var output = new StringWriter();
        try
        {
            Console.SetOut(output);
            using var provider = new KOptDiagnosticLoggerProvider();
            var logger = provider.CreateLogger("KOpt.Api.Tests.Diagnostic");
            logger.LogInformation("No diagnostic should be emitted for information.");
            logger.LogError(
                new InvalidOperationException("C:\\Users\\Private\\game.exe should not be logged."),
                "Failure for {Executable}",
                "game.exe");
        }
        finally
        {
            Console.SetOut(originalOutput);
        }

        var record = output.ToString();
        Assert.Contains("KOPT-DIAGNOSTIC:", record, StringComparison.Ordinal);
        Assert.Contains("KOpt.Api.Tests.Diagnostic", record, StringComparison.Ordinal);
        Assert.Contains("InvalidOperationException", record, StringComparison.Ordinal);
        Assert.Contains("Failure for {Executable}", record, StringComparison.Ordinal);
        Assert.DoesNotContain("C:\\Users\\Private", record, StringComparison.Ordinal);
        Assert.DoesNotContain("game.exe", record, StringComparison.Ordinal);
        Assert.DoesNotContain("No diagnostic", record, StringComparison.Ordinal);
    }
}
