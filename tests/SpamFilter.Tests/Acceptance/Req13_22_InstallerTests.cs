using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.Data.Sqlite;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Processing;
using SpamFilter.Core.Training;
using SpamFilter.Storage;
using SpamFilter.Tests.TestSupport;
using Xunit;

namespace SpamFilter.Tests.Acceptance
{
    /// <summary>REQ-13 (static part) and REQ-22: installer definition and upgrade data preservation.
    /// Live install/upgrade/uninstall is verified by build/Test-Installation.ps1 on Windows.</summary>
    public class Req13_22_InstallerTests
    {
        private static readonly XNamespace Wix = "http://wixtoolset.org/schemas/v4/wxs";

        private static XDocument Package() => XDocument.Load(RepoPaths.Combine("src", "SpamFilter.Installer", "Package.wxs"));

        [Fact]
        public void Req13_PackageIsPerUserAndRegistersAddInUnderHkcuForBothOutlookBitnesses()
        {
            var doc = Package();
            var package = doc.Descendants(Wix + "Package").Single();
            Assert.Equal("perUser", (string)package.Attribute("Scope"));

            var addinKey = doc.Descendants(Wix + "RegistryKey")
                .Single(k => (string)k.Attribute("Key") == @"Software\Microsoft\Office\Outlook\Addins\SpamFilter.Outlook");
            Assert.Equal("HKCU", (string)addinKey.Attribute("Root"));
            var values = addinKey.Elements(Wix + "RegistryValue").ToDictionary(v => (string)v.Attribute("Name"), v => v);
            Assert.Equal("3", (string)values["LoadBehavior"].Attribute("Value"));
            Assert.Equal("integer", (string)values["LoadBehavior"].Attribute("Type"));
            Assert.Equal("file:///[INSTALLFOLDER]SpamFilter.Outlook.vsto|vstolocal", (string)values["Manifest"].Attribute("Value"));
            Assert.True(values.ContainsKey("FriendlyName"));
            Assert.True(values.ContainsKey("Description"));
        }

        [Fact]
        public void Req13_PackageWritesNothingMachineWide()
        {
            var doc = Package();
            var roots = doc.Descendants().Where(e => e.Name == Wix + "RegistryKey" || e.Name == Wix + "RegistryValue")
                .Select(e => (string)e.Attribute("Root")).Where(r => r != null).Distinct().ToList();
            Assert.Equal(new[] { "HKCU" }, roots);
        }

