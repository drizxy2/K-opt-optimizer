using System.IO;
using Xunit;

namespace KOpt.Desktop.Tests;

public sealed class SystemProtectionLauncherTests
{
    [Fact]
    public void CreateStartInfo_UsesWindowsSystemDirectoryAndShellExecution()
    {
        var systemDirectory = Path.Combine("C:\\Windows", "System32");

        var startInfo = SystemProtectionLauncher.CreateStartInfo(systemDirectory);

        Assert.Equal(
            Path.Combine(systemDirectory, "SystemPropertiesProtection.exe"),
            startInfo.FileName);
        Assert.True(startInfo.UseShellExecute);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void CreateStartInfo_RejectsMissingSystemDirectory(string systemDirectory)
    {
        Assert.Throws<ArgumentException>(
            () => SystemProtectionLauncher.CreateStartInfo(systemDirectory));
    }
}
