using Microsoft.Extensions.Logging.Abstractions;
using Senkron.Agent.Firewall;
using Senkron.Shared.Contracts;

namespace Senkron.Agent.Tests;

public sealed class WindowsFirewallProviderTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _baselinePath;

    public WindowsFirewallProviderTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "senkron-fw-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _baselinePath = Path.Combine(_tempDir, "firewall-baseline.json");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public async Task Restrict_AddsAllowRulesBeforeBlockingOutbound_AndPreservesInstitutionalRules()
    {
        var adapter = new FakeFirewallComAdapter();
        // Pre-existing institutional rule that must NEVER be touched
        adapter.AllRules.Add(new FirewallRuleSpec
        {
            Name = "Corp_Allow_Internal_App",
            Grouping = "CorpIT",
            Direction = WindowsFirewallConstants.DirectionOut,
            Action = WindowsFirewallConstants.ActionAllow
        });

        var provider = new WindowsFirewallNetworkPolicyProvider(
            adapter,
            _baselinePath,
            NullLogger<WindowsFirewallNetworkPolicyProvider>.Instance);

        var opts = new NetworkRestrictionOptions
        {
            ManagementServerAddresses = ["192.168.122.1", "fe80::1"],
            ManagementServerPort = 5443,
            AllowDns = true,
            AllowDhcp = true
        };

        var restrictRes = await provider.RestrictToManagementOnlyAsync(opts);
        Assert.True(restrictRes.Success);
        Assert.True(restrictRes.Verified);
        Assert.False(restrictRes.InternetAllowed);
        Assert.True(await provider.IsRestrictedAsync());

        // Verify allow rules were added BEFORE any profile switched to Block
        var firstAddIdx = adapter.OperationLog.FindIndex(op => op.StartsWith("AddRule:Senkron_Allow_ManagementServer_TCP"));
        var firstBlockIdx = adapter.OperationLog.FindIndex(op => op.Contains("Action=0"));
        Assert.True(firstAddIdx >= 0 && firstBlockIdx > firstAddIdx,
            "Management ALLOW rule must be added BEFORE switching DefaultOutboundAction to BLOCK.");

        // Verify all 3 profiles are blocked
        foreach (var profile in WindowsFirewallConstants.IndividualProfiles)
        {
            Assert.Equal(WindowsFirewallConstants.ActionBlock, adapter.GetProfileState(profile).DefaultOutboundAction);
        }

        // Verify institutional rule is intact
        Assert.Contains(adapter.AllRules, r => r.Name == "Corp_Allow_Internal_App" && r.Grouping == "CorpIT");
        Assert.True(File.Exists(_baselinePath));

        // Now restore and verify baseline + institutional rules
        var restoreRes = await provider.RestoreNormalAsync();
        Assert.True(restoreRes.Success);
        Assert.True(restoreRes.InternetAllowed);
        Assert.False(await provider.IsRestrictedAsync());
        Assert.False(File.Exists(_baselinePath));

        foreach (var profile in WindowsFirewallConstants.IndividualProfiles)
        {
            Assert.Equal(WindowsFirewallConstants.ActionAllow, adapter.GetProfileState(profile).DefaultOutboundAction);
        }

        Assert.Single(adapter.AllRules);
        Assert.Equal("Corp_Allow_Internal_App", adapter.AllRules[0].Name);
    }

    [Fact]
    public async Task RestrictTwice_DoesNotOverwriteOriginalInstitutionalBaseline()
    {
        var adapter = new FakeFirewallComAdapter();
        // Suppose Domain profile originally had FirewallEnabled=false, Outbound=Allow
        adapter.Profiles[WindowsFirewallConstants.ProfileDomain] = new FirewallProfileSnapshot
        {
            Profile = WindowsFirewallConstants.ProfileDomain,
            FirewallEnabled = false,
            DefaultOutboundAction = WindowsFirewallConstants.ActionAllow
        };

        var provider = new WindowsFirewallNetworkPolicyProvider(
            adapter,
            _baselinePath,
            NullLogger<WindowsFirewallNetworkPolicyProvider>.Instance);

        var opts = new NetworkRestrictionOptions { ManagementServerAddresses = ["10.0.0.5"], ManagementServerPort = 5443 };

        Assert.True((await provider.RestrictToManagementOnlyAsync(opts)).Success);
        Assert.True((await provider.RestrictToManagementOnlyAsync(opts)).Success);

        var restoreRes = await provider.RestoreNormalAsync();
        Assert.True(restoreRes.Success);

        // Original Domain profile setting (FirewallEnabled=false) must be preserved
        var restoredDomain = adapter.GetProfileState(WindowsFirewallConstants.ProfileDomain);
        Assert.False(restoredDomain.FirewallEnabled);
        Assert.Equal(WindowsFirewallConstants.ActionAllow, restoredDomain.DefaultOutboundAction);
    }

    [Fact]
    public async Task Restrict_FailsCleanlyWhenNotAdministrator()
    {
        var adapter = new FakeFirewallComAdapter { IsAdmin = false };
        var provider = new WindowsFirewallNetworkPolicyProvider(
            adapter,
            _baselinePath,
            NullLogger<WindowsFirewallNetworkPolicyProvider>.Instance);

        var res = await provider.RestrictToManagementOnlyAsync(new NetworkRestrictionOptions
        {
            ManagementServerAddresses = ["192.168.1.10"],
            ManagementServerPort = 5443
        });

        Assert.False(res.Success);
        Assert.Equal("NOT_ADMIN", res.ErrorCode);
        Assert.Empty(adapter.OperationLog);
    }

    private sealed class FakeFirewallComAdapter : IFirewallComAdapter
    {
        public bool IsSupported { get; set; } = true;
        public bool IsAdmin { get; set; } = true;
        public List<string> OperationLog { get; } = new();
        public List<FirewallRuleSpec> AllRules { get; } = new();
        public Dictionary<int, FirewallProfileSnapshot> Profiles { get; } = new()
        {
            [WindowsFirewallConstants.ProfileDomain] = new() { Profile = WindowsFirewallConstants.ProfileDomain, FirewallEnabled = true, DefaultOutboundAction = WindowsFirewallConstants.ActionAllow },
            [WindowsFirewallConstants.ProfilePrivate] = new() { Profile = WindowsFirewallConstants.ProfilePrivate, FirewallEnabled = true, DefaultOutboundAction = WindowsFirewallConstants.ActionAllow },
            [WindowsFirewallConstants.ProfilePublic] = new() { Profile = WindowsFirewallConstants.ProfilePublic, FirewallEnabled = true, DefaultOutboundAction = WindowsFirewallConstants.ActionAllow }
        };

        public bool IsSupportedOnCurrentPlatform() => IsSupported;
        public bool IsAdministrator() => IsAdmin;
        public FirewallProfileSnapshot GetProfileState(int profile) => Profiles[profile];

        public void SetProfileState(int profile, bool firewallEnabled, int defaultOutboundAction)
        {
            OperationLog.Add($"SetProfile:{profile}:Enabled={firewallEnabled}:Action={defaultOutboundAction}");
            Profiles[profile] = new FirewallProfileSnapshot
            {
                Profile = profile,
                FirewallEnabled = firewallEnabled,
                DefaultOutboundAction = defaultOutboundAction
            };
        }

        public void AddRule(FirewallRuleSpec spec)
        {
            OperationLog.Add($"AddRule:{spec.Name}");
            AllRules.Add(spec);
        }

        public IReadOnlyList<FirewallRuleSpec> ListRules() =>
            AllRules.Where(r => WindowsComFirewallAdapter.IsSenkronRule(r.Name, r.Grouping)).ToList();

        public void RemoveRule(string ruleName)
        {
            OperationLog.Add($"RemoveRule:{ruleName}");
            AllRules.RemoveAll(r => string.Equals(r.Name, ruleName, StringComparison.OrdinalIgnoreCase));
        }
    }
}
