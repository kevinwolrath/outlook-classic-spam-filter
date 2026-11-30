# Acceptance Contract (FROZEN)

Status: **frozen** at the commit titled `acceptance: freeze contract, fixtures and acceptance tests`.
Frozen files are listed with SHA-256 hashes in [`acceptance/contract.lock`](../acceptance/contract.lock) and are
verified on every test run by `ContractIntegrityTests`. Changing a frozen assertion to make an implementation
pass is a fatal implementation failure. Implementation defects are fixed in implementation code, never here.

## Evidence levels

| Level | Meaning | Where it runs |
|---|---|---|
| **U** | Automated unit/component test against the real engine, real SQLite storage and real processing pipeline. Outlook is replaced only by `InMemoryMailbox` (test support), which simulates stores/folders/moves. | Any OS with .NET 8 SDK (`net8.0`) and Windows (`net48`) |
| **S** | Automated static verification of shipped artefacts (Ribbon XML, WiX source, assembly metadata). | Any OS |
| **O** | Automated Outlook integration test that drives a real classic Outlook through COM and the add-in's automation object, using a real IMAP test mailbox. | Windows workstation with Outlook + add-in installed (see `docs/INTEGRATION_TESTING.md`) |
| **I** | Installer verification script (`build/Test-Installation.ps1`) that installs, verifies, upgrades and uninstalls the MSI. | Windows workstation with Outlook |

A requirement is only reported as *verified* for the levels that were actually executed (see `evidence/`).

## Domain constants (frozen)

- `Verdict`: `Legitimate = 0`, `Suspicious = 1`, `Spam = 2`
- `TrainingLabel`: `Legitimate = 0`, `Spam = 1`
- `ListKind`: `Allow = 0`, `Block = 1`
- Default thresholds: Suspicious ≥ 50, Spam ≥ 85 (score range 0–100)
- Default mode: **audit-only** (`AuditOnly = true`) until automatic quarantine is explicitly enabled.
- Reason codes asserted by the corpus: `AUTH_DMARC_FAIL`, `AUTH_DMARC_PASS`, `AUTH_SPF_FAIL`, `AUTH_DKIM_FAIL`,
  `AUTH_UNKNOWN`, `LINK_TEXT_MISMATCH`, `URL_IP_HOST`, `URL_SHORTENER`, `DISPLAY_NAME_BRAND_SPOOF`,
  `ATTACHMENT_EXECUTABLE`, `ATTACHMENT_DOUBLE_EXTENSION`, `REPLY_TO_MISMATCH`, `FAKE_REPLY_SUBJECT`,
  `OBFUSCATION_ZERO_WIDTH`, `OBFUSCATION_MIXED_SCRIPT`, `OBFUSCATION_HTML_ENTITIES`, `HTML_HIDDEN_TEXT`,
  `SPAM_PHRASE`, `SUBJECT_ALL_CAPS`, `MISSING_MESSAGE_ID`, `SENDER_ALLOWLISTED`, `SENDER_BLOCKLISTED`.

## Assertions

