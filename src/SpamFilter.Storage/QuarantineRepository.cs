using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Processing;

namespace SpamFilter.Storage
{
    /// <summary>Quarantine index. Stores sender, subject and reasons for display; never message bodies.</summary>
    public sealed class QuarantineRepository : IQuarantineLog
    {
        private const string Columns = "id, message_key, store_id, account_name, entry_id, original_folder_id, original_folder_path, quarantine_folder_id, sender, subject, received_at, score, reasons, quarantined_at, restored_at";
        private readonly SpamFilterDatabase _db;

        public QuarantineRepository(SpamFilterDatabase db)
        {
            _db = db ?? throw new ArgumentNullException(nameof(db));
        }

        public event EventHandler Changed;

        public long Add(QuarantineRecord record)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));
            long id;
            using (var connection = _db.OpenConnection())
            using (var cmd = Sql.Command(connection,
                "INSERT INTO quarantine (message_key, store_id, account_name, entry_id, original_folder_id, original_folder_path, quarantine_folder_id, sender, subject, received_at, score, reasons, quarantined_at, restored_at) " +
                "VALUES ($mk, $st, $an, $en, $of, $op, $qf, $se, $su, $ra, $sc, $re, $qa, NULL); SELECT last_insert_rowid();"))
            {
                cmd.Parameters.AddWithValue("$mk", record.MessageKey);
                cmd.Parameters.AddWithValue("$st", record.StoreId ?? string.Empty);
                cmd.Parameters.AddWithValue("$an", Sql.Value(record.AccountName));
                cmd.Parameters.AddWithValue("$en", record.EntryId ?? string.Empty);
                cmd.Parameters.AddWithValue("$of", record.OriginalFolderId ?? string.Empty);
                cmd.Parameters.AddWithValue("$op", Sql.Value(record.OriginalFolderPath));
                cmd.Parameters.AddWithValue("$qf", Sql.Value(record.QuarantineFolderId));
                cmd.Parameters.AddWithValue("$se", Sql.Value(record.Sender));
                cmd.Parameters.AddWithValue("$su", Sql.Value(record.Subject));
                cmd.Parameters.AddWithValue("$ra", Sql.TimeOrNull(record.ReceivedAt));
                cmd.Parameters.AddWithValue("$sc", record.Score);
                cmd.Parameters.AddWithValue("$re", SerializeReasons(record.Reasons));
                cmd.Parameters.AddWithValue("$qa", Sql.Time(record.QuarantinedAt == default ? DateTimeOffset.UtcNow : record.QuarantinedAt));
                id = (long)cmd.ExecuteScalar();
            }
            record.Id = id;
            Changed?.Invoke(this, EventArgs.Empty);
            return id;
        }

        public QuarantineRecord Get(long id)
        {
            using (var connection = _db.OpenConnection())
            using (var cmd = Sql.Command(connection, "SELECT " + Columns + " FROM quarantine WHERE id = $id"))
            {
                cmd.Parameters.AddWithValue("$id", id);
                using (var reader = cmd.ExecuteReader())
                {
                    return reader.Read() ? Read(reader) : null;
                }
            }
        }

        public IReadOnlyList<QuarantineRecord> List(bool includeRestored = false)
        {
            var list = new List<QuarantineRecord>();
            using (var connection = _db.OpenConnection())
            using (var cmd = Sql.Command(connection, "SELECT " + Columns + " FROM quarantine" + (includeRestored ? string.Empty : " WHERE restored_at IS NULL") + " ORDER BY quarantined_at DESC, id DESC"))
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read()) list.Add(Read(reader));
            }
            return list;
        }

        public void MarkRestored(long id, DateTimeOffset restoredAt, string restoredEntryId)
        {
            using (var connection = _db.OpenConnection())
            using (var cmd = Sql.Command(connection, "UPDATE quarantine SET restored_at = $t, entry_id = coalesce($e, entry_id) WHERE id = $id"))
            {
                cmd.Parameters.AddWithValue("$t", Sql.Time(restoredAt));
                cmd.Parameters.AddWithValue("$e", Sql.Value(restoredEntryId));
                cmd.Parameters.AddWithValue("$id", id);
                cmd.ExecuteNonQuery();
            }
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void UpdateOriginalFolder(long id, string folderId)
        {
            using (var connection = _db.OpenConnection())
            using (var cmd = Sql.Command(connection, "UPDATE quarantine SET original_folder_id = $f WHERE id = $id"))
            {
                cmd.Parameters.AddWithValue("$f", folderId ?? string.Empty);
                cmd.Parameters.AddWithValue("$id", id);
                cmd.ExecuteNonQuery();
            }
        }

        /// <summary>Updates the stored location when Outlook re-synchronises the quarantined item under a new EntryID.</summary>
        public void UpdateEntryId(long id, string entryId)
        {
            using (var connection = _db.OpenConnection())
            using (var cmd = Sql.Command(connection, "UPDATE quarantine SET entry_id = $e WHERE id = $id"))
            {
                cmd.Parameters.AddWithValue("$e", entryId ?? string.Empty);
                cmd.Parameters.AddWithValue("$id", id);
                cmd.ExecuteNonQuery();
            }
        }

        /// <summary>Removes the index entry only (the message itself is never deleted).</summary>
        public void Forget(long id)
        {
            using (var connection = _db.OpenConnection())
            using (var cmd = Sql.Command(connection, "DELETE FROM quarantine WHERE id = $id"))
            {
                cmd.Parameters.AddWithValue("$id", id);
                cmd.ExecuteNonQuery();
            }
            Changed?.Invoke(this, EventArgs.Empty);
        }

        private static QuarantineRecord Read(Microsoft.Data.Sqlite.SqliteDataReader r) => new QuarantineRecord
        {
            Id = r.GetInt64(0),
            MessageKey = r.GetString(1),
            StoreId = r.GetString(2),
            AccountName = Sql.ReadString(r, 3),
            EntryId = r.GetString(4),
            OriginalFolderId = r.GetString(5),
            OriginalFolderPath = Sql.ReadString(r, 6),
            QuarantineFolderId = Sql.ReadString(r, 7),
            Sender = Sql.ReadString(r, 8),
            Subject = Sql.ReadString(r, 9),
            ReceivedAt = Sql.ReadTime(r, 10),
            Score = r.GetDouble(11),
            Reasons = DeserializeReasons(r.GetString(12)),
            QuarantinedAt = Sql.ReadTime(r, 13) ?? DateTimeOffset.MinValue,
            RestoredAt = Sql.ReadTime(r, 14),
        };

        internal static string SerializeReasons(IEnumerable<ClassificationReason> reasons) =>
            string.Join("\n", (reasons ?? Enumerable.Empty<ClassificationReason>()).Select(r =>
                r.Code + "\t" + r.Points.ToString("R", CultureInfo.InvariantCulture) + "\t" + (r.Description ?? string.Empty).Replace('\n', ' ').Replace('\t', ' ')));

        internal static IReadOnlyList<ClassificationReason> DeserializeReasons(string value)
        {
            var list = new List<ClassificationReason>();
            if (string.IsNullOrWhiteSpace(value)) return list;
            foreach (var line in value.Split('\n'))
            {
                var parts = line.Split('\t');
                if (parts[0].Trim().Length == 0) continue;
                var points = parts.Length > 1 && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var p) ? p : 0;
                var description = parts.Length > 2 ? parts[2] : parts[0].Trim();
                list.Add(new ClassificationReason(parts[0].Trim(), description, points));
            }
            return list;
        }
    }
}
