using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Senkron.Agent.Configuration;
using Senkron.Agent.Firewall;
using Senkron.Agent.Security;
using Senkron.Agent.Services;
using Senkron.Agent.Storage;
using Senkron.Agent.Workers;
using Senkron.MockServer;
using Senkron.Server;
using Senkron.Shared.Contracts;
using Senkron.Shared.Enums;
using Senkron.Shared.Models;

namespace Senkron.Agent.Tests;

public sealed class ManagementServerIntegrationTests
{
    [Fact]
    public async Task TwoAgentsPairAndReportSeparateResultsForSelectedDevices()
    {
        using var folder = new TempDirectory();
        using var certificate = SelfSignedCertFactory.CreateDevelopmentCertificate();
        await using var app = await StartServerAsync(folder, certificate, TimeProvider.System);

        var address = GetServerAddress(app);
        var fingerprint = certificate.GetCertHashString(HashAlgorithmName.SHA256);
        var registry = app.Services.GetRequiredService<DeviceRegistry>();
        var dispatcher = app.Services.GetRequiredService<PolicyDispatcher>();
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
            await Assert.ThrowsAsync<InvalidOperationException>(() => dispatcher.SendPolicyAsync([secondId], exam));

            using var reconnecting = new TestAgent(Path.Combine(folder.Path, "second"));
            await reconnecting.Worker.StartAsync(deadline.Token);
            try
            {
                await WaitForAsync(() => reconnecting.Orchestrator.CurrentPolicy.PolicyVersion == 3, deadline.Token);
                Assert.Equal(exam.ExpiresAtUtc, reconnecting.Orchestrator.CurrentPolicy.ExpiresAtUtc);
            }
            finally
            {
                await reconnecting.Worker.StopAsync(CancellationToken.None);
            }

            await WaitForAsync(() => registry.GetDevices().Single(device => device.DeviceId == secondId)
                .ConnectionStatus == DeviceConnectionStatus.Offline, deadline.Token);
            Assert.Null(Assert.Single(await dispatcher.SendPolicyAsync([secondId], PolicyState.Normal(4))).CommandId);
            using var ending = new TestAgent(Path.Combine(folder.Path, "second"));
            await ending.Worker.StartAsync(deadline.Token);
            try
            {
                await WaitForAsync(() => ending.Orchestrator.CurrentPolicy.PolicyVersion == 4, deadline.Token);
                Assert.Equal(PolicyModeType.Normal, ending.Orchestrator.CurrentPolicy.ModeType);
                Assert.Null(ending.Orchestrator.CurrentPolicy.ExpiresAtUtc);
            }
            finally
            {
                await ending.Worker.StopAsync(CancellationToken.None);
            }
        }
        finally
        {
            await second.Worker.StopAsync(CancellationToken.None);
            await first.Worker.StopAsync(CancellationToken.None);
            await app.StopAsync();
        }
    }

    [Fact]
    public async Task ExpiredQuizIsNotReplayedAndDoesNotLeaveAgentInExamMode()
    {
        using var folder = new TempDirectory();
        using var certificate = SelfSignedCertFactory.CreateDevelopmentCertificate();
        var clock = new TestClock();
        await using var app = await StartServerAsync(folder, certificate, clock);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        using var online = new TestAgent(Path.Combine(folder.Path, "online"), clock);
        using var offline = new TestAgent(Path.Combine(folder.Path, "offline"), clock);
        var registry = app.Services.GetRequiredService<DeviceRegistry>();
        var dispatcher = app.Services.GetRequiredService<PolicyDispatcher>();
        var thumbprint = certificate.GetCertHashString(HashAlgorithmName.SHA256);
        var address = GetServerAddress(app);
        var onlineId = await online.PairAsync(address, registry.GeneratePairingCode(), thumbprint, deadline.Token);
        var offlineId = await offline.PairAsync(address, registry.GeneratePairingCode(), thumbprint, deadline.Token);
        await online.Worker.StartAsync(deadline.Token);
        try
        {
            await WaitForAsync(() => registry.GetDevices().Any(device => device.DeviceId == onlineId
                && device.ConnectionStatus == DeviceConnectionStatus.Online), deadline.Token);
            var quiz = new PolicyState
            {
                ModeType = PolicyModeType.Exam,
                ModeName = "Zamanlı quiz",
                SessionId = "timed-quiz",
                PolicyVersion = 1,
                ExpiresAtUtc = clock.GetUtcNow().AddMinutes(1)
            };
            var sent = await dispatcher.SendPolicyAsync([onlineId, offlineId], quiz);
            await WaitForResultAsync(dispatcher, sent[0], deadline.Token);
            Assert.Null(sent[1].CommandId);

            clock.Advance(TimeSpan.FromMinutes(2));
            Assert.True(await online.Orchestrator.CheckDeadlineAsync(deadline.Token));
            Assert.Equal(PolicyModeType.Normal, online.Orchestrator.CurrentPolicy.ModeType);
            Assert.Null(dispatcher.GetDesiredPolicy(offlineId));
            Assert.Equal(1, dispatcher.GetLatestPolicyVersion(offlineId));

            await offline.Worker.StartAsync(deadline.Token);
            // ConnectionEstablished is uploaded after the reconnect policy call completes.
            await WaitForAsync(() => registry.GetRecentEvents(offlineId).Any(evt =>
                evt.EventType == ActivityEventType.ConnectionEstablished), deadline.Token);
            Assert.Equal(PolicyModeType.Normal, offline.Orchestrator.CurrentPolicy.ModeType);
            Assert.Equal(0, offline.Orchestrator.CurrentPolicy.PolicyVersion);
        }
        finally
        {
            await offline.Worker.StopAsync(CancellationToken.None);
            await online.Worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task ServerRestartPreservesPairingPolicyResultsProfilesAndDeduplicatedEvents()
    {
        using var folder = new TempDirectory();
        using var certificate = SelfSignedCertFactory.CreateDevelopmentCertificate();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var thumbprint = certificate.GetCertHashString(HashAlgorithmName.SHA256);
        PairingIdentity identity;
        Guid commandId;
        ActivityEvent activity;
        var profile = new PolicyState { ModeType = PolicyModeType.Lesson, ModeName = "Ders profili" };

        await using (var app = await StartServerAsync(folder, certificate, TimeProvider.System))
        using (var agent = new TestAgent(Path.Combine(folder.Path, "agent")))
        {
            var registry = app.Services.GetRequiredService<DeviceRegistry>();
            var dispatcher = app.Services.GetRequiredService<PolicyDispatcher>();
            var paired = await agent.Pairing.PairAsync(GetServerAddress(app), registry.GeneratePairingCode(), thumbprint, deadline.Token);
            Assert.True(paired.Success, paired.Message);
            identity = new PairingIdentity(paired.Identity!.DeviceId, paired.Identity.DeviceToken);

            await agent.Worker.StartAsync(deadline.Token);
            try
            {
                await WaitForAsync(() => registry.GetDevices().Single().LastHeartbeat is not null, deadline.Token);
                var dispatch = Assert.Single(await dispatcher.SendPolicyAsync([identity.Id], profile with { PolicyVersion = 1 }));
                var outcome = await WaitForResultAsync(dispatcher, dispatch, deadline.Token);
                Assert.Equal(CommandStatus.Applied, outcome.Status);
                commandId = outcome.Command.CommandId;
                app.Services.GetRequiredService<PolicyProfiles>().Save(profile);
            }
            finally
            {
                await agent.Worker.StopAsync(CancellationToken.None);
            }

            activity = new ActivityEvent { DeviceId = identity.Id, EventType = ActivityEventType.AppStarted, Summary = "Editor" };
            await using var connection = CreateConnection(app, identity, thumbprint);
            await connection.StartAsync(deadline.Token);
            Assert.Equal(1, await SendActivityAsync(connection, activity, deadline.Token));
            Assert.Equal(1, await SendActivityAsync(connection, activity, deadline.Token));
        }

        await using var restarted = await StartServerAsync(folder, certificate, TimeProvider.System);
        var reopenedRegistry = restarted.Services.GetRequiredService<DeviceRegistry>();
        var reopenedDispatcher = restarted.Services.GetRequiredService<PolicyDispatcher>();
        Assert.Equal(DeviceConnectionStatus.Offline, Assert.Single(reopenedRegistry.GetDevices()).ConnectionStatus);
        Assert.Equal(profile.ModeName, reopenedDispatcher.GetDesiredPolicy(identity.Id)!.ModeName);
        Assert.Equal(CommandStatus.Applied, reopenedDispatcher.GetCommand(commandId)!.Status);
        Assert.Equal(commandId, Assert.Single(reopenedDispatcher.GetRecentCommands(identity.Id)).Command.CommandId);
        Assert.Equal(profile.ModeName, Assert.Single(restarted.Services.GetRequiredService<PolicyProfiles>().List()).ModeName);

        await using var reconnected = CreateConnection(restarted, identity, thumbprint);
        await reconnected.StartAsync(deadline.Token);
        Assert.True(await reconnected.InvokeAsync<bool>(nameof(ISenkronHub.ConfirmConnectivityAsync), identity.Id, deadline.Token));
        Assert.Equal(1, await SendActivityAsync(reconnected, activity, deadline.Token));
        var stored = Assert.Single(reopenedRegistry.GetRecentEvents(identity.Id), evt => evt.EventId == activity.EventId);
        Assert.NotNull(stored.ReceivedAtUtc);
    }

    [Fact]
    public async Task AgentReconnects_WhenPanelComesBackAfterAutomaticRetriesWereExhausted()
    {
        // Field bug: the teacher closed the panel for longer than SignalR's automatic reconnect
        // schedule; the agent then stayed disconnected until its service was restarted.
        using var folder = new TempDirectory();
        using var certificate = SelfSignedCertFactory.CreateDevelopmentCertificate();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var thumbprint = certificate.GetCertHashString(HashAlgorithmName.SHA256);
        var port = GetFreePort();
        using var agent = new TestAgent(Path.Combine(folder.Path, "agent"), reconnectDelaysSeconds: [0]);

        string deviceId;
        await using (var first = await StartServerAsync(folder, certificate, TimeProvider.System, port))
        {
            var registry = first.Services.GetRequiredService<DeviceRegistry>();
            deviceId = await agent.PairAsync(GetServerAddress(first), registry.GeneratePairingCode(), thumbprint, deadline.Token);
            await agent.Worker.StartAsync(deadline.Token);
            await WaitForAsync(() => registry.GetDevices().Single().ConnectionStatus == DeviceConnectionStatus.Online, deadline.Token);
            await first.StopAsync(deadline.Token);
        }

        try
        {
            // Long enough for the (shortened) automatic reconnect attempts to give up.
            await Task.Delay(TimeSpan.FromSeconds(3), deadline.Token);

            await using var second = await StartServerAsync(folder, certificate, TimeProvider.System, port);
            var reopened = second.Services.GetRequiredService<DeviceRegistry>();
            await WaitForAsync(() => reopened.GetDevices().Single(d => d.DeviceId == deviceId).ConnectionStatus
                == DeviceConnectionStatus.Online, deadline.Token);
        }
        finally
        {
            await agent.Worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task ChangingServerAddress_KeepsPairingAndReconnectsAtNewAddress()
    {
        // Teacher laptop got a new IP from the hotspot: the same panel (same certificate)
        // now listens elsewhere. Students must follow without re-pairing.
        using var folder = new TempDirectory();
        using var certificate = SelfSignedCertFactory.CreateDevelopmentCertificate();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var thumbprint = certificate.GetCertHashString(HashAlgorithmName.SHA256);
        using var agent = new TestAgent(Path.Combine(folder.Path, "agent"), reconnectDelaysSeconds: [0]);

        string deviceId;
        await using (var oldAddress = await StartServerAsync(folder, certificate, TimeProvider.System))
        {
            var registry = oldAddress.Services.GetRequiredService<DeviceRegistry>();
            deviceId = await agent.PairAsync(GetServerAddress(oldAddress), registry.GeneratePairingCode(), thumbprint, deadline.Token);
            await oldAddress.StopAsync(deadline.Token);
        }

        await using var newAddress = await StartServerAsync(folder, certificate, TimeProvider.System);
        var port = new Uri(GetServerAddress(newAddress)).Port;

        var result = await agent.ServerAddress.ChangeAsync($"127.0.0.1:{port}", deadline.Token);

        Assert.True(result.Success, result.Message);
        Assert.True(result.Changed);
        var saved = await agent.Identity.LoadAsync(deadline.Token);
        var again = await agent.ServerAddress.ChangeAsync($"https://127.0.0.1:{port}/", deadline.Token);
        Assert.True(again.Success && !again.Changed, again.Message);
        Assert.Equal($"https://127.0.0.1:{port}", saved!.ServerUrl);
        Assert.Equal(deviceId, saved.DeviceId);

        await agent.Worker.StartAsync(deadline.Token);
        try
        {
            var registry = newAddress.Services.GetRequiredService<DeviceRegistry>();
            await WaitForAsync(() => registry.GetDevices().Single(d => d.DeviceId == deviceId).ConnectionStatus
                == DeviceConnectionStatus.Online, deadline.Token);
        }
        finally
        {
            await agent.Worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task ChangingServerAddress_RefusesServerWithDifferentCertificate()
    {
        using var folder = new TempDirectory();
        using var teacherCertificate = SelfSignedCertFactory.CreateDevelopmentCertificate();
        using var impostorCertificate = SelfSignedCertFactory.CreateDevelopmentCertificate();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var agent = new TestAgent(Path.Combine(folder.Path, "agent"));

        string originalUrl;
        await using (var teacher = await StartServerAsync(folder, teacherCertificate, TimeProvider.System))
        {
            originalUrl = GetServerAddress(teacher);
            await agent.PairAsync(originalUrl, teacher.Services.GetRequiredService<DeviceRegistry>().GeneratePairingCode(),
                teacherCertificate.GetCertHashString(HashAlgorithmName.SHA256), deadline.Token);
        }

        using var impostorFolder = new TempDirectory();
        await using var impostor = await StartServerAsync(impostorFolder, impostorCertificate, TimeProvider.System);

        var result = await agent.ServerAddress.ChangeAsync(GetServerAddress(impostor), deadline.Token);

        Assert.False(result.Success);
        Assert.Contains("sertifika", result.Message);
        Assert.Equal(originalUrl.TrimEnd('/'), (await agent.Identity.LoadAsync(deadline.Token))!.ServerUrl);
    }

    [Fact]
    public async Task ChangingServerAddress_LeavesPairingUntouchedWhenNothingAnswers()
    {
        using var folder = new TempDirectory();
        using var certificate = SelfSignedCertFactory.CreateDevelopmentCertificate();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var agent = new TestAgent(Path.Combine(folder.Path, "agent"));

        string originalUrl;
        await using (var teacher = await StartServerAsync(folder, certificate, TimeProvider.System))
        {
            originalUrl = GetServerAddress(teacher);
            await agent.PairAsync(originalUrl, teacher.Services.GetRequiredService<DeviceRegistry>().GeneratePairingCode(),
                certificate.GetCertHashString(HashAlgorithmName.SHA256), deadline.Token);
        }

        var result = await agent.ServerAddress.ChangeAsync($"https://127.0.0.1:{GetFreePort()}", deadline.Token);

        Assert.False(result.Success);
        Assert.Equal(originalUrl.TrimEnd('/'), (await agent.Identity.LoadAsync(deadline.Token))!.ServerUrl);
    }

    private static int GetFreePort()
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    [Fact]
    public async Task RevocationAndPanelPasswordSurviveRestartWithoutDeletingActivity()
    {
        using var folder = new TempDirectory();
        using var certificate = SelfSignedCertFactory.CreateDevelopmentCertificate();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var thumbprint = certificate.GetCertHashString(HashAlgorithmName.SHA256);
        const string password = "integration-test-password";
        PairingIdentity identity;
        Guid eventId;

        await using (var app = await StartServerAsync(folder, certificate, TimeProvider.System))
        using (var agent = new TestAgent(Path.Combine(folder.Path, "agent")))
        {
            var credentials = app.Services.GetRequiredService<PanelPassword>();
            Assert.False(credentials.IsConfigured);
            Assert.False(credentials.VerifyOrInitialize("short"));
            Assert.True(credentials.VerifyOrInitialize(password));
            Assert.False(credentials.VerifyOrInitialize("different-test-password"));

            var registry = app.Services.GetRequiredService<DeviceRegistry>();
            var dispatcher = app.Services.GetRequiredService<PolicyDispatcher>();
            var code = registry.IssuePairingCode();
            Assert.True(registry.IsPairingCodeActive(code.Code));
            registry.CancelPairingCode();
            Assert.False(registry.IsPairingCodeActive(code.Code));
            var pairing = registry.IssuePairingCode();
            var paired = await agent.Pairing.PairAsync(GetServerAddress(app), pairing.Code, thumbprint, deadline.Token);
            Assert.True(paired.Success, paired.Message);
            Assert.False(registry.IsPairingCodeActive(pairing.Code));
            identity = new PairingIdentity(paired.Identity!.DeviceId, paired.Identity.DeviceToken);

            await using var connection = CreateConnection(app, identity, thumbprint);
            var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            connection.Closed += _ =>
            {
                disconnected.TrySetResult();
                return Task.CompletedTask;
            };
            await connection.StartAsync(deadline.Token);
            var activity = new ActivityEvent { DeviceId = identity.Id, Summary = "Test olayı" };
            eventId = activity.EventId;
            Assert.Equal(1, await SendActivityAsync(connection, activity, deadline.Token));
            await dispatcher.SendPolicyAsync([identity.Id], PolicyState.Normal(1));
            Assert.NotNull(dispatcher.GetDevicePolicies()[identity.Id].Target);

            Assert.True(registry.RevokeDevice(identity.Id));
            await disconnected.Task.WaitAsync(deadline.Token);
            Assert.Null(dispatcher.GetDesiredPolicy(identity.Id));
            Assert.Empty(registry.GetDevices());
        }

        await using var restarted = await StartServerAsync(folder, certificate, TimeProvider.System);
        var reopened = restarted.Services.GetRequiredService<DeviceRegistry>();
        var reopenedDispatcher = restarted.Services.GetRequiredService<PolicyDispatcher>();
        Assert.Empty(reopened.GetDevices());
        Assert.Empty(reopenedDispatcher.GetDevicePolicies());
        Assert.NotNull(Assert.Single(reopenedDispatcher.GetRecentCommandActivity()).Command);
        Assert.Equal(eventId, Assert.Single(reopened.GetRecentActivity()).Event.EventId);
        var restartedCredentials = restarted.Services.GetRequiredService<PanelPassword>();
        Assert.True(restartedCredentials.VerifyOrInitialize(password));
        Assert.False(restartedCredentials.VerifyOrInitialize("different-test-password"));

        await using var reconnect = CreateConnection(restarted, identity, thumbprint);
        async Task ConnectWithRevokedIdentity()
        {
            await reconnect.StartAsync(deadline.Token);
            await reconnect.InvokeAsync<bool>(nameof(ISenkronHub.ConfirmConnectivityAsync), identity.Id, deadline.Token);
        }

        await Assert.ThrowsAnyAsync<Exception>(ConnectWithRevokedIdentity);
        Assert.Empty(reopened.GetDevices());
    }

    [Fact]
    public async Task PanelSchedulesCommonQuizAndPreservesDeadlineOnNetworkChangeAndRetry()
    {
        using var folder = new TempDirectory();
        using var certificate = SelfSignedCertFactory.CreateDevelopmentCertificate();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var clock = new TestClock();
        await using var app = await StartServerAsync(folder, certificate, clock);
        using var agent = new TestAgent(Path.Combine(folder.Path, "agent"), clock);
        var registry = app.Services.GetRequiredService<DeviceRegistry>();
        var dispatcher = app.Services.GetRequiredService<PolicyDispatcher>();
        var panel = app.Services.GetRequiredService<PanelPolicies>();
        var fingerprint = certificate.GetCertHashString(HashAlgorithmName.SHA256);
        var url = GetServerAddress(app);
        var first = await agent.PairAsync(url, registry.GeneratePairingCode(), fingerprint, deadline.Token);
        var second = await agent.PairAsync(url, registry.GeneratePairingCode(), fingerprint, deadline.Token);
        var profile = new PolicyState { ModeName = "Sınav", ModeType = PolicyModeType.Exam };

        var dispatched = await panel.ApplyModeAsync([first, second], profile, TimeSpan.FromMinutes(20));
        Assert.Equal(2, dispatched.Count);
        Assert.All(dispatched, dispatch => Assert.Null(dispatch.CommandId));
        var quiz = dispatcher.GetDesiredPolicy(first)!;
        var secondQuiz = dispatcher.GetDesiredPolicy(second)!;
        Assert.NotNull(quiz.SessionId);
        Assert.Equal(quiz.SessionId, secondQuiz.SessionId);
        Assert.Equal(quiz.ExpiresAtUtc, secondQuiz.ExpiresAtUtc);

        clock.Advance(TimeSpan.FromMinutes(3));
        await panel.SetInternetAsync([first], false, TimeSpan.FromMinutes(90));
        var updated = dispatcher.GetDesiredPolicy(first)!;
        Assert.False(updated.InternetAllowed);
        Assert.Equal(quiz.PolicyVersion + 1, updated.PolicyVersion);
        Assert.Equal(quiz.SessionId, updated.SessionId);
        Assert.Equal(quiz.ExpiresAtUtc, updated.ExpiresAtUtc);
        Assert.True(dispatcher.GetDesiredPolicy(second)!.InternetAllowed);

        await panel.RetryFailedAsync([first]);
        Assert.Equal(updated.ExpiresAtUtc, dispatcher.GetDesiredPolicy(first)!.ExpiresAtUtc);
        Assert.Equal(updated.PolicyVersion, dispatcher.GetDesiredPolicy(first)!.PolicyVersion);
        clock.Advance(TimeSpan.FromMinutes(30));
        await panel.RetryFailedAsync([first]);
        Assert.Null(dispatcher.GetDevicePolicies()[first].Target);
    }

    private static async Task<WebApplication> StartServerAsync(TempDirectory folder, X509Certificate2 certificate, TimeProvider clock, int port = 0)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(server =>
            server.Listen(IPAddress.Loopback, port, listen => listen.UseHttps(certificate)));
        builder.Services.AddSingleton(clock);
        builder.Services.AddSenkronServer(Path.Combine(folder.Path, "test-server.db"));
        var app = builder.Build();
        app.MapSenkronServer();
        await app.StartAsync();
        return app;
    }

    private static string GetServerAddress(WebApplication app) => app.Services.GetRequiredService<IServer>()
        .Features.Get<IServerAddressesFeature>()!.Addresses.Single();

    private static HubConnection CreateConnection(WebApplication app, PairingIdentity identity, string thumbprint) =>
        new HubConnectionBuilder().WithUrl(GetServerAddress(app) + SenkronRoutes.HubPath, options =>
        {
            options.AccessTokenProvider = () => Task.FromResult<string?>(identity.Token);
            options.Headers[SenkronRoutes.DeviceIdHeader] = identity.Id;
            options.HttpMessageHandlerFactory = _ => TlsCertificatePinning.CreatePinnedHttpMessageHandler(thumbprint);
        }).Build();

    private static Task<int> SendActivityAsync(HubConnection connection, ActivityEvent activity, CancellationToken token) =>
        connection.InvokeAsync<int>(nameof(ISenkronHub.SyncEventsAsync), new[] { activity }, token);

    private sealed record PairingIdentity(string Id, string Token);

    private sealed class TestClock : TimeProvider
    {
        private long _offset;

        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow.AddTicks(Interlocked.Read(ref _offset));

        public void Advance(TimeSpan delta) => Interlocked.Add(ref _offset, delta.Ticks);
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
        public TestAgent(string directory, TimeProvider? clock = null, int[]? reconnectDelaysSeconds = null)
        {
            clock ??= TimeProvider.System;
            var agentOptions = new AgentOptions { DataDirectory = directory, UseSimulatedFirewall = true };
            if (reconnectDelaysSeconds is not null)
            {
                agentOptions.ReconnectDelaysSeconds = reconnectDelaysSeconds;
                agentOptions.HeartbeatIntervalSeconds = 3;
            }
            var options = Options.Create(agentOptions);
            var identity = new FileAgentIdentityStore(options, NullLogger<FileAgentIdentityStore>.Instance);
            var state = new FileAgentStateStore(options, NullLogger<FileAgentStateStore>.Instance);
            var probe = new HttpManagementConnectivityProbe(identity, options,
                NullLogger<HttpManagementConnectivityProbe>.Instance);
            var events = new InMemoryEventCollector();
            Pairing = new PairingClient(identity, NullLogger<PairingClient>.Instance);
            Orchestrator = new PolicyOrchestrator(new SimulatedNetworkPolicyProvider(NullLogger<SimulatedNetworkPolicyProvider>.Instance),
                new NoOpAppRestrictionProvider(NullLogger<NoOpAppRestrictionProvider>.Instance), state, identity, probe,
                events, new LoggingTrayNotifier(NullLogger<LoggingTrayNotifier>.Instance), options, clock,
                NullLogger<PolicyOrchestrator>.Instance);
            Worker = new AgentConnectionWorker(identity, Orchestrator, events, options, clock,
                NullLogger<AgentConnectionWorker>.Instance);
            Identity = identity;
            ServerAddress = new ServerAddressChanger(identity, NullLogger<ServerAddressChanger>.Instance);
        }

        public IAgentIdentityStore Identity { get; }
        public ServerAddressChanger ServerAddress { get; }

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
