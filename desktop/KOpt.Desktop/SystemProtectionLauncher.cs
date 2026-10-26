using System.Diagnostics;
using System.IO;

namespace KOpt.Desktop;

internal static class SystemProtectionLauncher
{
    internal static ProcessStartInfo CreateStartInfo(string systemDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(systemDirectory);
        return new ProcessStartInfo
        {
            FileName = Path.Combine(systemDirectory, "SystemPropertiesProtection.exe"),
            UseShellExecute = true,
        };
    }

    internal static void Launch()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("A Proteção do Sistema está disponível somente no Windows.");

        var startInfo = CreateStartInfo(Environment.GetFolderPath(Environment.SpecialFolder.System));
        if (!File.Exists(startInfo.FileName))
            throw new FileNotFoundException("O Windows não encontrou a ferramenta Proteção do Sistema.", startInfo.FileName);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("O Windows não iniciou a ferramenta Proteção do Sistema.");
    }
}
