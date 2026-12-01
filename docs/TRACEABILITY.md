# Requirement traceability

Evidence levels: **U** component test (real engine/storage/pipeline, in-memory mailbox), **S** static verification of
shipped artefacts, **O** live Outlook test, **I** installer script. Status reflects what was actually executed (all U/S tests pass on Linux net8.0 and on Windows net8.0 + net48); see
[evidence/README.md](../evidence/README.md) for logs.

| ID | Requirement | Tests | Implementation | Executed evidence | Pending evidence |
|---|---|---|---|---|---|
| REQ-01 | Add-in loads and shows native Ribbon controls | `Req01_RibbonTests` (S); `OutlookAddInTests.Req01_*` (O) | `src/SpamFilter.Outlook/Ribbon/*`, `ThisAddIn.cs` | S passed; VSTO add-in built and manifests signed on Windows CI | O on Windows + Outlook |
| REQ-02 | New IMAP messages classified automatically | `Req02_AutomaticClassificationTests` (U); `Req02_NewImapMessageIsClassified` (O) | `Mail/MailIntake.cs`, `Processing/ProcessingPipeline.cs` | U passed | O |
| REQ-03 | Frozen corpus produces expected classifications | `Req03_CorpusTests` (U, 33 cases) | `Classification/*`, `Training/*` | U passed; scores in `evidence/corpus-scores.md` | — |
| REQ-04 | High-confidence spam moved to the IMAP junk folder | `Req04_QuarantineMoveTests` (U); `Req04_SpamMovedToImapJunk` (O) | `ProcessingPipeline.ExecuteOnMailboxThread`, `Mail/OutlookMailbox.cs` (junk discovery, Move) | U passed | O |
| REQ-05 | Spam training increases scores of matching features | `Req05_06_TrainingDirectionTests.Req05_*` (U, memory + SQLite) | `Training/Trainer.cs`, `BayesianCombiner.cs`, `SqliteTrainingStore.cs` | U passed | — |
| REQ-06 | Legitimate training reduces scores | `Req05_06_TrainingDirectionTests.Req06_*` (U) | as REQ-05 | U passed | — |
| REQ-07 | Training and settings survive restarts | `Req07_PersistenceTests` (U); `Req07_SettingsSurviveRestart` (O) | `SpamFilterDatabase.cs`, `SettingsRepository.cs` | U passed | O |
| REQ-08 | Allowlisted senders bypass quarantine | `Req08_09_SenderListTests.Req08_*` (U) | `SenderLists`, `SpamClassifier` list handling | U passed | — |
| REQ-09 | Blocklisted senders quarantined unless allowlisted | `Req08_09_SenderListTests.Req09_*` (U) | as REQ-08 | U passed | — |
| REQ-10 | No external network requests | `Req10_20_IsolationTests` (U+S: IL scan, runtime network listener) | Core/Storage contain no network APIs | U+S passed (net8.0 Linux + Windows; net48 IL scan on Windows) | — |
| REQ-11 | Classification does not block the UI thread | `Req11_UiThreadTests` (U) | `ProcessingPipeline` worker + dispatcher, `MailIntake` batched extraction | U passed | O-level observation of Outlook responsiveness during bulk sync |
| REQ-12 | Quarantined emails restored intact | `Req12_RestoreTests` (U); `Req12_RestoreFromJunkIntact` (O) | `QuarantineService.cs`, `QuarantineWindow` | U passed | O |
| REQ-13 | Install/uninstall on supported Outlook architectures | `Req13_22_InstallerTests` (S); `build/Test-Installation.ps1` (I) | `src/SpamFilter.Installer/Package.wxs`, `build/build.ps1` | S passed; MSI built and decompiled on Windows CI | I on 32-bit and 64-bit Outlook |
| REQ-14 | Repeated sync events do not duplicate processing | `Req14_DuplicateEventTests` (U); `Req14_RepeatedSyncDoesNotReprocess` (O) | `MessageKey`, `ProcessingPipeline.Enqueue`, `ProcessingLedger` | U passed | O |
| REQ-15 | Missed messages discovered | `Req15_ReconciliationTests` (U); `Req15_ReconciliationFindsMissedMessages` (O) | `ReconciliationPlanner`, `MailIntake.Reconcile` (Table scan) | U passed | O |
| REQ-16 | Failures leave emails intact | `Req16_FailureSafetyTests` (U) | pipeline failure paths, move-only adapter | U passed | — |
| REQ-17 | Audit mode records without moving | `Req17_AuditModeTests` (U); `Req17_AuditModeDoesNotMove` (O) | `ProcessingPipeline`, `FilterSettings.AuditOnly` (default true) | U passed | O |
| REQ-18 | Never move between accounts | `Req18_CrossAccountTests` (U) | pipeline + `QuarantineService` store checks, `OutlookMailbox.MoveMessage` re-check, Settings folder picker check | U passed | — |
| REQ-19 | Correction reverses original contribution | `Req19_TrainingCorrectionTests` (U, memory + SQLite) | `TrainingRecord` token sets, `ApplyTraining`/`RemoveTraining` | U passed | — |
| REQ-20 | Never executes attachments, follows links or downloads remote content | `Req10_20_IsolationTests` (U+S) | `AttachmentInfo` (no content), `HtmlAnalyzer`, `UrlInfo` (static parsing) | U+S passed | — |
| REQ-21 | Supervised bulk training from inbox/junk | `Req21_BulkTrainingTests` (U) | `BulkTrainer`, `AddInController.TrainFromFolderAsync`, `TrainFromFolderWindow` | U passed | O-level manual check of Train from Folder |
| REQ-22 | Upgrades preserve settings and training | `Req13_22_InstallerTests.Req22_*` (U+S); `Test-Installation.ps1 -UpgradeMsi` (I) | `Migrations`, MSI `MajorUpgrade`, data outside install folder | U+S passed | I |

