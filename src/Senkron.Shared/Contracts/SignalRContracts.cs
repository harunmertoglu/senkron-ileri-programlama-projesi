using Senkron.Shared.Models;

namespace Senkron.Shared.Contracts;

public static class SenkronRoutes
{
    public const string HubPath = "/hubs/senkron";
    public const string PairEndpoint = "/api/pairing/pair";
    public const string HealthEndpoint = "/api/health";
    public const string DeviceIdHeader = "X-Senkron-DeviceId";
}

/// <summary>
/// Methods invoked by Senkron.Agent on the management server hub.
/// </summary>
public interface ISenkronHub
{
    Task ReportHeartbeatAsync(DeviceHeartbeat heartbeat);
    Task ReportCommandResultAsync(CommandResult result);
    Task<PolicyCommand?> ReportCurrentStateAsync(DeviceHeartbeat currentState);
    Task<int> SyncEventsAsync(IReadOnlyList<ActivityEvent> events);
    Task<bool> ConfirmConnectivityAsync(string deviceId);
}

/// <summary>
/// Methods pushed by the management server hub to connected Senkron.Agent instances.
/// </summary>
public interface ISenkronClient
{
    Task ApplyPolicyAsync(PolicyCommand command);
    Task RevertToNormalAsync(Guid commandId, string? closedSessionId);
    Task QueryStateAsync();
    Task RevokeDeviceAsync(string reason);
}
