using System;
using System.IO;
using System.Linq;
using SpamFilter.Core;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Processing;
using SpamFilter.Core.Training;
using SpamFilter.Storage;
using SpamFilter.Tests.TestSupport;
using Xunit;

namespace SpamFilter.Tests.Unit
{
    public class StorageTests
    {
        [Fact]
        public void SettingsRoundTripEveryField()
        {
            using var dir = new TempDirectory();
            using var db = SpamFilterDatabase.Open(dir.File("s.db"));
            var repo = new SettingsRepository(db);
            var s = repo.Load();
            s.AutoFilteringEnabled = false;
            s.FlagSuspicious = false;
            s.MinTrainingPerClass = 25;
            s.TrustedAuthServIds = new System.Collections.Generic.List<string> { "mx.example.com" };
            s.CustomSpamPhrases = new System.Collections.Generic.List<string> { "special offer" };
            s.MaxProcessingAttempts = 5;
            s.ReconciliationIntervalMinutes = 9;
            s.ReconciliationLookbackHours = 48;
            s.ReconciliationBatchSize = 123;
            s.ExcludeSuspiciousFromLegitimateTraining = false;
            s.DisabledStores = new System.Collections.Generic.List<string> { "STORE-X" };
            s.SetQuarantineFolder("STORE-A", "F1");
            repo.Save(s);
            s.SetQuarantineFolder("STORE-A", null);
            s.SetQuarantineFolder("STORE-B", "F2");
            repo.Save(s);

            var loaded = repo.Load();
            Assert.False(loaded.AutoFilteringEnabled);
            Assert.False(loaded.FlagSuspicious);
            Assert.Equal(25, loaded.MinTrainingPerClass);
            Assert.Equal(new[] { "mx.example.com" }, loaded.TrustedAuthServIds);
            Assert.Equal(new[] { "special offer" }, loaded.CustomSpamPhrases);
            Assert.Equal(5, loaded.MaxProcessingAttempts);
            Assert.Equal(9, loaded.ReconciliationIntervalMinutes);
            Assert.Equal(48, loaded.ReconciliationLookbackHours);
            Assert.Equal(123, loaded.ReconciliationBatchSize);
            Assert.False(loaded.ExcludeSuspiciousFromLegitimateTraining);
            Assert.False(loaded.IsStoreEnabled("STORE-X"));
            Assert.Null(loaded.GetQuarantineFolder("STORE-A"));
            Assert.Equal("F2", loaded.GetQuarantineFolder("STORE-B"));
        }

        [Fact]
        public void TrainingExportImportRoundTripsAndRejectsInvalidFiles()
        {
            using var dir = new TempDirectory();
            using var db = SpamFilterDatabase.Open(dir.File("t.db"));
            var store = new SqliteTrainingStore(db);
            var trainer = new Trainer(store);
            foreach (var f in new[] { "corpus/train/spam/s01-pharma.eml", "corpus/train/ham/h01-meeting.eml", "corpus/train/ham/h02-project-update.eml" })
            {
                var m = Fixtures.Load(f);
                trainer.Train(m, MessageKey.Compute(m, "s"), f.Contains("/spam/") ? TrainingLabel.Spam : TrainingLabel.Legitimate);
            }
            var probe = Fixtures.Load("messages/spam-variant-pharma.eml");
            var hashes = Tokenizer.HashedTokens(probe);
            var before = store.GetTokenCounts(hashes);
            var porter = new TrainingDataPorter(store);
            var file = dir.File("export.json");
            using (var stream = File.Create(file)) Assert.Equal(3, porter.Export(stream));
            Assert.DoesNotContain("pharmacy", File.ReadAllText(file));

            porter.Reset();
            Assert.Equal(0, store.GetCorpusCounts().SpamMessages);
            ImportSummary summary;
            using (var stream = File.OpenRead(file)) summary = porter.Import(stream, ImportMode.Merge);
            Assert.Equal(3, summary.Imported);
            Assert.Equal(1, store.GetCorpusCounts().SpamMessages);
            Assert.Equal(2, store.GetCorpusCounts().HamMessages);
            var after = store.GetTokenCounts(hashes);
            Assert.All(hashes, h => Assert.Equal(before[h], after[h]));

            using (var stream = File.OpenRead(file)) Assert.Equal(3, porter.Import(stream, ImportMode.Merge).Skipped);
            File.WriteAllText(dir.File("bad.json"), "{\"format\":\"something-else\",\"version\":1,\"records\":[]}");
            using (var stream = File.OpenRead(dir.File("bad.json"))) Assert.Throws<InvalidDataException>(() => porter.Import(stream, ImportMode.Merge));
            File.WriteAllText(dir.File("garbage.json"), "not json");
            using (var stream = File.OpenRead(dir.File("garbage.json"))) Assert.ThrowsAny<Exception>(() => porter.Import(stream, ImportMode.Merge));
        }

