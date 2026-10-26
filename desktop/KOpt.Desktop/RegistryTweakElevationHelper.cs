using System.Globalization;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using System.Windows;

namespace KOpt.Desktop;

internal static class RegistryTweakElevationHelper
{
    private const string Invocation = "--kopt-registry-tweak-helper";
    private const string PriorityControlKey = @"SYSTEM\CurrentControlSet\Control\PriorityControl";
    private const string ValueName = "Win32PrioritySeparation";
    private const int MaxSnapshotLength = 4096;
    private const int DWordKind = (int)RegistryValueKind.DWord;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly HashSet<string> SnapshotProperties = new(StringComparer.Ordinal)
    {
        "exists",
        "kind",
        "stringValue",
        "numericValue",
        "multiStringValue",
        "binaryBase64",
    };
    private sealed record MachineTarget(string KeyPath, string ValueName, long[] AllowedValues);

    private static readonly IReadOnlyDictionary<string, MachineTarget> MachineTargets =
        new Dictionary<string, MachineTarget>(StringComparer.Ordinal)
        {
            ["network-throttling-index"] = new(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "NetworkThrottlingIndex", [uint.MaxValue]),
            ["system-responsiveness"] = new(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "SystemResponsiveness", [0, 10, 20]),
            ["mmcss-games-gpu-priority"] = new(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "GPU Priority", [8]),
            ["mmcss-games-priority"] = new(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "Priority", [6]),
            ["disable-paging-executive"] = new(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "DisablePagingExecutive", [1]),
            ["power-throttling-off"] = new(@"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", [1]),
            ["ntfs-disable-last-access-update"] = new(@"SYSTEM\CurrentControlSet\Control\FileSystem", "NtfsDisableLastAccessUpdate", [1]),
            ["ntfs-disable-8dot3-name-creation"] = new(@"SYSTEM\CurrentControlSet\Control\FileSystem", "NtfsDisable8dot3NameCreation", [1]),
            ["mouse-data-queue-size"] = new(@"SYSTEM\CurrentControlSet\Services\mouclass\Parameters", "MouseDataQueueSize", [200]),
            ["core-parking-visibility"] = new(@"SYSTEM\CurrentControlSet\Control\Power\PowerSettings\54533251-82be-4824-96c1-47b60b740d00\0cc5b647-c196-478f-a5e3-647960ef56db", "Attributes", [0]),
            ["delivery-optimization-download-mode"] = new(@"SOFTWARE\Microsoft\Windows\CurrentVersion\DeliveryOptimization\Settings", "DownloadMode", [0]),
        };

    public static bool IsInvocation(string[] args) =>
        args.Length > 0 && args[0] == Invocation;

    public static int Run(string[] args)
    {
        try
        {
            if (!OperatingSystem.IsWindows() || !IsValidOperationArguments(args))
                throw new InvalidDataException("Parâmetros inválidos para a alteração fixa de Registro.");

            using var identity = WindowsIdentity.GetCurrent();
            if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
                throw new UnauthorizedAccessException("O helper não recebeu privilégios administrativos.");

            var legacy = args.Length == 3;
            var id = legacy ? "win32-priority-separation" : args[2];
            var valueOrSnapshot = legacy ? args[2] : args[3];
            if (args[1] == "set")
                SetValue(id, ParseAllowedValue(id, valueOrSnapshot));
            else
                RestoreValue(id, DecodeSnapshot(valueOrSnapshot));

            return 0;
        }
        catch (Exception ex) when (
            ex is InvalidDataException or FormatException or JsonException or
            UnauthorizedAccessException or IOException or ArgumentException or
            System.Security.SecurityException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(
                $"A alteração fixa do Registro falhou e não foi confirmada.\n\n{ex.Message}",
                "K-OPT · Ajuste do Windows",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return 1;
        }
    }

    internal static bool IsValidOperationArguments(string[] args)
    {
        if (args.Length is not (3 or 4) || args[0] != Invocation)
            return false;

        var legacy = args.Length == 3;
        var id = legacy ? "win32-priority-separation" : args[2];
        var valueOrSnapshot = legacy ? args[2] : args[3];
        if (!IsKnownTarget(id) || valueOrSnapshot.Length is 0 or > MaxSnapshotLength)
            return false;

        if (args[1] == "set")
        {
            try
            {
                _ = ParseAllowedValue(id, valueOrSnapshot);
                return true;
            }
            catch (Exception ex) when (ex is FormatException or InvalidDataException or OverflowException)
            {
                return false;
            }
        }
        if (args[1] != "restore")
            return false;

        try
        {
            _ = DecodeSnapshot(valueOrSnapshot);
            return true;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or InvalidDataException)
        {
            return false;
        }
    }

    private static RegistryValueSnapshot DecodeSnapshot(string encodedSnapshot)
    {
        var json = Encoding.UTF8.GetString(Convert.FromBase64String(encodedSnapshot));
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("O backup de Registro não é um objeto.");

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in root.EnumerateObject())
        {
            if (!SnapshotProperties.Contains(property.Name) || !names.Add(property.Name))
                throw new InvalidDataException("O backup contém propriedades desconhecidas ou duplicadas.");
        }
        if (!names.SetEquals(SnapshotProperties))
            throw new InvalidDataException("O backup não contém todos os campos esperados.");

        var snapshot = JsonSerializer.Deserialize<RegistryValueSnapshot>(json, JsonOptions)
            ?? throw new InvalidDataException("O backup de Registro está vazio.");
        if (snapshot.Exists)
        {
            if (snapshot.Kind != DWordKind ||
                snapshot.NumericValue is null or < int.MinValue or > int.MaxValue ||
                snapshot.StringValue is not null ||
                snapshot.MultiStringValue is not null ||
                snapshot.BinaryBase64 is not null)
                throw new InvalidDataException("O backup não contém um valor DWORD restaurável.");
        }
        else if (snapshot.Kind != 0 ||
                 snapshot.NumericValue is not null ||
                 snapshot.StringValue is not null ||
                 snapshot.MultiStringValue is not null ||
                 snapshot.BinaryBase64 is not null)
        {
            throw new InvalidDataException("O backup de valor ausente contém dados inesperados.");
        }

        return snapshot;
    }

