using System;
using System.Threading.Tasks;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Processing;
using SpamFilter.Tests.TestSupport;
using Xunit;

namespace SpamFilter.Tests.Acceptance
{
    /// <summary>REQ-17: audit mode records decisions without moving messages.</summary>
    public class Req17_AuditModeTests
    {
        [Fact]
        public async Task Req17_AuditModeIsTheDefaultAndRecordsWithoutMoving()
        {
            using var h = new PipelineHarness();
            Assert.True(h.CurrentSettings.AuditOnly);
            var spam = h.Deliver(PipelineHarness.StoreA, "corpus/test/spam-01-m365-phish.eml");
            var suspicious = h.Deliver(PipelineHarness.StoreA, "corpus/test/spam-07-parcel.eml");

            h.Pipeline.Enqueue(spam);
            h.Pipeline.Enqueue(suspicious);
            await h.WaitIdleAsync();

            var inbox = h.Mailbox.InboxFolderId(PipelineHarness.StoreA);
            Assert.Equal(inbox, h.Mailbox.FolderIdOf(spam.MessageKey));
            Assert.Equal(inbox, h.Mailbox.FolderIdOf(suspicious.MessageKey));
            Assert.False(h.Mailbox.IsFlaggedForReview(suspicious.MessageKey));
            Assert.Empty(h.Mailbox.MoveThreadIds);

            var entry = h.Ledger.Get(spam.MessageKey);
            Assert.Equal(Verdict.Spam, entry.Verdict);
            Assert.Equal(ProcessingAction.AuditOnly, entry.Action);
            Assert.Empty(h.Quarantine.List());

            var summary = h.Statistics.GetSummary(DateTimeOffset.UtcNow);
            Assert.Equal(2, summary.TotalProcessed);
            Assert.Equal(1, summary.SpamDetected);
            Assert.Equal(1, summary.SuspiciousDetected);
        }

        [Fact]
        public async Task Req17_EnablingQuarantineAfterAuditDoesNotRetroactivelyMoveAuditedMessages()
        {
            using var h = new PipelineHarness();
            var spam = h.Deliver(PipelineHarness.StoreA, "corpus/test/spam-01-m365-phish.eml");
            h.Pipeline.Enqueue(spam);
            await h.WaitIdleAsync();

            h.UpdateSettings(s => s.AuditOnly = false);
            Assert.Equal(EnqueueResult.Skipped, h.Pipeline.Enqueue(spam));
            await h.WaitIdleAsync();
            Assert.Equal(h.Mailbox.InboxFolderId(PipelineHarness.StoreA), h.Mailbox.FolderIdOf(spam.MessageKey));
        }
    }
}
