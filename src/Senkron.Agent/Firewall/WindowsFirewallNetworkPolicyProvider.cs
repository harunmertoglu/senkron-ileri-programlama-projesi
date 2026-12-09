using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Senkron.Agent.Configuration;
using Senkron.Shared.Contracts;

namespace Senkron.Agent.Firewall;

public sealed record FirewallBaseline
{
    public DateTimeOffset CapturedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public List<FirewallProfileSnapshot> Profiles { get; init; } = new();
}

/// <summary>
/// Implements internet restriction using the Windows Defender Firewall API (HNetCfg.FwPolicy2):
/// - Persists the institutional baseline before making any change (never overwrites an existing baseline).
/// - Adds allow rules for the management server (IPv4 & IPv6), DNS, and DHCP BEFORE blocking default outbound traffic.
/// - Places all Senkron rules into the dedicated "Senkron" rule group so revert only removes Senkron's own rules.
/// - Verifies applied/reverted state before reporting success.
/// </summary>
public sealed class WindowsFirewallNetworkPolicyProvider : INetworkPolicyProvider
{
    private const string ManagementRuleName = WindowsFirewallConstants.RulePrefix + "ManagementServer_TCP";
    private const string DnsUdpRuleName = WindowsFirewallConstants.RulePrefix + "DNS_UDP";
    private const string DnsTcpRuleName = WindowsFirewallConstants.RulePrefix + "DNS_TCP";
    private const string DhcpV4RuleName = WindowsFirewallConstants.RulePrefix + "DHCP_IPv4";
    private const string DhcpV6RuleName = WindowsFirewallConstants.RulePrefix + "DHCP_IPv6";
    private const string ExtraRuleName = WindowsFirewallConstants.RulePrefix + "ExtraAddresses";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly IFirewallComAdapter _adapter;
    private readonly string _baselinePath;
    private readonly ILogger<WindowsFirewallNetworkPolicyProvider> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public WindowsFirewallNetworkPolicyProvider(
        IFirewallComAdapter adapter,
        IOptions<AgentOptions> options,
        ILogger<WindowsFirewallNetworkPolicyProvider> logger)
        : this(adapter, Path.Combine(options.Value.ResolveDataDirectory(), "firewall-baseline.json"), logger)
    {
    }

    public WindowsFirewallNetworkPolicyProvider(
        IFirewallComAdapter adapter,
        string baselinePath,
        ILogger<WindowsFirewallNetworkPolicyProvider> logger)
    {
        _adapter = adapter;
        _baselinePath = baselinePath;
        _logger = logger;
    }

    public Task<(bool Available, string Detail)> CheckAvailabilityAsync(CancellationToken cancellationToken = default)
    {
        if (!_adapter.IsSupportedOnCurrentPlatform())
            return Task.FromResult((false, "Windows Defender Firewall COM API is only available on Windows."));

        if (!_adapter.IsAdministrator())
            return Task.FromResult((false, "Administrator privileges are required to manage Windows Firewall."));

        try
        {
            _ = _adapter.GetProfileState(WindowsFirewallConstants.ProfilePrivate);
            return Task.FromResult((true, "Windows Defender Firewall API is accessible."));
        }
        catch (Exception ex)
        {
            return Task.FromResult((false, $"Windows Defender Firewall API query failed: {ex.Message}"));
        }
    }

