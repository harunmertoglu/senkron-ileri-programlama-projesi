using Microsoft.Extensions.Logging;
using Senkron.Shared.Contracts;

namespace Senkron.Agent.Firewall;

/// <summary>
/// Cross-platform in-memory network policy provider used for Linux development,
/// dry-run testing, and automated integration tests.
/// </summary>
public sealed class SimulatedNetworkPolicyProvider : INetworkPolicyProvider
{
    private readonly ILogger<SimulatedNetworkPolicyProvider> _logger;
    private bool _restricted;
    private NetworkRestrictionOptions? _lastOptions;

    public SimulatedNetworkPolicyProvider(ILogger<SimulatedNetworkPolicyProvider> logger)
    {
        _logger = logger;
    }

    public NetworkRestrictionOptions? LastAppliedOptions => _lastOptions;

    public Task<(bool Available, string Detail)> CheckAvailabilityAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult((true, "Simulated firewall provider active (dev/test mode)."));

    public Task<bool> IsRestrictedAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(_restricted);

    public Task<NetworkPolicyResult> RestrictToManagementOnlyAsync(
        NetworkRestrictionOptions options,
        CancellationToken cancellationToken = default)
    {
        _restricted = true;
        _lastOptions = options;
        _logger.LogInformation(
            "[SIMULATED FIREWALL] Restricted outbound internet. Allowed management: {Addresses}:{Port} (DNS={Dns}, DHCP={Dhcp})",
            string.Join(", ", options.ManagementServerAddresses),
            options.ManagementServerPort,
            options.AllowDns,
            options.AllowDhcp);

        return Task.FromResult(NetworkPolicyResult.Ok(
            internetAllowed: false,
            $"[Simulated] Internet restricted; allowed {string.Join(", ", options.ManagementServerAddresses)}:{options.ManagementServerPort}."));
    }

    public Task<NetworkPolicyResult> RestoreNormalAsync(CancellationToken cancellationToken = default)
    {
        _restricted = false;
        _logger.LogInformation("[SIMULATED FIREWALL] Restored normal internet access.");
        return Task.FromResult(NetworkPolicyResult.Ok(internetAllowed: true, "[Simulated] Internet restored."));
    }
}
