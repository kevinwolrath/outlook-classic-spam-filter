using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Data.Sqlite;
using SpamFilter.Core.Training;

namespace SpamFilter.Storage
{
    /// <summary>Persistent Bayesian training data (hashed tokens and per-message contributions).</summary>
    public sealed class SqliteTrainingStore : ITrainingStore
    {
        private const int BatchSize = 400;
        private readonly SpamFilterDatabase _db;

        public SqliteTrainingStore(SpamFilterDatabase db)
        {
            _db = db ?? throw new ArgumentNullException(nameof(db));
        }

        public CorpusCounts GetCorpusCounts()
        {
            using (var connection = _db.OpenConnection())
            using (var cmd = Sql.Command(connection, "SELECT spam_messages, ham_messages FROM corpus WHERE id = 1"))
            using (var reader = cmd.ExecuteReader())
            {
                return reader.Read() ? new CorpusCounts(reader.GetInt32(0), reader.GetInt32(1)) : new CorpusCounts(0, 0);
            }
        }

        public IReadOnlyDictionary<string, TokenCounts> GetTokenCounts(IEnumerable<string> tokenHashes)
        {
            var requested = tokenHashes.Distinct(StringComparer.Ordinal).ToList();
            var result = requested.ToDictionary(h => h, _ => new TokenCounts(0, 0), StringComparer.Ordinal);
            if (requested.Count == 0) return result;
            using (var connection = _db.OpenConnection())
            {
                for (var offset = 0; offset < requested.Count; offset += BatchSize)
                {
                    var batch = requested.Skip(offset).Take(BatchSize).ToList();
                    using (var cmd = connection.CreateCommand())
                    {
                        var names = new List<string>(batch.Count);
                        for (var i = 0; i < batch.Count; i++)
                        {
                            var name = "$h" + i;
                            names.Add(name);
                            cmd.Parameters.AddWithValue(name, batch[i]);
                        }
                        cmd.CommandText = "SELECT hash, spam_count, ham_count FROM tokens WHERE hash IN (" + string.Join(",", names) + ")";
                        using (var reader = cmd.ExecuteReader())
                        {
                            while (reader.Read()) result[reader.GetString(0)] = new TokenCounts(reader.GetInt32(1), reader.GetInt32(2));
                        }
                    }
                }
            }
            return result;
        }

        public TrainingRecord GetTrainingRecord(string messageKey)
        {
            using (var connection = _db.OpenConnection())
            using (var cmd = Sql.Command(connection, "SELECT label, token_hashes, trained_at, source FROM trained_messages WHERE message_key = $k"))
            {
                cmd.Parameters.AddWithValue("$k", messageKey);
                using (var reader = cmd.ExecuteReader())
                {
                    if (!reader.Read()) return null;
                    return new TrainingRecord(messageKey, (TrainingLabel)reader.GetInt32(0), SplitTokens(reader.GetString(1)),
                        Sql.ReadTime(reader, 2) ?? DateTimeOffset.MinValue, reader.GetString(3));
                }
            }
        }

