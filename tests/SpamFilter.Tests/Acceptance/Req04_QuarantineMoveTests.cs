using System.Linq;
using System.Threading.Tasks;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Processing;
using SpamFilter.Tests.TestSupport;
using Xunit;

namespace SpamFilter.Tests.Acceptance
{
    /// <summary>REQ-04: high-confidence spam moves into the configured IMAP junk folder.</summary>
    public class Req04_QuarantineMoveTests
    {
        [Fact]
        public async Task Req04_SpamMovesIntoDetectedJunkFolderOfSameAccount()
        {
            using var h = new PipelineHarness();
            h.UpdateSettings(s => s.AuditOnly = false);
            var snapshot = h.Deliver(PipelineHarness.StoreA, "corpus/test/spam-01-m365-phish.eml");

            h.Pipeline.Enqueue(snapshot);
            await h.WaitIdleAsync();

            Assert.Equal(h.Mailbox.JunkFolderId(PipelineHarness.StoreA), h.Mailbox.FolderIdOf(snapshot.MessageKey));
            var entry = h.Ledger.Get(snapshot.MessageKey);
            Assert.Equal(ProcessingAction.Quarantined, entry.Action);
            var record = h.Quarantine.List().Single();
            Assert.Equal(snapshot.MessageKey, record.MessageKey);
            Assert.Equal(PipelineHarness.StoreA, record.StoreId);
            Assert.Equal(h.Mailbox.InboxFolderId(PipelineHarness.StoreA), record.OriginalFolderId);
            Assert.NotEmpty(record.ReasonCodes);
        }

        [Fact]
        public async Task Req04_SpamMovesIntoUserSelectedQuarantineFolder()
        {
            using var h = new PipelineHarness();
            var custom = h.Mailbox.AddFolder(PipelineHarness.StoreA, "Spam Review");
            h.UpdateSettings(s => { s.AuditOnly = false; s.SetQuarantineFolder(PipelineHarness.StoreA, custom); });
            var snapshot = h.Deliver(PipelineHarness.StoreA, "corpus/test/spam-02-invoice-exe.eml");

            h.Pipeline.Enqueue(snapshot);
            await h.WaitIdleAsync();

            Assert.Equal(custom, h.Mailbox.FolderIdOf(snapshot.MessageKey));
        }

        [Fact]
        public async Task Req04_LegitimateAndSuspiciousMessagesAreNotMoved()
        {
            using var h = new PipelineHarness();
            h.UpdateSettings(s => s.AuditOnly = false);
            var ham = h.Deliver(PipelineHarness.StoreA, "corpus/test/ham-02-supplier-invoice.eml");
            var suspicious = h.Deliver(PipelineHarness.StoreA, "corpus/test/spam-07-parcel.eml");

            h.Pipeline.Enqueue(ham);
            h.Pipeline.Enqueue(suspicious);
            await h.WaitIdleAsync();

            var inbox = h.Mailbox.InboxFolderId(PipelineHarness.StoreA);
            Assert.Equal(inbox, h.Mailbox.FolderIdOf(ham.MessageKey));
            Assert.Equal(inbox, h.Mailbox.FolderIdOf(suspicious.MessageKey));
            Assert.Equal(Verdict.Suspicious, h.Ledger.Get(suspicious.MessageKey).Verdict);
            Assert.Equal(ProcessingAction.Flagged, h.Ledger.Get(suspicious.MessageKey).Action);
            Assert.True(h.Mailbox.IsFlaggedForReview(suspicious.MessageKey));
            Assert.Empty(h.Quarantine.List());
        }

        [Fact]
        public async Task Req04_NothingIsEverDeleted()
        {
            using var h = new PipelineHarness();
            h.UpdateSettings(s => s.AuditOnly = false);
            var before = h.Mailbox.TotalMessageCount;
            foreach (var file in new[] { "corpus/test/spam-01-m365-phish.eml", "corpus/test/spam-02-invoice-exe.eml", "corpus/test/spam-03-obfuscated.eml" })
            {
                h.Pipeline.Enqueue(h.Deliver(PipelineHarness.StoreA, file));
            }
            await h.WaitIdleAsync();
            Assert.Equal(before + 3, h.Mailbox.TotalMessageCount);
            Assert.Equal(0, h.Mailbox.DeleteCount);
        }
    }
}