## Specification items beyond the REQ table

| Spec section | Item | Where |
|---|---|---|
| §4 | SPF/DKIM/DMARC, sender/reply-to mismatch, URLs, phrases, attachments, HTML/Unicode obfuscation, lists, normalised score, reasons, three outcomes, configurable thresholds | `Classification/*`; unit tests `AnalysisTests` |
| §5 | duplicate prevention, correction, import/export/reset, rule protection before training | `Training/*`, `TrainingDataPorter`; `StorageTests.TrainingExportImport*` |
| §6 | Ribbon group, context menus, multi-selection | `SpamFilterRibbon.xml`, `SpamFilterRibbon.cs` (selection / context handling) |
| §7 | account discovery, per-account junk folders, alternative folders, offline/reconnect (SyncEnd), shutdown (Quit) | `MailIntake`, `OutlookMailbox`, `ThisAddIn` |
| §8 | Settings UI incl. audit default, thresholds, per-account folders, lists, training, diagnostics | `SettingsWindow` |
| §9 | Quarantine UI incl. restore, correction, trust/block, multi-select, stale-result protection | `QuarantineWindow`, `QuarantineService`, ledger override |
| §10 | Statistics dashboard | `StatisticsRepository`, `StatisticsWindow`; `StorageTests.Statistics*` |
| §11 | privacy, logging, data location, fail-safe | `FileDiagnosticLog`, `Redact`, `AppDataPaths`; `StorageTests.DiagnosticLog*` |
| §12 | prerequisites, architecture detection, signing/trust, clean uninstall, upgrades | `Package.wxs`, `build.ps1`, `Test-Installation.ps1` |

## Implementation history by requirement

| Commit | Requirements |
|---|---|
| `acceptance: freeze contract, fixtures and acceptance tests` | contract for REQ-01..22 (tests written before implementation) |
| `core, storage: classification engine, training, processing pipeline, SQLite persistence` | REQ-02..12, REQ-14..22 (component level) |
| `outlook, ui, installer: VSTO add-in, WPF management windows, per-user MSI` | REQ-01, -02, -04, -11..16, -18, -21, -22 (Outlook and installer layers) |
| `tests, ci: component unit tests, corpus score report, Windows CI workflow` | supporting tests, evidence, Windows CI |

`git log --stat` per commit lists the files of each step; `evidence/implementation-map.md` is the generated file-level
map.
