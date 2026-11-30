using System;
using System.Collections.Generic;
using System.Linq;
using SpamFilter.Core;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Training;
using SpamFilter.Tests.TestSupport;
using Xunit;

namespace SpamFilter.Tests.Acceptance
{
    /// <summary>REQ-21: existing inbox and junk messages can be used for supervised bulk training.</summary>
    public class Req21_BulkTrainingTests
    {
        private static List<BulkTrainingItem> Items(params string[] files) =>
            files.Select(f => { var m = Fixtures.Load(f); return new BulkTrainingItem(m, MessageKey.Compute(m, "store")); }).ToList();

        private static (BulkTrainer trainer, InMemoryTrainingStore store) Create()
        {
            var store = new InMemoryTrainingStore();
            var classifier = new ClassificationService(store, FilterSettings.CreateDefault, () => SenderLists.Empty);
            return (new BulkTrainer(new Trainer(store), classifier), store);
        }

        [Fact]
        public void Req21_LabelMustBeChosenExplicitly()
        {
            var (trainer, _) = Create();
            Assert.Throws<ArgumentException>(() => trainer.Train(Items("corpus/train/ham/h01-meeting.eml"), new BulkTrainingOptions()));
        }

        [Fact]
        public void Req21_InboxTrainingAsLegitimateExcludesMessagesThatLookLikeSpam()
        {
            var (trainer, store) = Create();
            var inbox = Items("corpus/train/ham/h01-meeting.eml", "corpus/train/ham/h02-project-update.eml", "corpus/train/ham/h03-supplier-invoice.eml",
                              "corpus/test/spam-02-invoice-exe.eml", "corpus/test/spam-01-m365-phish.eml");

            var summary = trainer.Train(inbox, new BulkTrainingOptions { Label = TrainingLabel.Legitimate });

            Assert.Equal(3, summary.Trained);
            Assert.Equal(2, summary.ExcludedForReview);
            Assert.Equal(2, summary.ExcludedMessageKeys.Count);
            Assert.Equal(3, store.GetCorpusCounts().HamMessages);
            Assert.Equal(0, store.GetCorpusCounts().SpamMessages);
        }

        [Fact]
        public void Req21_JunkFolderTrainingAsSpamTrainsEverySelectedMessage()
        {
            var (trainer, store) = Create();
            var junk = Items("corpus/train/spam/s01-pharma.eml", "corpus/train/spam/s02-lottery.eml", "corpus/train/spam/s06-seo.eml");
            var summary = trainer.Train(junk, new BulkTrainingOptions { Label = TrainingLabel.Spam });
            Assert.Equal(3, summary.Trained);
            Assert.Equal(3, store.GetCorpusCounts().SpamMessages);
        }

        [Fact]
        public void Req21_RepeatedBulkTrainingDoesNotDoubleCount()
        {
            var (trainer, store) = Create();
            var junk = Items("corpus/train/spam/s01-pharma.eml", "corpus/train/spam/s02-lottery.eml");
            trainer.Train(junk, new BulkTrainingOptions { Label = TrainingLabel.Spam });
            var second = trainer.Train(junk, new BulkTrainingOptions { Label = TrainingLabel.Spam });
            Assert.Equal(0, second.Trained);
            Assert.Equal(2, second.AlreadyTrained);
            Assert.Equal(2, store.GetCorpusCounts().SpamMessages);
        }

        [Fact]
        public void Req21_BulkTrainingHonoursMaximumAndCancellation()
        {
            var (trainer, store) = Create();
            var junk = Items("corpus/train/spam/s01-pharma.eml", "corpus/train/spam/s02-lottery.eml", "corpus/train/spam/s03-crypto.eml");
            var summary = trainer.Train(junk, new BulkTrainingOptions { Label = TrainingLabel.Spam, MaxMessages = 2 });
            Assert.Equal(2, summary.Trained);

            using var cts = new System.Threading.CancellationTokenSource();
            cts.Cancel();
            var cancelled = trainer.Train(Items("corpus/train/spam/s04-invoice-exe.eml"), new BulkTrainingOptions { Label = TrainingLabel.Spam }, cts.Token);
            Assert.True(cancelled.Cancelled);
            Assert.Equal(2, store.GetCorpusCounts().SpamMessages);
        }
    }
}
