namespace KOpt.Api.Models;

public sealed record RegistryTweakDefinition(
    string Id,
    string KeyPath,
    string ValueName,
    long[] AllowedValues,
    long DefaultValue,
    bool RequiresAdministrator,
    bool RebootRequired)
{
    public bool Allows(long value) => AllowedValues.Contains(value);
}

public static class RegistryTweakDefinitions
{
    public static readonly IReadOnlyList<RegistryTweakDefinition> MachineDwordTweaks =
    [
        new("network-throttling-index", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "NetworkThrottlingIndex", [uint.MaxValue], uint.MaxValue, true, true),
        new("system-responsiveness", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "SystemResponsiveness", [0, 10, 20], 20, true, true),
        new("mmcss-games-gpu-priority", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "GPU Priority", [8], 8, true, true),
        new("mmcss-games-priority", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "Priority", [6], 6, true, true),
        new("disable-paging-executive", @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "DisablePagingExecutive", [1], 1, true, true),
        new("power-throttling-off", @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", [1], 1, true, true),
        new("ntfs-disable-last-access-update", @"SYSTEM\CurrentControlSet\Control\FileSystem", "NtfsDisableLastAccessUpdate", [1], 1, true, true),
        new("ntfs-disable-8dot3-name-creation", @"SYSTEM\CurrentControlSet\Control\FileSystem", "NtfsDisable8dot3NameCreation", [1], 1, true, true),
        new("mouse-data-queue-size", @"SYSTEM\CurrentControlSet\Services\mouclass\Parameters", "MouseDataQueueSize", [200], 200, true, true),
        new("core-parking-visibility", @"SYSTEM\CurrentControlSet\Control\Power\PowerSettings\54533251-82be-4824-96c1-47b60b740d00\0cc5b647-c196-478f-a5e3-647960ef56db", "Attributes", [0], 0, true, true),
        new("delivery-optimization-download-mode", @"SOFTWARE\Microsoft\Windows\CurrentVersion\DeliveryOptimization\Settings", "DownloadMode", [0], 0, true, true)
    ];

    private static readonly IReadOnlyDictionary<string, RegistryTweakDefinition> ById =
        MachineDwordTweaks.ToDictionary(item => item.Id, StringComparer.Ordinal);

    public static bool TryGet(string id, out RegistryTweakDefinition definition) =>
        ById.TryGetValue(id, out definition!);
}
