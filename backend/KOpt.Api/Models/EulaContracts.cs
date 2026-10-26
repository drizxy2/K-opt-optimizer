namespace KOpt.Api.Models;

public sealed record EulaConsentStatus(
    bool Accepted,
    string CurrentVersion,
    string? AcceptedVersion,
    DateTimeOffset? AcceptedAt);

public sealed record AcceptEulaConsentRequest(string? Version);

public sealed record EulaConsentRecord(string Version, DateTimeOffset AcceptedAt);