| ID | Acceptance assertion | Executable tests | Levels |
|---|---|---|---|
| REQ-01 | Add-in loads successfully and displays native Ribbon controls. | `Req01_RibbonTests` (Ribbon XML declares group "Spam Filter" with the nine controls on the Outlook Explorer mail tab and mail context menus); `OutlookAddInTests.Req01_AddInIsConnectedAndRibbonLoaded` | S, O |
| REQ-02 | Newly synchronised IMAP messages are automatically classified. | `Req02_AutomaticClassificationTests`; `OutlookAddInTests.Req02_NewImapMessageIsClassified` | U, O |
| REQ-03 | A frozen corpus of labelled emails produces expected classifications. | `Req03_CorpusTests` (rules-only and trained verdicts, required/forbidden reasons per `tests/Fixtures/corpus/expected.json`) | U |
| REQ-04 | High-confidence spam moves into the configured IMAP junk folder. | `Req04_QuarantineMoveTests`; `OutlookAddInTests.Req04_SpamMovedToImapJunk` | U, O |
| REQ-05 | Spam training increases scores for matching spam features. | `Req05_06_TrainingDirectionTests.Req05_*` (in-memory and SQLite stores) | U |
| REQ-06 | Legitimate training reduces scores for matching features. | `Req05_06_TrainingDirectionTests.Req06_*` | U |
| REQ-07 | Training and settings survive Outlook restarts. | `Req07_PersistenceTests` (database closed and reopened from disk); `OutlookAddInTests.Req07_SettingsSurviveRestart` | U, O |
| REQ-08 | Allowlisted senders bypass automatic quarantine. | `Req08_09_SenderListTests.Req08_*` | U |
| REQ-09 | Blocklisted senders are quarantined unless explicitly allowlisted. | `Req08_09_SenderListTests.Req09_*` | U |
| REQ-10 | Classification performs no external network requests. | `Req10_20_IsolationTests` (IL metadata scan of shipped engine/storage assemblies for networking APIs; runtime network event listener while classifying URL-heavy content on net8.0) | U, S |
| REQ-11 | Classification does not block Outlook's UI thread. | `Req11_UiThreadTests` (classification observed off the mailbox thread; moves observed on it; enqueue returns promptly) | U |
| REQ-12 | Quarantined emails can be restored intact. | `Req12_RestoreTests`; `OutlookAddInTests.Req12_RestoreFromJunkIntact` | U, O |
| REQ-13 | Installation and uninstallation work on supported Outlook architectures. | `Req13_22_InstallerTests` (WiX source: per-user HKCU registration valid for 32- and 64-bit Outlook, LoadBehavior 3, inclusion-list trust, Outlook detection, clean removal); `build/Test-Installation.ps1` | S, I |
| REQ-14 | Repeated synchronisation events do not cause duplicate processing. | `Req14_DuplicateEventTests` | U, O |
| REQ-15 | Messages missed during bulk synchronisation are discovered. | `Req15_ReconciliationTests`; `OutlookAddInTests.Req15_ReconciliationFindsMissedMessages` | U, O |
| REQ-16 | Processing failures leave original emails intact. | `Req16_FailureSafetyTests` | U |
| REQ-17 | Audit mode records decisions without moving messages. | `Req17_AuditModeTests`; `OutlookAddInTests.Req17_AuditModeDoesNotMove` | U, O |
| REQ-18 | Messages never move between unrelated email accounts. | `Req18_CrossAccountTests` | U |
| REQ-19 | Correcting previous training reverses its original contribution. | `Req19_TrainingCorrectionTests` | U |
| REQ-20 | Classification never executes attachments, follows links or downloads remote content. | `Req10_20_IsolationTests` (attachment model carries no content; no process/network/dynamic-load APIs referenced; runtime network listener) | U, S |
| REQ-21 | Existing inbox and junk messages can be used for supervised bulk training. | `Req21_BulkTrainingTests` (explicit label required, suspicious messages excluded from legitimate training, duplicates skipped) | U |
| REQ-22 | Upgrading the add-in preserves existing settings and training data. | `Req13_22_InstallerTests.Req22_*` (frozen v1 database migrates with data intact; MSI MajorUpgrade keeps the per-user data folder) | U, S, I |

## Frozen file set

- `tests/SpamFilter.Tests/Acceptance/**/*.cs`
- `tests/SpamFilter.Outlook.IntegrationTests/OutlookAddInTests.cs`
- `tests/Fixtures/**` (corpus, expected results, upgrade snapshot, single-purpose messages)
- this document

Test-support code (`tests/SpamFilter.Tests/TestSupport/**`) is not frozen: it contains harness plumbing only
(fixture loading, temporary databases, the in-memory mailbox simulation) and holds no assertions.
