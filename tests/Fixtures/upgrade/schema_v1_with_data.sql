-- Frozen snapshot of a version 1.0 (schema version 1) SpamFilter database with user data.
-- Used by REQ-22 to prove that upgrading preserves settings and training data.
PRAGMA user_version = 1;
CREATE TABLE settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);
CREATE TABLE tokens (hash TEXT PRIMARY KEY, spam_count INTEGER NOT NULL DEFAULT 0, ham_count INTEGER NOT NULL DEFAULT 0);
CREATE TABLE corpus (id INTEGER PRIMARY KEY CHECK (id = 1), spam_messages INTEGER NOT NULL, ham_messages INTEGER NOT NULL);
CREATE TABLE trained_messages (message_key TEXT PRIMARY KEY, label INTEGER NOT NULL, token_hashes TEXT NOT NULL, trained_at TEXT NOT NULL, source TEXT NOT NULL);
CREATE TABLE sender_lists (entry TEXT NOT NULL, kind INTEGER NOT NULL, added_at TEXT NOT NULL, PRIMARY KEY (entry, kind));
CREATE TABLE processed_messages (message_key TEXT PRIMARY KEY, state INTEGER NOT NULL, verdict INTEGER, score REAL, action INTEGER, attempts INTEGER NOT NULL DEFAULT 0, last_error TEXT, updated_at TEXT NOT NULL);
CREATE TABLE quarantine (id INTEGER PRIMARY KEY AUTOINCREMENT, message_key TEXT NOT NULL, store_id TEXT NOT NULL, account_name TEXT, entry_id TEXT NOT NULL, original_folder_id TEXT NOT NULL, original_folder_path TEXT, quarantine_folder_id TEXT, sender TEXT, subject TEXT, received_at TEXT, score REAL NOT NULL, reasons TEXT NOT NULL, quarantined_at TEXT NOT NULL, restored_at TEXT);
CREATE TABLE classification_log (id INTEGER PRIMARY KEY AUTOINCREMENT, logged_at TEXT NOT NULL, verdict INTEGER NOT NULL, score REAL NOT NULL, elapsed_ms REAL NOT NULL, action INTEGER NOT NULL, reason_codes TEXT NOT NULL);

INSERT INTO settings VALUES ('AutoFilteringEnabled', 'true');
INSERT INTO settings VALUES ('AuditOnly', 'false');
INSERT INTO settings VALUES ('SuspiciousThreshold', '40');
INSERT INTO settings VALUES ('SpamThreshold', '90');
INSERT INTO settings VALUES ('QuarantineFolder:STORE-A', 'FOLDER-JUNK-A');

INSERT INTO corpus VALUES (1, 1, 1);
INSERT INTO tokens VALUES ('aaaaaaaaaaaaaaaa', 1, 0);
INSERT INTO tokens VALUES ('bbbbbbbbbbbbbbbb', 0, 1);
INSERT INTO tokens VALUES ('cccccccccccccccc', 1, 1);
INSERT INTO trained_messages VALUES ('legacy-spam-key', 1, 'aaaaaaaaaaaaaaaa cccccccccccccccc', '2026-10-01T10:00:00.0000000+00:00', 'manual');
INSERT INTO trained_messages VALUES ('legacy-ham-key', 0, 'bbbbbbbbbbbbbbbb cccccccccccccccc', '2026-10-01T10:05:00.0000000+00:00', 'manual');

INSERT INTO sender_lists VALUES ('boss@corp-mail.example', 0, '2026-10-01T09:00:00.0000000+00:00');
INSERT INTO sender_lists VALUES ('spam-domain.example', 1, '2026-10-01T09:01:00.0000000+00:00');

INSERT INTO processed_messages VALUES ('legacy-processed-key', 0, 2, 97.5, 2, 1, NULL, '2026-10-02T08:00:00.0000000+00:00');
INSERT INTO quarantine (message_key, store_id, account_name, entry_id, original_folder_id, original_folder_path, quarantine_folder_id, sender, subject, received_at, score, reasons, quarantined_at, restored_at)
VALUES ('legacy-processed-key', 'STORE-A', 'office@corp-mail.example', 'ENTRY-1', 'FOLDER-INBOX-A', '\\office@corp-mail.example\Inbox', 'FOLDER-JUNK-A', 'spammer@spam-domain.example', 'Legacy quarantined message', '2026-10-02T07:59:00.0000000+00:00', 97.5, 'SENDER_BLOCKLISTED', '2026-10-02T08:00:00.0000000+00:00', NULL);
INSERT INTO classification_log (logged_at, verdict, score, elapsed_ms, action, reason_codes) VALUES ('2026-10-02T08:00:00.0000000+00:00', 2, 97.5, 3.2, 2, 'SENDER_BLOCKLISTED');
