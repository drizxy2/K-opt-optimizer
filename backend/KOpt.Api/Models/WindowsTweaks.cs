namespace KOpt.Api.Models;

public sealed record ApplyWindowsTweakRequest(
    bool Enabled,
    bool InformedConfirmation,
    bool RollbackBackupAcknowledged,
    long? Value = null);

public sealed record WindowsTweakStatus(
    string Id,
    bool Enabled,
    bool Available,
    bool RequiresAdministrator,
    bool RebootRequired,
    string? Limitation,
    string ObservedState = "unknown",
    bool RollbackBackupAvailable = false,
    long? ConfiguredValue = null,
    bool OriginalSnapshotAvailable = false);

public sealed record WindowsTweaksResponse(IReadOnlyList<WindowsTweakStatus> Tweaks);

public sealed record GameExecutableTweaksResponse(
    string Executable,
    bool PathConfigured,
    bool FileExists,
    IReadOnlyList<WindowsTweakStatus> Tweaks);

public sealed record WindowsTweakOperationResponse(
    string Id,
    bool Enabled,
    bool Success,
    bool RebootRequired,
    string Message);

public sealed record RegistryValueSnapshot(
    bool Exists,
    int Kind,
    string? StringValue = null,
    long? NumericValue = null,
    string[]? MultiStringValue = null,
    string? BinaryBase64 = null);

public sealed record DiagTrackServiceSnapshot(int StartType, bool WasRunning);

public sealed record GameDvrSnapshot(
    RegistryValueSnapshot GameDvrEnabled,
    RegistryValueSnapshot AppCaptureEnabled);

public sealed record GameExecutableTweakSnapshot(
    string ExecutablePath,
    RegistryValueSnapshot OriginalValue);

public sealed record WindowsTweakOriginalState(
    string Id,
    string SnapshotJson,
    DateTimeOffset CapturedAt);
