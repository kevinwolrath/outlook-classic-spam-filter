using System.Threading.Tasks;
using SpamFilter.Core;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Mime;
using SpamFilter.Core.Processing;
using SpamFilter.Core.Training;
using SpamFilter.Tests.TestSupport;
using Xunit;

namespace SpamFilter.Tests.Acceptance
{
    /// <summary>REQ-16: processing failures leave original emails intact.</summary>
    public class Req16_FailureSafetyTests
    {
        [Fact]
        public async Task Req16_FailedMoveLeavesMessageInPlaceAndIsRetriedLater()
        {
            using var h = new PipelineHarness();
            h.UpdateSettings(s => s.AuditOnly = false);
            var snapshot = h.Deliver(PipelineHarness.StoreA, "corpus/test/spam-02-invoice-exe.eml");
            var original = h.Mailbox.ContentOf(snapshot.MessageKey);
            h.Mailbox.FailNextMoves = 1;

            h.Pipeline.Enqueue(snapshot);
            await h.WaitIdleAsync();

            Assert.Equal(h.Mailbox.InboxFolderId(PipelineHarness.StoreA), h.Mailbox.FolderIdOf(snapshot.MessageKey));
            Assert.Equal(original, h.Mailbox.ContentOf(snapshot.MessageKey));
            var entry = h.Ledger.Get(snapshot.MessageKey);
            Assert.Equal(ProcessingState.Failed, entry.State);
            Assert.Equal(1, entry.Attempts);
            Assert.Empty(h.Quarantine.List());
            Assert.Single(h.Observer.Failures);

            Assert.Equal(new[] { snapshot.MessageKey }, h.Reconciliation.SelectUnprocessed(new[] { snapshot.MessageKey }, 10));
            Assert.Equal(EnqueueResult.Accepted, h.Pipeline.Enqueue(snapshot));
            await h.WaitIdleAsync();
            Assert.Equal(h.Mailbox.JunkFolderId(PipelineHarness.StoreA), h.Mailbox.FolderIdOf(snapshot.MessageKey));
            Assert.Equal(original, h.Mailbox.ContentOf(snapshot.MessageKey));
        }

        [Fact]
        public async Task Req16_PersistentFailuresStopAfterMaximumAttempts()
        {
            using var h = new PipelineHarness();
            h.UpdateSettings(s => s.AuditOnly = false);
            var snapshot = h.Deliver(PipelineHarness.StoreA, "corpus/test/spam-02-invoice-exe.eml");
            h.Mailbox.FailNextMoves = 100;

            for (var i = 0; i < FilterSettings.CreateDefault().MaxProcessingAttempts; i++)
            {
                Assert.Equal(EnqueueResult.Accepted, h.Pipeline.Enqueue(snapshot));
                await h.WaitIdleAsync();
            }

            Assert.Equal(EnqueueResult.Skipped, h.Pipeline.Enqueue(snapshot));
            Assert.Empty(h.Reconciliation.SelectUnprocessed(new[] { snapshot.MessageKey }, 10));
            Assert.Equal(h.Mailbox.InboxFolderId(PipelineHarness.StoreA), h.Mailbox.FolderIdOf(snapshot.MessageKey));
            Assert.Equal(0, h.Mailbox.DeleteCount);
        }

        [Fact]
        public async Task Req16_MalformedMessageIsHandledWithoutLosingIt()
        {
            var raw = Fixtures.Raw("messages/malformed.eml");
            var parsed = MimeMessageParser.Parse(raw);
            Assert.NotNull(parsed);
            var result = new SpamClassifier(new InMemoryTrainingStore(), FilterSettings.CreateDefault()).Classify(parsed, SenderLists.Empty);
            Assert.InRange(result.Score, 0.0, 100.0);

            using var h = new PipelineHarness();
            h.UpdateSettings(s => s.AuditOnly = false);
            var snapshot = h.Deliver(PipelineHarness.StoreA, "messages/malformed.eml");
            h.Pipeline.Enqueue(snapshot);
            await h.WaitIdleAsync();
            Assert.Equal(h.Mailbox.InboxFolderId(PipelineHarness.StoreA), h.Mailbox.FolderIdOf(snapshot.MessageKey));
            Assert.Equal(raw, h.Mailbox.ContentOf(snapshot.MessageKey));
        }

        [Fact]
        public async Task Req16_MissingQuarantineFolderLeavesMessageInPlace()
        {
            using var h = new PipelineHarness();
            h.UpdateSettings(s => { s.AuditOnly = false; s.SetQuarantineFolder(PipelineHarness.StoreA, "FOLDER-THAT-WAS-DELETED"); });
            h.Mailbox.RemoveJunkFolder(PipelineHarness.StoreA);
            var snapshot = h.Deliver(PipelineHarness.StoreA, "corpus/test/spam-01-m365-phish.eml");
            h.Pipeline.Enqueue(snapshot);
            await h.WaitIdleAsync();

            Assert.Equal(h.Mailbox.InboxFolderId(PipelineHarness.StoreA), h.Mailbox.FolderIdOf(snapshot.MessageKey));
            Assert.NotEqual(ProcessingAction.Quarantined, h.Ledger.Get(snapshot.MessageKey).Action);
        }
    }
}
