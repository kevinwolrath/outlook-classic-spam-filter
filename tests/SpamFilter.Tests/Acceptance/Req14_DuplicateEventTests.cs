using System.Linq;
using System.Threading.Tasks;
using SpamFilter.Core.Processing;
using SpamFilter.Tests.TestSupport;
using Xunit;

namespace SpamFilter.Tests.Acceptance
{
    /// <summary>REQ-14: repeated synchronisation events do not cause duplicate processing.</summary>
    public class Req14_DuplicateEventTests
    {
        [Fact]
        public async Task Req14_ConcurrentDuplicateEventsProcessOnce()
        {
            using var h = new PipelineHarness();
            h.UpdateSettings(s => s.AuditOnly = false);
            var snapshot = h.Deliver(PipelineHarness.StoreA, "corpus/test/spam-01-m365-phish.eml");

            var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(() => h.Pipeline.Enqueue(snapshot))));
            await h.WaitIdleAsync();

            Assert.Equal(1, results.Count(r => r == EnqueueResult.Accepted));
            Assert.Equal(1, h.Observer.ClassificationThreadIds.Count);
            Assert.Single(h.Mailbox.MoveThreadIds);
            Assert.Single(h.Quarantine.List());
            Assert.Equal(1, h.Statistics.GetSummary(System.DateTimeOffset.UtcNow).TotalProcessed);
        }

        [Fact]
        public async Task Req14_ResynchronisedCopyWithNewEntryIdIsNotReprocessed()
        {
            using var h = new PipelineHarness();
            var snapshot = h.Deliver(PipelineHarness.StoreA, "corpus/test/ham-01-meeting-reply.eml");
            h.Pipeline.Enqueue(snapshot);
            await h.WaitIdleAsync();

            var resynced = h.Mailbox.SimulateResync(snapshot.MessageKey);
            Assert.NotEqual(snapshot.Locator.EntryId, resynced.Locator.EntryId);
            Assert.Equal(snapshot.MessageKey, resynced.MessageKey);
            Assert.Equal(EnqueueResult.Skipped, h.Pipeline.Enqueue(resynced));
        }

        [Fact]
        public async Task Req14_ProcessedStateSurvivesPipelineRestart()
        {
            using var h = new PipelineHarness();
            var snapshot = h.Deliver(PipelineHarness.StoreA, "corpus/test/ham-02-supplier-invoice.eml");
            h.Pipeline.Enqueue(snapshot);
            await h.WaitIdleAsync();

            h.RestartPipeline();
            Assert.Equal(EnqueueResult.Skipped, h.Pipeline.Enqueue(snapshot));
            await h.WaitIdleAsync();
            Assert.Equal(1, h.Statistics.GetSummary(System.DateTimeOffset.UtcNow).TotalProcessed);
        }
    }
}
