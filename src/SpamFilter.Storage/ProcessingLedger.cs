using System;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Processing;
using SpamFilter.Core.Training;

namespace SpamFilter.Storage
{
    public sealed class ProcessingLedger : IProcessingLedger
    {
        private readonly SpamFilterDatabase _db;

        public ProcessingLedger(SpamFilterDatabase db)
        {
            _db = db ?? throw new ArgumentNullException(nameof(db));
        }

        public LedgerEntry Get(string messageKey)
        {
            using (var connection = _db.OpenConnection())
            using (var cmd = Sql.Command(connection, "SELECT state, verdict, score, action, attempts, last_error, updated_at FROM processed_messages WHERE message_key = $k"))
            {
                cmd.Parameters.AddWithValue("$k", messageKey);
                using (var reader = cmd.ExecuteReader())
                {
                    if (!reader.Read()) return null;
                    return new LedgerEntry
                    {
                        MessageKey = messageKey,
                        State = (ProcessingState)reader.GetInt32(0),
                        Verdict = reader.IsDBNull(1) ? (Verdict?)null : (Verdict)reader.GetInt32(1),
                        Score = reader.IsDBNull(2) ? (double?)null : reader.GetDouble(2),
                        Action = reader.IsDBNull(3) ? ProcessingAction.None : (ProcessingAction)reader.GetInt32(3),
                        Attempts = reader.GetInt32(4),
                        LastError = Sql.ReadString(reader, 5),
                        UpdatedAt = Sql.ReadTime(reader, 6) ?? DateTimeOffset.MinValue,
                    };
                }
            }
        }

        public void RecordCompleted(string messageKey, Verdict verdict, double score, ProcessingAction action, string note)
        {
            using (var connection = _db.OpenConnection())
            using (var cmd = Sql.Command(connection,
                "INSERT INTO processed_messages (message_key, state, verdict, score, action, attempts, last_error, updated_at) VALUES ($k, 0, $v, $s, $a, 1, $n, $t) " +
                "ON CONFLICT(message_key) DO UPDATE SET state = CASE WHEN state = 2 THEN 2 ELSE 0 END, verdict = excluded.verdict, score = excluded.score, action = excluded.action, attempts = attempts + 1, last_error = excluded.last_error, updated_at = excluded.updated_at"))
            {
                cmd.Parameters.AddWithValue("$k", messageKey);
                cmd.Parameters.AddWithValue("$v", (int)verdict);
                cmd.Parameters.AddWithValue("$s", score);
                cmd.Parameters.AddWithValue("$a", (int)action);
                cmd.Parameters.AddWithValue("$n", Sql.Value(note));
                cmd.Parameters.AddWithValue("$t", Sql.Time(DateTimeOffset.UtcNow));
                cmd.ExecuteNonQuery();
            }
        }

        public int RecordFailure(string messageKey, Verdict? verdict, double? score, string error)
        {
            using (var connection = _db.OpenConnection())
            {
                using (var cmd = Sql.Command(connection,
                    "INSERT INTO processed_messages (message_key, state, verdict, score, action, attempts, last_error, updated_at) VALUES ($k, 1, $v, $s, 0, 1, $e, $t) " +
                    "ON CONFLICT(message_key) DO UPDATE SET state = CASE WHEN state = 2 THEN 2 ELSE 1 END, verdict = coalesce(excluded.verdict, verdict), score = coalesce(excluded.score, score), attempts = attempts + 1, last_error = excluded.last_error, updated_at = excluded.updated_at"))
                {
                    cmd.Parameters.AddWithValue("$k", messageKey);
                    cmd.Parameters.AddWithValue("$v", verdict.HasValue ? (object)(int)verdict.Value : DBNull.Value);
                    cmd.Parameters.AddWithValue("$s", score.HasValue ? (object)score.Value : DBNull.Value);
                    cmd.Parameters.AddWithValue("$e", Sql.Value(error));
                    cmd.Parameters.AddWithValue("$t", Sql.Time(DateTimeOffset.UtcNow));
                    cmd.ExecuteNonQuery();
                }
                using (var read = Sql.Command(connection, "SELECT attempts FROM processed_messages WHERE message_key = $k"))
                {
                    read.Parameters.AddWithValue("$k", messageKey);
                    return Convert.ToInt32(read.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
                }
            }
        }

        public void SetUserOverride(string messageKey, TrainingLabel label)
        {
            using (var connection = _db.OpenConnection())
            using (var cmd = Sql.Command(connection,
                "INSERT INTO processed_messages (message_key, state, verdict, score, action, attempts, last_error, updated_at, override_label) VALUES ($k, 2, NULL, NULL, 0, 0, NULL, $t, $l) " +
                "ON CONFLICT(message_key) DO UPDATE SET state = 2, override_label = excluded.override_label, updated_at = excluded.updated_at"))
            {
                cmd.Parameters.AddWithValue("$k", messageKey);
                cmd.Parameters.AddWithValue("$t", Sql.Time(DateTimeOffset.UtcNow));
                cmd.Parameters.AddWithValue("$l", (int)label);
                cmd.ExecuteNonQuery();
            }
        }

        public int CountEntries()
        {
            using (var connection = _db.OpenConnection())
            using (var cmd = Sql.Command(connection, "SELECT count(*) FROM processed_messages"))
            {
                return Convert.ToInt32(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        /// <summary>Removes completed entries older than the cut-off (user overrides are kept).</summary>
        public int PurgeCompletedBefore(DateTimeOffset cutoff)
        {
            using (var connection = _db.OpenConnection())
            using (var cmd = Sql.Command(connection, "DELETE FROM processed_messages WHERE state = 0 AND updated_at < $c"))
            {
                cmd.Parameters.AddWithValue("$c", Sql.Time(cutoff));
                return cmd.ExecuteNonQuery();
            }
        }
    }
}
