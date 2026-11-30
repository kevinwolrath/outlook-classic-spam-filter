using System;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace SpamFilter.Storage
{
    internal static class Sql
    {
        public static string Time(DateTimeOffset value) => value.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);

        public static object TimeOrNull(DateTimeOffset? value) => value.HasValue ? (object)Time(value.Value) : DBNull.Value;

        public static DateTimeOffset? ReadTime(SqliteDataReader reader, int ordinal)
        {
            if (reader.IsDBNull(ordinal)) return null;
            return DateTimeOffset.TryParse(reader.GetString(ordinal), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var v) ? v : (DateTimeOffset?)null;
        }

        public static string ReadString(SqliteDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

        public static SqliteCommand Command(SqliteConnection connection, string sql, SqliteTransaction tx = null)
        {
            var cmd = connection.CreateCommand();
            cmd.CommandText = sql;
            cmd.Transaction = tx;
            return cmd;
        }

        public static object Value(object value) => value ?? DBNull.Value;
    }
}
