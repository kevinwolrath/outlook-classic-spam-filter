using System;
using System.Collections.Generic;
using System.Linq;
using SpamFilter.Core.Classification;

namespace SpamFilter.Storage
{
    public sealed class SenderListEntry
    {
        public SenderListEntry(string entry, ListKind kind, DateTimeOffset addedAt)
        {
            Entry = entry;
            Kind = kind;
            AddedAt = addedAt;
        }

        public string Entry { get; }

        public ListKind Kind { get; }

        public DateTimeOffset AddedAt { get; }

        public override string ToString() => Entry;
    }

    public sealed class SenderListRepository
    {
        private readonly SpamFilterDatabase _db;

        public SenderListRepository(SpamFilterDatabase db)
        {
            _db = db ?? throw new ArgumentNullException(nameof(db));
        }

        public event EventHandler Changed;

        /// <summary>Adds an address or domain. Returns false if it was already present.</summary>
        public bool Add(string entry, ListKind kind)
        {
            if (!SenderLists.IsValidEntry(entry)) throw new ArgumentException("Enter an e-mail address (name@example.com) or a domain (example.com).", nameof(entry));
            var normalized = SenderLists.NormalizeEntry(entry);
            int rows;
            using (var connection = _db.OpenConnection())
            using (var cmd = Sql.Command(connection, "INSERT OR IGNORE INTO sender_lists (entry, kind, added_at) VALUES ($e, $k, $t)"))
            {
                cmd.Parameters.AddWithValue("$e", normalized);
                cmd.Parameters.AddWithValue("$k", (int)kind);
                cmd.Parameters.AddWithValue("$t", Sql.Time(DateTimeOffset.UtcNow));
                rows = cmd.ExecuteNonQuery();
            }
            if (rows > 0) Changed?.Invoke(this, EventArgs.Empty);
            return rows > 0;
        }

        public bool Remove(string entry, ListKind kind)
        {
            int rows;
            using (var connection = _db.OpenConnection())
            using (var cmd = Sql.Command(connection, "DELETE FROM sender_lists WHERE entry = $e AND kind = $k"))
            {
                cmd.Parameters.AddWithValue("$e", SenderLists.NormalizeEntry(entry));
                cmd.Parameters.AddWithValue("$k", (int)kind);
                rows = cmd.ExecuteNonQuery();
            }
            if (rows > 0) Changed?.Invoke(this, EventArgs.Empty);
            return rows > 0;
        }

        public IReadOnlyList<SenderListEntry> GetAll(ListKind kind)
        {
            var list = new List<SenderListEntry>();
            using (var connection = _db.OpenConnection())
            using (var cmd = Sql.Command(connection, "SELECT entry, added_at FROM sender_lists WHERE kind = $k ORDER BY entry"))
            {
                cmd.Parameters.AddWithValue("$k", (int)kind);
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        list.Add(new SenderListEntry(reader.GetString(0), kind, Sql.ReadTime(reader, 1) ?? DateTimeOffset.MinValue));
                    }
                }
            }
            return list;
        }

        public SenderLists ToSenderLists() =>
            new SenderLists(GetAll(ListKind.Allow).Select(e => e.Entry), GetAll(ListKind.Block).Select(e => e.Entry));
    }
}
