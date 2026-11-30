using System.Linq;
using System.Threading.Tasks;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Processing;
using SpamFilter.Core.Training;
using SpamFilter.Tests.TestSupport;
using Xunit;

namespace SpamFilter.Tests.Acceptance
{
    /// <summary>REQ-12: quarantined emails can be restored intact and are not immediately re-quarantined.</summary>
    public class Req12_RestoreTests
    {
        [Fact]
        public async Task Req12_RestoredMessageReturnsToOriginalFolderUnchanged()
        {
            using var h = new PipelineHarness();
            h.UpdateSettings(s => s.AuditOnly = false);
            var snapshot = h.Deliver(PipelineHarness.StoreA, "corpus/test/spam-02-invoice-exe.eml");
            var originalContent = h.Mailbox.ContentOf(snapshot.MessageKey);
            h.Pipeline.Enqueue(snapshot);
            await h.WaitIdleAsync();
            Assert.Equal(h.Mailbox.JunkFolderId(PipelineHarness.StoreA), h.Mailbox.FolderIdOf(snapshot.MessageKey));

            var record = h.Quarantine.List().Single();
            var outcome = h.RunOnUi(() => h.QuarantineService.Restore(record.Id, trainAsLegitimate: false));

            Assert.Equal(RestoreOutcome.Restored, outcome);
            Assert.Equal(h.Mailbox.InboxFolderId(PipelineHarness.StoreA), h.Mailbox.FolderIdOf(snapshot.MessageKey));
            Assert.Equal(originalContent, h.Mailbox.ContentOf(snapshot.MessageKey));
            Assert.NotNull(h.Quarantine.Get(record.Id).RestoredAt);
            Assert.Equal(0, h.Mailbox.DeleteCount);
        }

        [Fact]
        public async Task Req12_RestoredMessageIsNotQuarantinedAgainByStaleResults()
        {
            using var h = new PipelineHarness();
            h.UpdateSettings(s => s.AuditOnly = false);
            var snapshot = h.Deliver(PipelineHarness.StoreA, "corpus/test/spam-01-m365-phish.eml");
            h.Pipeline.Enqueue(snapshot);
            await h.WaitIdleAsync();
            var record = h.Quarantine.List().Single();
            h.RunOnUi(() => h.QuarantineService.Restore(record.Id, trainAsLegitimate: false));

            // The restore move raises a new "item added" event in the inbox and the next reconciliation scan sees it again.
            var restoredSnapshot = h.Mailbox.Snapshot(snapshot.MessageKey);
            Assert.Equal(EnqueueResult.Skipped, h.Pipeline.Enqueue(restoredSnapshot));
            Assert.Empty(h.Reconciliation.SelectUnprocessed(new[] { restoredSnapshot.MessageKey }, 100));
            await h.WaitIdleAsync();
            Assert.Equal(h.Mailbox.InboxFolderId(PipelineHarness.StoreA), h.Mailbox.FolderIdOf(snapshot.MessageKey));
            Assert.Equal(ProcessingState.UserOverride, h.Ledger.Get(snapshot.MessageKey).State);
        }

        [Fact]
        public async Task Req12_RestoreWithCorrectionTrainsLegitimateAndCountsFalsePositive()
        {
            using var h = new PipelineHarness();
            h.UpdateSettings(s => s.AuditOnly = false);
            var snapshot = h.Deliver(PipelineHarness.StoreA, "corpus/test/spam-01-m365-phish.eml");
            h.Pipeline.Enqueue(snapshot);
            await h.WaitIdleAsync();
            var record = h.Quarantine.List().Single();

            h.RunOnUi(() => h.QuarantineService.Restore(record.Id, trainAsLegitimate: true));

            Assert.Equal(1, h.TrainingStore.GetCorpusCounts().HamMessages);
            Assert.Equal(TrainingLabel.Legitimate, h.TrainingStore.GetTrainingRecord(snapshot.MessageKey).Label);
            Assert.Equal(1, h.Statistics.GetSummary(System.DateTimeOffset.UtcNow).FalsePositivesCorrected);
        }
    }
}
