using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SpamFilter.Core;

namespace SpamFilter.Storage
{
    /// <summary>Key/value persistence of <see cref="FilterSettings"/>. Unknown keys are preserved across versions.</summary>
    public sealed class SettingsRepository
    {
        private const string QuarantinePrefix = "QuarantineFolder:";
        private readonly SpamFilterDatabase _db;

        public SettingsRepository(SpamFilterDatabase db)
        {
            _db = db ?? throw new ArgumentNullException(nameof(db));
        }

        public FilterSettings Load()
        {
            var values = ReadAll();
            var s = FilterSettings.CreateDefault();
            s.AutoFilteringEnabled = Bool(values, "AutoFilteringEnabled", s.AutoFilteringEnabled);
            s.AuditOnly = Bool(values, "AuditOnly", s.AuditOnly);
            s.SuspiciousThreshold = Double(values, "SuspiciousThreshold", s.SuspiciousThreshold);
            s.SpamThreshold = Double(values, "SpamThreshold", s.SpamThreshold);
            s.FlagSuspicious = Bool(values, "FlagSuspicious", s.FlagSuspicious);
            s.MinTrainingPerClass = Int(values, "MinTrainingPerClass", s.MinTrainingPerClass);
            s.TrustedAuthServIds = List(values, "TrustedAuthServIds");
            s.CustomSpamPhrases = List(values, "CustomSpamPhrases");
            s.MaxProcessingAttempts = Int(values, "MaxProcessingAttempts", s.MaxProcessingAttempts);
            s.ReconciliationIntervalMinutes = Int(values, "ReconciliationIntervalMinutes", s.ReconciliationIntervalMinutes);
            s.ReconciliationLookbackHours = Int(values, "ReconciliationLookbackHours", s.ReconciliationLookbackHours);
            s.ReconciliationBatchSize = Int(values, "ReconciliationBatchSize", s.ReconciliationBatchSize);
            s.ExcludeSuspiciousFromLegitimateTraining = Bool(values, "ExcludeSuspiciousFromLegitimateTraining", s.ExcludeSuspiciousFromLegitimateTraining);
            s.DisabledStores = List(values, "DisabledStores");
            if (values.TryGetValue("DiagnosticLevel", out var level) && Enum.TryParse<DiagnosticLevel>(level, true, out var parsed)) s.DiagnosticLevel = parsed;
            foreach (var kv in values.Where(kv => kv.Key.StartsWith(QuarantinePrefix, StringComparison.Ordinal)))
            {
                s.SetQuarantineFolder(kv.Key.Substring(QuarantinePrefix.Length), kv.Value);
            }
            s.Normalize();
            return s;
        }

        public void Save(FilterSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            var s = settings.Clone();
            s.Normalize();
            var values = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["AutoFilteringEnabled"] = B(s.AutoFilteringEnabled),
                ["AuditOnly"] = B(s.AuditOnly),
                ["SuspiciousThreshold"] = D(s.SuspiciousThreshold),
                ["SpamThreshold"] = D(s.SpamThreshold),
                ["FlagSuspicious"] = B(s.FlagSuspicious),
                ["MinTrainingPerClass"] = I(s.MinTrainingPerClass),
                ["TrustedAuthServIds"] = string.Join("\n", s.TrustedAuthServIds),
                ["CustomSpamPhrases"] = string.Join("\n", s.CustomSpamPhrases),
                ["MaxProcessingAttempts"] = I(s.MaxProcessingAttempts),
                ["ReconciliationIntervalMinutes"] = I(s.ReconciliationIntervalMinutes),
                ["ReconciliationLookbackHours"] = I(s.ReconciliationLookbackHours),
                ["ReconciliationBatchSize"] = I(s.ReconciliationBatchSize),
                ["ExcludeSuspiciousFromLegitimateTraining"] = B(s.ExcludeSuspiciousFromLegitimateTraining),
                ["DiagnosticLevel"] = s.DiagnosticLevel.ToString(),
                ["DisabledStores"] = string.Join("\n", s.DisabledStores),
            };
            foreach (var kv in s.QuarantineFolders) values[QuarantinePrefix + kv.Key] = kv.Value;

            using (var connection = _db.OpenConnection())
            using (var tx = connection.BeginTransaction())
            {
                using (var delete = Sql.Command(connection, "DELETE FROM settings WHERE key LIKE 'QuarantineFolder:%'", tx))
                {
                    delete.ExecuteNonQuery();
                }
                using (var upsert = Sql.Command(connection, "INSERT INTO settings (key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value", tx))
                {
                    var k = upsert.Parameters.Add("$k", Microsoft.Data.Sqlite.SqliteType.Text);
                    var v = upsert.Parameters.Add("$v", Microsoft.Data.Sqlite.SqliteType.Text);
                    foreach (var kv in values)
                    {
                        k.Value = kv.Key;
                        v.Value = kv.Value ?? string.Empty;
                        upsert.ExecuteNonQuery();
                    }
                }
                tx.Commit();
            }
        }

        private Dictionary<string, string> ReadAll()
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            using (var connection = _db.OpenConnection())
            using (var cmd = Sql.Command(connection, "SELECT key, value FROM settings"))
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read()) values[reader.GetString(0)] = reader.GetString(1);
            }
            return values;
        }

        private static string B(bool v) => v ? "true" : "false";

        private static string D(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        private static string I(int v) => v.ToString(CultureInfo.InvariantCulture);

        private static bool Bool(Dictionary<string, string> values, string key, bool fallback) =>
            values.TryGetValue(key, out var v) && bool.TryParse(v, out var b) ? b : fallback;

        private static double Double(Dictionary<string, string> values, string key, double fallback) =>
            values.TryGetValue(key, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : fallback;

        private static int Int(Dictionary<string, string> values, string key, int fallback) =>
            values.TryGetValue(key, out var v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : fallback;

        private static List<string> List(Dictionary<string, string> values, string key) =>
            values.TryGetValue(key, out var v) ? v.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToList() : new List<string>();
    }
}
