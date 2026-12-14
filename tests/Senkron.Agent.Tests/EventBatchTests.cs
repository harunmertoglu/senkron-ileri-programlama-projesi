using Senkron.Agent.Workers;
using Senkron.Shared.Models;

namespace Senkron.Agent.Tests;

public sealed class EventBatchTests
{
    private const string Current = "642c4533b6ba453ca051273c6ccae31f";

    private static ActivityEvent Event(string deviceId) => new() { EventId = Guid.NewGuid(), DeviceId = deviceId, Summary = "x" };

    [Fact]
    public void EventsFromAnEarlierPairing_AreDiscarded_NotSent()
    {
        // The server rejects a whole batch that contains another device's event; keeping such
        // events in the queue blocked all later events forever after re-pairing.
        var old = Event("8f50d145416a405793c55ae1d8c66a1b");
        var current = Event(Current);

        var batch = EventBatch.Prepare([old, current], Current);

        Assert.Equal([current.EventId], batch.ToSend.Select(e => e.EventId));
        Assert.Equal([old.EventId], batch.ToDiscard);
    }

    [Fact]
    public void EventsRecordedBeforePairing_AreSentAsThisDevice()
    {
        var unpaired = Event("");

        var batch = EventBatch.Prepare([unpaired], Current);

        var sent = Assert.Single(batch.ToSend);
        Assert.Equal(unpaired.EventId, sent.EventId);
        Assert.Equal(Current, sent.DeviceId);
        Assert.Empty(batch.ToDiscard);
    }

    [Fact]
    public void BatchOfOnlyOldEvents_SendsNothing_AndDiscardsAll()
    {
        var batch = EventBatch.Prepare([Event("old-1"), Event("old-2")], Current);

        Assert.Empty(batch.ToSend);
        Assert.Equal(2, batch.ToDiscard.Count);
    }
}
