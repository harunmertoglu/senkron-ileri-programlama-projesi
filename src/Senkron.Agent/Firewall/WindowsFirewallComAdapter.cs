using System.Collections;
using System.Reflection;
using System.Runtime.Versioning;

namespace Senkron.Agent.Firewall;

public static class WindowsFirewallConstants
{
    public const string RuleGroup = "Senkron";
    public const string RulePrefix = "Senkron_Allow_";

    // NET_FW_PROFILE_TYPE2_
    public const int ProfileDomain = 1;
    public const int ProfilePrivate = 2;
    public const int ProfilePublic = 4;
    public const int ProfileAll = 0x7FFFFFFF;

    public static readonly int[] IndividualProfiles = [ProfileDomain, ProfilePrivate, ProfilePublic];

    // NET_FW_ACTION_
    public const int ActionBlock = 0;
    public const int ActionAllow = 1;

    // NET_FW_RULE_DIRECTION_
    public const int DirectionIn = 1;
    public const int DirectionOut = 2;

    // NET_FW_IP_PROTOCOL_
    public const int ProtocolTcp = 6;
    public const int ProtocolUdp = 17;
    public const int ProtocolAny = 256;
}

public sealed record FirewallRuleSpec
{
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Grouping { get; init; } = WindowsFirewallConstants.RuleGroup;
    public int Direction { get; init; } = WindowsFirewallConstants.DirectionOut;
    public int Action { get; init; } = WindowsFirewallConstants.ActionAllow;
    public int Protocol { get; init; } = WindowsFirewallConstants.ProtocolTcp;
    public string? RemoteAddresses { get; init; }
    public string? RemotePorts { get; init; }
    public int Profiles { get; init; } = WindowsFirewallConstants.ProfileAll;
    public bool Enabled { get; init; } = true;
}

public sealed record FirewallProfileSnapshot
{
    public int Profile { get; init; }
    public bool FirewallEnabled { get; init; }
    public int DefaultOutboundAction { get; init; }
}

/// <summary>
/// Thin abstraction over Windows Firewall COM API (HNetCfg.FwPolicy2 / HNetCfg.FWRule)
/// so firewall policy logic, rule ordering, baseline preservation, and rollback can be
/// exhaustively unit tested on both Linux and Windows.
/// </summary>
public interface IFirewallComAdapter
{
    bool IsSupportedOnCurrentPlatform();
    bool IsAdministrator();
    FirewallProfileSnapshot GetProfileState(int profile);
    void SetProfileState(int profile, bool firewallEnabled, int defaultOutboundAction);
    void AddRule(FirewallRuleSpec spec);
    IReadOnlyList<FirewallRuleSpec> ListRules();
    void RemoveRule(string ruleName);
}

/// <summary>
/// Real Windows Defender Firewall COM API adapter using HNetCfg.FwPolicy2 and HNetCfg.FWRule
/// via IDispatch (Type.InvokeMember), avoiding fragile vtable ComImport declarations.
/// </summary>
public sealed class WindowsComFirewallAdapter : IFirewallComAdapter
{
    private const string PolicyProgId = "HNetCfg.FwPolicy2";
    private const string RuleProgId = "HNetCfg.FWRule";

    public bool IsSupportedOnCurrentPlatform()
    {
        if (!OperatingSystem.IsWindows())
            return false;

        return Type.GetTypeFromProgID(PolicyProgId) is not null
            && Type.GetTypeFromProgID(RuleProgId) is not null;
    }

    public bool IsAdministrator() =>
        OperatingSystem.IsWindows() && Environment.IsPrivilegedProcess;

    [SupportedOSPlatform("windows")]
    public FirewallProfileSnapshot GetProfileState(int profile)
    {
        var (policy, policyType) = CreatePolicy();
        var enabled = Convert.ToBoolean(policyType.InvokeMember(
            "FirewallEnabled",
            BindingFlags.GetProperty,
            null,
            policy,
            [profile]));

        var outbound = Convert.ToInt32(policyType.InvokeMember(
            "DefaultOutboundAction",
            BindingFlags.GetProperty,
            null,
            policy,
            [profile]));

        return new FirewallProfileSnapshot
        {
            Profile = profile,
            FirewallEnabled = enabled,
            DefaultOutboundAction = outbound
        };
    }

    [SupportedOSPlatform("windows")]
    public void SetProfileState(int profile, bool firewallEnabled, int defaultOutboundAction)
    {
        var (policy, policyType) = CreatePolicy();

        policyType.InvokeMember(
            "FirewallEnabled",
            BindingFlags.SetProperty,
            null,
            policy,
            [profile, firewallEnabled]);

        policyType.InvokeMember(
            "DefaultOutboundAction",
            BindingFlags.SetProperty,
            null,
            policy,
            [profile, defaultOutboundAction]);
    }

