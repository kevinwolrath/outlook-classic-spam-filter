# Implementation map: commits → files → requirement IDs

Generated from `git log` (`--numstat`). Use `git show <commit> -- <file>` for the exact diff of any row.

## 269e931 — acceptance: freeze contract, fixtures and acceptance tests (2026-11-30)

| File | +/− | Requirements |
|---|---:|---|
| `.gitattributes` | +11/−0 |  |
| `.gitignore` | +10/−0 |  |
| `Directory.Build.props` | +15/−0 |  |
| `acceptance/contract.lock` | +70/−0 |  |
| `build/update-contract-lock.py` | +15/−0 |  |
| `docs/ACCEPTANCE_CONTRACT.md` | +67/−0 |  |
| `tests/Fixtures/corpus/expected.json` | +22/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/test/ham-01-meeting-reply.eml` | +22/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/test/ham-02-supplier-invoice.eml` | +30/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/test/ham-03-newsletter-esp.eml` | +35/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/test/ham-04-no-auth-headers.eml` | +16/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/test/ham-05-it-password.eml` | +30/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/test/ham-06-forwarded-forged-fail.eml` | +21/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/test/ham-07-retailer-html.eml` | +30/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/test/ham-08-zip-from-colleague.eml` | +29/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/test/spam-01-m365-phish.eml` | +31/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/test/spam-02-invoice-exe.eml` | +31/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/test/spam-03-obfuscated.eml` | +27/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/test/spam-04-lottery.eml` | +21/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/test/spam-05-seo.eml` | +17/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/test/spam-06-crypto.eml` | +17/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/test/spam-07-parcel.eml` | +28/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/test/spam-08-entity-html.eml` | +17/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/train/ham/h01-meeting.eml` | +21/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/train/ham/h02-project-update.eml` | +21/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/train/ham/h03-supplier-invoice.eml` | +30/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/train/ham/h04-lunch.eml` | +20/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/train/ham/h05-it-maintenance.eml` | +20/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/train/ham/h06-association-newsletter.eml` | +31/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/train/ham/h07-hr-policy.eml` | +20/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/train/ham/h08-client-question.eml` | +20/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/train/ham/h09-shipping.eml` | +20/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/train/ham/h10-password-policy.eml` | +21/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/train/ham/h11-conference.eml` | +20/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/train/ham/h12-quarterly-report.eml` | +30/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/train/spam/s01-pharma.eml` | +21/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/train/spam/s02-lottery.eml` | +22/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/train/spam/s03-crypto.eml` | +21/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/train/spam/s04-invoice-exe.eml` | +31/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/train/spam/s05-bank-phish.eml` | +30/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/train/spam/s06-seo.eml` | +18/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/train/spam/s07-dating.eml` | +16/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/train/spam/s08-loan.eml` | +20/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/train/spam/s09-parcel.eml` | +29/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/train/spam/s10-warranty.eml` | +16/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/train/spam/s11-inheritance.eml` | +18/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/corpus/train/spam/s12-watches.eml` | +17/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/messages/allowlisted-sender-spammy.eml` | +29/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/messages/blocklisted-sender-clean.eml` | +19/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/messages/ham-variant-project.eml` | +19/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/messages/malformed.eml` | +15/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/messages/remote-content-attachments.eml` | +38/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/messages/spam-variant-pharma.eml` | +15/−0 | REQ-03 and others (fixtures) |
| `tests/Fixtures/upgrade/schema_v1_with_data.sql` | +32/−0 | REQ-03 and others (fixtures) |
| `tests/SpamFilter.Outlook.IntegrationTests/OutlookAddInTests.cs` | +165/−0 | REQ-01/02/04/07/12/14/15/17 (O) |
| `tests/SpamFilter.Outlook.IntegrationTests/SpamFilter.Outlook.IntegrationTests.csproj` | +19/−0 | REQ-01/02/04/07/12/14/15/17 (O) |
| `tests/SpamFilter.Tests/Acceptance/ContractIntegrityTests.cs` | +34/−0 |  |
| `tests/SpamFilter.Tests/Acceptance/Req01_RibbonTests.cs` | +70/−0 | REQ-01 |
| `tests/SpamFilter.Tests/Acceptance/Req02_AutomaticClassificationTests.cs` | +57/−0 | REQ-02 |
| `tests/SpamFilter.Tests/Acceptance/Req03_CorpusTests.cs` | +110/−0 | REQ-03 |
| `tests/SpamFilter.Tests/Acceptance/Req04_QuarantineMoveTests.cs` | +83/−0 | REQ-04 |
| `tests/SpamFilter.Tests/Acceptance/Req05_06_TrainingDirectionTests.cs` | +121/−0 | REQ-05, REQ-06 |
| `tests/SpamFilter.Tests/Acceptance/Req07_PersistenceTests.cs` | +80/−0 | REQ-07 |
| `tests/SpamFilter.Tests/Acceptance/Req08_09_SenderListTests.cs` | +101/−0 | REQ-08, REQ-09 |
| `tests/SpamFilter.Tests/Acceptance/Req10_20_IsolationTests.cs` | +141/−0 | REQ-10, REQ-20 |
| `tests/SpamFilter.Tests/Acceptance/Req11_UiThreadTests.cs` | +73/−0 | REQ-11 |
| `tests/SpamFilter.Tests/Acceptance/Req12_RestoreTests.cs` | +72/−0 | REQ-12 |
| `tests/SpamFilter.Tests/Acceptance/Req13_22_InstallerTests.cs` | +156/−0 | REQ-13, REQ-22 |
| `tests/SpamFilter.Tests/Acceptance/Req14_DuplicateEventTests.cs` | +57/−0 | REQ-14 |
| `tests/SpamFilter.Tests/Acceptance/Req15_ReconciliationTests.cs` | +59/−0 | REQ-15 |
| `tests/SpamFilter.Tests/Acceptance/Req16_FailureSafetyTests.cs` | +94/−0 | REQ-16 |
| `tests/SpamFilter.Tests/Acceptance/Req17_AuditModeTests.cs` | +56/−0 | REQ-17 |
| `tests/SpamFilter.Tests/Acceptance/Req18_CrossAccountTests.cs` | +66/−0 | REQ-18 |
| `tests/SpamFilter.Tests/Acceptance/Req19_TrainingCorrectionTests.cs` | +87/−0 | REQ-19 |
| `tests/SpamFilter.Tests/Acceptance/Req21_BulkTrainingTests.cs` | +85/−0 | REQ-21 |
| `tests/SpamFilter.Tests/SpamFilter.Tests.csproj` | +21/−0 |  |

