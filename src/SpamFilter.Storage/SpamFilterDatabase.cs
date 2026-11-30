using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;

namespace SpamFilter.Storage
{
    /// <summary>
    /// The add-in's SQLite database. Opening it applies pending schema migrations in a transaction, so upgrading the
    /// add-in keeps existing settings and training data (REQ-22). Each operation uses its own pooled connection, which
    /// makes the repositories safe to use from Outlook's thread and the background worker at the same time.
    /// </summary>
    public sealed class SpamFilterDatabase : IDisposable
    {
        public const int CurrentSchemaVersion = 2;

        private readonly string _connectionString;
        private bool _disposed;

        private SpamFilterDatabase(string path)
        {
            Path = path;
            _connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Cache = SqliteCacheMode.Private,
                Pooling = true,
            }.ToString();
        }

        public string Path { get; }

        public int SchemaVersion { get; private set; }

        public static SpamFilterDatabase Open(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A database path is required.", nameof(path));
            NativeSqliteLoader.EnsureLoaded();
            var directory = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            var db = new SpamFilterDatabase(path);
            db.Initialize();
            return db;
        }

        internal SqliteConnection OpenConnection()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(SpamFilterDatabase));
            var connection = new SqliteConnection(_connectionString);
            connection.Open();
            using (var pragma = connection.CreateCommand())
            {
                pragma.CommandText = "PRAGMA busy_timeout = 10000; PRAGMA foreign_keys = ON;";
                pragma.ExecuteNonQuery();
            }
            return connection;
        }

        private void Initialize()
        {
            using (var connection = OpenConnection())
            {
                using (var wal = connection.CreateCommand())
                {
                    wal.CommandText = "PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL;";
                    wal.ExecuteNonQuery();
                }
                var version = ReadVersion(connection);
                if (version > CurrentSchemaVersion)
                {
                    throw new InvalidOperationException($"The database was created by a newer version of the add-in (schema {version}). Install the newer version or restore a backup.");
                }
                foreach (var migration in Migrations.All)
                {
                    if (migration.Version <= version) continue;
                    using (var tx = connection.BeginTransaction())
                    {
                        foreach (var statement in migration.Statements)
                        {
                            using (var cmd = connection.CreateCommand())
                            {
                                cmd.Transaction = tx;
                                cmd.CommandText = statement;
                                cmd.ExecuteNonQuery();
                            }
                        }
                        using (var setVersion = connection.CreateCommand())
                        {
                            setVersion.Transaction = tx;
                            setVersion.CommandText = "PRAGMA user_version = " + migration.Version;
                            setVersion.ExecuteNonQuery();
                        }
                        tx.Commit();
                    }
                    version = migration.Version;
                }
                SchemaVersion = ReadVersion(connection);
            }
        }

        private static int ReadVersion(SqliteConnection connection)
        {
            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = "PRAGMA user_version";
                return Convert.ToInt32(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        /// <summary>Writes a consistent copy of the database (used before reset/import and for user backups).</summary>
        public void BackupTo(string destinationPath)
        {
            using (var source = OpenConnection())
            using (var destination = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = destinationPath, Pooling = false }.ToString()))
            {
                destination.Open();
                source.BackupDatabase(destination);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            using (var connection = new SqliteConnection(_connectionString))
            {
                SqliteConnection.ClearPool(connection);
            }
        }
    }

    internal sealed class Migration
    {
        public Migration(int version, params string[] statements)
        {
            Version = version;
            Statements = statements;
        }

        public int Version { get; }

        public IReadOnlyList<string> Statements { get; }
    }

    /// <summary>Ordered, append-only schema migrations. Never edit a released migration; add a new one.</summary>
    internal static class Migrations
    {
        public static readonly Migration[] All =
        {
            new Migration(1,
                "CREATE TABLE settings (key TEXT PRIMARY KEY, value TEXT NOT NULL)",
                "CREATE TABLE tokens (hash TEXT PRIMARY KEY, spam_count INTEGER NOT NULL DEFAULT 0, ham_count INTEGER NOT NULL DEFAULT 0)",
                "CREATE TABLE corpus (id INTEGER PRIMARY KEY CHECK (id = 1), spam_messages INTEGER NOT NULL, ham_messages INTEGER NOT NULL)",
                "INSERT INTO corpus (id, spam_messages, ham_messages) VALUES (1, 0, 0)",
                "CREATE TABLE trained_messages (message_key TEXT PRIMARY KEY, label INTEGER NOT NULL, token_hashes TEXT NOT NULL, trained_at TEXT NOT NULL, source TEXT NOT NULL)",
                "CREATE TABLE sender_lists (entry TEXT NOT NULL, kind INTEGER NOT NULL, added_at TEXT NOT NULL, PRIMARY KEY (entry, kind))",
                "CREATE TABLE processed_messages (message_key TEXT PRIMARY KEY, state INTEGER NOT NULL, verdict INTEGER, score REAL, action INTEGER, attempts INTEGER NOT NULL DEFAULT 0, last_error TEXT, updated_at TEXT NOT NULL)",
                "CREATE TABLE quarantine (id INTEGER PRIMARY KEY AUTOINCREMENT, message_key TEXT NOT NULL, store_id TEXT NOT NULL, account_name TEXT, entry_id TEXT NOT NULL, original_folder_id TEXT NOT NULL, original_folder_path TEXT, quarantine_folder_id TEXT, sender TEXT, subject TEXT, received_at TEXT, score REAL NOT NULL, reasons TEXT NOT NULL, quarantined_at TEXT NOT NULL, restored_at TEXT)",
                "CREATE TABLE classification_log (id INTEGER PRIMARY KEY AUTOINCREMENT, logged_at TEXT NOT NULL, verdict INTEGER NOT NULL, score REAL NOT NULL, elapsed_ms REAL NOT NULL, action INTEGER NOT NULL, reason_codes TEXT NOT NULL)"),
            new Migration(2,
                "ALTER TABLE classification_log ADD COLUMN audit_only INTEGER NOT NULL DEFAULT 0",
                "ALTER TABLE processed_messages ADD COLUMN override_label INTEGER",
                "CREATE TABLE corrections (id INTEGER PRIMARY KEY AUTOINCREMENT, corrected_at TEXT NOT NULL, message_key TEXT NOT NULL, from_verdict INTEGER, to_label INTEGER NOT NULL)",
                "CREATE INDEX IF NOT EXISTS ix_classification_log_logged_at ON classification_log (logged_at)",
                "CREATE INDEX IF NOT EXISTS ix_quarantine_message_key ON quarantine (message_key)",
                "CREATE INDEX IF NOT EXISTS ix_quarantine_restored ON quarantine (restored_at)",
                "CREATE INDEX IF NOT EXISTS ix_processed_updated ON processed_messages (updated_at)"),
        };
    }
}
