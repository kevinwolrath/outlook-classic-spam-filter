using System.Linq;
using SpamFilter.Core;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Training;
using SpamFilter.Storage;
using SpamFilter.Tests.TestSupport;
using Xunit;

namespace SpamFilter.Tests.Acceptance
{
    /// <summary>REQ-07: training and settings survive Outlook restarts (database closed and reopened).</summary>
    public class Req07_PersistenceTests
    {
        [Fact]
        public void Req07_SettingsListsAndTrainingSurviveReopen()
        {
            using var dir = new TempDirectory();
            var path = dir.File("spamfilter.db");
            var probe = Fixtures.Load("messages/spam-variant-pharma.eml");
            double scoreBefore;

            using (var db = SpamFilterDatabase.Open(path))
            {
                var settingsRepo = new SettingsRepository(db);
                var settings = settingsRepo.Load();
                settings.AuditOnly = false;
                settings.SuspiciousThreshold = 45;
                settings.SpamThreshold = 88;
                settings.SetQuarantineFolder("STORE-A", "FOLDER-X");
                settings.DiagnosticLevel = DiagnosticLevel.Debug;
                settingsRepo.Save(settings);

                var lists = new SenderListRepository(db);
                lists.Add("friend@corp-mail.example", ListKind.Allow);
                lists.Add("spam-domain.example", ListKind.Block);

                var store = new SqliteTrainingStore(db);
                var trainer = new Trainer(store);
                var m = Fixtures.Load("corpus/train/spam/s01-pharma.eml");
                trainer.Train(m, MessageKey.Compute(m, "s"), TrainingLabel.Spam);
                var h = Fixtures.Load("corpus/train/ham/h01-meeting.eml");
                trainer.Train(h, MessageKey.Compute(h, "s"), TrainingLabel.Legitimate);
                scoreBefore = new SpamClassifier(store, settings).Classify(probe, lists.ToSenderLists()).Score;
            }

            using (var db = SpamFilterDatabase.Open(path))
            {
                var settings = new SettingsRepository(db).Load();
                Assert.False(settings.AuditOnly);
                Assert.Equal(45, settings.SuspiciousThreshold);
                Assert.Equal(88, settings.SpamThreshold);
                Assert.Equal("FOLDER-X", settings.GetQuarantineFolder("STORE-A"));
                Assert.Equal(DiagnosticLevel.Debug, settings.DiagnosticLevel);

                var lists = new SenderListRepository(db);
                Assert.Contains("friend@corp-mail.example", lists.GetAll(ListKind.Allow).Select(e => e.Entry));
                Assert.Contains("spam-domain.example", lists.GetAll(ListKind.Block).Select(e => e.Entry));

                var store = new SqliteTrainingStore(db);
                var counts = store.GetCorpusCounts();
                Assert.Equal(1, counts.SpamMessages);
                Assert.Equal(1, counts.HamMessages);
                var scoreAfter = new SpamClassifier(store, settings).Classify(probe, lists.ToSenderLists()).Score;
                Assert.Equal(scoreBefore, scoreAfter);
            }
        }

        [Fact]
        public void Req07_FreshDatabaseDefaultsToAuditOnlyMode()
        {
            using var dir = new TempDirectory();
            using var db = SpamFilterDatabase.Open(dir.File("spamfilter.db"));
            var settings = new SettingsRepository(db).Load();
            Assert.True(settings.AuditOnly);
            Assert.True(settings.AutoFilteringEnabled);
            Assert.Equal(50, settings.SuspiciousThreshold);
            Assert.Equal(85, settings.SpamThreshold);
        }
    }
}