## 3a98f3e — core, storage: classification engine, training, processing pipeline, SQLite persistence (2026-11-30)

| File | +/− | Requirements |
|---|---:|---|
| `SpamFilter.sln` | +43/−0 |  |
| `global.json` | +6/−0 |  |
| `src/SpamFilter.Core/Classification/AuthenticationAnalyzer.cs` | +172/−0 | REQ-03 (auth) |
| `src/SpamFilter.Core/Classification/BayesianCombiner.cs` | +131/−0 | REQ-05, REQ-06, REQ-19 |
| `src/SpamFilter.Core/Classification/MessageAnalysis.cs` | +92/−0 | REQ-03, REQ-08, REQ-09 |
| `src/SpamFilter.Core/Classification/Rules/RuleContext.cs` | +38/−0 | REQ-03, REQ-08, REQ-09 |
| `src/SpamFilter.Core/Classification/Rules/StandardRules.cs` | +385/−0 | REQ-03, REQ-08, REQ-09 |
| `src/SpamFilter.Core/Classification/SpamClassifier.cs` | +134/−0 | REQ-03, REQ-08, REQ-09 |
| `src/SpamFilter.Core/Classification/Verdict.cs` | +143/−0 | REQ-03, REQ-08, REQ-09 |
| `src/SpamFilter.Core/Diagnostics/Redact.cs` | +10/−0 | Privacy §11 |
| `src/SpamFilter.Core/FilterSettings.cs` | +129/−0 | REQ-07, REQ-17 |
| `src/SpamFilter.Core/MessageKey.cs` | +51/−0 | REQ-14 |
| `src/SpamFilter.Core/Mime/MimeMessageParser.cs` | +611/−0 | REQ-03, REQ-16, REQ-20 |
| `src/SpamFilter.Core/Model/AttachmentInfo.cs` | +38/−0 |  |
| `src/SpamFilter.Core/Model/EmailAddress.cs` | +45/−0 |  |
| `src/SpamFilter.Core/Model/EmailMessage.cs` | +37/−0 |  |
| `src/SpamFilter.Core/Model/HeaderCollection.cs` | +67/−0 |  |
| `src/SpamFilter.Core/Polyfills.cs` | +7/−0 |  |
| `src/SpamFilter.Core/Processing/FeedbackService.cs` | +125/−0 | REQ-05, REQ-06, REQ-12, REQ-19 |
| `src/SpamFilter.Core/Processing/ProcessingPipeline.cs` | +381/−0 | REQ-02, REQ-04, REQ-11, REQ-14, REQ-16, REQ-17, REQ-18 |
| `src/SpamFilter.Core/Processing/ProcessingTypes.cs` | +260/−0 | REQ-02, REQ-11 |
| `src/SpamFilter.Core/Processing/QuarantineService.cs` | +58/−0 | REQ-12, REQ-18 |
| `src/SpamFilter.Core/Processing/ReconciliationPlanner.cs` | +42/−0 | REQ-15, REQ-16 |
| `src/SpamFilter.Core/Processing/SynchronizationContextDispatcher.cs` | +22/−0 | REQ-02, REQ-11 |
| `src/SpamFilter.Core/SpamFilter.Core.csproj` | +12/−0 |  |
| `src/SpamFilter.Core/Text/DomainUtil.cs` | +107/−0 | REQ-03, REQ-20 |
| `src/SpamFilter.Core/Text/Hashing.cs` | +25/−0 | REQ-03, REQ-20 |
| `src/SpamFilter.Core/Text/HtmlAnalyzer.cs` | +315/−0 | REQ-03, REQ-20 |
| `src/SpamFilter.Core/Text/TextNormalizer.cs` | +151/−0 | REQ-03, REQ-20 |
| `src/SpamFilter.Core/Text/UrlInfo.cs` | +108/−0 | REQ-03, REQ-20 |
| `src/SpamFilter.Core/Training/BulkTrainer.cs` | +152/−0 | REQ-21 |
| `src/SpamFilter.Core/Training/InMemoryTrainingStore.cs` | +85/−0 | REQ-05, REQ-06, REQ-19 |
| `src/SpamFilter.Core/Training/Tokenizer.cs` | +91/−0 | REQ-05, REQ-06, REQ-19 |
| `src/SpamFilter.Core/Training/Trainer.cs` | +47/−0 | REQ-05, REQ-06, REQ-19 |
| `src/SpamFilter.Core/Training/TrainingTypes.cs` | +100/−0 | REQ-05, REQ-06, REQ-19 |
| `src/SpamFilter.Storage/AppDataPaths.cs` | +32/−0 |  |
| `src/SpamFilter.Storage/FileDiagnosticLog.cs` | +72/−0 | Privacy §11 |
| `src/SpamFilter.Storage/NativeSqliteLoader.cs` | +54/−0 | REQ-13 (32/64-bit) |
| `src/SpamFilter.Storage/ProcessingLedger.cs` | +115/−0 | REQ-14, REQ-16 |
| `src/SpamFilter.Storage/QuarantineRepository.cs` | +163/−0 | REQ-12 |
| `src/SpamFilter.Storage/SenderListRepository.cs` | +90/−0 | REQ-08, REQ-09 |
| `src/SpamFilter.Storage/SettingsRepository.cs` | +124/−0 | REQ-07 |
| `src/SpamFilter.Storage/SpamFilter.Storage.csproj` | +13/−0 |  |
| `src/SpamFilter.Storage/SpamFilterDatabase.cs` | +171/−0 | REQ-07, REQ-22 |
| `src/SpamFilter.Storage/Sql.cs` | +31/−0 |  |
| `src/SpamFilter.Storage/SqliteTrainingStore.cs` | +183/−0 | REQ-05, REQ-06, REQ-07, REQ-19 |
| `src/SpamFilter.Storage/StatisticsRepository.cs` | +212/−0 | Stats §10, REQ-17 |
| `src/SpamFilter.Storage/TrainingDataPorter.cs` | +128/−0 | REQ-05, REQ-06, REQ-07, REQ-19 |
| `tests/SpamFilter.Tests/SpamFilter.Tests.csproj` | +5/−0 |  |
| `tests/SpamFilter.Tests/TestSupport/InMemoryMailbox.cs` | +214/−0 |  |
| `tests/SpamFilter.Tests/TestSupport/MetadataReaderCompatibility.cs` | +22/−0 |  |
| `tests/SpamFilter.Tests/TestSupport/PipelineHarness.cs` | +203/−0 |  |
| `tests/SpamFilter.Tests/TestSupport/RepoPaths.cs` | +94/−0 |  |
| `tests/SpamFilter.Tests/TestSupport/UiThread.cs` | +78/−0 |  |
| `tests/SpamFilter.Tests/xunit.runner.json` | +5/−0 |  |

