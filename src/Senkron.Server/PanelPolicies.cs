using Senkron.Shared.Enums;
using Senkron.Shared.Models;

namespace Senkron.Server;

public sealed class PanelPolicies(DeviceRegistry devices, PolicyDispatcher dispatcher, TimeProvider clock)
{
    public Task<IReadOnlyList<PolicyDispatch>> ApplyModeAsync(string[] deviceIds, PolicyState profile, TimeSpan duration)
    {
        var version = deviceIds.Select(dispatcher.GetLatestPolicyVersion).DefaultIfEmpty().Max() + 1;
        var needsDeadline = profile.ModeType == PolicyModeType.Exam || profile.HasAnyRestriction;
        var policy = profile with
        {
            PolicyVersion = version,
            SessionId = needsDeadline ? Guid.NewGuid().ToString("N") : null,
            ExpiresAtUtc = needsDeadline ? clock.GetUtcNow() + duration : null
        };

        return dispatcher.SendPolicyAsync(deviceIds, policy);
    }

    public async Task SetInternetAsync(string[] deviceIds, bool allowed, TimeSpan duration)
    {
        var now = clock.GetUtcNow();
        var targetIds = deviceIds.ToHashSet(StringComparer.Ordinal);
        foreach (var device in devices.GetDevices().Where(device => targetIds.Contains(device.DeviceId)))
        {
            var id = device.DeviceId;
            var version = dispatcher.GetLatestPolicyVersion(id) + 1;
            var current = dispatcher.GetDesiredPolicy(id) ?? device.LastHeartbeat?.CurrentPolicy;
            if (current is null || current.ExpiresAtUtc <= now)
                current = PolicyState.Normal();

            var policy = current with { InternetAllowed = allowed, PolicyVersion = version };
            if (policy.ModeType == PolicyModeType.Normal && !allowed)
                policy = policy with { ModeName = "İnternet kısıtlı", ModeType = PolicyModeType.Custom };

            if (policy.ModeName == "İnternet kısıtlı" && !policy.HasAnyRestriction)
                policy = PolicyState.Normal(version);

            if (policy.HasAnyRestriction || policy.ModeType == PolicyModeType.Exam)
            {
                policy = policy with
                {
                    SessionId = policy.SessionId ?? Guid.NewGuid().ToString("N"),
                    ExpiresAtUtc = policy.ExpiresAtUtc ?? now + duration
                };
            }

            await dispatcher.SendPolicyAsync([id], policy);
        }
    }

    public async Task RetryFailedAsync(string[] deviceIds)
    {
        foreach (var id in deviceIds)
        {
            var desired = dispatcher.GetDesiredPolicy(id);
            if (desired is not null)
                await dispatcher.SendPolicyAsync([id], desired);
        }
    }
}
