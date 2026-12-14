using Senkron.Shared.Models;

namespace Senkron.Agent.Workers;

/// <summary>
/// Splits queued events before upload. The server rejects a whole batch that contains another
/// device's event, so events stamped by an earlier pairing are discarded (they belong to a
/// different server registration) instead of blocking the queue forever. Events recorded
/// before pairing have no device id and are sent as this device.
/// </summary>
public sealed record EventBatch(IReadOnlyList<ActivityEvent> ToSend, IReadOnlyList<Guid> ToDiscard)
{
    public static EventBatch Prepare(IReadOnlyList<ActivityEvent> queued, string currentDeviceId)
    {
        var send = new List<ActivityEvent>();
        var discard = new List<Guid>();
        foreach (var evt in queued)
        {
            if (string.IsNullOrEmpty(evt.DeviceId))
                send.Add(evt with { DeviceId = currentDeviceId });
            else if (string.Equals(evt.DeviceId, currentDeviceId, StringComparison.Ordinal))
                send.Add(evt);
            else
                discard.Add(evt.EventId);
        }

        return new EventBatch(send, discard);
    }
}