## 3c98bde — outlook, ui, installer: VSTO add-in, WPF management windows, per-user MSI (2026-11-30)

| File | +/− | Requirements |
|---|---:|---|
| `.gitignore` | +2/−0 |  |
| `SpamFilter.Portable.slnf` | +13/−0 |  |
| `SpamFilter.sln` | +108/−3 |  |
| `build/Test-Installation.ps1` | +137/−0 | REQ-13, REQ-22 |
| `build/build.ps1` | +116/−0 | REQ-13, REQ-22 |
| `src/SpamFilter.Core/Training/BulkTrainer.cs` | +7/−7 | REQ-21 |
| `src/SpamFilter.Installer/Generated/README.txt` | +2/−0 | REQ-13, REQ-22 |
| `src/SpamFilter.Installer/License.rtf` | +6/−0 | REQ-13, REQ-22 |
| `src/SpamFilter.Installer/Package.wxs` | +128/−0 | REQ-13, REQ-22 |
| `src/SpamFilter.Installer/SpamFilter.Installer.wixproj` | +20/−0 | REQ-13, REQ-22 |
| `src/SpamFilter.Outlook/AddInController.cs` | +421/−0 | REQ-02, REQ-07, REQ-11, REQ-21 |
| `src/SpamFilter.Outlook/Automation/Json.cs` | +68/−0 | REQ-01, REQ-02, REQ-15 (test surface) |
| `src/SpamFilter.Outlook/Automation/SpamFilterAutomation.cs` | +141/−0 | REQ-01, REQ-02, REQ-15 (test surface) |
| `src/SpamFilter.Outlook/Mail/ComRelease.cs` | +21/−0 |  |
| `src/SpamFilter.Outlook/Mail/MailIntake.cs` | +469/−0 | REQ-02, REQ-11, REQ-14, REQ-15 |
| `src/SpamFilter.Outlook/Mail/MessageExtractor.cs` | +166/−0 | REQ-02, REQ-11, REQ-20 |
| `src/SpamFilter.Outlook/Mail/OutlookMailbox.cs` | +285/−0 | REQ-04, REQ-12, REQ-16, REQ-18 |
| `src/SpamFilter.Outlook/Mail/OutlookProps.cs` | +12/−0 |  |
| `src/SpamFilter.Outlook/Properties/AssemblyInfo.cs` | +12/−0 |  |
| `src/SpamFilter.Outlook/Ribbon/RibbonIcons.cs` | +142/−0 | REQ-01 |
| `src/SpamFilter.Outlook/Ribbon/SpamFilterInspectorRibbon.xml` | +16/−0 | REQ-01 |
| `src/SpamFilter.Outlook/Ribbon/SpamFilterRibbon.cs` | +297/−0 | REQ-01 |
| `src/SpamFilter.Outlook/Ribbon/SpamFilterRibbon.xml` | +44/−0 | REQ-01 |
| `src/SpamFilter.Outlook/SpamFilter.Outlook.csproj` | +173/−0 |  |
| `src/SpamFilter.Outlook/ThisAddIn.Designer.cs` | +208/−0 | REQ-01 |
| `src/SpamFilter.Outlook/ThisAddIn.Designer.xml` | +4/−0 | REQ-01 |
| `src/SpamFilter.Outlook/ThisAddIn.cs` | +54/−0 | REQ-01 |
| `src/SpamFilter.Storage/FileDiagnosticLog.cs` | +1/−1 | Privacy §11 |
| `src/SpamFilter.UI/ISpamFilterHost.cs` | +68/−0 | UI §8-§10, REQ-12, REQ-21 |
| `src/SpamFilter.UI/QuarantineWindow.xaml` | +45/−0 | UI §8-§10, REQ-12, REQ-21 |
| `src/SpamFilter.UI/QuarantineWindow.xaml.cs` | +186/−0 | UI §8-§10, REQ-12, REQ-21 |
| `src/SpamFilter.UI/SettingsWindow.xaml` | +168/−0 | UI §8-§10, REQ-12, REQ-21 |
| `src/SpamFilter.UI/SettingsWindow.xaml.cs` | +363/−0 | UI §8-§10, REQ-12, REQ-21 |
| `src/SpamFilter.UI/SpamFilter.UI.csproj` | +19/−0 | UI §8-§10, REQ-12, REQ-21 |
| `src/SpamFilter.UI/StatisticsWindow.xaml` | +52/−0 | UI §8-§10, REQ-12, REQ-21 |
| `src/SpamFilter.UI/StatisticsWindow.xaml.cs` | +159/−0 | UI §8-§10, REQ-12, REQ-21 |
| `src/SpamFilter.UI/Theme.xaml` | +44/−0 | UI §8-§10, REQ-12, REQ-21 |
| `src/SpamFilter.UI/TrainFromFolderWindow.xaml` | +27/−0 | UI §8-§10, REQ-12, REQ-21 |
| `src/SpamFilter.UI/TrainFromFolderWindow.xaml.cs` | +123/−0 | UI §8-§10, REQ-12, REQ-21 |
| `src/SpamFilter.UI/UiHelpers.cs` | +30/−0 | UI §8-§10, REQ-12, REQ-21 |
| `tests/SpamFilter.Outlook.IntegrationTests/Support/ImapTestMailbox.cs` | +111/−0 | REQ-01/02/04/07/12/14/15/17 (O) |
| `tests/SpamFilter.Outlook.IntegrationTests/Support/OutlookFact.cs` | +39/−0 | REQ-01/02/04/07/12/14/15/17 (O) |
| `tests/SpamFilter.Outlook.IntegrationTests/Support/OutlookSession.cs` | +231/−0 | REQ-01/02/04/07/12/14/15/17 (O) |
| `tools/OutlookCompileCheck/OutlookCompileCheck.csproj` | +36/−0 | REQ-01 (compile evidence) |

## 54108c5 — tests, ci: component unit tests, corpus score report, Windows CI workflow (2026-11-30)

| File | +/− | Requirements |
|---|---:|---|
| `.github/workflows/windows-build.yml` | +66/−0 | REQ-13, REQ-10 (net48) |
| `evidence/corpus-scores.md` | +20/−0 |  |
| `src/SpamFilter.Outlook/Ribbon/SpamFilterRibbon.cs` | +0/−21 | REQ-01 |
| `src/SpamFilter.Outlook/Ribbon/SpamFilterRibbon.xml` | +4/−4 | REQ-01 |
| `tests/SpamFilter.Tests/Unit/AnalysisTests.cs` | +163/−0 |  |
| `tests/SpamFilter.Tests/Unit/CorpusReport.cs` | +51/−0 |  |
| `tests/SpamFilter.Tests/Unit/MimeParserTests.cs` | +94/−0 |  |
| `tests/SpamFilter.Tests/Unit/ServiceTests.cs` | +129/−0 |  |
| `tests/SpamFilter.Tests/Unit/StorageTests.cs` | +202/−0 |  |

