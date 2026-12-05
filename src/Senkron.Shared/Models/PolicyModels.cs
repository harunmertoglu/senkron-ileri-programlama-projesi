using Senkron.Shared.Enums;

namespace Senkron.Shared.Models;

/// <summary>
/// Represents the complete target or verified policy state on a student device.
/// Network and application rules are versioned together so single-setting overrides
/// never conflict with an active mode.
/// </summary>
public sealed record PolicyState
{
    public string ModeName { get; init; } = "Normal";
    public PolicyModeType ModeType { get; init; } = PolicyModeType.Normal;
    public bool InternetAllowed { get; init; } = true;
    public IReadOnlyList<string> BlockedApplications { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> AllowedApplications { get; init; } = Array.Empty<string>();
    public int PolicyVersion { get; init; }
    public string? SessionId { get; init; }
    public DateTimeOffset? ExpiresAtUtc { get; init; }
    public int OpenAppWarningSeconds { get; init; } = 30;

    public bool HasAnyRestriction =>
        !InternetAllowed || BlockedApplications.Count > 0;

    public static PolicyState Normal(int policyVersion = 0, string? sessionId = null) => new()
    {
        ModeName = "Normal",
        ModeType = PolicyModeType.Normal,
        InternetAllowed = true,
        BlockedApplications = Array.Empty<string>(),
        AllowedApplications = Array.Empty<string>(),
        PolicyVersion = policyVersion,
        SessionId = sessionId,
        ExpiresAtUtc = null
    };
}

/// <summary>
/// Idempotent desired-state command sent from the management server to a student device.
/// </summary>
public sealed record PolicyCommand
{
    public Guid CommandId { get; init; } = Guid.NewGuid();
    public string TargetDeviceId { get; init; } = string.Empty;
    public string? SessionId { get; init; }
    public int PolicyVersion { get; init; }
    public bool OrderAcrossSessions { get; init; }
    public DateTimeOffset IssuedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CommandValidUntilUtc { get; init; }
    public PolicyState DesiredPolicy { get; init; } = PolicyState.Normal();
}

/// <summary>
/// Verified outcome reported by the student agent after applying or reverting a policy.
/// Separates network and application outcomes so partial success is explicit.
/// </summary>
public sealed record CommandResult
{
    public Guid CommandId { get; init; }
    public string DeviceId { get; init; } = string.Empty;
    public string? SessionId { get; init; }
    public int PolicyVersion { get; init; }
    public CommandStatus Status { get; init; }
    public bool NetworkApplied { get; init; }
    public bool AppRestrictionApplied { get; init; }
    public string? NetworkMessage { get; init; }
    public string? AppRestrictionMessage { get; init; }
    public string? ErrorMessage { get; init; }
    public PolicyState? VerifiedPolicy { get; init; }
    public DateTimeOffset VerifiedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}
