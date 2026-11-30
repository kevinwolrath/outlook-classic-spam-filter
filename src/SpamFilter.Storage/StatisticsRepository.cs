using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Processing;
using SpamFilter.Core.Training;

namespace SpamFilter.Storage
{
    public sealed class VolumePoint
    {
        public VolumePoint(DateTime periodStart, int spam, int suspicious, int legitimate)
        {
            PeriodStart = periodStart;
            Spam = spam;
            Suspicious = suspicious;
            Legitimate = legitimate;
        }

        public DateTime PeriodStart { get; }

        public int Spam { get; }

        public int Suspicious { get; }

        public int Legitimate { get; }
    }

    public sealed class IndicatorCount
    {
        public IndicatorCount(string code, int count)
        {
            Code = code;
            Count = count;
        }

        public string Code { get; }

        public int Count { get; }
    }

    public sealed class StatisticsSummary
    {
        public int TotalProcessed { get; set; }

        public int SpamDetected { get; set; }

        public int SuspiciousDetected { get; set; }

        public int LegitimateDetected { get; set; }

        public int Quarantined { get; set; }

        public int FalsePositivesCorrected { get; set; }

        public int FalseNegativesCorrected { get; set; }

        public int SpamTrainingSamples { get; set; }

        public int LegitimateTrainingSamples { get; set; }

        public double AverageClassificationMilliseconds { get; set; }

        public List<VolumePoint> Daily { get; set; } = new List<VolumePoint>();

        public List<VolumePoint> Weekly { get; set; } = new List<VolumePoint>();

        public List<IndicatorCount> TopIndicators { get; set; } = new List<IndicatorCount>();
    }

    /// <summary>Decision log for the statistics dashboard. Stores verdicts, timings and reason codes only.</summary>
    public sealed class StatisticsRepository : IStatisticsSink
    {
        private readonly SpamFilterDatabase _db;

        public StatisticsRepository(SpamFilterDatabase db)
        {
            _db = db ?? throw new ArgumentNullException(nameof(db));
        }

        public void RecordClassification(ClassificationLogEntry entry)
        {
            using (var connection = _db.OpenConnection())
            using (var cmd = Sql.Command(connection, "INSERT INTO classification_log (logged_at, verdict, score, elapsed_ms, action, reason_codes, audit_only) VALUES ($t, $v, $s, $e, $a, $r, $au)"))
            {
                cmd.Parameters.AddWithValue("$t", Sql.Time(entry.LoggedAt == default ? DateTimeOffset.UtcNow : entry.LoggedAt));
                cmd.Parameters.AddWithValue("$v", (int)entry.Verdict);
                cmd.Parameters.AddWithValue("$s", entry.Score);
                cmd.Parameters.AddWithValue("$e", entry.ElapsedMilliseconds);
                cmd.Parameters.AddWithValue("$a", (int)entry.Action);
                cmd.Parameters.AddWithValue("$r", string.Join(",", entry.ReasonCodes ?? Array.Empty<string>()));
                cmd.Parameters.AddWithValue("$au", entry.AuditOnly ? 1 : 0);
                cmd.ExecuteNonQuery();
            }
        }

        public void RecordCorrection(string messageKey, Verdict? previousVerdict, TrainingLabel toLabel)
        {
            using (var connection = _db.OpenConnection())
            using (var cmd = Sql.Command(connection, "INSERT INTO corrections (corrected_at, message_key, from_verdict, to_label) VALUES ($t, $k, $f, $l)"))
            {
                cmd.Parameters.AddWithValue("$t", Sql.Time(DateTimeOffset.UtcNow));
                cmd.Parameters.AddWithValue("$k", messageKey ?? string.Empty);
                cmd.Parameters.AddWithValue("$f", previousVerdict.HasValue ? (object)(int)previousVerdict.Value : DBNull.Value);
                cmd.Parameters.AddWithValue("$l", (int)toLabel);
                cmd.ExecuteNonQuery();
            }
        }

