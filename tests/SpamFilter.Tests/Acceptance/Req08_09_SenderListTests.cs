using System.Linq;
using System.Threading.Tasks;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Processing;
using SpamFilter.Storage;
using SpamFilter.Tests.TestSupport;
using Xunit;

namespace SpamFilter.Tests.Acceptance
{
    /// <summary>REQ-08 allowlist bypass; REQ-09 blocklist quarantine unless allowlisted.</summary>
    public class Req08_09_SenderListTests
    {
        private const string Spammy = "messages/allowlisted-sender-spammy.eml";
        private const string Clean = "messages/blocklisted-sender-clean.eml";

        [Fact]
        public async Task Req08_ControlWithoutAllowlistTheMessageIsQuarantined()
        {
            using var h = new PipelineHarness();
            h.UpdateSettings(s => s.AuditOnly = false);
            var snapshot = h.Deliver(PipelineHarness.StoreA, Spammy);
            h.Pipeline.Enqueue(snapshot);
            await h.WaitIdleAsync();
            Assert.Equal(Verdict.Spam, h.Ledger.Get(snapshot.MessageKey).Verdict);
            Assert.Equal(h.Mailbox.JunkFolderId(PipelineHarness.StoreA), h.Mailbox.FolderIdOf(snapshot.MessageKey));
        }

        [Theory]
        [InlineData("promo@trusted-partner.com")]
        [InlineData("trusted-partner.com")]
        [InlineData("@trusted-partner.com")]
        public async Task Req08_AllowlistedSenderBypassesQuarantine(string entry)
        {
            using var h = new PipelineHarness();
            h.UpdateSettings(s => s.AuditOnly = false);
            h.Lists.Add(entry, ListKind.Allow);
            var snapshot = h.Deliver(PipelineHarness.StoreA, Spammy);
            h.Pipeline.Enqueue(snapshot);
            await h.WaitIdleAsync();

            var ledger = h.Ledger.Get(snapshot.MessageKey);
            Assert.Equal(Verdict.Legitimate, ledger.Verdict);
            Assert.Equal(h.Mailbox.InboxFolderId(PipelineHarness.StoreA), h.Mailbox.FolderIdOf(snapshot.MessageKey));
            Assert.Empty(h.Quarantine.List());
        }

        [Fact]
        public void Req08_AllowlistReasonIsReported()
        {
            var lists = new SenderLists(new[] { "trusted-partner.com" }, new string[0]);
            var result = new SpamClassifier(new SpamFilter.Core.Training.InMemoryTrainingStore(), SpamFilter.Core.FilterSettings.CreateDefault())
                .Classify(Fixtures.Load(Spammy), lists);
            Assert.Equal(Verdict.Legitimate, result.Verdict);
            Assert.Equal(ListMatch.Allowed, result.ListMatch);
            Assert.Contains("SENDER_ALLOWLISTED", result.Reasons.Select(r => r.Code));
        }

        [Theory]
        [InlineData("jane.roe@unwanted-vendor.com")]
        [InlineData("unwanted-vendor.com")]
        public async Task Req09_BlocklistedSenderIsQuarantined(string entry)
        {
            using var h = new PipelineHarness();
            h.UpdateSettings(s => s.AuditOnly = false);
            h.Lists.Add(entry, ListKind.Block);
            var snapshot = h.Deliver(PipelineHarness.StoreA, Clean);
            h.Pipeline.Enqueue(snapshot);
            await h.WaitIdleAsync();

            Assert.Equal(Verdict.Spam, h.Ledger.Get(snapshot.MessageKey).Verdict);
            Assert.Equal(h.Mailbox.JunkFolderId(PipelineHarness.StoreA), h.Mailbox.FolderIdOf(snapshot.MessageKey));
            Assert.Contains("SENDER_BLOCKLISTED", h.Quarantine.List().Single().ReasonCodes);
        }

        [Fact]
        public async Task Req09_ExplicitAllowlistOverridesBlocklist()
        {
            using var h = new PipelineHarness();
            h.UpdateSettings(s => s.AuditOnly = false);
            h.Lists.Add("unwanted-vendor.com", ListKind.Block);
            h.Lists.Add("jane.roe@unwanted-vendor.com", ListKind.Allow);
            var snapshot = h.Deliver(PipelineHarness.StoreA, Clean);
            h.Pipeline.Enqueue(snapshot);
            await h.WaitIdleAsync();

            Assert.Equal(Verdict.Legitimate, h.Ledger.Get(snapshot.MessageKey).Verdict);
            Assert.Equal(h.Mailbox.InboxFolderId(PipelineHarness.StoreA), h.Mailbox.FolderIdOf(snapshot.MessageKey));
        }

        [Fact]
        public void Req09_BlocklistDoesNotMatchUnrelatedLookalikeDomains()
        {
            var lists = new SenderLists(new string[0], new[] { "unwanted-vendor.com" });
            Assert.Equal(ListMatch.Blocked, lists.Match("a@unwanted-vendor.com"));
            Assert.Equal(ListMatch.Blocked, lists.Match("a@mail.unwanted-vendor.com"));
            Assert.Equal(ListMatch.None, lists.Match("a@not-unwanted-vendor.com"));
            Assert.Equal(ListMatch.None, lists.Match("a@unwanted-vendor.com.evil.example"));
        }
    }
}
