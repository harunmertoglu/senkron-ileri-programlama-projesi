using Microsoft.Extensions.Options;
using Senkron.Agent.ApplicationControl;
using Senkron.Agent.Configuration;
using Senkron.Shared.Models;

namespace Senkron.Agent.Tests;

public sealed class SqliteEventCollectorTests
{
    [Fact]
    public async Task QueueSurvivesNewInstanceAndOnlyRemovesAcknowledgedEvents()
    {
        var dir = Path.Combine(Path.GetTempPath(), "senkron-events-" + Guid.NewGuid());
        try
        {
            var options = Options.Create(new AgentOptions { DataDirectory = dir });
            var first = new SqliteEventCollector(options);
            var a = new ActivityEvent { DeviceId = "test", Summary = "a" };
            var b = new ActivityEvent { DeviceId = "test", Summary = "b" };
            await first.RecordAsync(a);
            await first.RecordAsync(a);
            await first.RecordAsync(b);
            var second = new SqliteEventCollector(options);
            var batch = await second.DequeueBatchAsync(10);
            Assert.Equal(new[] { a.EventId, b.EventId }, batch.Select(e => e.EventId).ToArray());
            Assert.True(batch[0].SequenceNumber < batch[1].SequenceNumber);
            Assert.Equal(2, await second.GetPendingCountAsync());
            await second.AcknowledgeAsync(new[] { a.EventId });
            Assert.Equal(b.EventId, Assert.Single(await first.DequeueBatchAsync(10)).EventId);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task ConcurrentWritesRemainUniqueAndRepeatedAcksAreIdempotent()
    {
        var dir = Path.Combine(Path.GetTempPath(), "senkron-events-" + Guid.NewGuid());
        try
        {
            var collector = new SqliteEventCollector(Options.Create(new AgentOptions { DataDirectory = dir }));
            var items = Enumerable.Range(0, 20).Select(i => new ActivityEvent { DeviceId = "test", Summary = i.ToString() }).ToArray();
            await Task.WhenAll(items.Select(e => collector.RecordAsync(e)));
            await Task.WhenAll(items.Select(e => collector.RecordAsync(e)));
            Assert.Equal(20, await collector.GetPendingCountAsync());
            var first = await collector.DequeueBatchAsync(7);
            var retry = await collector.DequeueBatchAsync(7);
            Assert.Equal(first.Select(e => e.EventId).ToArray(), retry.Select(e => e.EventId).ToArray());
            var ids = first.Select(e => e.EventId).ToArray();
            await collector.AcknowledgeAsync(ids);
            await collector.AcknowledgeAsync(ids);
            Assert.Equal(13, await collector.GetPendingCountAsync());
            Assert.DoesNotContain((await collector.DequeueBatchAsync(20)), e => ids.Contains(e.EventId));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Theory]
    [InlineData("chrome", "chrome.exe")]
    [InlineData("msedge.exe", "msedge.exe")]
    public void NormalizesExecutableName(string input, string expected)
        => Assert.Equal(expected, BrowserRestrictionProvider.Normalize(input));
}
