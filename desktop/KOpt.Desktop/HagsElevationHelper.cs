using System.Security.Principal;
using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using System.Windows;

namespace KOpt.Desktop;

internal static class HagsElevationHelper
{
    private const string GraphicsDriversKey = @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers";
    private const string ValueName = "HwSchMode";
    private const int MaxSnapshotLength = 16384;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static bool IsInvocation(string[] args) =>
        args.Length > 0 && args[0] == "--kopt-hags-helper";

    public static int Run(string[] args)
    {
        try
        {
            if (!OperatingSystem.IsWindows() || !IsValidOperationArguments(args))
            {
                throw new InvalidDataException("Parâmetros inválidos para a operação administrativa de HAGS.");
            }

            using var identity = WindowsIdentity.GetCurrent();
            if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            {
                throw new UnauthorizedAccessException("O helper não recebeu privilégios administrativos.");
            }

            if (args[1] is "enable" or "disable")
            {
                SetHagsEnabled(args[1] == "enable");
            }
            else
            {
                var json = Encoding.UTF8.GetString(Convert.FromBase64String(args[2]));
                var snapshot = JsonSerializer.Deserialize<RegistryValueSnapshot>(json, JsonOptions)
                    ?? throw new InvalidDataException("O backup original do HAGS está vazio.");
                RestoreHags(snapshot);
            }

            return 0;
        }
        catch (Exception ex) when (
            ex is InvalidDataException or FormatException or JsonException or
            UnauthorizedAccessException or IOException or ArgumentException or
            System.Security.SecurityException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(
                $"A operação de HAGS falhou e não foi confirmada.\n\n{ex.Message}",
                "K-OPT · Agendamento de GPU",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return 1;
        }
    }

    internal static bool IsValidOperationArguments(string[] args) =>
        args.Length == 3 &&
        args[0] == "--kopt-hags-helper" &&
        args[1] is ("enable" or "disable" or "restore") &&
        args[2].Length <= MaxSnapshotLength &&
        (args[1] == "restore" ? args[2].Length > 0 : args[2].Length == 0);

    private static void SetHagsEnabled(bool enabled)
    {
        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = baseKey.OpenSubKey(GraphicsDriversKey, writable: true)
            ?? baseKey.CreateSubKey(GraphicsDriversKey, writable: true)
            ?? throw new IOException("A chave GraphicsDrivers não está disponível.");
        var expectedValue = enabled ? 2 : 1;
        key.SetValue(ValueName, expectedValue, RegistryValueKind.DWord);
        if (key.GetValueKind(ValueName) != RegistryValueKind.DWord ||
            key.GetValue(ValueName) is not int value ||
            value != expectedValue)
        {
            throw new IOException($"O Windows não confirmou o valor HwSchMode={expectedValue}.");
        }
    }

    private static void RestoreHags(RegistryValueSnapshot snapshot)
    {
        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = baseKey.OpenSubKey(GraphicsDriversKey, writable: true)
            ?? (snapshot.Exists ? baseKey.CreateSubKey(GraphicsDriversKey, writable: true) : null);
        if (!snapshot.Exists)
        {
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        else
        {
            if (key is null)
            {
                throw new IOException("Não foi possível reabrir a chave GraphicsDrivers para restaurar o backup.");
            }

            var kind = (RegistryValueKind)snapshot.Kind;
            object value = kind switch
            {
                RegistryValueKind.DWord => checked((int)snapshot.NumericValue!.Value),
                RegistryValueKind.QWord => snapshot.NumericValue!.Value,
                RegistryValueKind.String or RegistryValueKind.ExpandString => snapshot.StringValue ?? string.Empty,
                RegistryValueKind.MultiString => snapshot.MultiStringValue ?? Array.Empty<string>(),
                RegistryValueKind.Binary => Convert.FromBase64String(snapshot.BinaryBase64 ?? string.Empty),
                _ => throw new InvalidDataException("O tipo do valor original do HAGS não pode ser restaurado.")
            };
            key.SetValue(ValueName, value, kind);
        }

        if (JsonSerializer.Serialize(CaptureHagsValue(), JsonOptions) !=
            JsonSerializer.Serialize(snapshot, JsonOptions))
        {
            throw new IOException("O estado original do HAGS não foi restaurado exatamente.");
        }
    }

    private static RegistryValueSnapshot CaptureHagsValue()
    {
        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = baseKey.OpenSubKey(GraphicsDriversKey, writable: false);
        if (key?.GetValueNames().Contains(ValueName, StringComparer.OrdinalIgnoreCase) != true)
        {
            return new RegistryValueSnapshot(false, 0);
        }

        var kind = key.GetValueKind(ValueName);
        var raw = key.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        return kind switch
        {
            RegistryValueKind.DWord or RegistryValueKind.QWord =>
                new RegistryValueSnapshot(true, (int)kind, NumericValue: Convert.ToInt64(raw)),
            RegistryValueKind.String or RegistryValueKind.ExpandString =>
                new RegistryValueSnapshot(true, (int)kind, StringValue: (string?)raw),
            RegistryValueKind.MultiString =>
                new RegistryValueSnapshot(true, (int)kind, MultiStringValue: (string[]?)raw),
            RegistryValueKind.Binary =>
                new RegistryValueSnapshot(true, (int)kind, BinaryBase64: Convert.ToBase64String((byte[])raw!)),
            _ => throw new InvalidDataException($"Tipo de registro não restaurável: {kind}.")
        };
    }

    private sealed record RegistryValueSnapshot(
        bool Exists,
        int Kind,
        string? StringValue = null,
        long? NumericValue = null,
        string[]? MultiStringValue = null,
        string? BinaryBase64 = null);
}
