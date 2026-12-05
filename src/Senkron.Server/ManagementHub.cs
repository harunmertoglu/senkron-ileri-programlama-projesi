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
            || !devices.Connect(deviceId.ToString(), token, Context.ConnectionId))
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
        if (heartbeat is null || !devices.RecordHeartbeat(Context.ConnectionId, heartbeat))
            throw new HubException("Bu cihaz için geçerli bir bağlantı yok.");

        return Task.CompletedTask;
    }

    public async Task<PolicyCommand?> ReportCurrentStateAsync(DeviceHeartbeat currentState)
    {
        await ReportHeartbeatAsync(currentState);
        return null;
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
        // Agent retains its buffered events until the persistent event store is wired up.
        return Task.FromResult(0);
    }

    public Task<bool> ConfirmConnectivityAsync(string deviceId) =>
        Task.FromResult(devices.IsCurrentConnection(Context.ConnectionId, deviceId));
}