        [Fact]
        public void Req13_TrustIsGrantedThroughVstoInclusionListNotBySecurityBypass()
        {
            var doc = Package();
            var inclusion = doc.Descendants(Wix + "RegistryKey")
                .Single(k => ((string)k.Attribute("Key") ?? string.Empty).StartsWith(@"Software\Microsoft\VSTO\Security\Inclusion\", StringComparison.Ordinal));
            Assert.Equal("HKCU", (string)inclusion.Attribute("Root"));
            var names = inclusion.Elements(Wix + "RegistryValue").Select(v => (string)v.Attribute("Name")).ToList();
            Assert.Contains("Url", names);
            Assert.Contains("PublicKey", names);
            var text = doc.ToString();
            Assert.DoesNotContain("TrustCenter", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("DisableAllAddins", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("VSTO_SUPPRESSDISPLAYALERTS", text, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void Req13_PrerequisitesAndOutlookArchitectureAreDetected()
        {
            var doc = Package();
            var searches = doc.Descendants(Wix + "RegistrySearch").ToList();
            Assert.Contains(searches, s => ((string)s.Attribute("Key") ?? "").Contains(@"NET Framework Setup\NDP\v4\Full"));
            Assert.Contains(searches, s => ((string)s.Attribute("Key") ?? "").Contains("VSTO Runtime Setup"));
            Assert.Contains(searches, s => ((string)s.Attribute("Key") ?? "").Contains(@"Outlook") && (string)s.Attribute("Name") == "Bitness");
            Assert.Contains(searches, s => (string)s.Attribute("Bitness") == "always64");
            Assert.Contains(searches, s => (string)s.Attribute("Bitness") == "always32");
            Assert.True(doc.Descendants(Wix + "Launch").Count() >= 3);
        }

        [Fact]
        public void Req13_22_UpgradesReplaceOldVersionAndKeepUserDataFolder()
        {
            var doc = Package();
            Assert.Single(doc.Descendants(Wix + "MajorUpgrade"));
            var text = doc.ToString();
            Assert.DoesNotContain("RemoveFolderEx", text, StringComparison.Ordinal);
            Assert.DoesNotContain(doc.Descendants(Wix + "RemoveFile"), e => ((string)e.Attribute("Directory") ?? "").Contains("DATA"));
        }

        [Fact]
        public void Req22_VersionOneDatabaseUpgradesWithSettingsAndTrainingIntact()
        {
            using var dir = new TempDirectory();
            var path = dir.File("spamfilter.db");
            using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = File.ReadAllText(RepoPaths.Fixture("upgrade/schema_v1_with_data.sql"));
                command.ExecuteNonQuery();
            }

            using var db = SpamFilterDatabase.Open(path);
            Assert.Equal(SpamFilterDatabase.CurrentSchemaVersion, db.SchemaVersion);
            Assert.True(SpamFilterDatabase.CurrentSchemaVersion > 1);

            var settings = new SettingsRepository(db).Load();
            Assert.False(settings.AuditOnly);
            Assert.True(settings.AutoFilteringEnabled);
            Assert.Equal(40, settings.SuspiciousThreshold);
            Assert.Equal(90, settings.SpamThreshold);
            Assert.Equal("FOLDER-JUNK-A", settings.GetQuarantineFolder("STORE-A"));

            var store = new SqliteTrainingStore(db);
            Assert.Equal(1, store.GetCorpusCounts().SpamMessages);
            Assert.Equal(1, store.GetCorpusCounts().HamMessages);
            var counts = store.GetTokenCounts(new[] { "aaaaaaaaaaaaaaaa", "bbbbbbbbbbbbbbbb", "cccccccccccccccc" });
            Assert.Equal(1, counts["aaaaaaaaaaaaaaaa"].Spam);
            Assert.Equal(1, counts["bbbbbbbbbbbbbbbb"].Ham);
            Assert.Equal(1, counts["cccccccccccccccc"].Spam);
            Assert.Equal(1, counts["cccccccccccccccc"].Ham);
            Assert.Equal(TrainingLabel.Spam, store.GetTrainingRecord("legacy-spam-key").Label);

            var lists = new SenderListRepository(db);
            Assert.Contains("boss@corp-mail.example", lists.GetAll(ListKind.Allow).Select(e => e.Entry));
            Assert.Contains("spam-domain.example", lists.GetAll(ListKind.Block).Select(e => e.Entry));

            var ledger = new ProcessingLedger(db).Get("legacy-processed-key");
            Assert.Equal(ProcessingState.Completed, ledger.State);
            Assert.Equal(Verdict.Spam, ledger.Verdict);
            var quarantined = new QuarantineRepository(db).List().Single();
            Assert.Equal("Legacy quarantined message", quarantined.Subject);
            Assert.Equal(1, new StatisticsRepository(db).GetSummary(DateTimeOffset.UtcNow).TotalProcessed);

            // Legacy training remains correctable after the upgrade (REQ-19 on migrated data).
            Assert.True(new Trainer(store).Untrain("legacy-spam-key"));
            Assert.Equal(0, store.GetTokenCounts(new[] { "aaaaaaaaaaaaaaaa" })["aaaaaaaaaaaaaaaa"].Spam);
            Assert.Equal(0, store.GetCorpusCounts().SpamMessages);
        }

        [Fact]
        public void Req22_OpeningAnUpToDateDatabaseTwiceIsIdempotent()
        {
            using var dir = new TempDirectory();
            var path = dir.File("spamfilter.db");
            using (var db = SpamFilterDatabase.Open(path))
            {
                new SenderListRepository(db).Add("keep@corp-mail.example", ListKind.Allow);
            }
            using (var db = SpamFilterDatabase.Open(path))
            {
                Assert.Equal(SpamFilterDatabase.CurrentSchemaVersion, db.SchemaVersion);
                Assert.Single(new SenderListRepository(db).GetAll(ListKind.Allow));
            }
        }
    }
}
