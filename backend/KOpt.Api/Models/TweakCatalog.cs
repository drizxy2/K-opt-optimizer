namespace KOpt.Api.Models;

public static class TweakCatalog
{
    public static readonly IReadOnlyList<string> KnownIds =
    [
        "windows-game-mode",
        "high-performance-power-plan",
        "hags",
        "win32-priority-separation",
        "network-throttling-index",
        "system-responsiveness",
        "mmcss-games-gpu-priority",
        "mmcss-games-priority",
        "disable-paging-executive",
        "power-throttling-off",
        "ntfs-disable-last-access-update",
        "ntfs-disable-8dot3-name-creation",
        "mouse-data-queue-size",
        "core-parking-visibility",
        "delivery-optimization-download-mode",
        "tcp-ack-frequency",
        "tcp-nodelay",
        "shutdown-wait-to-kill-service-timeout",
        "shutdown-wait-to-kill-app-timeout",
        "shutdown-hung-app-timeout",
        "shutdown-auto-end-tasks",
        "game-dvr-fse-behavior-mode",
        "game-dvr-dxgi-honor-fullscreen-compatible",
        "mouse-acceleration",
        "telemetry-service-pause",
        "advanced-registry-tuning",
        "game-bar-dvr-disable",
        "disable-background-apps-hkcu",
        "system-timer-resolution",
        "high-performance-gpu",
        "disable-fullscreen-optimizations",
        "visual-effects-performance",
        "process-priority-high",
        "cpu-affinity-pcores",
        "working-set-trim-background",
        "disable-memory-compression",
        "network-throttling-disable",
        "system-responsiveness-gaming",
        "background-process-suspend",
        "mmcss-priority-boost",
        "directstorage-bypass-io",
        "hibernate-file-disable",
        "paged-pool-quota-boost"
    ];

    public static bool IsKnown(string? id) =>
        id is not null && (KnownIds.Contains(id, StringComparer.Ordinal) || id == "disable-background-services");

    public static IReadOnlyDictionary<string, bool> CreateDefaultStates() =>
        KnownIds.ToDictionary(id => id, _ => false, StringComparer.Ordinal);

    public static string MigrateId(string id) =>
        id == "disable-background-services" ? "telemetry-service-pause" : id;
}
