namespace KOpt.Api.Models;

public record ErrorResponse(
    string Code,
    string Message,
    object? Details = null
);

public record HardwareResponse(
    CpuHardwareInfo Cpu,
    MemoryHardwareInfo Memory,
    GpuHardwareInfo? Gpu,
    string GpuStatus,
    IReadOnlyList<GpuHardwareInfo>? Gpus = null
);

public record CpuHardwareInfo(
    string Model,
    int? PhysicalCores,
    string PhysicalCoresStatus,
    int LogicalCores,
    long? L3CacheBytes,
    string L3CacheStatus
);

public record MemoryHardwareInfo(
    long? TotalBytes,
    string TotalBytesStatus,
    string MemoryType
);

public record GpuHardwareInfo(
    string Model,
    long? VramTotalBytes,
    string VramStatus,
    string VramSource = "unavailable"
);

public record TelemetryResponse(
    DateTimeOffset CapturedAt,
    CpuTelemetry Cpu,
    GpuTelemetry Gpu,
    FrametimeTelemetry? Frametime
);

public record CpuTelemetry(
    double? UsagePercent,
    string UsageUnit,
    string UsageStatus,
    double? TemperatureCelsius,
    string? TemperatureUnit,
    string TemperatureStatus
);

public record GpuTelemetry(
    double? UsagePercent,
    string? UsageUnit,
    double? TemperatureCelsius,
    string? TemperatureUnit,
    long? VramUsedBytes,
    string? VramUnit,
    string Status,
    string UsageStatus = "unavailable",
    string TemperatureStatus = "unavailable",
    string VramStatus = "unavailable",
    string Source = "none",
    string TemperatureSource = "none",
    bool? ThermalThrottlingDetected = null,
    string ThermalThrottlingStatus = "unavailable",
    string ThermalThrottlingSource = "none"
);

public record FrametimeTelemetry(
    double? AverageMs,
    double? P95Ms,
    string Unit,
    IReadOnlyList<double> SamplesMs,
    string Status,
    bool Available = false,
    string Source = "none",
    string? Limitation = null
);

public record UpgradeAssessmentResponse(
    string Status,
    string Summary,
    HardwareResponse Hardware,
    TelemetryResponse Telemetry,
    string? ActiveGame,
    IReadOnlyList<string> Evidence,
    IReadOnlyList<string> MissingEvidence,
    IReadOnlyList<UpgradeRecommendation> Recommendations,
    DateTimeOffset EvaluatedAt
);

public record UpgradeRecommendation(
    string Category,
    string Limitation,
    string Evidence,
    string Confidence,
    string CompatibilityStatus
);

public record ProcessItem(
    int Pid,
    string Name,
    double? CpuUsagePercent,
    long MemoryWorkingSetBytes,
    string PriorityClass
);

public record ProcessResponse(
    IReadOnlyList<ProcessItem> Processes,
    DateTimeOffset CapturedAt,
    string DataSource,
    int SkippedProcessCount = 0
);

public record PreferencesResponse(
    IReadOnlyList<string> Whitelist,
    IReadOnlyList<string> Games,
    bool MonitorEnabled,
    string AffinityProfile,
    string GamePriority,
    IReadOnlyDictionary<string, bool> Tweaks,
    string StorageStatus = "ok",
    DateTimeOffset? UpdatedAt = null,
    IReadOnlyDictionary<string, string>? GameExecutablePaths = null
);

public record GamesResponse(
    IReadOnlyList<string> Games,
    string StorageStatus = "ok",
    DateTimeOffset? UpdatedAt = null,
    IReadOnlyDictionary<string, string>? GameExecutablePaths = null
);

public record WhitelistResponse(
    IReadOnlyList<string> Entries,
    string StorageStatus = "ok",
    DateTimeOffset? UpdatedAt = null
);

public record GameProcessInfo(
    string Executable,
    int Pid,
    DateTimeOffset FirstObservedAt,
    DateTimeOffset LastSeenAt,
    bool StartTimeReliable
);

public record ProcessActionDetail(
    string ActionType,
    string TargetProcess,
    int Pid,
    bool Success,
    string? OriginalValue,
    string? AppliedValue,
    string? ErrorMessage
);

public record ProcessRestorationDetail(
    string TargetProcess,
    int Pid,
    bool Confirmed,
    string? OriginalValue,
    string? RestoredValue,
    string? ErrorMessage
);

public record GameSessionSummary(
    string Executable,
    int Pid,
    DateTimeOffset EndedAt,
    double? DurationSeconds,
    string EndReason,
    bool VisibilityLossDuringSession,
    IReadOnlyList<ProcessRestorationDetail>? Restorations = null
);

public record GameSessionError(
    string Reason,
    string Message,
    DateTimeOffset OccurredAt
);

public record GameSessionResponse(
    string Status,
    bool MonitoringEnabled,
    bool ProcessStateKnown,
    int PollIntervalMs,
    double? ProcessReadDurationMs,
    int SkippedProcessCount,
    GameProcessInfo? Game,
    GameSessionSummary? LastSession,
    IReadOnlyList<string> AdditionalMatches,
    IReadOnlyList<string> ProcessActionsApplied,
    IReadOnlyList<ProcessActionDetail>? DetailedActions,
    GameSessionError? LastError,
    DateTimeOffset ObservedAt
);

public record ExecutableRequest(string? Executable);

public record ExecutablePathRequest(string? Path);

public record StartGameSessionRequest(
    string? Executable,
    string? AffinityProfile,
    string? GamePriority
);

public record UpdatePreferencesRequest(
    IReadOnlyList<string>? Whitelist,
    IReadOnlyList<string>? Games,
    bool? MonitorEnabled,
    string? AffinityProfile,
    string? GamePriority,
    IReadOnlyDictionary<string, bool>? Tweaks,
    IReadOnlyDictionary<string, string>? GameExecutablePaths = null
);
