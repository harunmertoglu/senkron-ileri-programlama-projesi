using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Senkron.Agent.Configuration;
using Senkron.Agent.Storage;
using Senkron.Shared.Contracts;
using Senkron.Shared.Enums;
using Senkron.Shared.Models;

namespace Senkron.Agent.Services;

/// <summary>
/// Coordinates policy application, partial-success reporting, idempotency,
/// fail-safe network rollback, offline session deadlines, and reboot recovery.
/// </summary>
public sealed class PolicyOrchestrator
{
    private readonly INetworkPolicyProvider _networkProvider;
    private readonly IAppRestrictionProvider _appProvider;
    private readonly IAgentStateStore _stateStore;
    private readonly IAgentIdentityStore _identityStore;
    private readonly IManagementConnectivityProbe _connectivityProbe;
    private readonly IEventCollector _eventCollector;
    private readonly ITrayNotifier _trayNotifier;
    private readonly IOptions<AgentOptions> _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PolicyOrchestrator> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private PersistedAgentState _state = new();
    private bool _initialized;

    public PolicyOrchestrator(
        INetworkPolicyProvider networkProvider,
        IAppRestrictionProvider appProvider,
        IAgentStateStore stateStore,
        IAgentIdentityStore identityStore,
        IManagementConnectivityProbe connectivityProbe,
        IEventCollector eventCollector,
        ITrayNotifier trayNotifier,
        IOptions<AgentOptions> options,
        TimeProvider timeProvider,
        ILogger<PolicyOrchestrator> logger)
    {
        _networkProvider = networkProvider;
        _appProvider = appProvider;
        _stateStore = stateStore;
        _identityStore = identityStore;
        _connectivityProbe = connectivityProbe;
        _eventCollector = eventCollector;
        _trayNotifier = trayNotifier;
        _options = options;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public PolicyState CurrentPolicy => _state.EffectivePolicy;
    public bool HasUnverifiedRestrictions => _state.HasUnverifiedRestrictions;

    /// <summary>
    /// Restores persisted state after startup/reboot:
    /// - If a deadline has already expired, reverts cleanly to Normal mode.
    /// - If a restriction is still within its deadline, re-enforces it without extending the deadline.
    /// </summary>
    public async Task InitializeOnStartupAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            _initialized = false;
            await EnsureInitializedCoreAsync(cancellationToken);

            var policy = _state.EffectivePolicy;
            var now = _timeProvider.GetUtcNow();

            if (policy.ExpiresAtUtc.HasValue && policy.ExpiresAtUtc.Value <= now)
            {
                _logger.LogInformation(
                    "Persisted session {SessionId} expired at {ExpiresAtUtc}. Reverting to Normal mode on startup.",
                    policy.SessionId,
                    policy.ExpiresAtUtc);

                await RevertToNormalCoreAsync(
                    Guid.NewGuid(),
                    policy.SessionId,
                    "Session deadline expired while offline/powered off.",
                    cancellationToken);
                return;
            }

            if (!policy.HasAnyRestriction)
            {
                _logger.LogInformation("Startup state: {Mode} (no active restrictions).", policy.ModeName);
                var cleanup = await _appProvider.ClearRestrictionsAsync(cancellationToken);
                if (!cleanup.Success)
                {
                    _state = _state with { HasUnverifiedRestrictions = true };
                    await _stateStore.SaveAsync(_state, cancellationToken);
                }
                return;
            }

            _logger.LogInformation(
                "Re-enforcing persisted policy '{ModeName}' (session={SessionId}, version={Version}, expires={ExpiresAtUtc}) after startup.",
                policy.ModeName,
                policy.SessionId,
                policy.PolicyVersion,
                policy.ExpiresAtUtc);

            await ReEnforcePolicyCoreAsync(policy, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<CommandResult> ApplyCommandAsync(
        PolicyCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            await EnsureInitializedCoreAsync(cancellationToken);
            var now = _timeProvider.GetUtcNow();
            var deviceId = await GetDeviceIdAsync(cancellationToken);

            // 1. Reject expired command envelope
            if (command.CommandValidUntilUtc.HasValue && command.CommandValidUntilUtc.Value <= now)
            {
                return Reject(command, deviceId, "Command validity window has already expired.");
            }

            // 2. Reject delayed commands belonging to an already closed session
            var targetSessionId = command.SessionId ?? command.DesiredPolicy.SessionId;
            if (!string.IsNullOrWhiteSpace(targetSessionId)
                && _state.ClosedSessionIds.Contains(targetSessionId, StringComparer.Ordinal))
            {
                return Reject(command, deviceId, $"Session '{targetSessionId}' is already closed.");
            }

            // 3. Reject already-expired policy deadlines
            if (command.DesiredPolicy.ExpiresAtUtc.HasValue && command.DesiredPolicy.ExpiresAtUtc.Value <= now)
            {
                return Reject(command, deviceId, "Desired policy deadline has already passed.");
            }

            if (command.OrderAcrossSessions && command.PolicyVersion < _state.LastOrderedPolicyVersion)
                return Reject(command, deviceId, "A newer management policy has already been processed.");

            // 4. Idempotency: duplicate command ID returns current verified state without inverting
            if (_state.ProcessedCommandIds.Contains(command.CommandId))
            {
                _logger.LogInformation("Duplicate command {CommandId} ignored (idempotent).", command.CommandId);
                return new CommandResult
                {
                    CommandId = command.CommandId,
                    DeviceId = deviceId,
                    SessionId = _state.EffectivePolicy.SessionId,
                    PolicyVersion = _state.EffectivePolicy.PolicyVersion,
                    Status = _state.HasUnverifiedRestrictions ? CommandStatus.Unverified : CommandStatus.Applied,
                    NetworkApplied = true,
                    AppRestrictionApplied = true,
                    VerifiedPolicy = _state.EffectivePolicy,
                    VerifiedAtUtc = now
                };
            }

            // 5. Reject stale policy version within the same active session
            if (!string.IsNullOrWhiteSpace(targetSessionId)
                && string.Equals(_state.EffectivePolicy.SessionId, targetSessionId, StringComparison.Ordinal)
                && command.PolicyVersion < _state.EffectivePolicy.PolicyVersion)
            {
                return Reject(
                    command,
                    deviceId,
                    $"Stale policy version {command.PolicyVersion} < active version {_state.EffectivePolicy.PolicyVersion}.");
            }

            await RecordEventAsync(
                deviceId,
                targetSessionId,
                ActivityEventType.CommandReceived,
                $"Received policy '{command.DesiredPolicy.ModeName}' (v{command.PolicyVersion}, internet={command.DesiredPolicy.InternetAllowed}).",
                cancellationToken);

            var desired = command.DesiredPolicy with
            {
                SessionId = targetSessionId,
                PolicyVersion = command.PolicyVersion
            };

            // 6. Apply network policy (with fail-safe connectivity verification when restricting)
            var (networkResult, effectiveInternetAllowed) = await ApplyNetworkPolicyCoreAsync(desired.InternetAllowed, cancellationToken);

            // 7. Apply application restrictions (delegated to IAppRestrictionProvider)
            AppRestrictionResult appResult;
            IReadOnlyList<string> effectiveBlockedApps;
            if (desired.BlockedApplications.Count > 0)
            {
                appResult = await _appProvider.ApplyRestrictionsAsync(
                    desired.BlockedApplications,
                    desired.OpenAppWarningSeconds,
                    cancellationToken);
                effectiveBlockedApps = appResult.Success ? desired.BlockedApplications : _state.EffectivePolicy.BlockedApplications;
            }
            else
            {
                appResult = await _appProvider.ClearRestrictionsAsync(cancellationToken);
                effectiveBlockedApps = appResult.Success ? Array.Empty<string>() : _state.EffectivePolicy.BlockedApplications;
            }

            // 8. Compute verified effective state and command status
            var status = (networkResult.Success, appResult.Success) switch
            {
                (true, true) => CommandStatus.Applied,
                (true, false) or (false, true) => CommandStatus.PartiallyApplied,
                (false, false) => CommandStatus.Failed
            };

            var verifiedPolicy = desired with
            {
                InternetAllowed = effectiveInternetAllowed,
                BlockedApplications = effectiveBlockedApps
            };

            var hasUnverified = !networkResult.Verified || status != CommandStatus.Applied;
            var processed = new List<Guid>(_state.ProcessedCommandIds) { command.CommandId };

            _state = _state with
            {
                EffectivePolicy = status == CommandStatus.Failed ? _state.EffectivePolicy : verifiedPolicy,
                LastOrderedPolicyVersion = command.OrderAcrossSessions
                    ? command.PolicyVersion : _state.LastOrderedPolicyVersion,
                HasUnverifiedRestrictions = hasUnverified,
                LastUpdatedUtc = now,
                ProcessedCommandIds = processed
            };

            await _stateStore.SaveAsync(_state, cancellationToken);

            var result = new CommandResult
            {
                CommandId = command.CommandId,
                DeviceId = deviceId,
                SessionId = targetSessionId,
                PolicyVersion = command.PolicyVersion,
                Status = status,
                NetworkApplied = networkResult.Success,
                AppRestrictionApplied = appResult.Success,
                NetworkMessage = networkResult.Message,
                AppRestrictionMessage = appResult.Message,
                ErrorMessage = status == CommandStatus.Applied
                    ? null
                    : string.Join("; ", new[] { networkResult.Success ? null : networkResult.Message, appResult.Success ? null : appResult.Message }.Where(s => !string.IsNullOrWhiteSpace(s))),
                VerifiedPolicy = _state.EffectivePolicy,
                VerifiedAtUtc = _timeProvider.GetUtcNow()
            };

            await RecordEventAsync(
                deviceId,
                targetSessionId,
                status == CommandStatus.Applied ? ActivityEventType.CommandApplied : ActivityEventType.CommandFailed,
                $"Policy '{desired.ModeName}' result: {status}. {result.ErrorMessage ?? networkResult.Message}",
                cancellationToken);

            if (status is CommandStatus.Applied or CommandStatus.PartiallyApplied)
            {
                await _trayNotifier.NotifyAsync(new TrayNotification
                {
                    Severity = desired.HasAnyRestriction ? TrayNotificationSeverity.Warning : TrayNotificationSeverity.Info,
                    Title = $"Mod değişti: {desired.ModeName}",
                    Message = desired.InternetAllowed
                        ? (effectiveBlockedApps.Count > 0
                            ? $"İnternet açık. Kısıtlı uygulamalar: {string.Join(", ", effectiveBlockedApps)}."
                            : "İnternet erişimi açık.")
                        : (effectiveBlockedApps.Count > 0
                            ? $"İnternet erişimi ve {string.Join(", ", effectiveBlockedApps)} kısıtlandı."
                            : "İnternet erişimi kısıtlandı. Yönetim bağlantısı aktif."),
                    ModeName = desired.ModeName,
                    InternetAllowed = effectiveInternetAllowed,
                    ExpiresAtUtc = desired.ExpiresAtUtc,
                    BlockedApplications = effectiveBlockedApps
                }, cancellationToken);
            }

            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<CommandResult> RevertToNormalAsync(
        Guid commandId,
        string? closedSessionId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await EnsureInitializedCoreAsync(cancellationToken);
            return await RevertToNormalCoreAsync(commandId, closedSessionId, reason, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> CheckDeadlineAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await EnsureInitializedCoreAsync(cancellationToken);
            var policy = _state.EffectivePolicy;
            if (!policy.ExpiresAtUtc.HasValue)
                return false;

            if (_timeProvider.GetUtcNow() < policy.ExpiresAtUtc.Value)
                return false;

            _logger.LogInformation(
                "Active policy '{ModeName}' (session={SessionId}) reached deadline {ExpiresAtUtc}. Reverting to Normal.",
                policy.ModeName,
                policy.SessionId,
                policy.ExpiresAtUtc.Value);

            await RevertToNormalCoreAsync(
                Guid.NewGuid(),
                policy.SessionId,
                "Session deadline expired.",
                cancellationToken);

            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Independent local administrator recovery path: restores firewall rules and clears local
    /// policy state without requiring management server connectivity.
    /// </summary>
    public async Task<CommandResult> LocalAdminRecoverAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await EnsureInitializedCoreAsync(cancellationToken);
            var result = await RevertToNormalCoreAsync(
                Guid.NewGuid(),
                _state.EffectivePolicy.SessionId,
                "Local administrator recovery executed.",
                cancellationToken);

            var deviceId = await GetDeviceIdAsync(cancellationToken);
            await RecordEventAsync(
                deviceId,
                null,
                ActivityEventType.LocalRecovery,
                $"Local recovery completed with status {result.Status}. {result.NetworkMessage}",
                cancellationToken);

            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<DeviceHeartbeat> BuildHeartbeatAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await EnsureInitializedCoreAsync(cancellationToken);
            var deviceId = await GetDeviceIdAsync(cancellationToken);
            var (fwAvailable, fwDetail) = await _networkProvider.CheckAvailabilityAsync(cancellationToken);
            var apps = await _appProvider.CheckAvailabilityAsync(cancellationToken);
            var (launchBlockingAvailable, wmiAvailable) = (apps.LaunchBlocking, apps.Wmi);
            var pendingEvents = await _eventCollector.GetPendingCountAsync(cancellationToken);

            var isAdmin = OperatingSystem.IsWindows()
                ? Environment.IsPrivilegedProcess
                : true; // In Linux simulated dev mode, allow readiness reporting for testing.

            // Report every failing check (not only the first) so the panel can show the full picture.
            var problems = new List<string>();
            if (!isAdmin)
                problems.Add("Agent is not running with Administrator privileges.");
            if (!fwAvailable)
                problems.Add($"Firewall provider unavailable: {fwDetail}");
            // apps.Detail carries the provider's reason (foreign IFEO entry, missing student SID, WMI error...).
            if (!launchBlockingAvailable || !wmiAvailable)
            {
                var missing = (launchBlockingAvailable, wmiAvailable) switch
                {
                    (false, false) => "Launch blocking (IFEO) and WMI safety net unavailable",
                    (false, true) => "Launch blocking (IFEO) unavailable",
                    _ => "WMI safety net unavailable; restricted apps that start are not closed"
                };
                problems.Add($"{missing}: {apps.Detail}");
            }
            var warning = problems.Count == 0 ? null : string.Join(" ", problems);

            return new DeviceHeartbeat
            {
                DeviceId = deviceId,
                MachineName = Environment.MachineName,
                TimestampUtc = _timeProvider.GetUtcNow(),
                CurrentPolicy = _state.EffectivePolicy,
                HasUnverifiedRestrictions = _state.HasUnverifiedRestrictions,
                PendingEventCount = pendingEvents,
                ProtocolVersion = SenkronProtocol.Version,
                AgentBuild = AgentBuildInfo.Current,
                Readiness = new DeviceReadiness
                {
                    IsRunningAsAdministrator = isAdmin,
                    FirewallApiAvailable = fwAvailable,
                    LaunchBlockingAvailable = launchBlockingAvailable,
                    WmiAvailable = wmiAvailable,
                    ReadinessWarning = warning
                }
            };
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task EnsureInitializedCoreAsync(CancellationToken cancellationToken)
    {
        if (!_initialized)
        {
            _state = await _stateStore.LoadAsync(cancellationToken);
            _initialized = true;
        }

        await ResetVersionsIfPairedWithNewServerCoreAsync(cancellationToken);
    }

    /// <summary>
    /// Policy versions are numbered per management server (a fresh panel database starts at 1).
    /// After pairing with a different server, the old server's counters would make the agent
    /// reject every new command as "older" and make the server think the agent is up to date.
    /// Only the version numbering restarts; any active restriction and its deadline are kept,
    /// so re-pairing is never a way to leave an exam early.
    /// </summary>
    private async Task ResetVersionsIfPairedWithNewServerCoreAsync(CancellationToken cancellationToken)
    {
        var identity = await _identityStore.LoadAsync(cancellationToken);
        if (identity is not { IsComplete: true }
            || string.Equals(_state.PairedDeviceId, identity.DeviceId, StringComparison.Ordinal))
            return;

        _logger.LogInformation(
            "Agent is paired as {DeviceId} (previous: {PreviousDeviceId}); restarting policy version numbering from {OldVersion}.",
            identity.DeviceId,
            _state.PairedDeviceId ?? "unknown",
            Math.Max(_state.LastOrderedPolicyVersion, _state.EffectivePolicy.PolicyVersion));

        _state = _state with
        {
            PairedDeviceId = identity.DeviceId,
            LastOrderedPolicyVersion = 0,
            EffectivePolicy = _state.EffectivePolicy with { PolicyVersion = 0 },
            ProcessedCommandIds = new List<Guid>()
        };

        await _stateStore.SaveAsync(_state, cancellationToken);
    }

    private async Task<(NetworkPolicyResult Result, bool EffectiveInternetAllowed)> ApplyNetworkPolicyCoreAsync(
        bool internetAllowed,
        CancellationToken cancellationToken)
    {
        if (internetAllowed)
        {
            var restore = await _networkProvider.RestoreNormalAsync(cancellationToken);
            var actuallyRestricted = await _networkProvider.IsRestrictedAsync(cancellationToken);
            return (restore, !actuallyRestricted);
        }

        var restrictionOptions = await BuildNetworkRestrictionOptionsAsync(cancellationToken);
        if (restrictionOptions.ManagementServerAddresses.Count == 0)
        {
            return (
                NetworkPolicyResult.Fail(
                    internetAllowed: true,
                    "Cannot restrict internet: management server address could not be resolved.",
                    "MISSING_MGMT_ADDR"),
                true);
        }

        var restrict = await _networkProvider.RestrictToManagementOnlyAsync(restrictionOptions, cancellationToken);
        if (!restrict.Success)
        {
            var actuallyRestricted = await _networkProvider.IsRestrictedAsync(cancellationToken);
            return (restrict, !actuallyRestricted);
        }

        // Fail-safe: verify management server remains reachable after firewall activation.
        var reachable = await _connectivityProbe.VerifyConnectivityAsync(cancellationToken);
        if (!reachable)
        {
            _logger.LogError("Management server unreachable after restricting internet. Triggering automatic rollback!");
            var rollback = await _networkProvider.RestoreNormalAsync(cancellationToken);
            var stillRestricted = await _networkProvider.IsRestrictedAsync(cancellationToken);

            var msg = rollback.Success
                ? "Management connectivity check failed after applying firewall policy; automatically reverted."
                : $"Management connectivity check failed AND automatic rollback failed: {rollback.Message}";

            return (
                NetworkPolicyResult.Fail(!stillRestricted, msg, "CONNECTIVITY_FAILSAFE_ROLLBACK"),
                !stillRestricted);
        }

        return (restrict, false);
    }

    private async Task ReEnforcePolicyCoreAsync(PolicyState policy, CancellationToken cancellationToken)
    {
        var (netResult, effectiveInternet) = await ApplyNetworkPolicyCoreAsync(policy.InternetAllowed, cancellationToken);
        var appResult = policy.BlockedApplications.Count > 0
            ? await _appProvider.ApplyRestrictionsAsync(policy.BlockedApplications, policy.OpenAppWarningSeconds, cancellationToken)
            : await _appProvider.ClearRestrictionsAsync(cancellationToken);

        _state = _state with
        {
            EffectivePolicy = policy with { InternetAllowed = effectiveInternet },
            HasUnverifiedRestrictions = !netResult.Success || !appResult.Success,
            LastUpdatedUtc = _timeProvider.GetUtcNow()
        };

        await _stateStore.SaveAsync(_state, cancellationToken);
    }

    private async Task<CommandResult> RevertToNormalCoreAsync(
        Guid commandId,
        string? closedSessionId,
        string reason,
        CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();
        var deviceId = await GetDeviceIdAsync(cancellationToken);

        var netResult = await _networkProvider.RestoreNormalAsync(cancellationToken);
        var appResult = await _appProvider.ClearRestrictionsAsync(cancellationToken);

        var closedSessions = new List<string>(_state.ClosedSessionIds);
        var sessionToClose = closedSessionId ?? _state.EffectivePolicy.SessionId;
        if (!string.IsNullOrWhiteSpace(sessionToClose)
            && !closedSessions.Contains(sessionToClose, StringComparer.Ordinal))
        {
            closedSessions.Add(sessionToClose);
        }

        var processed = new List<Guid>(_state.ProcessedCommandIds) { commandId };
        var allReverted = netResult.Success && appResult.Success;

        var newPolicy = allReverted
            ? PolicyState.Normal(_state.EffectivePolicy.PolicyVersion + 1)
            : _state.EffectivePolicy with
            {
                InternetAllowed = netResult.Success || _state.EffectivePolicy.InternetAllowed,
                BlockedApplications = appResult.Success ? Array.Empty<string>() : _state.EffectivePolicy.BlockedApplications
            };

        _state = _state with
        {
            EffectivePolicy = newPolicy,
            HasUnverifiedRestrictions = !allReverted,
            LastUpdatedUtc = now,
            ClosedSessionIds = closedSessions,
            ProcessedCommandIds = processed
        };

        await _stateStore.SaveAsync(_state, cancellationToken);

        var status = (netResult.Success, appResult.Success) switch
        {
            (true, true) => CommandStatus.Applied,
            (true, false) or (false, true) => CommandStatus.PartiallyApplied,
            (false, false) => CommandStatus.Failed
        };

        await RecordEventAsync(
            deviceId,
            sessionToClose,
            ActivityEventType.PolicyReverted,
            $"Revert to Normal ({reason}): {status}. Network={netResult.Message}",
            cancellationToken);

        if (allReverted)
        {
            await _trayNotifier.NotifyAsync(new TrayNotification
            {
                Severity = TrayNotificationSeverity.Info,
                Title = "Normal moda dönüldü",
                Message = "Tüm Senkron kısıtlamaları kaldırıldı.",
                ModeName = "Normal",
                InternetAllowed = true,
                ExpiresAtUtc = null,
                BlockedApplications = Array.Empty<string>()
            }, cancellationToken);
        }

        return new CommandResult
        {
            CommandId = commandId,
            DeviceId = deviceId,
            SessionId = sessionToClose,
            PolicyVersion = newPolicy.PolicyVersion,
            Status = status,
            NetworkApplied = netResult.Success,
            AppRestrictionApplied = appResult.Success,
            NetworkMessage = netResult.Message,
            AppRestrictionMessage = appResult.Message,
            ErrorMessage = allReverted ? null : $"Revert incomplete: {netResult.Message}; {appResult.Message}",
            VerifiedPolicy = _state.EffectivePolicy,
            VerifiedAtUtc = _timeProvider.GetUtcNow()
        };
    }

    private async Task<NetworkRestrictionOptions> BuildNetworkRestrictionOptionsAsync(CancellationToken cancellationToken)
    {
        var identity = await _identityStore.LoadAsync(cancellationToken);
        var addresses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var port = 5443;

        if (identity is not null && Uri.TryCreate(identity.ServerUrl, UriKind.Absolute, out var uri))
        {
            port = uri.Port > 0 ? uri.Port : 443;
            var host = uri.Host;

            if (IPAddress.TryParse(host, out var ip))
            {
                addresses.Add(ip.ToString());
            }
            else
            {
                try
                {
                    var resolved = await Dns.GetHostAddressesAsync(host, cancellationToken);
                    foreach (var addr in resolved)
                        addresses.Add(addr.ToString());
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Could not resolve management server hostname '{Host}'.", host);
                }
            }
        }

        foreach (var extra in _options.Value.ExtraAllowedAddresses)
        {
            if (!string.IsNullOrWhiteSpace(extra))
                addresses.Add(extra.Trim());
        }

        return new NetworkRestrictionOptions
        {
            ManagementServerAddresses = addresses.ToList(),
            ManagementServerPort = port,
            AllowDns = _options.Value.AllowDnsWhenRestricted,
            AllowDhcp = _options.Value.AllowDhcpWhenRestricted,
            ExtraAllowedAddresses = _options.Value.ExtraAllowedAddresses
        };
    }

    private CommandResult Reject(PolicyCommand command, string deviceId, string reason)
    {
        _logger.LogWarning("Rejected command {CommandId}: {Reason}", command.CommandId, reason);
        return new CommandResult
        {
            CommandId = command.CommandId,
            DeviceId = deviceId,
            SessionId = command.SessionId ?? command.DesiredPolicy.SessionId,
            PolicyVersion = command.PolicyVersion,
            Status = CommandStatus.Rejected,
            NetworkApplied = false,
            AppRestrictionApplied = false,
            ErrorMessage = reason,
            VerifiedPolicy = _state.EffectivePolicy,
            VerifiedAtUtc = _timeProvider.GetUtcNow()
        };
    }

    private async Task<string> GetDeviceIdAsync(CancellationToken cancellationToken)
    {
        var identity = await _identityStore.LoadAsync(cancellationToken);
        return !string.IsNullOrWhiteSpace(identity?.DeviceId) ? identity.DeviceId : Environment.MachineName;
    }

    private Task RecordEventAsync(
        string deviceId,
        string? sessionId,
        ActivityEventType type,
        string summary,
        CancellationToken cancellationToken)
    {
        return _eventCollector.RecordAsync(new ActivityEvent
        {
            DeviceId = deviceId,
            SessionId = sessionId,
            OccurredAtUtc = _timeProvider.GetUtcNow(),
            EventType = type,
            Summary = summary
        }, cancellationToken);
    }
}
