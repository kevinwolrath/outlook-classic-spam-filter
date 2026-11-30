# Architecture

## Projects and dependencies

```
SpamFilter.Outlook (VSTO, net48) ──► SpamFilter.UI (WPF, net48) ──► SpamFilter.Storage (netstandard2.0) ──► SpamFilter.Core (netstandard2.0)
        │                                                                     │
        └──────────── Outlook Object Model (COM)                              └── Microsoft.Data.Sqlite (+ native e_sqlite3 x86/x64/arm64)
SpamFilter.Installer (WiX 5) packages the SpamFilter.Outlook output.
```

`SpamFilter.Core` has no package dependencies and no Outlook types. Everything that decides what happens to a message
(classification, training, deduplication, quarantine, restore, reconciliation) lives there and is tested without
Outlook. `SpamFilter.Outlook` only adapts Outlook to the Core interfaces (`IMailboxActions`, `IMailboxDispatcher`).

## Message lifecycle

```
 Outlook UI thread                                              Background worker
 ─────────────────                                              ─────────────────
 Items.ItemAdd (per IMAP inbox) ─┐
 Application.NewMailEx ──────────┼─► pending EntryID queue
 SyncObject.SyncEnd ──► deferred reconciliation scan ─┤
 Timer (every N min) ──► bounded reconciliation scan ─┘
          │  (timer drains 15 per 250 ms)
          ▼
 MessageExtractor: MailItem → immutable EmailMessage snapshot
 (headers, bodies as text, attachment name/type/size only)
          │
          ▼
 ProcessingPipeline.Enqueue ── dedupe (in-flight set + SQLite ledger) ──► queue ──► SpamClassifier.Classify
                                                                                     │ (rules + Bayes)
          ┌──────────────────────────────── post back via SynchronizationContext ◄──┘
          ▼
 Re-check ledger (user decision wins) → audit? record only : Suspicious → category / Spam → Move to same-account junk
 → ledger + quarantine index + statistics
```

* **No reliance on a single event.** ItemAdd is skipped by Outlook during bulk synchronisation (more than ~16 items), so
  NewMailEx, end-of-Send/Receive (`SyncEnd`, which also covers reconnecting after working offline) and a periodic
  bounded scan (`Table` query on `ReceivedTime`, Message-IDs read as columns) feed the same queue. The
  `ReconciliationPlanner` selects only messages that are unknown to the ledger, not in flight, and not exhausted by
  failures, `ReconciliationBatchSize` per pass.
* **Deduplication.** The key is a hash of the store id and the Internet Message-ID (content fingerprint if absent),
  so it survives IMAP moves and re-synchronisation that change Outlook's EntryID. Keys are checked against the in-flight
  set and the persistent ledger, so repeated events, scans and restarts never process a message twice (REQ-14).
* **Recursion.** Moves into junk do not touch monitored inboxes; restores move back into the inbox *after* the ledger
  records a user override, so the resulting ItemAdd is skipped (REQ-12).
* **Threading (REQ-11).** All COM calls happen on Outlook's UI thread. Event handlers only queue EntryIDs; extraction is
  done in small timer batches; classification and training run on a background worker; mailbox actions are posted back
  to the UI thread. Long user operations (bulk training, feedback training) are awaited, not blocking.
* **Failure safety (REQ-16).** A message is only ever *moved* with `MailItem.Move`, never copied or deleted. Any failure
  (classification, folder resolution, COM error, offline server error) leaves it where it is, increments the attempt
  counter and lets reconciliation retry up to `MaxProcessingAttempts`.
* **Account isolation (REQ-18).** The pipeline refuses targets in another store; the Outlook adapter re-checks
  `Folder.StoreID` before every move; restores refuse original folders that resolve into another account; the folder
  picker in Settings rejects folders from other accounts.
* **Shutdown.** `Application.Quit` (and VSTO Shutdown) stop timers, unhook events and stop the worker. Unprocessed
  messages are untouched and picked up by the next scan.

## Classification

`SpamClassifier` combines evidence in log-odds space and maps it to a 0–100 score:

```
logOdds = −3.0 (prior: unknown mail is presumed legitimate)
        + Σ rule points / 10
        + 1.2 × maturity × softcap(Bayesian log-odds)        maturity = min(1, min(spam, ham trained) / MinTrainingPerClass)
score   = 100 / (1 + e^(−logOdds))            Suspicious ≥ 50, Spam ≥ 85 (configurable)
```

Without training data only the rules contribute (initial protection). The Bayesian model uses Robinson/Fisher
chi-square combining of up to 150 discriminating tokens; its log-odds are computed directly from both chi-square tails
(each by its own convergent series) so additional training always remains visible in the score, and a logarithmic soft
cap limits the influence of extreme content scores without saturating.

Rules (each emits a human-readable reason with a stable code):

