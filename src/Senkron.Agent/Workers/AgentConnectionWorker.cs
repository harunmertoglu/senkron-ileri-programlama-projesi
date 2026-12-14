using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Senkron.Agent.Configuration;
using Senkron.Agent.Security;
using Senkron.Agent.Services;
using Senkron.Agent.Storage;
using Senkron.Shared.Contracts;
using Senkron.Shared.Enums;
using Senkron.Shared.Models;

namespace Senkron.Agent.Workers;

/// <summary>
/// Maintains the persistent TLS-pinned SignalR connection to the management server,
/// dispatches incoming commands to PolicyOrchestrator, sends periodic heartbeats,
/// and flushes buffered activity events when connected.
/// </summary>
public sealed class AgentConnectionWorker : BackgroundService
{
    private readonly IAgentIdentityStore _identityStore;
    private readonly PolicyOrchestrator _orchestrator;
    private readonly IEventCollector _eventCollector;
    private readonly IOptions<AgentOptions> _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AgentConnectionWorker> _logger;

    private HubConnection? _connection;

    public AgentConnectionWorker(
        IAgentIdentityStore identityStore,
        PolicyOrchestrator orchestrator,
        IEventCollector eventCollector,
        IOptions<AgentOptions> options,
        TimeProvider timeProvider,
        ILogger<AgentConnectionWorker> logger)
    {
        _identityStore = identityStore;
        _orchestrator = orchestrator;
        _eventCollector = eventCollector;
        _options = options;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public HubConnectionState ConnectionState => _connection?.State ?? HubConnectionState.Disconnected;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var heartbeatInterval = TimeSpan.FromSeconds(Math.Clamp(_options.Value.HeartbeatIntervalSeconds, 3, 120));

        while (!stoppingToken.IsCancellationRequested)
        {
            var identity = await _identityStore.LoadAsync(stoppingToken);
            if (identity is null || !identity.IsComplete)
            {
                _logger.LogWarning(
                    "Agent is not paired (or device token was revoked). Run 'Senkron.Agent --pair --server <https://...> --code <code>'. Checking again in 15s.");
                await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
                continue;
            }

            try
            {
                await RunConnectionSessionAsync(identity, heartbeatInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "SignalR connection loop interrupted. Retrying in 5 seconds.");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task RunConnectionSessionAsync(
        AgentIdentity identity,
        TimeSpan heartbeatInterval,
        CancellationToken stoppingToken)
    {
        var hubUrl = new Uri(new Uri(identity.ServerUrl.TrimEnd('/') + "/"), SenkronRoutes.HubPath.TrimStart('/'));

        var connection = new HubConnectionBuilder()
            .WithUrl(hubUrl, httpOptions =>
            {
                httpOptions.AccessTokenProvider = () => Task.FromResult<string?>(identity.DeviceToken);
                httpOptions.Headers[SenkronRoutes.DeviceIdHeader] = identity.DeviceId;
                httpOptions.HttpMessageHandlerFactory = _ =>
                    TlsCertificatePinning.CreatePinnedHttpMessageHandler(identity.ServerThumbprintSha256);
            })
            .WithAutomaticReconnect(_options.Value.ReconnectDelaysSeconds
                .Select(seconds => TimeSpan.FromSeconds(Math.Max(0, seconds)))
                .ToArray())
            .Build();

        _connection = connection;

        RegisterServerHandlers(connection, identity, stoppingToken);

        connection.Reconnecting += async error =>
        {
            _logger.LogWarning(error, "Lost connection to management server {Url}. Reconnecting...", hubUrl);
            await RecordConnectionEventAsync(identity.DeviceId, ActivityEventType.ConnectionLost,
                $"Connection lost: {error?.Message ?? "transport closed"}", CancellationToken.None);
        };

        connection.Reconnected += async connectionId =>
        {
            _logger.LogInformation("Reconnected to management server (connectionId={ConnectionId}).", connectionId);
            await RecordConnectionEventAsync(identity.DeviceId, ActivityEventType.ConnectionEstablished,
                "Reconnected to management server.", CancellationToken.None);
            await SyncStateAndEventsAsync(connection, stoppingToken);
        };

        connection.Closed += async error =>
        {
            if (error is not null)
                _logger.LogWarning(error, "SignalR connection closed with error.");
            await RecordConnectionEventAsync(identity.DeviceId, ActivityEventType.ConnectionLost,
                $"Connection closed: {error?.Message ?? "normal shutdown"}", CancellationToken.None);
        };

        try
        {
            _logger.LogInformation("Connecting to management server {HubUrl} as device {DeviceId}...", hubUrl, identity.DeviceId);
            await connection.StartAsync(stoppingToken);
            _logger.LogInformation("Connected to management server {HubUrl}.", hubUrl);

            await RecordConnectionEventAsync(identity.DeviceId, ActivityEventType.ConnectionEstablished,
                $"Connected to {identity.ServerUrl}.", stoppingToken);

            await SyncStateAndEventsAsync(connection, stoppingToken);

            using var timer = new PeriodicTimer(heartbeatInterval);
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                var latestIdentity = await _identityStore.LoadAsync(stoppingToken);
                if (latestIdentity is null || !latestIdentity.IsComplete)
                {
                    _logger.LogWarning("Device identity revoked or removed. Disconnecting.");
                    break;
                }

                // Automatic reconnect gave up (panel closed longer than its schedule): end this
                // session so ExecuteAsync builds a new connection instead of waiting forever.
                if (connection.State == HubConnectionState.Disconnected)
                {
                    _logger.LogWarning("Connection to management server closed; starting a new connection.");
                    break;
                }

                if (connection.State == HubConnectionState.Connected)
                {
                    var heartbeat = await _orchestrator.BuildHeartbeatAsync(stoppingToken);
                    await connection.InvokeAsync(nameof(ISenkronHub.ReportHeartbeatAsync), heartbeat, stoppingToken);
                    await FlushEventsAsync(connection, stoppingToken);
                }
            }
        }
        finally
        {
            _connection = null;
            await connection.DisposeAsync();
        }
    }

    private void RegisterServerHandlers(
        HubConnection connection,
        AgentIdentity identity,
        CancellationToken stoppingToken)
    {
        connection.On<PolicyCommand>(nameof(ISenkronClient.ApplyPolicyAsync), async command =>
        {
            _logger.LogInformation(
                "Received ApplyPolicyAsync command {CommandId} (mode={Mode}, internet={Internet}, v{Version}).",
                command.CommandId,
                command.DesiredPolicy.ModeName,
                command.DesiredPolicy.InternetAllowed,
                command.PolicyVersion);

            var result = await _orchestrator.ApplyCommandAsync(command, stoppingToken);
            await TryReportResultAsync(connection, result, stoppingToken);
        });

        connection.On<Guid, string?>(nameof(ISenkronClient.RevertToNormalAsync), async (commandId, closedSessionId) =>
        {
            _logger.LogInformation(
                "Received RevertToNormalAsync command {CommandId} (session={SessionId}).",
                commandId,
                closedSessionId);

            var result = await _orchestrator.RevertToNormalAsync(
                commandId,
                closedSessionId,
                "Requested by management server.",
                stoppingToken);

            await TryReportResultAsync(connection, result, stoppingToken);
        });

        connection.On(nameof(ISenkronClient.QueryStateAsync), async () =>
        {
            var heartbeat = await _orchestrator.BuildHeartbeatAsync(stoppingToken);
            if (connection.State == HubConnectionState.Connected)
            {
                await connection.InvokeAsync(nameof(ISenkronHub.ReportHeartbeatAsync), heartbeat, stoppingToken);
            }
        });

        connection.On<string>(nameof(ISenkronClient.RevokeDeviceAsync), async reason =>
        {
            _logger.LogWarning("Device {DeviceId} revoked by server: {Reason}", identity.DeviceId, reason);
            await _orchestrator.RevertToNormalAsync(Guid.NewGuid(), null, $"Device revoked: {reason}", stoppingToken);
            await _identityStore.MarkRevokedAsync(stoppingToken);
            await connection.StopAsync(stoppingToken);
        });
    }

    private async Task SyncStateAndEventsAsync(HubConnection connection, CancellationToken stoppingToken)
    {
        try
        {
            var heartbeat = await _orchestrator.BuildHeartbeatAsync(stoppingToken);
            var updatedPolicyCommand = await connection.InvokeAsync<PolicyCommand?>(
                nameof(ISenkronHub.ReportCurrentStateAsync),
                heartbeat,
                stoppingToken);

            if (updatedPolicyCommand is not null)
            {
                _logger.LogInformation(
                    "Server returned updated policy command {CommandId} on reconnect.",
                    updatedPolicyCommand.CommandId);

                var result = await _orchestrator.ApplyCommandAsync(updatedPolicyCommand, stoppingToken);
                await TryReportResultAsync(connection, result, stoppingToken);
            }

            await FlushEventsAsync(connection, stoppingToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to synchronize state/events with server.");
        }
    }

    private async Task FlushEventsAsync(HubConnection connection, CancellationToken stoppingToken)
    {
        const int batchSize = 50;
        var queued = await _eventCollector.DequeueBatchAsync(batchSize, stoppingToken);
        if (queued.Count == 0)
            return;

        try
        {
            var identity = await _identityStore.LoadAsync(stoppingToken);
            if (identity is null || !identity.IsComplete)
                return;

            var batch = EventBatch.Prepare(queued, identity.DeviceId);
            if (batch.ToDiscard.Count > 0)
            {
                _logger.LogInformation("Discarding {Count} buffered events recorded under an earlier pairing.", batch.ToDiscard.Count);
                await _eventCollector.AcknowledgeAsync(batch.ToDiscard, stoppingToken);
            }

            if (batch.ToSend.Count == 0)
                return;

            var acked = await connection.InvokeAsync<int>(nameof(ISenkronHub.SyncEventsAsync), batch.ToSend, stoppingToken);
            if (acked > 0)
            {
                var ids = batch.ToSend.Take(acked).Select(e => e.EventId).ToList();
                await _eventCollector.AcknowledgeAsync(ids, stoppingToken);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not sync {Count} buffered events; will retry.", queued.Count);
        }
    }

    private async Task TryReportResultAsync(HubConnection connection, CommandResult result, CancellationToken stoppingToken)
    {
        if (connection.State != HubConnectionState.Connected)
        {
            _logger.LogWarning("Cannot immediately report result for command {CommandId}: disconnected.", result.CommandId);
            return;
        }

        try
        {
            await connection.InvokeAsync(nameof(ISenkronHub.ReportCommandResultAsync), result, stoppingToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send command result {CommandId} to server.", result.CommandId);
        }
    }

    private Task RecordConnectionEventAsync(
        string deviceId,
        ActivityEventType type,
        string summary,
        CancellationToken cancellationToken)
    {
        return _eventCollector.RecordAsync(new ActivityEvent
        {
            DeviceId = deviceId,
            SessionId = _orchestrator.CurrentPolicy.SessionId,
            OccurredAtUtc = _timeProvider.GetUtcNow(),
            EventType = type,
            Summary = summary
        }, cancellationToken);
    }
}