        [Fact]
        public void StatisticsAggregatesVolumesIndicatorsAndCorrections()
        {
            using var dir = new TempDirectory();
            using var db = SpamFilterDatabase.Open(dir.File("st.db"));
            var stats = new StatisticsRepository(db);
            var now = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
            stats.RecordClassification(new ClassificationLogEntry { LoggedAt = now, Verdict = Verdict.Spam, Score = 99, ElapsedMilliseconds = 4, Action = ProcessingAction.Quarantined, ReasonCodes = new[] { "URL_IP_HOST", "AUTH_DMARC_FAIL" } });
            stats.RecordClassification(new ClassificationLogEntry { LoggedAt = now.AddDays(-1), Verdict = Verdict.Spam, Score = 90, ElapsedMilliseconds = 2, Action = ProcessingAction.AuditOnly, ReasonCodes = new[] { "URL_IP_HOST" } });
            stats.RecordClassification(new ClassificationLogEntry { LoggedAt = now.AddDays(-1), Verdict = Verdict.Suspicious, Score = 60, ElapsedMilliseconds = 3, Action = ProcessingAction.Flagged, ReasonCodes = new[] { "SPAM_PHRASE" } });
            stats.RecordClassification(new ClassificationLogEntry { LoggedAt = now.AddDays(-20), Verdict = Verdict.Legitimate, Score = 3, ElapsedMilliseconds = 3, Action = ProcessingAction.None, ReasonCodes = new string[0] });
            stats.RecordCorrection("k1", Verdict.Spam, TrainingLabel.Legitimate);
            stats.RecordCorrection("k2", Verdict.Legitimate, TrainingLabel.Spam);

            var s = stats.GetSummary(now);
            Assert.Equal(4, s.TotalProcessed);
            Assert.Equal(2, s.SpamDetected);
            Assert.Equal(1, s.SuspiciousDetected);
            Assert.Equal(1, s.LegitimateDetected);
            Assert.Equal(1, s.Quarantined);
            Assert.Equal(1, s.FalsePositivesCorrected);
            Assert.Equal(1, s.FalseNegativesCorrected);
            Assert.Equal(3, s.AverageClassificationMilliseconds);
            Assert.Equal(14, s.Daily.Count);
            Assert.Equal(1, s.Daily.Last().Spam);
            Assert.Equal(1, s.Daily[12].Spam);
            Assert.Equal(1, s.Daily[12].Suspicious);
            Assert.Equal(8, s.Weekly.Count);
            Assert.Equal(3, s.Weekly.Sum(w => w.Spam + w.Suspicious));
            Assert.Equal("URL_IP_HOST", s.TopIndicators.First().Code);
            Assert.Equal(2, s.TopIndicators.First().Count);
        }

