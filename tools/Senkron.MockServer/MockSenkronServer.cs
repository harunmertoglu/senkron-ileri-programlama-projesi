using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.SignalR;
using Senkron.Shared.Contracts;
using Senkron.Shared.Enums;
using Senkron.Shared.Models;

namespace Senkron.MockServer;

public sealed record RegisteredDevice(
    string DeviceId,
    string DeviceToken,
    string MachineName,
    string? ConnectionId,
    DateTimeOffset LastSeenUtc,
    DeviceHeartbeat? LastHeartbeat,
    bool IsRevoked);

public sealed class MockServerState
{
    public ConcurrentDictionary<string, DateTimeOffset> ActivePairingCodes { get; } = new(StringComparer.OrdinalIgnoreCase);
    public ConcurrentDictionary<string, RegisteredDevice> Devices { get; } = new(StringComparer.OrdinalIgnoreCase);
    public ConcurrentDictionary<string, string> ConnectionToDevice { get; } = new(StringComparer.Ordinal);
    public ConcurrentQueue<CommandResult> CommandResults { get; } = new();
    public ConcurrentQueue<ActivityEvent> ReceivedEvents { get; } = new();
    public ConcurrentDictionary<string, PolicyCommand> DesiredPolicyByDevice { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string ServerThumbprintSha256 { get; set; } = string.Empty;

    public string GeneratePairingCode()
    {
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(3));
        ActivePairingCodes[code] = DateTimeOffset.UtcNow.AddMinutes(10);
        return code;
    }

    public bool TryConsumePairingCode(string code)
    {
        if (!ActivePairingCodes.TryRemove(code.Trim(), out var expires))
            return false;
        return expires >= DateTimeOffset.UtcNow;
    }

    public bool ValidateDeviceAuth(string? deviceId, string? token)
    {
        if (string.IsNullOrWhiteSpace(deviceId) || string.IsNullOrWhiteSpace(token))
            return false;

        return Devices.TryGetValue(deviceId, out var dev)
            && !dev.IsRevoked
            && CryptographicOperations.FixedTimeEquals(
                System.Text.Encoding.UTF8.GetBytes(dev.DeviceToken),
                System.Text.Encoding.UTF8.GetBytes(token));
    }
}

public sealed class MockSenkronHub : Hub<ISenkronClient>, ISenkronHub
{
    private readonly MockServerState _state;
    private readonly ILogger<MockSenkronHub> _logger;

    public MockSenkronHub(MockServerState state, ILogger<MockSenkronHub> logger)
    {
        _state = state;
        _logger = logger;
    }

    public override Task OnConnectedAsync()
    {
        var http = Context.GetHttpContext();
        var deviceId = http?.Request.Headers[SenkronRoutes.DeviceIdHeader].FirstOrDefault();
        var auth = http?.Request.Headers.Authorization.FirstOrDefault();
        var token = auth is not null && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? auth["Bearer ".Length..].Trim()
            : http?.Request.Query["access_token"].FirstOrDefault();

        if (!_state.ValidateDeviceAuth(deviceId, token))
        {
            _logger.LogWarning("Rejected unauthorized SignalR connection (deviceId={DeviceId}).", deviceId ?? "<none>");
            Context.Abort();
            return Task.CompletedTask;
        }

        _state.ConnectionToDevice[Context.ConnectionId] = deviceId!;
        _state.Devices.AddOrUpdate(
            deviceId!,
            _ => new RegisteredDevice(deviceId!, token!, deviceId!, Context.ConnectionId, DateTimeOffset.UtcNow, null, false),
            (_, existing) => existing with { ConnectionId = Context.ConnectionId, LastSeenUtc = DateTimeOffset.UtcNow });

        _logger.LogInformation("Device {DeviceId} connected (connectionId={ConnectionId}).", deviceId, Context.ConnectionId);
        return base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        if (_state.ConnectionToDevice.TryRemove(Context.ConnectionId, out var deviceId)
            && _state.Devices.TryGetValue(deviceId, out var dev)
            && dev.ConnectionId == Context.ConnectionId)
        {
            _state.Devices[deviceId] = dev with { ConnectionId = null, LastSeenUtc = DateTimeOffset.UtcNow };
            _logger.LogInformation("Device {DeviceId} disconnected.", deviceId);
        }

        return base.OnDisconnectedAsync(exception);
    }