    public async Task<bool> IsRestrictedAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!_adapter.IsSupportedOnCurrentPlatform())
                return false;

            var senkronRules = _adapter.ListRules();
            var hasMgmtRule = senkronRules.Any(r =>
                string.Equals(r.Name, ManagementRuleName, StringComparison.OrdinalIgnoreCase) && r.Enabled);

            if (!hasMgmtRule)
                return false;

            return WindowsFirewallConstants.IndividualProfiles.All(p =>
                _adapter.GetProfileState(p).DefaultOutboundAction == WindowsFirewallConstants.ActionBlock);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not determine firewall restriction state.");
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<NetworkPolicyResult> RestrictToManagementOnlyAsync(
        NetworkRestrictionOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!_adapter.IsSupportedOnCurrentPlatform())
                return NetworkPolicyResult.Fail(true, "Windows Defender Firewall API is unavailable on this OS.", "UNSUPPORTED_OS");

            if (!_adapter.IsAdministrator())
                return NetworkPolicyResult.Fail(true, "Administrator privileges are required to modify Windows Firewall.", "NOT_ADMIN");

            var mgmtAddresses = options.ManagementServerAddresses
                .Where(a => !string.IsNullOrWhiteSpace(a))
                .Select(a => a.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (mgmtAddresses.Count == 0)
                return NetworkPolicyResult.Fail(true, "At least one management server IP address is required.", "NO_MGMT_IP");

            if (options.ManagementServerPort is <= 0 or > 65535)
                return NetworkPolicyResult.Fail(true, $"Invalid management port: {options.ManagementServerPort}", "INVALID_PORT");

            // 1. Capture institutional baseline BEFORE making any change (do not overwrite an existing baseline).
            await CaptureBaselineIfMissingAsync(cancellationToken);

            // 2. Remove stale Senkron rules (never touches institutional rules).
            RemoveSenkronRulesOnly();

            // 3. Add ALLOW rules BEFORE setting default outbound action to BLOCK so management channel never drops.
            _adapter.AddRule(new FirewallRuleSpec
            {
                Name = ManagementRuleName,
                Description = "Senkron: Allow outbound management channel to teacher laptop.",
                Grouping = WindowsFirewallConstants.RuleGroup,
                Direction = WindowsFirewallConstants.DirectionOut,
                Action = WindowsFirewallConstants.ActionAllow,
                Protocol = WindowsFirewallConstants.ProtocolTcp,
                RemoteAddresses = string.Join(",", mgmtAddresses),
                RemotePorts = options.ManagementServerPort.ToString(),
                Profiles = WindowsFirewallConstants.ProfileAll,
                Enabled = true
            });

            if (options.AllowDns)
            {
                _adapter.AddRule(new FirewallRuleSpec
                {
                    Name = DnsUdpRuleName,
                    Description = "Senkron: Allow outbound DNS (UDP 53) for local infrastructure.",
                    Grouping = WindowsFirewallConstants.RuleGroup,
                    Direction = WindowsFirewallConstants.DirectionOut,
                    Action = WindowsFirewallConstants.ActionAllow,
                    Protocol = WindowsFirewallConstants.ProtocolUdp,
                    RemotePorts = "53",
                    Profiles = WindowsFirewallConstants.ProfileAll,
                    Enabled = true
                });

                _adapter.AddRule(new FirewallRuleSpec
                {
                    Name = DnsTcpRuleName,
                    Description = "Senkron: Allow outbound DNS (TCP 53) for local infrastructure.",
                    Grouping = WindowsFirewallConstants.RuleGroup,
                    Direction = WindowsFirewallConstants.DirectionOut,
                    Action = WindowsFirewallConstants.ActionAllow,
                    Protocol = WindowsFirewallConstants.ProtocolTcp,
                    RemotePorts = "53",
                    Profiles = WindowsFirewallConstants.ProfileAll,
                    Enabled = true
                });
            }

            if (options.AllowDhcp)
            {
                _adapter.AddRule(new FirewallRuleSpec
                {
                    Name = DhcpV4RuleName,
                    Description = "Senkron: Allow outbound DHCPv4 (UDP 67-68).",
                    Grouping = WindowsFirewallConstants.RuleGroup,
                    Direction = WindowsFirewallConstants.DirectionOut,
                    Action = WindowsFirewallConstants.ActionAllow,
                    Protocol = WindowsFirewallConstants.ProtocolUdp,
                    RemotePorts = "67,68",
                    Profiles = WindowsFirewallConstants.ProfileAll,
                    Enabled = true
                });

                _adapter.AddRule(new FirewallRuleSpec
                {
                    Name = DhcpV6RuleName,
                    Description = "Senkron: Allow outbound DHCPv6 (UDP 546-547).",
                    Grouping = WindowsFirewallConstants.RuleGroup,
                    Direction = WindowsFirewallConstants.DirectionOut,
                    Action = WindowsFirewallConstants.ActionAllow,
                    Protocol = WindowsFirewallConstants.ProtocolUdp,
                    RemotePorts = "546,547",
                    Profiles = WindowsFirewallConstants.ProfileAll,
                    Enabled = true
                });
            }

            var extraAddresses = options.ExtraAllowedAddresses
                .Where(a => !string.IsNullOrWhiteSpace(a))
                .Select(a => a.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (extraAddresses.Count > 0)
            {
                _adapter.AddRule(new FirewallRuleSpec
                {
                    Name = ExtraRuleName,
                    Description = "Senkron: Allow configured extra local infrastructure addresses.",
                    Grouping = WindowsFirewallConstants.RuleGroup,
                    Direction = WindowsFirewallConstants.DirectionOut,
                    Action = WindowsFirewallConstants.ActionAllow,
                    Protocol = WindowsFirewallConstants.ProtocolAny,
                    RemoteAddresses = string.Join(",", extraAddresses),
                    Profiles = WindowsFirewallConstants.ProfileAll,
                    Enabled = true
                });
            }

            // 4. Enable firewall and switch DefaultOutboundAction to BLOCK on all 3 profiles (Domain, Private, Public).
            foreach (var profile in WindowsFirewallConstants.IndividualProfiles)
            {
                _adapter.SetProfileState(profile, firewallEnabled: true, defaultOutboundAction: WindowsFirewallConstants.ActionBlock);
            }

            // 5. Verify applied state before claiming success.
            var allBlocked = WindowsFirewallConstants.IndividualProfiles.All(p =>
            {
                var st = _adapter.GetProfileState(p);
                return st.FirewallEnabled && st.DefaultOutboundAction == WindowsFirewallConstants.ActionBlock;
            });

            var mgmtRuleVerified = _adapter.ListRules().Any(r =>
                string.Equals(r.Name, ManagementRuleName, StringComparison.OrdinalIgnoreCase) && r.Enabled);

            if (!allBlocked || !mgmtRuleVerified)
            {
                _logger.LogError("Firewall verification failed after applying rules. Rolling back.");
                await RestoreCoreAsync(cancellationToken);
                return NetworkPolicyResult.Fail(true, "Firewall state verification failed; rolled back.", "VERIFY_FAILED");
            }

            _logger.LogInformation(
                "Internet restricted via Windows Defender Firewall. Allowed management endpoint(s): {Endpoints}:{Port}",
                string.Join(", ", mgmtAddresses),
                options.ManagementServerPort);

            return NetworkPolicyResult.Ok(
                internetAllowed: false,
                $"Internet restricted. Management channel allowed ({string.Join(", ", mgmtAddresses)}:{options.ManagementServerPort}).");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to apply Windows Firewall restriction. Attempting rollback.");
            try
            {
                await RestoreCoreAsync(cancellationToken);
            }
            catch (Exception rollbackEx)
            {
                _logger.LogError(rollbackEx, "Rollback also failed after restriction error.");
            }

            return NetworkPolicyResult.Fail(true, $"Firewall restriction failed: {ex.Message}", "FIREWALL_ERROR");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<NetworkPolicyResult> RestoreNormalAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!_adapter.IsSupportedOnCurrentPlatform())
                return NetworkPolicyResult.Fail(false, "Windows Defender Firewall API is unavailable on this OS.", "UNSUPPORTED_OS");

            if (!_adapter.IsAdministrator())
                return NetworkPolicyResult.Fail(false, "Administrator privileges are required to restore Windows Firewall.", "NOT_ADMIN");

            return await RestoreCoreAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to restore Windows Firewall state.");
            return NetworkPolicyResult.Fail(false, $"Firewall restore failed: {ex.Message}", "RESTORE_ERROR");
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<NetworkPolicyResult> RestoreCoreAsync(CancellationToken cancellationToken)
    {
        var baseline = await LoadBaselineAsync(cancellationToken);

        // 1. Restore saved profile baseline (or restore outbound Allow without disabling firewall if baseline is missing).
        if (baseline is not null && baseline.Profiles.Count > 0)
        {
            foreach (var snap in baseline.Profiles)
            {
                _adapter.SetProfileState(snap.Profile, snap.FirewallEnabled, snap.DefaultOutboundAction);
            }
        }
        else
        {
            foreach (var profile in WindowsFirewallConstants.IndividualProfiles)
            {
                var current = _adapter.GetProfileState(profile);
                _adapter.SetProfileState(profile, current.FirewallEnabled, WindowsFirewallConstants.ActionAllow);
            }
        }

        // 2. Remove ONLY Senkron's own rules (institutional rules remain untouched).
        RemoveSenkronRulesOnly();

        // 3. Verify clean revert before removing the baseline file.
        var remainingSenkronRules = _adapter.ListRules();
        if (remainingSenkronRules.Count > 0)
        {
            return NetworkPolicyResult.Fail(
                internetAllowed: false,
                $"Revert incomplete: {remainingSenkronRules.Count} Senkron firewall rule(s) still present.",
                "REVERT_INCOMPLETE");
        }

        if (baseline is not null)
        {
            foreach (var snap in baseline.Profiles)
            {
                var current = _adapter.GetProfileState(snap.Profile);
                if (current.DefaultOutboundAction != snap.DefaultOutboundAction)
                {
                    return NetworkPolicyResult.Fail(
                        internetAllowed: false,
                        $"Revert verification failed on firewall profile {snap.Profile}.",
                        "REVERT_VERIFY_FAILED");
                }
            }
        }

        DeleteBaselineFile();
        _logger.LogInformation("Windows Defender Firewall restored to baseline; all Senkron rules removed.");
        return NetworkPolicyResult.Ok(internetAllowed: true, "Windows Firewall restored and Senkron rules removed.");
    }

    private void RemoveSenkronRulesOnly()
    {
        var senkronRules = _adapter.ListRules()
            .Where(r => WindowsComFirewallAdapter.IsSenkronRule(r.Name, r.Grouping))
            .Select(r => r.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var name in senkronRules)
        {
            _adapter.RemoveRule(name);
        }
    }

    private async Task CaptureBaselineIfMissingAsync(CancellationToken cancellationToken)
    {
        if (File.Exists(_baselinePath))
            return;

        var snapshots = WindowsFirewallConstants.IndividualProfiles
            .Select(p => _adapter.GetProfileState(p))
            .ToList();

        var baseline = new FirewallBaseline
        {
            CapturedAtUtc = DateTimeOffset.UtcNow,
            Profiles = snapshots
        };

        var dir = Path.GetDirectoryName(_baselinePath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        var tmpPath = _baselinePath + ".tmp";
        var json = JsonSerializer.Serialize(baseline, JsonOptions);
        await File.WriteAllTextAsync(tmpPath, json, cancellationToken);
        File.Move(tmpPath, _baselinePath, overwrite: true);
    }

    private async Task<FirewallBaseline?> LoadBaselineAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_baselinePath))
            return null;

        try
        {
            var json = await File.ReadAllTextAsync(_baselinePath, cancellationToken);
            return JsonSerializer.Deserialize<FirewallBaseline>(json, JsonOptions);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read firewall baseline at {Path}; falling back to Outbound=Allow.", _baselinePath);
            return null;
        }
    }

    private void DeleteBaselineFile()
    {
        try
        {
            if (File.Exists(_baselinePath))
                File.Delete(_baselinePath);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not remove firewall baseline file {Path}.", _baselinePath);
        }
    }
}
