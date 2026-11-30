using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using SpamFilter.Core;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Training;
using SpamFilter.Tests.TestSupport;
using Xunit;

namespace SpamFilter.Tests.Acceptance
{
    /// <summary>REQ-03: a frozen corpus of labelled emails produces the expected classifications.</summary>
    public class Req03_CorpusTests
    {
        public sealed class ExpectedMessage
        {
            public string File { get; set; }
            public string Label { get; set; }
            public string RulesOnly { get; set; }
            public string Trained { get; set; }
            public List<string> RequiredReasons { get; set; } = new List<string>();
            public List<string> ForbiddenReasons { get; set; } = new List<string>();
            public override string ToString() => File;
        }

        public sealed class ExpectedCorpus
        {
            public List<string> TrustedAuthServIds { get; set; } = new List<string>();
            public List<ExpectedMessage> Messages { get; set; } = new List<ExpectedMessage>();
        }

        private static ExpectedCorpus LoadExpected()
        {
            var json = System.IO.File.ReadAllText(RepoPaths.Fixture("corpus/expected.json"));
            return JsonSerializer.Deserialize<ExpectedCorpus>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }

        public static IEnumerable<object[]> Cases() => LoadExpected().Messages.Select(m => new object[] { m.File });

        private static FilterSettings Settings()
        {
            var settings = FilterSettings.CreateDefault();
            settings.TrustedAuthServIds = LoadExpected().TrustedAuthServIds.ToList();
            return settings;
        }

        private static ExpectedMessage Expected(string file) => LoadExpected().Messages.Single(m => m.File == file);

        private static void TrainCorpus(Trainer trainer)
        {
            foreach (var (folder, label) in new[] { ("spam", TrainingLabel.Spam), ("ham", TrainingLabel.Legitimate) })
            {
                foreach (var path in Directory.GetFiles(RepoPaths.Fixture("corpus/train/" + folder), "*.eml").OrderBy(p => p, System.StringComparer.Ordinal))
                {
                    var message = Fixtures.LoadAbsolute(path);
                    Assert.Equal(TrainResult.Trained, trainer.Train(message, MessageKey.Compute(message, "fixture-store"), label, "fixture"));
                }
            }
        }

        [Theory]
        [MemberData(nameof(Cases))]
        public void Req03_RulesOnlyClassificationMatchesFrozenExpectation(string file)
        {
            var expected = Expected(file);
            var classifier = new SpamClassifier(new InMemoryTrainingStore(), Settings());
            var result = classifier.Classify(Fixtures.Load("corpus/" + file), SenderLists.Empty);

            Assert.Equal(expected.RulesOnly, result.Verdict.ToString());
            var codes = result.Reasons.Select(r => r.Code).ToList();
            foreach (var required in expected.RequiredReasons) Assert.Contains(required, codes);
            foreach (var forbidden in expected.ForbiddenReasons) Assert.DoesNotContain(forbidden, codes);
            Assert.InRange(result.Score, 0.0, 100.0);
            Assert.All(result.Reasons, r => Assert.False(string.IsNullOrWhiteSpace(r.Description)));
        }

        [Theory]
        [MemberData(nameof(Cases))]
        public void Req03_TrainedClassificationMatchesFrozenExpectation(string file)
        {
            var expected = Expected(file);
            var store = new InMemoryTrainingStore();
            TrainCorpus(new Trainer(store));
            var classifier = new SpamClassifier(store, Settings());
            var result = classifier.Classify(Fixtures.Load("corpus/" + file), SenderLists.Empty);

            Assert.Equal(expected.Trained, result.Verdict.ToString());
            Assert.NotNull(result.BayesProbability);
            var codes = result.Reasons.Select(r => r.Code).ToList();
            foreach (var required in expected.RequiredReasons) Assert.Contains(required, codes);
            foreach (var forbidden in expected.ForbiddenReasons) Assert.DoesNotContain(forbidden, codes);
        }

        [Fact]
        public void Req03_ClassificationIsDeterministic()
        {
            var store = new InMemoryTrainingStore();
            TrainCorpus(new Trainer(store));
            var classifier = new SpamClassifier(store, Settings());
            foreach (var m in LoadExpected().Messages)
            {
                var a = classifier.Classify(Fixtures.Load("corpus/" + m.File), SenderLists.Empty);
                var b = classifier.Classify(Fixtures.Load("corpus/" + m.File), SenderLists.Empty);
                Assert.Equal(a.Score, b.Score);
                Assert.Equal(a.Reasons.Select(r => r.Code), b.Reasons.Select(r => r.Code));
            }
        }
    }
}
