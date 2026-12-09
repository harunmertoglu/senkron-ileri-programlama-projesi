using System.Net.Http.Headers;
using Microsoft.AspNetCore.SignalR;
using Senkron.Shared.Contracts;
using Senkron.Shared.Models;

namespace Senkron.Server;

public sealed class ManagementHub(DeviceRegistry devices, PolicyDispatcher dispatcher) : Hub<ISenkronClient>, ISenkronHub
{
    public override Task OnConnectedAsync()
    {
        var request = Context.GetHttpContext()?.Request;
        if (request is not { IsHttps: true }
            || !request.Headers.TryGetValue(SenkronRoutes.DeviceIdHeader, out var deviceId)
            || deviceId.Count != 1
            || !AuthenticationHeaderValue.TryParse(request.Headers.Authorization.ToString(), out var authorization)
            || !string.Equals(authorization.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase)
            || authorization.Parameter is not { } token
            || !devices.Connect(deviceId.ToString(), token, Context.ConnectionId, Context.Abort))
        {
            Context.Abort();
            return Task.CompletedTask;
        }

        return base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        devices.Disconnect(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }

    public Task ReportHeartbeatAsync(DeviceHeartbeat heartbeat)
    {
        if (heartbeat is null || heartbeat.CurrentPolicy is null || !devices.RecordHeartbeat(Context.ConnectionId, heartbeat))
            throw new HubException("Bu cihaz için geçerli bir bağlantı yok.");

        return Task.CompletedTask;
    }

    public async Task<PolicyCommand?> ReportCurrentStateAsync(DeviceHeartbeat currentState)
    {
        await ReportHeartbeatAsync(currentState);
        return dispatcher.GetPolicyForReconnect(currentState);
    }

    public Task ReportCommandResultAsync(CommandResult result)
    {
        if (result is null || !devices.IsCurrentConnection(Context.ConnectionId, result.DeviceId)
            || !dispatcher.TryRecordResult(result))
            throw new HubException("Komut sonucu bu cihazın bekleyen bir işlemiyle eşleşmedi.");

        return Task.CompletedTask;
    }

    public Task<int> SyncEventsAsync(IReadOnlyList<ActivityEvent> events)
    {
        if (events is null || events.Count > 100 || !devices.TryRecordEvents(Context.ConnectionId, events))
            throw new HubException("Etkinlik paketi bu bağlantı için geçerli değil.");

        return Task.FromResult(events.Count);
    }

    public Task<bool> ConfirmConnectivityAsync(string deviceId) =>
        Task.FromResult(devices.IsCurrentConnection(Context.ConnectionId, deviceId));
}
