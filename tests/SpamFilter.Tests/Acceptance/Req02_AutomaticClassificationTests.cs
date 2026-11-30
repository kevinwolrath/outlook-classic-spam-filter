using System;
using System.Threading.Tasks;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Processing;
using SpamFilter.Tests.TestSupport;
using Xunit;

namespace SpamFilter.Tests.Acceptance
{
    /// <summary>REQ-02: newly synchronised IMAP messages are automatically classified.</summary>
    public class Req02_AutomaticClassificationTests
    {
        [Fact]
        public async Task Req02_NewlyArrivedMessageIsClassifiedAndRecorded()
        {
            using var h = new PipelineHarness();
            var snapshot = h.Deliver(PipelineHarness.StoreA, "corpus/test/spam-01-m365-phish.eml");

            Assert.Equal(EnqueueResult.Accepted, h.Pipeline.Enqueue(snapshot));
            await h.WaitIdleAsync();

            var entry = h.Ledger.Get(snapshot.MessageKey);
            Assert.NotNull(entry);
            Assert.Equal(ProcessingState.Completed, entry.State);
            Assert.Equal(Verdict.Spam, entry.Verdict);
            Assert.Equal(1, h.Statistics.GetSummary(DateTimeOffset.UtcNow).TotalProcessed);
        }

        [Fact]
        public async Task Req02_MessagesInSeveralAccountsAreClassifiedIndependently()
        {
            using var h = new PipelineHarness();
            var a = h.Deliver(PipelineHarness.StoreA, "corpus/test/ham-01-meeting-reply.eml");
            var b = h.Deliver(PipelineHarness.StoreB, "corpus/test/spam-02-invoice-exe.eml");

            Assert.Equal(EnqueueResult.Accepted, h.Pipeline.Enqueue(a));
            Assert.Equal(EnqueueResult.Accepted, h.Pipeline.Enqueue(b));
            await h.WaitIdleAsync();

            Assert.Equal(Verdict.Legitimate, h.Ledger.Get(a.MessageKey).Verdict);
            Assert.Equal(Verdict.Spam, h.Ledger.Get(b.MessageKey).Verdict);
            Assert.NotEqual(a.MessageKey, b.MessageKey);
        }

        [Fact]
        public async Task Req02_DisabledAutomaticFilteringDoesNotClassify()
        {
            using var h = new PipelineHarness();
            h.UpdateSettings(s => s.AutoFilteringEnabled = false);
            var snapshot = h.Deliver(PipelineHarness.StoreA, "corpus/test/spam-01-m365-phish.eml");

            Assert.Equal(EnqueueResult.Disabled, h.Pipeline.Enqueue(snapshot));
            await h.WaitIdleAsync();
            Assert.Null(h.Ledger.Get(snapshot.MessageKey));
        }
    }
}