    private static long ParseAllowedValue(string id, string raw)
    {
        if (!long.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
            throw new FormatException("O valor solicitado não é numérico.");
        var allowedValues = id == "win32-priority-separation"
            ? new long[] { 0x26, 0x2A }
            : MachineTargets.TryGetValue(id, out var target) ? target.AllowedValues : [];
        if (!allowedValues.Contains(value))
            throw new InvalidDataException("O valor solicitado não está na allowlist.");
        return value;
    }

    private static bool IsKnownTarget(string id) =>
        id == "win32-priority-separation" || MachineTargets.ContainsKey(id);

    private static (string KeyPath, string ValueName) GetTarget(string id) =>
        id == "win32-priority-separation"
            ? (PriorityControlKey, ValueName)
            : MachineTargets.TryGetValue(id, out var target)
                ? (target.KeyPath, target.ValueName)
                : throw new InvalidDataException("O alvo não está na lista permitida.");

    private static void SetValue(string id, long value)
    {
        var target = GetTarget(id);
        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = baseKey.OpenSubKey(target.KeyPath, writable: true)
            ?? baseKey.CreateSubKey(target.KeyPath, writable: true)
            ?? throw new IOException($"A chave permitida para {id} não está disponível.");
        var dword = unchecked((int)(uint)value);
        key.SetValue(target.ValueName, dword, RegistryValueKind.DWord);
        if (key.GetValueKind(target.ValueName) != RegistryValueKind.DWord ||
            key.GetValue(target.ValueName) is not int confirmed ||
            unchecked((uint)confirmed) != (uint)value)
            throw new IOException($"O Windows não confirmou o valor DWORD solicitado para {id}.");
    }

    private static void RestoreValue(string id, RegistryValueSnapshot snapshot)
    {
        var target = GetTarget(id);
        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = baseKey.OpenSubKey(target.KeyPath, writable: true)
            ?? (snapshot.Exists ? baseKey.CreateSubKey(target.KeyPath, writable: true) : null);
        if (!snapshot.Exists)
        {
            key?.DeleteValue(target.ValueName, throwOnMissingValue: false);
        }
        else
        {
            if (key is null)
                throw new IOException($"A chave de {id} não pôde ser reaberta para restauração.");
            key.SetValue(target.ValueName, unchecked((int)(uint)snapshot.NumericValue!.Value), RegistryValueKind.DWord);
        }

        if (CaptureValue(id) != snapshot)
            throw new IOException($"O valor original de {id} não foi restaurado exatamente.");
    }

    private static RegistryValueSnapshot CaptureValue(string id)
    {
        var target = GetTarget(id);
        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = baseKey.OpenSubKey(target.KeyPath, writable: false);
        if (key?.GetValueNames().Contains(target.ValueName, StringComparer.OrdinalIgnoreCase) != true)
            return new RegistryValueSnapshot(false, 0);
        if (key.GetValueKind(target.ValueName) != RegistryValueKind.DWord)
            throw new InvalidDataException($"O valor {id} deixou de ser REG_DWORD.");
        return new RegistryValueSnapshot(
            true,
            DWordKind,
            NumericValue: Convert.ToInt64(key.GetValue(target.ValueName)));
    }

    private sealed record RegistryValueSnapshot(
        bool Exists,
        int Kind,
        string? StringValue = null,
        long? NumericValue = null,
        string[]? MultiStringValue = null,
        string? BinaryBase64 = null);
}
