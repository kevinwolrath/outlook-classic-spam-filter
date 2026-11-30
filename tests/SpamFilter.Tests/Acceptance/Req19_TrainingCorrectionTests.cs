using System.Linq;
using SpamFilter.Core;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Training;
using SpamFilter.Tests.TestSupport;
using Xunit;

namespace SpamFilter.Tests.Acceptance
{
    /// <summary>REQ-19: correcting previous training reverses its original contribution.</summary>
    public class Req19_TrainingCorrectionTests
    {
        public static TheoryData<string> Stores => new TheoryData<string> { "memory", "sqlite" };

        private static void Seed(Trainer trainer)
        {
            foreach (var file in new[] { "corpus/train/spam/s02-lottery.eml", "corpus/train/ham/h05-it-maintenance.eml" })
            {
                var m = Fixtures.Load(file);
                trainer.Train(m, MessageKey.Compute(m, "seed"), file.Contains("/spam/") ? TrainingLabel.Spam : TrainingLabel.Legitimate);
            }
        }

        [Theory]
        [MemberData(nameof(Stores))]
        public void Req19_CorrectionMovesExactContributionToTheOtherLabel(string storeKind)
        {
            using var stores = TrainingStores.Create(storeKind);
            var trainer = new Trainer(stores.Store);
            Seed(trainer);
            var message = Fixtures.Load("corpus/train/ham/h08-client-question.eml");
            var key = MessageKey.Compute(message, "x");
            var hashes = Tokenizer.HashedTokens(message);
            var baseline = Snapshot(stores.Store, hashes);
            var baselineCorpus = stores.Store.GetCorpusCounts();

            Assert.Equal(TrainResult.Trained, trainer.Train(message, key, TrainingLabel.Spam));
            Assert.Equal(TrainResult.Corrected, trainer.Train(message, key, TrainingLabel.Legitimate));

            var corrected = Snapshot(stores.Store, hashes);
            foreach (var hash in hashes)
            {
                Assert.Equal(baseline[hash].Spam, corrected[hash].Spam);
                Assert.Equal(baseline[hash].Ham + 1, corrected[hash].Ham);
            }
            Assert.Equal(baselineCorpus.SpamMessages, stores.Store.GetCorpusCounts().SpamMessages);
            Assert.Equal(baselineCorpus.HamMessages + 1, stores.Store.GetCorpusCounts().HamMessages);
            Assert.Equal(TrainingLabel.Legitimate, stores.Store.GetTrainingRecord(key).Label);
        }

        [Theory]
        [MemberData(nameof(Stores))]
        public void Req19_UntrainRestoresExactPriorStateAndScore(string storeKind)
        {
            using var stores = TrainingStores.Create(storeKind);
            var trainer = new Trainer(stores.Store);
            Seed(trainer);
            var classifier = new SpamClassifier(stores.Store, FilterSettings.CreateDefault());
            var probe = Fixtures.Load("corpus/test/spam-04-lottery.eml");
            var message = Fixtures.Load("corpus/train/spam/s11-inheritance.eml");
            var key = MessageKey.Compute(message, "y");
            var hashes = Tokenizer.HashedTokens(message).Concat(Tokenizer.HashedTokens(probe)).Distinct().ToList();
            var baseline = Snapshot(stores.Store, hashes);
            var baselineScore = classifier.Classify(probe, SenderLists.Empty).Score;

            trainer.Train(message, key, TrainingLabel.Spam);
            Assert.NotEqual(baselineScore, classifier.Classify(probe, SenderLists.Empty).Score);
            Assert.True(trainer.Untrain(key));

            var after = Snapshot(stores.Store, hashes);
            foreach (var hash in hashes)
            {
                Assert.Equal(baseline[hash].Spam, after[hash].Spam);
                Assert.Equal(baseline[hash].Ham, after[hash].Ham);
            }
            Assert.Null(stores.Store.GetTrainingRecord(key));
            Assert.Equal(baselineScore, classifier.Classify(probe, SenderLists.Empty).Score);
            Assert.False(trainer.Untrain(key));
        }

        private static System.Collections.Generic.Dictionary<string, TokenCounts> Snapshot(ITokenStore store, System.Collections.Generic.IReadOnlyCollection<string> hashes)
        {
            var counts = store.GetTokenCounts(hashes);
            return hashes.ToDictionary(h => h, h => counts.TryGetValue(h, out var c) ? c : new TokenCounts(0, 0));
        }
    }
}
