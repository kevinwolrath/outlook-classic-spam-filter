using System.Linq;
using System.Threading.Tasks;
using SpamFilter.Core.Processing;
using SpamFilter.Tests.TestSupport;
using Xunit;

namespace SpamFilter.Tests.Acceptance
{
    /// <summary>REQ-15: messages missed during bulk synchronisation are discovered by bounded reconciliation.</summary>
    public class Req15_ReconciliationTests
    {
        [Fact]
        public async Task Req15_BoundedReconciliationDiscoversEveryMissedMessageExactlyOnce()
        {
            using var h = new PipelineHarness();
            var all = Enumerable.Range(0, 32)
                .Select(i => h.Deliver(PipelineHarness.StoreA, i % 2 == 0 ? "corpus/test/ham-01-meeting-reply.eml" : "corpus/test/spam-05-seo.eml", uniqueSuffix: i.ToString()))
                .ToList();
            // Only two "new item" events were raised during the bulk sync.
            h.Pipeline.Enqueue(all[0]);
            h.Pipeline.Enqueue(all[1]);
            await h.WaitIdleAsync();

            var passes = 0;
            while (true)
            {
                var candidates = h.Mailbox.ListSnapshots(PipelineHarness.StoreA, h.Mailbox.InboxFolderId(PipelineHarness.StoreA));
                var selected = h.Reconciliation.SelectUnprocessed(candidates.Select(c => c.MessageKey), 10);
                Assert.True(selected.Count <= 10);
                if (selected.Count == 0) break;
                passes++;
                foreach (var key in selected)
                {
                    Assert.Equal(EnqueueResult.Accepted, h.Pipeline.Enqueue(candidates.Single(c => c.MessageKey == key)));
                }
                await h.WaitIdleAsync();
            }

            Assert.Equal(3, passes);
            Assert.All(all, s => Assert.Equal(ProcessingState.Completed, h.Ledger.Get(s.MessageKey).State));
            Assert.Equal(32, h.Statistics.GetSummary(System.DateTimeOffset.UtcNow).TotalProcessed);
        }

        [Fact]
        public async Task Req15_InFlightMessagesAreNotSelectedTwice()
        {
            using var h = new PipelineHarness();
            var blocker = new System.Threading.ManualResetEventSlim(false);
            h.PostToUi(() => blocker.Wait(System.TimeSpan.FromSeconds(30)));
            h.UpdateSettings(s => s.AuditOnly = false);
            var snapshot = h.Deliver(PipelineHarness.StoreA, "corpus/test/spam-01-m365-phish.eml");
            h.Pipeline.Enqueue(snapshot);

            Assert.Empty(h.Reconciliation.SelectUnprocessed(new[] { snapshot.MessageKey }, 10));
            blocker.Set();
            await h.WaitIdleAsync();
        }
    }
}