        public IReadOnlyList<TrainingRecord> ListTrainingRecords()
        {
            var list = new List<TrainingRecord>();
            using (var connection = _db.OpenConnection())
            using (var cmd = Sql.Command(connection, "SELECT message_key, label, token_hashes, trained_at, source FROM trained_messages ORDER BY trained_at, message_key"))
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    list.Add(new TrainingRecord(reader.GetString(0), (TrainingLabel)reader.GetInt32(1), SplitTokens(reader.GetString(2)),
                        Sql.ReadTime(reader, 3) ?? DateTimeOffset.MinValue, reader.GetString(4)));
                }
            }
            return list;
        }

        public void ApplyTraining(TrainingRecord record, TrainingRecord replaced)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));
            using (var connection = _db.OpenConnection())
            using (var tx = connection.BeginTransaction())
            {
                if (replaced != null) Contribute(connection, tx, replaced, -1);
                Contribute(connection, tx, record, +1);
                using (var upsert = Sql.Command(connection,
                    "INSERT INTO trained_messages (message_key, label, token_hashes, trained_at, source) VALUES ($k, $l, $t, $at, $s) " +
                    "ON CONFLICT(message_key) DO UPDATE SET label = excluded.label, token_hashes = excluded.token_hashes, trained_at = excluded.trained_at, source = excluded.source", tx))
                {
                    upsert.Parameters.AddWithValue("$k", record.MessageKey);
                    upsert.Parameters.AddWithValue("$l", (int)record.Label);
                    upsert.Parameters.AddWithValue("$t", string.Join(" ", record.TokenHashes));
                    upsert.Parameters.AddWithValue("$at", Sql.Time(record.TrainedAt));
                    upsert.Parameters.AddWithValue("$s", record.Source);
                    upsert.ExecuteNonQuery();
                }
                tx.Commit();
            }
        }

        public void RemoveTraining(TrainingRecord record)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));
            using (var connection = _db.OpenConnection())
            using (var tx = connection.BeginTransaction())
            {
                int removed;
                using (var delete = Sql.Command(connection, "DELETE FROM trained_messages WHERE message_key = $k", tx))
                {
                    delete.Parameters.AddWithValue("$k", record.MessageKey);
                    removed = delete.ExecuteNonQuery();
                }
                if (removed > 0) Contribute(connection, tx, record, -1);
                tx.Commit();
            }
        }

        public void Reset()
        {
            using (var connection = _db.OpenConnection())
            using (var tx = connection.BeginTransaction())
            {
                foreach (var sql in new[] { "DELETE FROM tokens", "DELETE FROM trained_messages", "UPDATE corpus SET spam_messages = 0, ham_messages = 0 WHERE id = 1" })
                {
                    using (var cmd = Sql.Command(connection, sql, tx)) cmd.ExecuteNonQuery();
                }
                tx.Commit();
            }
        }

        private static void Contribute(SqliteConnection connection, SqliteTransaction tx, TrainingRecord record, int delta)
        {
            var spam = record.Label == TrainingLabel.Spam;
            using (var corpus = Sql.Command(connection, spam
                ? "UPDATE corpus SET spam_messages = max(0, spam_messages + $d) WHERE id = 1"
                : "UPDATE corpus SET ham_messages = max(0, ham_messages + $d) WHERE id = 1", tx))
            {
                corpus.Parameters.AddWithValue("$d", delta);
                corpus.ExecuteNonQuery();
            }
            var sql = delta > 0
                ? (spam
                    ? "INSERT INTO tokens (hash, spam_count, ham_count) VALUES ($h, 1, 0) ON CONFLICT(hash) DO UPDATE SET spam_count = spam_count + 1"
                    : "INSERT INTO tokens (hash, spam_count, ham_count) VALUES ($h, 0, 1) ON CONFLICT(hash) DO UPDATE SET ham_count = ham_count + 1")
                : (spam
                    ? "UPDATE tokens SET spam_count = max(0, spam_count - 1) WHERE hash = $h"
                    : "UPDATE tokens SET ham_count = max(0, ham_count - 1) WHERE hash = $h");
            using (var cmd = Sql.Command(connection, sql, tx))
            {
                var p = cmd.Parameters.Add("$h", SqliteType.Text);
                cmd.Prepare();
                foreach (var hash in record.TokenHashes)
                {
                    p.Value = hash;
                    cmd.ExecuteNonQuery();
                }
            }
            if (delta < 0)
            {
                using (var cleanup = Sql.Command(connection, "DELETE FROM tokens WHERE spam_count = 0 AND ham_count = 0", tx))
                {
                    cleanup.ExecuteNonQuery();
                }
            }
        }

        private static IReadOnlyList<string> SplitTokens(string value) =>
            string.IsNullOrEmpty(value) ? Array.Empty<string>() : value.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
    }
}
