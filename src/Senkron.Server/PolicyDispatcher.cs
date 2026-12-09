using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using Senkron.Shared.Contracts;
using Senkron.Shared.Enums;
using Senkron.Shared.Models;

namespace Senkron.Server;

public sealed record PolicyDispatch(string DeviceId, Guid? CommandId);

public sealed record TrackedCommand(PolicyCommand Command, CommandStatus Status, CommandResult? Result = null);

public sealed class PolicyDispatcher(
    DeviceRegistry devices,
    ServerStore store,
    IHubContext<ManagementHub, ISenkronClient> hub,
    TimeProvider clock,
    ILogger<PolicyDispatcher> logger)
{
    // Called inside the management host (for example by the WPF ViewModel).
    public async Task<IReadOnlyList<PolicyDispatch>> SendPolicyAsync(IEnumerable<string> deviceIds, PolicyState policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        if (policy.PolicyVersion < 1)
            throw new ArgumentException("Politika sürümü pozitif olmalı.", nameof(policy));

        var now = clock.GetUtcNow();
        var needsDeadline = policy.HasAnyRestriction || policy.ModeType == PolicyModeType.Exam;
        if ((policy.ExpiresAtUtc is { } end && end <= now)
            || (needsDeadline && (string.IsNullOrWhiteSpace(policy.SessionId) || policy.ExpiresAtUtc is null)))
            throw new ArgumentException("Sınav ve kısıtlamalar için geçerli bir oturum ve bitiş zamanı gerekli.", nameof(policy));

        var targets = deviceIds.Distinct(StringComparer.Ordinal).ToArray();
        var registered = targets.Where(devices.IsRegistered).ToHashSet(StringComparer.Ordinal);
        store.SaveTargets(registered.ToArray(), policy);

        var results = new List<PolicyDispatch>();
        foreach (var deviceId in targets)
        {
            var connectionId = registered.Contains(deviceId) ? devices.GetConnectionId(deviceId) : null;
            if (connectionId is null)
            {
                results.Add(new PolicyDispatch(deviceId, null));
                continue;
            }

            var command = TrackPolicyCommand(deviceId, policy, now);
            try
            {
                await hub.Clients.Client(connectionId).ApplyPolicyAsync(command);
            }
            catch (Exception error)
            {
                logger.LogWarning(error, "Could not verify delivery of command {CommandId} to {DeviceId}.",
                    command.CommandId, deviceId);
                store.SetCommandStatus(command.CommandId, CommandStatus.Unverified);
            }

            results.Add(new PolicyDispatch(deviceId, command.CommandId));
        }

        return results;
    }

    public TrackedCommand? GetCommand(Guid commandId)
    {
        var tracked = store.ReadCommand(commandId);
        return tracked is null ? null : ResolveStatus(tracked);
    }

    public IReadOnlyList<TrackedCommand> GetRecentCommands(string deviceId, int limit = 100) =>
        store.ReadRecentCommands(deviceId, limit).Select(ResolveStatus).ToArray();

    public IReadOnlyList<(string MachineName, TrackedCommand Command)> GetRecentCommandActivity(int limit = 100) =>
        store.ReadRecentCommandActivity(limit).Select(item => (item.MachineName, ResolveStatus(item.Command))).ToArray();

    public IReadOnlyDictionary<string, (PolicyState? Target, TrackedCommand? LatestCommand)> GetDevicePolicies()
    {
        var now = clock.GetUtcNow();
        return store.ReadDevicePolicies().ToDictionary(
            item => item.Key,
            item => (
                item.Value.Target?.ExpiresAtUtc <= now ? null : item.Value.Target,
                item.Value.LatestCommand is { } command ? ResolveStatus(command) : null),
            StringComparer.Ordinal);
    }

    public PolicyState? GetDesiredPolicy(string deviceId)
    {
        var policy = store.ReadTarget(deviceId);
        return policy?.ExpiresAtUtc <= clock.GetUtcNow() ? null : policy;
    }

    public int GetLatestPolicyVersion(string deviceId) => store.ReadTarget(deviceId)?.PolicyVersion ?? 0;

    private TrackedCommand ResolveStatus(TrackedCommand tracked) =>
        tracked.Status == CommandStatus.Sent && tracked.Command.IssuedAtUtc.AddMinutes(2) <= clock.GetUtcNow()
            ? tracked with { Status = CommandStatus.TimedOut } : tracked;

    internal PolicyCommand? GetPolicyForReconnect(DeviceHeartbeat state)
    {
        var desired = GetDesiredPolicy(state.DeviceId);
        if (desired is null)
            return null;

        var actual = state.CurrentPolicy;
        if (!state.HasUnverifiedRestrictions && actual.PolicyVersion >= desired.PolicyVersion
            && actual.SessionId == desired.SessionId && actual.ModeType == desired.ModeType)
            return null;

        return TrackPolicyCommand(state.DeviceId, desired, clock.GetUtcNow());
    }

    internal bool TryRecordResult(CommandResult result)
    {
        if (result.Status is not (CommandStatus.Applied or CommandStatus.PartiallyApplied
                or CommandStatus.Failed or CommandStatus.Unverified or CommandStatus.Rejected))
            return false;

        var tracked = store.ReadCommand(result.CommandId);
        if (tracked is null || tracked.Command.TargetDeviceId != result.DeviceId
            || tracked.Command.SessionId != result.SessionId
            || tracked.Command.PolicyVersion != result.PolicyVersion)
            return false;

        if (tracked.Result is null)
            store.SetCommandStatus(result.CommandId, result.Status, result);

        return true;
    }

    private PolicyCommand TrackPolicyCommand(string deviceId, PolicyState policy, DateTimeOffset now)
    {
        var expires = now.AddSeconds(30);
        if (policy.ExpiresAtUtc is { } end && end < expires)
            expires = end;

        var command = new PolicyCommand
        {
            TargetDeviceId = deviceId,
            SessionId = policy.SessionId,
            PolicyVersion = policy.PolicyVersion,
            OrderAcrossSessions = true,
            IssuedAtUtc = now,
            CommandValidUntilUtc = expires,
            DesiredPolicy = policy
        };
        store.AddCommand(command);
        return command;
    }
}
