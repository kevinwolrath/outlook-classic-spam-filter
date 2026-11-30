using System.Linq;
using System.Threading.Tasks;
using SpamFilter.Core.Processing;
using SpamFilter.Tests.TestSupport;
using Xunit;

namespace SpamFilter.Tests.Acceptance
{
    /// <summary>REQ-18: messages never move between unrelated email accounts.</summary>
    public class Req18_CrossAccountTests
    {
        [Fact]
        public async Task Req18_QuarantineFolderInAnotherAccountIsRefused()
        {
            using var h = new PipelineHarness();
            var foreignJunk = h.Mailbox.JunkFolderId(PipelineHarness.StoreB);
            h.UpdateSettings(s => { s.AuditOnly = false; s.SetQuarantineFolder(PipelineHarness.StoreA, foreignJunk); });
            var snapshot = h.Deliver(PipelineHarness.StoreA, "corpus/test/spam-01-m365-phish.eml");

            h.Pipeline.Enqueue(snapshot);
            await h.WaitIdleAsync();

            Assert.Equal(h.Mailbox.InboxFolderId(PipelineHarness.StoreA), h.Mailbox.FolderIdOf(snapshot.MessageKey));
            Assert.Equal(PipelineHarness.StoreA, h.Mailbox.StoreIdOf(snapshot.MessageKey));
            Assert.Empty(h.Mailbox.ListSnapshots(PipelineHarness.StoreB, foreignJunk));
            Assert.NotEqual(ProcessingAction.Quarantined, h.Ledger.Get(snapshot.MessageKey).Action);
            Assert.Empty(h.Mailbox.MoveThreadIds);
        }

        [Fact]
        public async Task Req18_EachAccountUsesItsOwnJunkFolder()
        {
            using var h = new PipelineHarness();
            h.UpdateSettings(s => s.AuditOnly = false);
            var a = h.Deliver(PipelineHarness.StoreA, "corpus/test/spam-01-m365-phish.eml");
            var b = h.Deliver(PipelineHarness.StoreB, "corpus/test/spam-02-invoice-exe.eml");
            h.Pipeline.Enqueue(a);
            h.Pipeline.Enqueue(b);
            await h.WaitIdleAsync();

            Assert.Equal(h.Mailbox.JunkFolderId(PipelineHarness.StoreA), h.Mailbox.FolderIdOf(a.MessageKey));
            Assert.Equal(h.Mailbox.JunkFolderId(PipelineHarness.StoreB), h.Mailbox.FolderIdOf(b.MessageKey));
            Assert.Equal(PipelineHarness.StoreA, h.Mailbox.StoreIdOf(a.MessageKey));
            Assert.Equal(PipelineHarness.StoreB, h.Mailbox.StoreIdOf(b.MessageKey));
        }

        [Fact]
        public async Task Req18_RestoreNeverTargetsAnotherAccount()
        {
            using var h = new PipelineHarness();
            h.UpdateSettings(s => s.AuditOnly = false);
            var a = h.Deliver(PipelineHarness.StoreA, "corpus/test/spam-01-m365-phish.eml");
            h.Pipeline.Enqueue(a);
            await h.WaitIdleAsync();
            var record = h.Quarantine.List().Single();

            // Simulate a corrupted/mismatched record whose original folder now resolves into another account.
            h.Quarantine.UpdateOriginalFolder(record.Id, h.Mailbox.InboxFolderId(PipelineHarness.StoreB));
            var outcome = h.RunOnUi(() => h.QuarantineService.Restore(record.Id, trainAsLegitimate: false));

            Assert.Equal(RestoreOutcome.Refused, outcome);
            Assert.Equal(PipelineHarness.StoreA, h.Mailbox.StoreIdOf(a.MessageKey));
            Assert.Equal(h.Mailbox.JunkFolderId(PipelineHarness.StoreA), h.Mailbox.FolderIdOf(a.MessageKey));
        }
    }
}
