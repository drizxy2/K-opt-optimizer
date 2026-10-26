namespace KOpt.Api.Models;

public sealed record SetTimerResolutionRequest(bool Enabled);

public sealed record TimerResolutionResponse(
    bool Enabled,
    bool Applied,
    string? Error);