    public Task ReportHeartbeatAsync(DeviceHeartbeat heartbeat)
    {
        if (_state.Devices.TryGetValue(heartbeat.DeviceId, out var dev))
        {
            _state.Devices[heartbeat.DeviceId] = dev with
            {
                MachineName = heartbeat.MachineName,
                LastSeenUtc = DateTimeOffset.UtcNow,
                LastHeartbeat = heartbeat
            };
        }

        return Task.CompletedTask;
    }

    public Task ReportCommandResultAsync(CommandResult result)
    {
        _state.CommandResults.Enqueue(result);
        _logger.LogInformation(
            "CommandResult from {DeviceId}: cmd={CommandId} status={Status} net={Net} app={App} msg={Msg}",
            result.DeviceId,
            result.CommandId,
            result.Status,
            result.NetworkApplied,
            result.AppRestrictionApplied,
            result.ErrorMessage ?? result.NetworkMessage);
        return Task.CompletedTask;
    }

    public Task<PolicyCommand?> ReportCurrentStateAsync(DeviceHeartbeat currentState)
    {
        ReportHeartbeatAsync(currentState);
        if (_state.DesiredPolicyByDevice.TryGetValue(currentState.DeviceId, out var desired))
        {
            if (desired.DesiredPolicy.ExpiresAtUtc is null || desired.DesiredPolicy.ExpiresAtUtc > DateTimeOffset.UtcNow)
            {
                if (currentState.CurrentPolicy.PolicyVersion < desired.PolicyVersion
                    || currentState.CurrentPolicy.SessionId != desired.SessionId)
                {
                    return Task.FromResult<PolicyCommand?>(desired);
                }
            }
        }

        return Task.FromResult<PolicyCommand?>(null);
    }

    public Task<int> SyncEventsAsync(IReadOnlyList<ActivityEvent> events)
    {
        foreach (var ev in events)
        {
            _state.ReceivedEvents.Enqueue(ev with { ReceivedAtUtc = DateTimeOffset.UtcNow });
        }

        return Task.FromResult(events.Count);
    }

    public Task<bool> ConfirmConnectivityAsync(string deviceId) => Task.FromResult(true);
}

public static class SelfSignedCertFactory
{
    public static X509Certificate2 CreateDevelopmentCertificate(string commonName = "Senkron-MockServer")
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest($"CN={commonName}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, false));

        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        san.AddIpAddress(IPAddress.Loopback);
        san.AddIpAddress(IPAddress.IPv6Loopback);
        req.CertificateExtensions.Add(san.Build());

        var now = DateTimeOffset.UtcNow;
        using var cert = req.CreateSelfSigned(now.AddMinutes(-5), now.AddYears(1));
        var pfxBytes = cert.Export(X509ContentType.Pfx);
        return X509CertificateLoader.LoadPkcs12(pfxBytes, password: null);
    }
}

public static class MockServerAppBuilder
{
    public static WebApplication Build(string[] args, int port, IPAddress listenAddress, X509Certificate2? certificate = null)
    {
        var cert = certificate ?? SelfSignedCertFactory.CreateDevelopmentCertificate();
        var thumbprint = cert.GetCertHashString(HashAlgorithmName.SHA256).ToUpperInvariant();

        var builder = WebApplication.CreateBuilder(args);
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.Listen(listenAddress, port, listen => listen.UseHttps(cert));
        });

        var state = new MockServerState { ServerThumbprintSha256 = thumbprint };
        builder.Services.AddSingleton(state);
        builder.Services.AddSignalR();

        var app = builder.Build();

        app.MapGet(SenkronRoutes.HealthEndpoint, () => Results.Ok(new { status = "ok", utc = DateTimeOffset.UtcNow }));

        app.MapPost(SenkronRoutes.PairEndpoint, (PairingRequest req, MockServerState srvState) =>
        {
            if (string.IsNullOrWhiteSpace(req.PairingCode) || !srvState.TryConsumePairingCode(req.PairingCode))
            {
                return Results.Unauthorized();
            }

            var deviceId = $"{req.MachineName}-{Convert.ToHexString(RandomNumberGenerator.GetBytes(3))}";
            var deviceToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            srvState.Devices[deviceId] = new RegisteredDevice(
                deviceId,
                deviceToken,
                req.MachineName,
                ConnectionId: null,
                LastSeenUtc: DateTimeOffset.UtcNow,
                LastHeartbeat: null,
                IsRevoked: false);

            return Results.Ok(new PairingResponse
            {
                Success = true,
                DeviceId = deviceId,
                DeviceToken = deviceToken,
                ServerThumbprintSha256 = srvState.ServerThumbprintSha256
            });
        });

        app.MapHub<MockSenkronHub>(SenkronRoutes.HubPath);
        return app;
    }
}
