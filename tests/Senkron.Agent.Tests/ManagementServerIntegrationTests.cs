using System.Net;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Senkron.Agent.Configuration;
using Senkron.Agent.Firewall;
using Senkron.Agent.Services;
using Senkron.Agent.Storage;
using Senkron.Agent.Workers;
using Senkron.MockServer;
using Senkron.Server;
using Senkron.Shared.Enums;
using Senkron.Shared.Models;

namespace Senkron.Agent.Tests;

public sealed class ManagementServerIntegrationTests
{
    [Fact]
    public async Task TwoAgentsPairAndReportSeparateResultsForSelectedDevices()
    {
        using var certificate = SelfSignedCertFactory.CreateDevelopmentCertificate();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(server =>
            server.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(certificate)));
        builder.Services.AddSenkronServer();
        await using var app = builder.Build();
        app.MapSenkronServer();
        await app.StartAsync();

        var address = app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        var fingerprint = certificate.GetCertHashString(HashAlgorithmName.SHA256);
        var registry = app.Services.GetRequiredService<DeviceRegistry>();
        var dispatcher = app.Services.GetRequiredService<PolicyDispatcher>();
        using var folder = new TempDirectory();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        using var first = new TestAgent(Path.Combine(folder.Path, "first"));
        using var second = new TestAgent(Path.Combine(folder.Path, "second"));

        var firstCode = registry.GeneratePairingCode();
        var firstId = await first.PairAsync(address, firstCode, fingerprint, deadline.Token);
        var usedCode = await second.Pairing.PairAsync(address, firstCode, fingerprint, deadline.Token);
        Assert.False(usedCode.Success);
        var secondId = await second.PairAsync(address, registry.GeneratePairingCode(), fingerprint, deadline.Token);
        Assert.NotEqual(firstId, secondId);

        await first.Worker.StartAsync(deadline.Token);
        await second.Worker.StartAsync(deadline.Token);
        try
        {
            await WaitForAsync(() => registry.GetDevices().Count(device =>
                device.ConnectionStatus == DeviceConnectionStatus.Online && device.LastHeartbeat is not null) == 2,
                deadline.Token);

            var exam = new PolicyState
            {
                ModeType = PolicyModeType.Exam,
                ModeName = "Deneme sınavı",
                InternetAllowed = true,
                SessionId = "integration-exam",
                PolicyVersion = 1,
                ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(2)
            };
            var onlyFirst = Assert.Single(await dispatcher.SendPolicyAsync([firstId], exam));
            var firstCommand = await WaitForResultAsync(dispatcher, onlyFirst, deadline.Token);
            Assert.Equal(CommandStatus.Applied, firstCommand.Status);
            Assert.Equal(firstId, firstCommand.Result!.DeviceId);
            Assert.Equal(PolicyModeType.Normal, second.Orchestrator.CurrentPolicy.ModeType);

            var batch = await dispatcher.SendPolicyAsync([firstId, secondId, firstId], exam with { PolicyVersion = 2 });
            Assert.Equal(2, batch.Count);
            Assert.Equal(2, batch.Select(dispatch => dispatch.CommandId).Distinct().Count());
            foreach (var dispatch in batch)
            {
                var tracked = await WaitForResultAsync(dispatcher, dispatch, deadline.Token);
                Assert.Equal(CommandStatus.Applied, tracked.Status);
                Assert.Equal(dispatch.DeviceId, tracked.Result!.DeviceId);
                Assert.Equal(exam.ExpiresAtUtc, tracked.Result.VerifiedPolicy!.ExpiresAtUtc);
            }

            await second.Worker.StopAsync(deadline.Token);
            await WaitForAsync(() => registry.GetDevices().Single(device => device.DeviceId == secondId)
                .ConnectionStatus == DeviceConnectionStatus.Offline, deadline.Token);

            var next = await dispatcher.SendPolicyAsync([firstId, secondId], exam with { PolicyVersion = 3 });
            Assert.Null(Assert.Single(next, dispatch => dispatch.DeviceId == secondId).CommandId);
            var onlineResult = await WaitForResultAsync(dispatcher,
                Assert.Single(next, dispatch => dispatch.DeviceId == firstId), deadline.Token);
            Assert.Equal(CommandStatus.Applied, onlineResult.Status);
        }
        finally
        {
            await second.Worker.StopAsync(CancellationToken.None);
            await first.Worker.StopAsync(CancellationToken.None);
            await app.StopAsync();
        }
    }

    private static async Task<TrackedCommand> WaitForResultAsync(PolicyDispatcher dispatcher, PolicyDispatch dispatch,
        CancellationToken cancellationToken)
    {
        Assert.NotNull(dispatch.CommandId);
        await WaitForAsync(() => dispatcher.GetCommand(dispatch.CommandId.Value)?.Result is not null, cancellationToken);
        return dispatcher.GetCommand(dispatch.CommandId.Value)!;
    }

    private static async Task WaitForAsync(Func<bool> condition, CancellationToken cancellationToken)
    {
        while (!condition())
            await Task.Delay(25, cancellationToken);
    }

    private sealed class TestAgent : IDisposable
    {
        public TestAgent(string directory)
        {
            var options = Options.Create(new AgentOptions { DataDirectory = directory, UseSimulatedFirewall = true });
            var identity = new FileAgentIdentityStore(options, NullLogger<FileAgentIdentityStore>.Instance);
            var state = new FileAgentStateStore(options, NullLogger<FileAgentStateStore>.Instance);
            var probe = new HttpManagementConnectivityProbe(identity, options,
                NullLogger<HttpManagementConnectivityProbe>.Instance);
            var events = new InMemoryEventCollector();
            Pairing = new PairingClient(identity, NullLogger<PairingClient>.Instance);
            Orchestrator = new PolicyOrchestrator(new SimulatedNetworkPolicyProvider(NullLogger<SimulatedNetworkPolicyProvider>.Instance),
                new NoOpAppRestrictionProvider(NullLogger<NoOpAppRestrictionProvider>.Instance), state, identity, probe,
                events, new LoggingTrayNotifier(NullLogger<LoggingTrayNotifier>.Instance), options, TimeProvider.System,
                NullLogger<PolicyOrchestrator>.Instance);
            Worker = new AgentConnectionWorker(identity, Orchestrator, events, options, TimeProvider.System,
                NullLogger<AgentConnectionWorker>.Instance);
        }

        public PairingClient Pairing { get; }
        public PolicyOrchestrator Orchestrator { get; }
        public AgentConnectionWorker Worker { get; }

        public async Task<string> PairAsync(string address, string code, string fingerprint, CancellationToken token)
        {
            var result = await Pairing.PairAsync(address, code, fingerprint, token);
            Assert.True(result.Success, result.Message);
            return result.Identity!.DeviceId;
        }

        public void Dispose() => Worker.Dispose();
    }

    private sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("senkron-server-").FullName;

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
