using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Senkron.Agent.Configuration;
using Senkron.Agent.Firewall;
using Senkron.Agent.Services;
using Senkron.Agent.Storage;
using Senkron.Shared.Contracts;
using Senkron.Shared.Enums;
using Senkron.Shared.Models;

namespace Senkron.Agent.Tests;

public sealed class PolicyOrchestratorTests : IDisposable
{
    private readonly string _tempDir;
    private readonly TestTimeProvider _clock;
    private readonly FileAgentStateStore _stateStore;
    private readonly FileAgentIdentityStore _identityStore;
    private readonly SimulatedNetworkPolicyProvider _networkProvider;
    private readonly FakeAppProvider _appProvider;
    private readonly FakeProbe _probe;
    private readonly InMemoryEventCollector _events;

    public PolicyOrchestratorTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "senkron-orch-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _clock = new TestTimeProvider(new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero));
        _stateStore = new FileAgentStateStore(Path.Combine(_tempDir, "state.json"), NullLogger<FileAgentStateStore>.Instance);
        _identityStore = new FileAgentIdentityStore(Path.Combine(_tempDir, "identity.json"), NullLogger<FileAgentIdentityStore>.Instance);
        _networkProvider = new SimulatedNetworkPolicyProvider(NullLogger<SimulatedNetworkPolicyProvider>.Instance);
        _appProvider = new FakeAppProvider();
        _probe = new FakeProbe { IsReachable = true };
        _events = new InMemoryEventCollector();

        _identityStore.SaveAsync(new AgentIdentity
        {
            DeviceId = "LAB-PC-01",
            DeviceToken = "secret-token",
            ServerUrl = "https://192.168.122.1:5443",
            ServerThumbprintSha256 = new string('A', 64)
        }).GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    private PolicyOrchestrator CreateOrchestrator() => new(
        _networkProvider,
        _appProvider,
        _stateStore,
        _identityStore,
        _probe,
        _events,
        new LoggingTrayNotifier(NullLogger<LoggingTrayNotifier>.Instance),
        Options.Create(new AgentOptions { DataDirectory = _tempDir }),
        _clock,
        NullLogger<PolicyOrchestrator>.Instance);

