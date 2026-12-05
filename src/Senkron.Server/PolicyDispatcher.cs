using System.Collections.Concurrent;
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
    IHubContext<ManagementHub, ISenkronClient> hub,
    TimeProvider clock,
    ILogger<PolicyDispatcher> logger)
{
    private readonly ConcurrentDictionary<Guid, TrackedCommand> _commands = new();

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

        var results = new List<PolicyDispatch>();
        foreach (var deviceId in deviceIds.Distinct(StringComparer.Ordinal))
        {
            var connectionId = devices.GetConnectionId(deviceId);
            if (connectionId is null)
            {
                results.Add(new PolicyDispatch(deviceId, null));
                continue;
            }

            var expires = now.AddSeconds(30);
            if (policy.ExpiresAtUtc is { } policyEnd && policyEnd < expires)
                expires = policyEnd;

            var command = new PolicyCommand
            {
                TargetDeviceId = deviceId,
                SessionId = policy.SessionId,
                PolicyVersion = policy.PolicyVersion,
                IssuedAtUtc = now,
                CommandValidUntilUtc = expires,
                DesiredPolicy = policy
            };

            var pending = new TrackedCommand(command, CommandStatus.Sent);
            _commands[command.CommandId] = pending;
            try
            {
                await hub.Clients.Client(connectionId).ApplyPolicyAsync(command);
            }
            catch (Exception error)
            {
                logger.LogWarning(error, "Could not verify delivery of command {CommandId} to {DeviceId}.",
                    command.CommandId, deviceId);
                _commands.TryUpdate(command.CommandId, pending with { Status = CommandStatus.Unverified }, pending);
            }

            results.Add(new PolicyDispatch(deviceId, command.CommandId));
        }

        return results;
    }

    public TrackedCommand? GetCommand(Guid commandId)
    {
        var tracked = _commands.GetValueOrDefault(commandId);
        if (tracked is { Status: CommandStatus.Sent } && tracked.Command.IssuedAtUtc.AddMinutes(2) <= clock.GetUtcNow())
            return tracked with { Status = CommandStatus.TimedOut };

        return tracked;
    }

    internal bool TryRecordResult(CommandResult result)
    {
        if (result.Status is not (CommandStatus.Applied or CommandStatus.PartiallyApplied
                or CommandStatus.Failed or CommandStatus.Unverified or CommandStatus.Rejected))
            return false;

        while (_commands.TryGetValue(result.CommandId, out var tracked))
        {
            if (tracked.Command.TargetDeviceId != result.DeviceId
                || tracked.Command.SessionId != result.SessionId
                || tracked.Command.PolicyVersion != result.PolicyVersion)
                return false;

            if (tracked.Result is not null
                || _commands.TryUpdate(result.CommandId, tracked with { Status = result.Status, Result = result }, tracked))
                return true;
        }

        return false;
    }
}