        [Fact]
        public void QuarantineReasonsRoundTrip()
        {
            using var dir = new TempDirectory();
            using var db = SpamFilterDatabase.Open(dir.File("q.db"));
            var repo = new QuarantineRepository(db);
            var id = repo.Add(new QuarantineRecord
            {
                MessageKey = "k", StoreId = "S", EntryId = "E", OriginalFolderId = "F", Score = 91.5,
                Reasons = new[] { new ClassificationReason("LINK_TEXT_MISMATCH", "shows a\tb\nc", 20), new ClassificationReason("BAYES_SPAM", "x", 12.3) },
            });
            var r = repo.Get(id);
            Assert.Equal(new[] { "LINK_TEXT_MISMATCH", "BAYES_SPAM" }, r.ReasonCodes);
            Assert.Equal(12.3, r.Reasons[1].Points);
            Assert.Equal("shows a b c", r.Reasons[0].Description);
            repo.MarkRestored(id, DateTimeOffset.UtcNow, "E2");
            Assert.Empty(repo.List());
            Assert.Equal("E2", repo.List(includeRestored: true).Single().EntryId);
        }

        [Fact]
        public void LedgerKeepsUserOverridesAndCountsAttempts()
        {
            using var dir = new TempDirectory();
            using var db = SpamFilterDatabase.Open(dir.File("l.db"));
            var ledger = new ProcessingLedger(db);
            Assert.Equal(1, ledger.RecordFailure("k", null, null, "move:IOException"));
            Assert.Equal(2, ledger.RecordFailure("k", Verdict.Spam, 95, "move:IOException"));
            ledger.SetUserOverride("k", TrainingLabel.Legitimate);
            ledger.RecordCompleted("k", Verdict.Spam, 95, ProcessingAction.Quarantined, null);
            Assert.Equal(ProcessingState.UserOverride, ledger.Get("k").State);
            Assert.Equal(0, ledger.PurgeCompletedBefore(DateTimeOffset.UtcNow.AddDays(1)));
        }

        [Fact]
        public void DatabaseFromNewerVersionIsRefused()
        {
            using var dir = new TempDirectory();
            var path = dir.File("future.db");
            using (var c = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + path + ";Pooling=False"))
            {
                c.Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "PRAGMA user_version = 99";
                cmd.ExecuteNonQuery();
            }
            Assert.Throws<InvalidOperationException>(() => SpamFilterDatabase.Open(path));
        }

        [Fact]
        public void BackupProducesAnOpenableCopy()
        {
            using var dir = new TempDirectory();
            using var db = SpamFilterDatabase.Open(dir.File("b.db"));
            new SenderListRepository(db).Add("x@example.com", ListKind.Allow);
            db.BackupTo(dir.File("copy.db"));
            using var copy = SpamFilterDatabase.Open(dir.File("copy.db"));
            Assert.Single(new SenderListRepository(copy).GetAll(ListKind.Allow));
        }

        [Fact]
        public void DiagnosticLogRedactsAddressesAndRespectsLevel()
        {
            using var dir = new TempDirectory();
            var level = DiagnosticLevel.Info;
            var log = new FileDiagnosticLog(dir.Path, () => level);
            log.Write(DiagnosticLevel.Info, "Event", "sender alice@example.com subject\nsecond line");
            log.Write(DiagnosticLevel.Debug, "Hidden", "should not appear");
            var text = File.ReadAllText(Directory.GetFiles(dir.Path, "spamfilter-*.log").Single());
            Assert.DoesNotContain("alice@example.com", text);
            Assert.Contains("<address>", text);
            Assert.DoesNotContain("Hidden", text);
            Assert.Single(text.Trim().Split('\n'));
            // A log directory that cannot be created (it lies under a regular file) must not throw.
            File.WriteAllText(dir.File("not-a-directory"), "x");
            new FileDiagnosticLog(Path.Combine(dir.File("not-a-directory"), "logs"), () => DiagnosticLevel.Debug).Write(DiagnosticLevel.Error, "x", "y");
        }
    }
}