    [SupportedOSPlatform("windows")]
    public void AddRule(FirewallRuleSpec spec)
    {
        var (policy, policyType) = CreatePolicy();
        var ruleType = Type.GetTypeFromProgID(RuleProgId)
            ?? throw new PlatformNotSupportedException($"COM ProgID '{RuleProgId}' is unavailable.");
        var rule = Activator.CreateInstance(ruleType)
            ?? throw new InvalidOperationException($"Failed to instantiate COM object '{RuleProgId}'.");

        SetProp(ruleType, rule, "Name", spec.Name);
        SetProp(ruleType, rule, "Description", spec.Description);
        SetProp(ruleType, rule, "Grouping", spec.Grouping);
        SetProp(ruleType, rule, "Direction", spec.Direction);
        SetProp(ruleType, rule, "Action", spec.Action);
        SetProp(ruleType, rule, "Protocol", spec.Protocol);
        SetProp(ruleType, rule, "Profiles", spec.Profiles);

        if (!string.IsNullOrWhiteSpace(spec.RemoteAddresses))
            SetProp(ruleType, rule, "RemoteAddresses", spec.RemoteAddresses);

        if (!string.IsNullOrWhiteSpace(spec.RemotePorts)
            && (spec.Protocol == WindowsFirewallConstants.ProtocolTcp || spec.Protocol == WindowsFirewallConstants.ProtocolUdp))
        {
            SetProp(ruleType, rule, "RemotePorts", spec.RemotePorts);
        }

        SetProp(ruleType, rule, "Enabled", spec.Enabled);

        var rules = policyType.InvokeMember("Rules", BindingFlags.GetProperty, null, policy, null)
            ?? throw new InvalidOperationException("Could not access INetFwPolicy2.Rules collection.");

        rules.GetType().InvokeMember("Add", BindingFlags.InvokeMethod, null, rules, [rule]);
    }

    [SupportedOSPlatform("windows")]
    public IReadOnlyList<FirewallRuleSpec> ListRules()
    {
        var (policy, policyType) = CreatePolicy();
        var rulesObj = policyType.InvokeMember("Rules", BindingFlags.GetProperty, null, policy, null)
            ?? throw new InvalidOperationException("Could not access INetFwPolicy2.Rules collection.");

        var list = new List<FirewallRuleSpec>();
        if (rulesObj is IEnumerable enumerable)
        {
            foreach (var rule in enumerable)
            {
                if (rule is null) continue;
                var rt = rule.GetType();
                var name = GetPropString(rt, rule, "Name") ?? string.Empty;
                var grouping = GetPropString(rt, rule, "Grouping") ?? string.Empty;

                // Only hydrate full details for Senkron rules to stay fast on machines with hundreds of rules.
                if (!IsSenkronRule(name, grouping))
                    continue;

                list.Add(new FirewallRuleSpec
                {
                    Name = name,
                    Description = GetPropString(rt, rule, "Description") ?? string.Empty,
                    Grouping = grouping,
                    Direction = GetPropInt(rt, rule, "Direction"),
                    Action = GetPropInt(rt, rule, "Action"),
                    Protocol = GetPropInt(rt, rule, "Protocol"),
                    RemoteAddresses = GetPropString(rt, rule, "RemoteAddresses"),
                    RemotePorts = GetPropString(rt, rule, "RemotePorts"),
                    Profiles = GetPropInt(rt, rule, "Profiles"),
                    Enabled = GetPropBool(rt, rule, "Enabled")
                });
            }
        }

        return list;
    }

    [SupportedOSPlatform("windows")]
    public void RemoveRule(string ruleName)
    {
        var (policy, policyType) = CreatePolicy();
        var rules = policyType.InvokeMember("Rules", BindingFlags.GetProperty, null, policy, null)
            ?? throw new InvalidOperationException("Could not access INetFwPolicy2.Rules collection.");

        rules.GetType().InvokeMember("Remove", BindingFlags.InvokeMethod, null, rules, [ruleName]);
    }

    public static bool IsSenkronRule(string? name, string? grouping) =>
        string.Equals(grouping, WindowsFirewallConstants.RuleGroup, StringComparison.OrdinalIgnoreCase)
        || (!string.IsNullOrWhiteSpace(name) && name.StartsWith(WindowsFirewallConstants.RulePrefix, StringComparison.OrdinalIgnoreCase));

    [SupportedOSPlatform("windows")]
    private static (object Policy, Type PolicyType) CreatePolicy()
    {
        var policyType = Type.GetTypeFromProgID(PolicyProgId)
            ?? throw new PlatformNotSupportedException($"COM ProgID '{PolicyProgId}' is unavailable.");
        var policy = Activator.CreateInstance(policyType)
            ?? throw new InvalidOperationException($"Failed to instantiate COM object '{PolicyProgId}'.");
        return (policy, policyType);
    }

    private static void SetProp(Type t, object target, string name, object value) =>
        t.InvokeMember(name, BindingFlags.SetProperty, null, target, [value]);

    private static string? GetPropString(Type t, object target, string name) =>
        t.InvokeMember(name, BindingFlags.GetProperty, null, target, null)?.ToString();

    private static int GetPropInt(Type t, object target, string name) =>
        Convert.ToInt32(t.InvokeMember(name, BindingFlags.GetProperty, null, target, null));

    private static bool GetPropBool(Type t, object target, string name) =>
        Convert.ToBoolean(t.InvokeMember(name, BindingFlags.GetProperty, null, target, null));
}