    [Fact]
    public async Task ApplyCommand_FailSafeRollback_WhenManagementProbeFails()
    {
        _probe.IsReachable = false;
        var orch = CreateOrchestrator();

        var cmd = new PolicyCommand
        {
            TargetDeviceId = "LAB-PC-01",
            SessionId = "exam-1",
            PolicyVersion = 1,
            DesiredPolicy = new PolicyState
            {
                ModeName = "Sınav",
                ModeType = PolicyModeType.Exam,
                InternetAllowed = false,
                ExpiresAtUtc = _clock.GetUtcNow().AddMinutes(30)
            }
        };

        var result = await orch.ApplyCommandAsync(cmd);

        Assert.False(result.NetworkApplied);
        Assert.False(await _networkProvider.IsRestrictedAsync());
        Assert.True(orch.CurrentPolicy.InternetAllowed);
        Assert.Contains("automatically reverted", result.NetworkMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ApplyCommand_DuplicateIdIsIdempotent_AndClosedSessionRejectsDelayedCommands()
    {
        var orch = CreateOrchestrator();
        var cmdId = Guid.NewGuid();

        var examCmd = new PolicyCommand
        {
            CommandId = cmdId,
            TargetDeviceId = "LAB-PC-01",
            SessionId = "exam-42",
            PolicyVersion = 1,
            DesiredPolicy = new PolicyState
            {
                ModeName = "Sınav",
                ModeType = PolicyModeType.Exam,
                InternetAllowed = false,
                ExpiresAtUtc = _clock.GetUtcNow().AddMinutes(20)
            }
        };

        var first = await orch.ApplyCommandAsync(examCmd);
        Assert.Equal(CommandStatus.Applied, first.Status);
        Assert.False(orch.CurrentPolicy.InternetAllowed);

        // Sending exact same command again must stay restricted (never toggle/invert)
        var dup = await orch.ApplyCommandAsync(examCmd);
        Assert.Equal(CommandStatus.Applied, dup.Status);
        Assert.False(orch.CurrentPolicy.InternetAllowed);

        // Revert & close session
        var revert = await orch.RevertToNormalAsync(Guid.NewGuid(), "exam-42", "Exam ended");
        Assert.Equal(CommandStatus.Applied, revert.Status);
        Assert.True(orch.CurrentPolicy.InternetAllowed);

        // Delayed command for closed session-42 must be rejected
        var delayed = examCmd with { CommandId = Guid.NewGuid(), PolicyVersion = 2 };
        var delayedRes = await orch.ApplyCommandAsync(delayed);
        Assert.Equal(CommandStatus.Rejected, delayedRes.Status);
        Assert.True(orch.CurrentPolicy.InternetAllowed);
    }

    [Fact]
    public async Task ApplyCommand_OlderServerVersionCannotReplaceNormalAfterRestart()
    {
        var orch = CreateOrchestrator();
        var normal = new PolicyCommand
        {
            TargetDeviceId = "LAB-PC-01",
            DesiredPolicy = PolicyState.Normal(2),
            PolicyVersion = 2,
            OrderAcrossSessions = true
        };
        Assert.Equal(CommandStatus.Applied, (await orch.ApplyCommandAsync(normal)).Status);

        var afterRestart = CreateOrchestrator();
        var delayed = new PolicyCommand
        {
            TargetDeviceId = normal.TargetDeviceId,
            PolicyVersion = 1,
            OrderAcrossSessions = true,
            SessionId = "older-quiz",
            DesiredPolicy = new PolicyState
            {
                ModeType = PolicyModeType.Exam,
                InternetAllowed = false,
                ExpiresAtUtc = _clock.GetUtcNow().AddMinutes(5)
            }
        };

        Assert.Equal(CommandStatus.Rejected, (await afterRestart.ApplyCommandAsync(delayed)).Status);
        Assert.Equal(PolicyModeType.Normal, afterRestart.CurrentPolicy.ModeType);
        Assert.False(await _networkProvider.IsRestrictedAsync());
    }

    [Fact]
    public async Task ApplyCommand_AcceptsVersionOneFromNewServer_AfterRepairing()
    {
        var orch = CreateOrchestrator();
        Assert.Equal(CommandStatus.Applied, (await orch.ApplyCommandAsync(OrderedNormal(10))).Status);

        await RepairWithNewServerAsync();
        var afterRepair = CreateOrchestrator();

        var result = await afterRepair.ApplyCommandAsync(OrderedInternetRestriction(1, "NEW-PANEL-DEVICE"));

        Assert.Equal(CommandStatus.Applied, result.Status);
        Assert.False(afterRepair.CurrentPolicy.InternetAllowed);
        Assert.True(await _networkProvider.IsRestrictedAsync());
    }

    [Fact]
    public async Task ApplyCommand_AcceptsVersionOne_WhenStateFileWasWrittenBeforePairingTracking()
    {
        // Field case: agent-state.json from earlier tests (no paired device recorded) with version 10.
        await File.WriteAllTextAsync(Path.Combine(_tempDir, "state.json"), """
            {
              "EffectivePolicy": { "ModeName": "Normal", "ModeType": 0, "InternetAllowed": true, "PolicyVersion": 10 },
              "LastOrderedPolicyVersion": 10,
              "HasUnverifiedRestrictions": false,
              "ClosedSessionIds": [],
              "ProcessedCommandIds": []
            }
            """);
        var orch = CreateOrchestrator();

        var result = await orch.ApplyCommandAsync(OrderedInternetRestriction(1, "LAB-PC-01"));

        Assert.Equal(CommandStatus.Applied, result.Status);
        Assert.False(orch.CurrentPolicy.InternetAllowed);
    }

    [Fact]
    public async Task Heartbeat_ReportsResetPolicyVersion_AfterRepairing_SoServerResendsTarget()
    {
        var orch = CreateOrchestrator();
        await orch.ApplyCommandAsync(OrderedNormal(10));

        await RepairWithNewServerAsync();
        var heartbeat = await CreateOrchestrator().BuildHeartbeatAsync();

        Assert.Equal("NEW-PANEL-DEVICE", heartbeat.DeviceId);
        Assert.Equal(0, heartbeat.CurrentPolicy.PolicyVersion);
    }

    [Fact]
    public async Task Heartbeat_CarriesProtocolVersionAndBuild_SoPanelCanDetectOutdatedAgents()
    {
        var heartbeat = await CreateOrchestrator().BuildHeartbeatAsync();

        Assert.Equal(SenkronProtocol.Version, heartbeat.ProtocolVersion);
        Assert.False(string.IsNullOrWhiteSpace(heartbeat.AgentBuild));
    }

    [Fact]
    public async Task Heartbeat_ExplainsWhyLaunchBlockingIsUnavailable()
    {
        _appProvider.Availability = new AppRestrictionAvailability(false, true, "Another program already controls the launch of chrome.exe.");

        var heartbeat = await CreateOrchestrator().BuildHeartbeatAsync();

        Assert.False(heartbeat.Readiness.IsReadyForExam);
        Assert.Contains("chrome.exe", heartbeat.Readiness.ReadinessWarning);
    }

    [Fact]
    public async Task Heartbeat_ExplainsWhyWmiSafetyNetIsUnavailable()
    {
        _appProvider.Availability = new AppRestrictionAvailability(true, false, "WMI unavailable: A dedicated student SID must be configured locally.");

        var heartbeat = await CreateOrchestrator().BuildHeartbeatAsync();

        Assert.True(heartbeat.Readiness.LaunchBlockingAvailable);
        Assert.Contains("student SID", heartbeat.Readiness.ReadinessWarning);
    }

    [Fact]
    public async Task Repairing_DoesNotLiftActiveExamRestrictionBeforeDeadline()
    {
        var deadline = _clock.GetUtcNow().AddMinutes(30);
        var orch = CreateOrchestrator();
        await orch.ApplyCommandAsync(new PolicyCommand
        {
            TargetDeviceId = "LAB-PC-01",
            SessionId = "exam-before-repair",
            PolicyVersion = 7,
            OrderAcrossSessions = true,
            DesiredPolicy = new PolicyState
            {
                ModeName = "Sınav", ModeType = PolicyModeType.Exam, InternetAllowed = false, ExpiresAtUtc = deadline
            }
        });

        await RepairWithNewServerAsync();
        var afterRepair = CreateOrchestrator();
        await afterRepair.InitializeOnStartupAsync();

        Assert.False(afterRepair.CurrentPolicy.InternetAllowed);
        Assert.Equal(deadline, afterRepair.CurrentPolicy.ExpiresAtUtc);
        Assert.True(await _networkProvider.IsRestrictedAsync());
    }

    private Task RepairWithNewServerAsync() => _identityStore.SaveAsync(new AgentIdentity
    {
        DeviceId = "NEW-PANEL-DEVICE",
        DeviceToken = "new-secret-token",
        ServerUrl = "https://192.168.43.10:5443",
        ServerThumbprintSha256 = new string('B', 64)
    });

    private static PolicyCommand OrderedNormal(int version) => new()
    {
        TargetDeviceId = "LAB-PC-01",
        PolicyVersion = version,
        OrderAcrossSessions = true,
        DesiredPolicy = PolicyState.Normal(version)
    };

    private PolicyCommand OrderedInternetRestriction(int version, string deviceId) => new()
    {
        TargetDeviceId = deviceId,
        SessionId = "new-panel-session",
        PolicyVersion = version,
        OrderAcrossSessions = true,
        DesiredPolicy = new PolicyState
        {
            ModeName = "İnternet kısıtlı",
            ModeType = PolicyModeType.Custom,
            InternetAllowed = false,
            ExpiresAtUtc = _clock.GetUtcNow().AddMinutes(40)
        }
    };

    [Fact]
    public async Task ApplyCommand_ReportsPartialSuccess_WhenAppRestrictionFails()
    {
        _appProvider.ShouldFail = true;
        var orch = CreateOrchestrator();

        var cmd = new PolicyCommand
        {
            TargetDeviceId = "LAB-PC-01",
            SessionId = "exam-partial",
            PolicyVersion = 1,
            DesiredPolicy = new PolicyState
            {
                ModeName = "Sınav",
                ModeType = PolicyModeType.Exam,
                InternetAllowed = false,
                BlockedApplications = ["chrome.exe"],
                ExpiresAtUtc = _clock.GetUtcNow().AddMinutes(15)
            }
        };

        var result = await orch.ApplyCommandAsync(cmd);
        Assert.Equal(CommandStatus.PartiallyApplied, result.Status);
        Assert.True(result.NetworkApplied);
        Assert.False(result.AppRestrictionApplied);
        Assert.True(orch.HasUnverifiedRestrictions);
    }

    [Fact]
    public async Task OfflineDeadline_AutomaticallyRevertsToNormalWhenTimeExpires()
    {
        var orch = CreateOrchestrator();
        var deadline = _clock.GetUtcNow().AddMinutes(10);

        await orch.ApplyCommandAsync(new PolicyCommand
        {
            TargetDeviceId = "LAB-PC-01",
            SessionId = "exam-timer",
            PolicyVersion = 1,
            DesiredPolicy = new PolicyState
            {
                ModeName = "Sınav",
                ModeType = PolicyModeType.Exam,
                InternetAllowed = false,
                ExpiresAtUtc = deadline
            }
        });

        Assert.False(orch.CurrentPolicy.InternetAllowed);

        // Before deadline: stays restricted
        _clock.Advance(TimeSpan.FromMinutes(9));
        Assert.False(await orch.CheckDeadlineAsync());
        Assert.False(orch.CurrentPolicy.InternetAllowed);

        // Past deadline: auto reverts even offline
        _clock.Advance(TimeSpan.FromMinutes(2));
        Assert.True(await orch.CheckDeadlineAsync());
        Assert.True(orch.CurrentPolicy.InternetAllowed);
        Assert.False(await _networkProvider.IsRestrictedAsync());
    }

    [Fact]
    public async Task RebootRecovery_ReEnforcesActiveDeadlineWithoutExtending_AndRevertsIfExpired()
    {
        var deadline = _clock.GetUtcNow().AddMinutes(15);
        var orchBeforeReboot = CreateOrchestrator();

        await orchBeforeReboot.ApplyCommandAsync(new PolicyCommand
        {
            TargetDeviceId = "LAB-PC-01",
            SessionId = "exam-reboot",
            PolicyVersion = 1,
            DesiredPolicy = new PolicyState
            {
                ModeName = "Sınav",
                ModeType = PolicyModeType.Exam,
                InternetAllowed = false,
                ExpiresAtUtc = deadline
            }
        });

        // Simulate reboot 5 minutes later (deadline still 10 minutes away)
        _clock.Advance(TimeSpan.FromMinutes(5));
        var freshNetProvider = new SimulatedNetworkPolicyProvider(NullLogger<SimulatedNetworkPolicyProvider>.Instance);
        var orchAfterReboot = new PolicyOrchestrator(
            freshNetProvider,
            _appProvider,
            _stateStore,
            _identityStore,
            _probe,
            _events,
            new LoggingTrayNotifier(NullLogger<LoggingTrayNotifier>.Instance),
            Options.Create(new AgentOptions { DataDirectory = _tempDir }),
            _clock,
            NullLogger<PolicyOrchestrator>.Instance);

        await orchAfterReboot.InitializeOnStartupAsync();
        Assert.True(await freshNetProvider.IsRestrictedAsync());
        Assert.Equal(deadline, orchAfterReboot.CurrentPolicy.ExpiresAtUtc);

        // Simulate second reboot AFTER deadline has passed
        _clock.Advance(TimeSpan.FromMinutes(20));
        var orchAfterExpiry = CreateOrchestrator();
        await orchAfterExpiry.InitializeOnStartupAsync();
        Assert.True(orchAfterExpiry.CurrentPolicy.InternetAllowed);
        Assert.False(await _networkProvider.IsRestrictedAsync());
    }

    private sealed class FakeAppProvider : IAppRestrictionProvider
    {
        public bool ShouldFail { get; set; }

        public Task<AppRestrictionResult> ApplyRestrictionsAsync(IReadOnlyList<string> blockedApplications, int openAppWarningSeconds, CancellationToken cancellationToken = default) =>
            Task.FromResult(ShouldFail
                ? AppRestrictionResult.Fail("Simulated launch blocking error")
                : AppRestrictionResult.Ok(AppRestrictionMode.LaunchBlocking, "Applied"));

        public Task<AppRestrictionResult> ClearRestrictionsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(AppRestrictionResult.Ok(AppRestrictionMode.None, "Cleared"));

        public AppRestrictionAvailability Availability { get; set; } = new(true, true, "ok");

        public Task<AppRestrictionAvailability> CheckAvailabilityAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Availability);
    }

    private sealed class FakeProbe : IManagementConnectivityProbe
    {
        public bool IsReachable { get; set; } = true;
        public Task<bool> VerifyConnectivityAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(IsReachable);
    }

    private sealed class TestTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;
        public TestTimeProvider(DateTimeOffset startUtc) => _utcNow = startUtc;
        public override DateTimeOffset GetUtcNow() => _utcNow;
        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }
}