| Area | Codes |
|---|---|
| Authentication (SPF/DKIM/DMARC) | `AUTH_DMARC_FAIL` +25, `AUTH_SPF_FAIL` +12, `AUTH_DKIM_FAIL` +10, `AUTH_SPF_SOFTFAIL` +4, `AUTH_DMARC_PASS` −10, `AUTH_DKIM_PASS` −3, `AUTH_SPF_PASS` −2, `AUTH_UNKNOWN` 0, `AUTH_HEADER_IGNORED` 0 |
| Sender | `DISPLAY_NAME_BRAND_SPOOF` +25, `DISPLAY_NAME_EMAIL_MISMATCH` +20, `REPLY_TO_MISMATCH` +10, `REPLY_TO_FREEMAIL` +5, `MISSING_FROM` +10, `MISSING_MESSAGE_ID` +6 |
| Subject | `FAKE_REPLY_SUBJECT` +12, `SUBJECT_ALL_CAPS` +8, `SUBJECT_EXCESSIVE_PUNCTUATION` +6 |
| Phrases | `SPAM_PHRASE` (capped at 20), `PHISHING_PHRASE` (capped at 24), user phrases +5 each |
| URLs | `LINK_TEXT_MISMATCH` +20, `URL_IP_HOST` +15, `URL_USERINFO` +15, `URL_SCRIPT_SCHEME` +15, `URL_SHORTENER` +10, `URL_PUNYCODE` +10, `SUSPICIOUS_TLD` +5, `URL_NONSTANDARD_PORT` +5, `MANY_LINKS` +3 |
| HTML / obfuscation | `OBFUSCATION_MIXED_SCRIPT` +20, `OBFUSCATION_ZERO_WIDTH` +15, `HTML_HIDDEN_TEXT` +15, `OBFUSCATION_HTML_ENTITIES` +12, `HTML_FORM` +10, `HTML_IMAGE_ONLY` +8, `HTML_SCRIPT` +5, `HTML_TRACKING_PIXEL` +2 |
| Attachments (by name/type only) | `ATTACHMENT_EXECUTABLE` +40, `ATTACHMENT_MACRO` +20, `ATTACHMENT_DOUBLE_EXTENSION` +15, `ATTACHMENT_HTML` +10, `ATTACHMENT_ARCHIVE` +3 |
| Lists | `SENDER_BLOCKLISTED` (score 100, Spam), `SENDER_ALLOWLISTED` (Legitimate), `ALLOWLIST_IGNORED_AUTH_FAIL` |
| Learning | `BAYES_SPAM`, `BAYES_LEGITIMATE` |

**Authentication headers are not trusted blindly.** Only an `Authentication-Results` header located in the receiving
server's own header block (above the second `Received` header) is used, and only if its authserv-id is configured as
trusted in Settings or—when none is configured—belongs to the same domain as the host in the topmost `Received` header.
Copies inserted by senders or relays are ignored (and reported as `AUTH_HEADER_IGNORED`). Missing results are
`AUTH_UNKNOWN` and add no points. An allowlisted sender whose trusted DMARC result fails is not given the allowlist
bypass.

## Learning

* Every trained message stores its exact set of token hashes (`trained_messages`), so duplicate training is ignored and
  a correction or removal reverses precisely the original contribution, even across versions (REQ-19).
* Bulk training requires an explicit label. When a folder is trained as legitimate, messages that currently score
  Suspicious or Spam are left out and reported for review, so an inbox is never assumed to be clean (REQ-21).
* Training data can be exported (JSON with hashes only), imported (merge or replace) and reset; the database is backed
  up automatically before import or reset.

## Storage and upgrades

SQLite database `%LOCALAPPDATA%\SpamFilter\spamfilter.db` (WAL mode, one pooled connection per operation, safe across
the UI thread and the worker). Schema changes are append-only migrations tracked in `PRAGMA user_version`, each applied
in a transaction on start-up. A database from a newer version is refused rather than modified. A corrupt database is
moved aside (`spamfilter.db.corrupt-<time>`) and replaced so Outlook keeps working. The MSI never contains this folder,
so upgrades and uninstalls keep it (REQ-07, REQ-22).

| Table | Contents |
|---|---|
| `settings` | key/value settings, including per-account quarantine folder ids |
| `tokens`, `corpus`, `trained_messages` | hashed token counts, message counts, per-message contributions |
| `sender_lists` | allow/block entries (address or domain) |
| `processed_messages` | decision ledger: state, verdict, score, action, attempts, user override |
| `quarantine` | quarantined messages: account, original folder, sender, subject, received date, score, reasons |
| `classification_log`, `corrections` | statistics (verdicts, timings, reason codes, false-positive/negative corrections) |

## Security and privacy

* **Local only (REQ-10).** Core and Storage reference no networking, process, shell or dynamic-loading APIs; an
  automated IL scan enforces this, and a runtime network listener checks classification of URL-heavy content. The
  add-in has no update check, telemetry or web requests. The only network activity is Outlook's own IMAP synchronisation.
* **Never executes content (REQ-20).** HTML is scanned as text (no rendering, no scripts, no image downloads, no link
  resolution); attachments are described by name, MIME type and size only and are never saved or opened. The attachment
  model has no content field. Note: reading `Body`/`HTMLBody` of an IMAP message that Outlook has synchronised as
  headers-only makes *Outlook* download the message from the user's own IMAP server, as when the user opens it.
* **Data minimisation.** No message bodies are stored. Training data contains one-way token hashes. The quarantine
  index keeps sender, subject and reasons for display. The ledger stores hashed message keys only.
* **Logs** contain event names, timings, reason codes and redacted identifiers; anything resembling an address is
  stripped before writing. Level is configurable (Off/Error/Info/Debug), retention 14 days.
* **No security bypass.** Trust is granted per user, for this add-in only, through the documented VSTO inclusion list
  bound to the manifest signing key. Office macro/add-in policies, Trust Center settings and antivirus are untouched;
  if an administrator disables add-ins by policy, the add-in does not load.

## Automation object

`COMAddIns("SpamFilter.Outlook").Object` implements `ISpamFilterAutomation` (`GetStatus`, `RunReconciliation`,
`WaitForIdle`, `GetDecision`, `SetAuditOnly`, `SetSpamThreshold`, `RestoreQuarantined`, `SuspendEventProcessing`).
It exposes status and decisions, never message content, and is used by the live integration tests and
`build\Test-Installation.ps1`.
