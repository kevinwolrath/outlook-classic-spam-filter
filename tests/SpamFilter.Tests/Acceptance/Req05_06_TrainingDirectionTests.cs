using System;
using SpamFilter.Core;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Training;
using SpamFilter.Tests.TestSupport;
using Xunit;

namespace SpamFilter.Tests.Acceptance
{
    /// <summary>REQ-05 / REQ-06: training moves scores in the direction of the label for matching features.</summary>
    public class Req05_06_TrainingDirectionTests
    {
        public static TheoryData<string> Stores => new TheoryData<string> { "memory", "sqlite" };

        private static void Seed(Trainer trainer)
        {
            foreach (var (file, label) in new[]
            {
                ("corpus/train/spam/s03-crypto.eml", TrainingLabel.Spam),
                ("corpus/train/spam/s06-seo.eml", TrainingLabel.Spam),
                ("corpus/train/ham/h04-lunch.eml", TrainingLabel.Legitimate),
                ("corpus/train/ham/h09-shipping.eml", TrainingLabel.Legitimate),
            })
            {
                var m = Fixtures.Load(file);
                trainer.Train(m, MessageKey.Compute(m, "seed"), label, "seed");
            }
        }

        [Theory]
        [MemberData(nameof(Stores))]
        public void Req05_SpamTrainingIncreasesScoreOfMessageWithMatchingFeatures(string storeKind)
        {
            using var stores = TrainingStores.Create(storeKind);
            var trainer = new Trainer(stores.Store);
            Seed(trainer);
            var classifier = new SpamClassifier(stores.Store, FilterSettings.CreateDefault());
            var probe = Fixtures.Load("messages/spam-variant-pharma.eml");
            var before = classifier.Classify(probe, SenderLists.Empty);

            var related = Fixtures.Load("corpus/train/spam/s01-pharma.eml");
            Assert.Equal(TrainResult.Trained, trainer.Train(related, MessageKey.Compute(related, "a"), TrainingLabel.Spam));
            var after = classifier.Classify(probe, SenderLists.Empty);

            Assert.True(after.Score > before.Score, $"score {before.Score} -> {after.Score}");
            Assert.True(after.BayesProbability > before.BayesProbability, $"bayes {before.BayesProbability} -> {after.BayesProbability}");
        }

        [Theory]
        [MemberData(nameof(Stores))]
        public void Req05_SpamTrainingIncreasesTokenSpamCounts(string storeKind)
        {
            using var stores = TrainingStores.Create(storeKind);
            var message = Fixtures.Load("corpus/train/spam/s01-pharma.eml");
            var hashes = Tokenizer.HashedTokens(message);
            var before = stores.Store.GetTokenCounts(hashes);

            new Trainer(stores.Store).Train(message, MessageKey.Compute(message, "a"), TrainingLabel.Spam);
            var after = stores.Store.GetTokenCounts(hashes);

            foreach (var hash in hashes)
            {
                var b = before.TryGetValue(hash, out var x) ? x.Spam : 0;
                Assert.Equal(b + 1, after[hash].Spam);
            }
            Assert.Equal(1, stores.Store.GetCorpusCounts().SpamMessages);
        }

        [Theory]
        [MemberData(nameof(Stores))]
        public void Req06_LegitimateTrainingReducesScoreOfMessageWithMatchingFeatures(string storeKind)
        {
            using var stores = TrainingStores.Create(storeKind);
            var trainer = new Trainer(stores.Store);
            Seed(trainer);
            var classifier = new SpamClassifier(stores.Store, FilterSettings.CreateDefault());
            var probe = Fixtures.Load("messages/ham-variant-project.eml");
            var before = classifier.Classify(probe, SenderLists.Empty);

            var related = Fixtures.Load("corpus/train/ham/h02-project-update.eml");
            Assert.Equal(TrainResult.Trained, trainer.Train(related, MessageKey.Compute(related, "b"), TrainingLabel.Legitimate));
            var after = classifier.Classify(probe, SenderLists.Empty);

            Assert.True(after.Score < before.Score, $"score {before.Score} -> {after.Score}");
            Assert.True(after.BayesProbability < before.BayesProbability, $"bayes {before.BayesProbability} -> {after.BayesProbability}");
        }

        [Theory]
        [MemberData(nameof(Stores))]
        public void Req06_LegitimateTrainingIncreasesTokenHamCounts(string storeKind)
        {
            using var stores = TrainingStores.Create(storeKind);
            var message = Fixtures.Load("corpus/train/ham/h02-project-update.eml");
            var hashes = Tokenizer.HashedTokens(message);

            new Trainer(stores.Store).Train(message, MessageKey.Compute(message, "b"), TrainingLabel.Legitimate);
            var after = stores.Store.GetTokenCounts(hashes);

            foreach (var hash in hashes)
            {
                Assert.Equal(1, after[hash].Ham);
                Assert.Equal(0, after[hash].Spam);
            }
            Assert.Equal(1, stores.Store.GetCorpusCounts().HamMessages);
        }

        [Theory]
        [MemberData(nameof(Stores))]
        public void Req05_06_DuplicateTrainingIsIgnored(string storeKind)
        {
            using var stores = TrainingStores.Create(storeKind);
            var trainer = new Trainer(stores.Store);
            var message = Fixtures.Load("corpus/train/spam/s01-pharma.eml");
            var key = MessageKey.Compute(message, "a");

            Assert.Equal(TrainResult.Trained, trainer.Train(message, key, TrainingLabel.Spam));
            Assert.Equal(TrainResult.AlreadyTrained, trainer.Train(message, key, TrainingLabel.Spam));
            Assert.Equal(1, stores.Store.GetCorpusCounts().SpamMessages);
        }
    }
}