        public StatisticsSummary GetSummary(DateTimeOffset now)
        {
            var summary = new StatisticsSummary();
            using (var connection = _db.OpenConnection())
            {
                using (var cmd = Sql.Command(connection, "SELECT verdict, count(*), avg(elapsed_ms), sum(CASE WHEN action = 2 THEN 1 ELSE 0 END) FROM classification_log GROUP BY verdict"))
                using (var reader = cmd.ExecuteReader())
                {
                    double weighted = 0;
                    while (reader.Read())
                    {
                        var count = reader.GetInt32(1);
                        summary.TotalProcessed += count;
                        weighted += reader.GetDouble(2) * count;
                        summary.Quarantined += reader.GetInt32(3);
                        switch ((Verdict)reader.GetInt32(0))
                        {
                            case Verdict.Spam:
                                summary.SpamDetected += count;
                                break;
                            case Verdict.Suspicious:
                                summary.SuspiciousDetected += count;
                                break;
                            default:
                                summary.LegitimateDetected += count;
                                break;
                        }
                    }
                    summary.AverageClassificationMilliseconds = summary.TotalProcessed > 0 ? Math.Round(weighted / summary.TotalProcessed, 2) : 0;
                }
                using (var cmd = Sql.Command(connection, "SELECT sum(CASE WHEN to_label = 0 THEN 1 ELSE 0 END), sum(CASE WHEN to_label = 1 THEN 1 ELSE 0 END) FROM corrections"))
                using (var reader = cmd.ExecuteReader())
                {
                    if (reader.Read())
                    {
                        summary.FalsePositivesCorrected = reader.IsDBNull(0) ? 0 : reader.GetInt32(0);
                        summary.FalseNegativesCorrected = reader.IsDBNull(1) ? 0 : reader.GetInt32(1);
                    }
                }
                using (var cmd = Sql.Command(connection, "SELECT spam_messages, ham_messages FROM corpus WHERE id = 1"))
                using (var reader = cmd.ExecuteReader())
                {
                    if (reader.Read())
                    {
                        summary.SpamTrainingSamples = reader.GetInt32(0);
                        summary.LegitimateTrainingSamples = reader.GetInt32(1);
                    }
                }

                var today = now.UtcDateTime.Date;
                var dailyStart = today.AddDays(-13);
                var weekStart = StartOfWeek(today).AddDays(-7 * 7);
                var daily = Enumerable.Range(0, 14).ToDictionary(i => dailyStart.AddDays(i), _ => new int[3]);
                var weekly = Enumerable.Range(0, 8).ToDictionary(i => weekStart.AddDays(7 * i), _ => new int[3]);
                var indicators = new Dictionary<string, int>(StringComparer.Ordinal);
                var since = new DateTimeOffset(today.AddDays(-90), TimeSpan.Zero);
                using (var cmd = Sql.Command(connection, "SELECT logged_at, verdict, reason_codes FROM classification_log WHERE logged_at >= $since"))
                {
                    cmd.Parameters.AddWithValue("$since", Sql.Time(since));
                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            if (!DateTimeOffset.TryParse(reader.GetString(0), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at)) continue;
                            var day = at.UtcDateTime.Date;
                            var verdict = reader.GetInt32(1);
                            var bucket = verdict == (int)Verdict.Spam ? 0 : verdict == (int)Verdict.Suspicious ? 1 : 2;
                            if (daily.TryGetValue(day, out var d)) d[bucket]++;
                            if (weekly.TryGetValue(StartOfWeek(day), out var w)) w[bucket]++;
                            if (verdict == (int)Verdict.Legitimate || (now - at).TotalDays > 90) continue;
                            foreach (var code in reader.GetString(2).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                            {
                                indicators.TryGetValue(code, out var n);
                                indicators[code] = n + 1;
                            }
                        }
                    }
                }
                summary.Daily = daily.OrderBy(kv => kv.Key).Select(kv => new VolumePoint(kv.Key, kv.Value[0], kv.Value[1], kv.Value[2])).ToList();
                summary.Weekly = weekly.OrderBy(kv => kv.Key).Select(kv => new VolumePoint(kv.Key, kv.Value[0], kv.Value[1], kv.Value[2])).ToList();
                summary.TopIndicators = indicators.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Take(10).Select(kv => new IndicatorCount(kv.Key, kv.Value)).ToList();
            }
            return summary;
        }

        private static DateTime StartOfWeek(DateTime day)
        {
            var offset = ((int)day.DayOfWeek + 6) % 7;
            return day.AddDays(-offset).Date;
        }

        public int PurgeOlderThan(DateTimeOffset cutoff)
        {
            using (var connection = _db.OpenConnection())
            using (var cmd = Sql.Command(connection, "DELETE FROM classification_log WHERE logged_at < $c"))
            {
                cmd.Parameters.AddWithValue("$c", Sql.Time(cutoff));
                return cmd.ExecuteNonQuery();
            }
        }
    }
}
