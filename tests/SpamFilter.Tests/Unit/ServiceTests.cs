using System;
using System.Linq;
using System.Threading.Tasks;
using SpamFilter.Core;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Processing;
using SpamFilter.Core.Training;
using SpamFilter.Tests.TestSupport;
using Xunit;

namespace SpamFilter.Tests.Unit
{
    public class ServiceTests
    {
        private static FeedbackService Feedback(PipelineHarness h) => new FeedbackService(h.Context, h.Trainer, h.QuarantineService);

        [Fact]
        public void MarkAsSpamTrainsMovesToJunkAndIsRestorable()
        {
            using var h = new PipelineHarness();
            var snapshot = h.Deliver(PipelineHarness.StoreA, "corpus/test/spam-05-seo.eml");
            var feedback = Feedback(h);

            Assert.Equal(TrainResult.Trained, feedback.Train(snapshot, TrainingLabel.Spam));
            Assert.Equal(FeedbackOutcome.MovedToQuarantine, h.RunOnUi(() => feedback.ApplyMailboxAction(snapshot, TrainingLabel.Spam, moveSpam: true)));
            Assert.Equal(h.Mailbox.JunkFolderId(PipelineHarness.StoreA), h.Mailbox.FolderIdOf(snapshot.MessageKey));
            Assert.Equal(ProcessingState.UserOverride, h.Ledger.Get(snapshot.MessageKey).State);
            Assert.Equal(1, h.TrainingStore.GetCorpusCounts().SpamMessages);

            var moved = h.Mailbox.Snapshot(snapshot.MessageKey);
            Assert.Equal(TrainResult.Corrected, feedback.Train(moved, TrainingLabel.Legitimate));
            Assert.Equal(FeedbackOutcome.Restored, h.RunOnUi(() => feedback.ApplyMailboxAction(moved, TrainingLabel.Legitimate, moveSpam: true)));
            Assert.Equal(h.Mailbox.InboxFolderId(PipelineHarness.StoreA), h.Mailbox.FolderIdOf(snapshot.MessageKey));
            Assert.Equal(0, h.TrainingStore.GetCorpusCounts().SpamMessages);
            Assert.Equal(1, h.TrainingStore.GetCorpusCounts().HamMessages);
        }

        [Fact]
        public async Task NotSpamOnAutomaticallyQuarantinedMessageCountsFalsePositive()
        {
            using var h = new PipelineHarness();
            h.UpdateSettings(s => s.AuditOnly = false);
            var snapshot = h.Deliver(PipelineHarness.StoreA, "corpus/test/spam-01-m365-phish.eml");
            h.Pipeline.Enqueue(snapshot);
            await h.WaitIdleAsync();
            var feedback = Feedback(h);
            var current = h.Mailbox.Snapshot(snapshot.MessageKey);

            feedback.Train(current, TrainingLabel.Legitimate);
            Assert.Equal(FeedbackOutcome.Restored, h.RunOnUi(() => feedback.ApplyMailboxAction(current, TrainingLabel.Legitimate, moveSpam: true)));
            Assert.Equal(h.Mailbox.InboxFolderId(PipelineHarness.StoreA), h.Mailbox.FolderIdOf(snapshot.MessageKey));
            Assert.True(h.Statistics.GetSummary(DateTimeOffset.UtcNow).FalsePositivesCorrected >= 1);
        }

        [Fact]
        public void MarkAsSpamWithoutJunkFolderLeavesMessageInPlace()
        {
            using var h = new PipelineHarness();
            h.Mailbox.RemoveJunkFolder(PipelineHarness.StoreA);
            var snapshot = h.Deliver(PipelineHarness.StoreA, "corpus/test/spam-05-seo.eml");
            var feedback = Feedback(h);
            feedback.Train(snapshot, TrainingLabel.Spam);
            Assert.Equal(FeedbackOutcome.NoQuarantineFolder, h.RunOnUi(() => feedback.ApplyMailboxAction(snapshot, TrainingLabel.Spam, moveSpam: true)));
            Assert.Equal(h.Mailbox.InboxFolderId(PipelineHarness.StoreA), h.Mailbox.FolderIdOf(snapshot.MessageKey));
        }

        [Fact]
        public void PipelineRefusesWorkAfterShutdown()
        {
            using var h = new PipelineHarness();
            var snapshot = h.Deliver(PipelineHarness.StoreA, "corpus/test/ham-01-meeting-reply.eml");
            h.Pipeline.Dispose();
            Assert.Equal(EnqueueResult.ShuttingDown, h.Pipeline.Enqueue(snapshot));
            Assert.Null(h.Ledger.Get(snapshot.MessageKey));
            h.RestartPipeline();
        }

        [Fact]
        public async Task DisabledAccountIsNotProcessed()
        {
            using var h = new PipelineHarness();
            h.UpdateSettings(s => s.DisabledStores.Add(PipelineHarness.StoreB));
            var b = h.Deliver(PipelineHarness.StoreB, "corpus/test/spam-01-m365-phish.eml");
            Assert.Equal(EnqueueResult.Disabled, h.Pipeline.Enqueue(b));
            await h.WaitIdleAsync();
            Assert.Null(h.Ledger.Get(b.MessageKey));
        }

        [Fact]
        public async Task UserDecisionDuringClassificationDiscardsStaleResult()
        {
            using var h = new PipelineHarness();
            h.UpdateSettings(s => s.AuditOnly = false);
            var release = new System.Threading.ManualResetEventSlim(false);
            h.PostToUi(() => release.Wait(TimeSpan.FromSeconds(30)));
            var snapshot = h.Deliver(PipelineHarness.StoreA, "corpus/test/spam-01-m365-phish.eml");
            h.Pipeline.Enqueue(snapshot);
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (h.Observer.ClassificationThreadIds.Count == 0 && DateTime.UtcNow < deadline) await Task.Delay(10);
            h.Ledger.SetUserOverride(snapshot.MessageKey, TrainingLabel.Legitimate);
            release.Set();
            await h.WaitIdleAsync();
            Assert.Equal(h.Mailbox.InboxFolderId(PipelineHarness.StoreA), h.Mailbox.FolderIdOf(snapshot.MessageKey));
        }

        [Fact]
        public void CustomPhrasesContributeToTheScore()
        {
            var settings = FilterSettings.CreateDefault();
            var message = Fixtures.Load("corpus/test/ham-02-supplier-invoice.eml");
            var baseline = new SpamClassifier(new InMemoryTrainingStore(), settings).Classify(message, SenderLists.Empty);
            settings.CustomSpamPhrases.Add("purchase order");
            var withPhrase = new SpamClassifier(new InMemoryTrainingStore(), settings).Classify(message, SenderLists.Empty);
            Assert.True(withPhrase.Score > baseline.Score);
            Assert.Contains(withPhrase.Reasons, r => r.Code == "SPAM_PHRASE" && r.Description.Contains("purchase order"));
        }

        [Fact]
        public void AllowlistIsIgnoredWhenTheSenderFailsDmarc()
        {
            var lists = new SenderLists(new[] { "m365-account-verify.top" }, new string[0]);
            var settings = FilterSettings.CreateDefault();
            settings.TrustedAuthServIds.Add("mx.corp-mail.example");
            var result = new SpamClassifier(new InMemoryTrainingStore(), settings).Classify(Fixtures.Load("corpus/test/spam-01-m365-phish.eml"), lists);
            Assert.Equal(Verdict.Spam, result.Verdict);
            Assert.Contains("ALLOWLIST_IGNORED_AUTH_FAIL", result.ReasonCodes);
        }
    }
}
