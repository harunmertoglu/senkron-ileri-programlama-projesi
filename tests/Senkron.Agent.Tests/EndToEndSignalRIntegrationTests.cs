using System.Net;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Senkron.Agent.Configuration;
using Senkron.Agent.Firewall;
using Senkron.Agent.Services;
using Senkron.Agent.Storage;
using Senkron.Agent.Workers;
using Senkron.MockServer;
using Senkron.Shared.Contracts;
using Senkron.Shared.Enums;
using Senkron.Shared.Models;

namespace Senkron.Agent.Tests;

public sealed class EndToEndSignalRIntegrationTests : IDisposable
{
    private readonly string _tempDir;

    public EndToEndSignalRIntegrationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "senkron-e2e-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public async Task Pair_ConnectWithPinnedTls_ApplyRestrictPolicy_AndRevertToNormal_EndToEnd()
    {
        // 1. Start real Kestrel HTTPS MockServer on an ephemeral localhost port
        await using var app = MockServerAppBuilder.Build([], port: 0, IPAddress.Loopback);
        await app.StartAsync();

        var serverAddress = app.Services
            .GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!
            .Addresses.First();

        var srvState = app.Services.GetRequiredService<MockServerState>();
        var hub = app.Services.GetRequiredService<IHubContext<MockSenkronHub, ISenkronClient>>();

        var options = Options.Create(new AgentOptions
        {
            DataDirectory = _tempDir,
            HeartbeatIntervalSeconds = 3,
            ConnectivityVerifyTimeoutSeconds = 5,
            UseSimulatedFirewall = true
        });

        var identityStore = new FileAgentIdentityStore(options, NullLogger<FileAgentIdentityStore>.Instance);
        var stateStore = new FileAgentStateStore(options, NullLogger<FileAgentStateStore>.Instance);
        var pairingClient = new PairingClient(identityStore, NullLogger<PairingClient>.Instance);

        // 2. Wrong pairing code must be rejected
        var badPair = await pairingClient.PairAsync(serverAddress, "WRONG1", srvState.ServerThumbprintSha256);
        Assert.False(badPair.Success);

        // 3. Valid one-time pairing code succeeds & pins TLS thumbprint
        var code = srvState.GeneratePairingCode();
        var goodPair = await pairingClient.PairAsync(serverAddress, code, srvState.ServerThumbprintSha256);
        Assert.True(goodPair.Success, goodPair.Message);
        Assert.NotNull(goodPair.Identity);
        Assert.Equal(srvState.ServerThumbprintSha256, goodPair.Identity!.ServerThumbprintSha256);

        // 4. Start real AgentConnectionWorker + PolicyOrchestrator + HttpManagementConnectivityProbe
        var networkProvider = new SimulatedNetworkPolicyProvider(NullLogger<SimulatedNetworkPolicyProvider>.Instance);
        var events = new InMemoryEventCollector();
        var probe = new HttpManagementConnectivityProbe(identityStore, options, NullLogger<HttpManagementConnectivityProbe>.Instance);
        var orchestrator = new PolicyOrchestrator(
            networkProvider,
            new NoOpAppRestrictionProvider(NullLogger<NoOpAppRestrictionProvider>.Instance),
            stateStore,
            identityStore,
            probe,
            events,
            new LoggingTrayNotifier(NullLogger<LoggingTrayNotifier>.Instance),
            options,
            TimeProvider.System,
            NullLogger<PolicyOrchestrator>.Instance);

        var worker = new AgentConnectionWorker(
            identityStore,
            orchestrator,
            events,
            options,
            TimeProvider.System,
            NullLogger<AgentConnectionWorker>.Instance);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await worker.StartAsync(cts.Token);

        try
        {
            // Wait for device to appear online on server
            var deviceId = goodPair.Identity.DeviceId;
            await WaitUntilAsync(() =>
                srvState.Devices.TryGetValue(deviceId, out var d) && d.ConnectionId is not null,
                TimeSpan.FromSeconds(8));

            var connId = srvState.Devices[deviceId].ConnectionId!;

            // 5. Push Exam mode (InternetAllowed = false); agent must verify connectivity over pinned HTTPS /api/health
            var examCmd = new PolicyCommand
            {
                TargetDeviceId = deviceId,
                SessionId = "e2e-exam-1",
                PolicyVersion = 1,
                DesiredPolicy = new PolicyState
                {
                    ModeName = "Sınav",
                    ModeType = PolicyModeType.Exam,
                    InternetAllowed = false,
                    ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(10)
                }
            };

            await hub.Clients.Client(connId).ApplyPolicyAsync(examCmd);

            await WaitUntilAsync(() =>
                srvState.CommandResults.Any(r => r.CommandId == examCmd.CommandId),
                TimeSpan.FromSeconds(8));

            var restrictResult = srvState.CommandResults.First(r => r.CommandId == examCmd.CommandId);
            Assert.Equal(CommandStatus.Applied, restrictResult.Status);
            Assert.True(restrictResult.NetworkApplied);
            Assert.True(await networkProvider.IsRestrictedAsync());

            // 6. Push RevertToNormalAsync and verify clean restore
            var revertId = Guid.NewGuid();
            await hub.Clients.Client(connId).RevertToNormalAsync(revertId, "e2e-exam-1");

            await WaitUntilAsync(() =>
                srvState.CommandResults.Any(r => r.CommandId == revertId),
                TimeSpan.FromSeconds(8));

            var revertResult = srvState.CommandResults.First(r => r.CommandId == revertId);
            Assert.Equal(CommandStatus.Applied, revertResult.Status);
            Assert.False(await networkProvider.IsRestrictedAsync());
            Assert.True(orchestrator.CurrentPolicy.InternetAllowed);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
            await app.StopAsync();
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (condition()) return;
            await Task.Delay(50);
        }

        Assert.True(condition(), $"Condition was not met within {timeout.TotalSeconds}s.");
    }
}
