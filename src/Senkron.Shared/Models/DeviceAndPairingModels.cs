using Senkron.Shared.Enums;

namespace Senkron.Shared.Models;

public sealed record PairingRequest
{
    public string PairingCode { get; init; } = string.Empty;
    public string MachineName { get; init; } = string.Empty;
    public string OsVersion { get; init; } = string.Empty;
    public string AgentVersion { get; init; } = "1.0.0";
}

public sealed record PairingResponse
{
    public bool Success { get; init; }
    public string? DeviceId { get; init; }
    public string? DeviceToken { get; init; }
    public string? ServerThumbprintSha256 { get; init; }
    public string? ErrorMessage { get; init; }
}

public sealed record DeviceReadiness
{
    public bool IsRunningAsAdministrator { get; init; }
    public bool FirewallApiAvailable { get; init; }
    public bool LaunchBlockingAvailable { get; init; }
    public bool WmiAvailable { get; init; }
    public string? ReadinessWarning { get; init; }

    public bool IsReadyForExam =>
        IsRunningAsAdministrator && FirewallApiAvailable && LaunchBlockingAvailable;
}

public sealed record DeviceHeartbeat
{
    public string DeviceId { get; init; } = string.Empty;
    public string MachineName { get; init; } = string.Empty;
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;
    public PolicyState CurrentPolicy { get; init; } = PolicyState.Normal();
    public DeviceReadiness Readiness { get; init; } = new();
    public int PendingEventCount { get; init; }
    public bool HasUnverifiedRestrictions { get; init; }

    /// <summary><see cref="Contracts.SenkronProtocol.Version"/> of the agent; 0 for agents built before versioning.</summary>
    public int ProtocolVersion { get; init; }

    /// <summary>Agent build (version + git commit) for diagnostics.</summary>
    public string? AgentBuild { get; init; }
}

public sealed record ActivityEvent
{
    public Guid EventId { get; init; } = Guid.NewGuid();
    public string DeviceId { get; init; } = string.Empty;
    public string? SessionId { get; init; }
    public long SequenceNumber { get; init; }
    public DateTimeOffset OccurredAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ReceivedAtUtc { get; init; }
    public ActivityEventType EventType { get; init; }
    public string Summary { get; init; } = string.Empty;
    public string? ApplicationName { get; init; }
    public string? PublisherName { get; init; }
}

public sealed record TrayNotification
{
    public Guid NotificationId { get; init; } = Guid.NewGuid();
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;
    public TrayNotificationSeverity Severity { get; init; } = TrayNotificationSeverity.Info;
    public string Title { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public int? CountdownSeconds { get; init; }
    public string? CloseApplication { get; init; }
    public int? CloseProcessId { get; init; }
    public string? ModeName { get; init; }
    public bool? InternetAllowed { get; init; }
    public DateTimeOffset? ExpiresAtUtc { get; init; }
    public IReadOnlyList<string>? BlockedApplications { get; init; }
    public bool IsStatusSync { get; init; }
}
