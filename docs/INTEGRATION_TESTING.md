# Live Outlook integration tests

`tests/SpamFilter.Outlook.IntegrationTests` drives a real classic Outlook through COM, talks to the installed add-in
through its automation object and delivers fixture messages into a real IMAP mailbox with IMAP `APPEND`. These tests
are the evidence for REQ-01, -02, -04, -07, -12, -14, -15 and -17 at level **O**. Without the environment below they are
reported as **Skipped** — never as passed.

## Required environment

* Windows 10/11 workstation (or VM) with classic Outlook (run once for 32-bit and once for 64-bit Outlook).
* The add-in installed from the MSI (`build\Test-Installation.ps1` also covers installation itself).
* A **dedicated IMAP test account** configured in Outlook, with a server-side junk folder (`Junk`, `Spam`, ...).
  Use a throw-away mailbox: the tests deliver test spam, switch audit mode and restore messages.
* Outlook running in the same user session; *Send/Receive* enabled for the test account.

| Variable | Meaning |
|---|---|
| `SPAMFILTER_IT` | `1` to enable the tests |
| `SPAMFILTER_IT_ACCOUNT` | Outlook display name or SMTP address of the test account |
| `SPAMFILTER_IT_IMAP_HOST` / `SPAMFILTER_IT_IMAP_PORT` | IMAP server for APPEND (TLS, default port 993) |
| `SPAMFILTER_IT_IMAP_USER` / `SPAMFILTER_IT_IMAP_PASSWORD` | credentials of the test mailbox (test harness only; the add-in never uses credentials) |

## Run

```powershell
$env:SPAMFILTER_IT = '1'
$env:SPAMFILTER_IT_ACCOUNT = 'spamfilter-test@example.com'
$env:SPAMFILTER_IT_IMAP_HOST = 'imap.example.com'
$env:SPAMFILTER_IT_IMAP_USER = 'spamfilter-test@example.com'
$env:SPAMFILTER_IT_IMAP_PASSWORD = Read-Host 'IMAP password'
dotnet test tests\SpamFilter.Outlook.IntegrationTests -c Release --logger trx --logger "console;verbosity=detailed" --results-directory evidence\integration
```

Then run the installation checks on the same machine:

```powershell
.\build\Test-Installation.ps1 -Msi .\artifacts\SpamFilterForOutlook-1.0.0.msi -UpgradeMsi .\artifacts\SpamFilterForOutlook-1.0.1.msi
```

Commit the resulting `evidence\integration\*.trx` and `evidence\installation-*.log` together with the Outlook version
(*File → Office Account → About Outlook*) and bitness.

## What each test proves

| Test | Requirement | Observation |
|---|---|---|
| `Req01_AddInIsConnectedAndRibbonLoaded` | REQ-01 | COMAddIn connected, Ribbon `onLoad` invoked, IMAP account discovered |
| `Req02_NewImapMessageIsClassified` | REQ-02 | APPENDed message is synchronised and classified without manual action |
| `Req04_SpamMovedToImapJunk` | REQ-04 | executable-attachment spam ends up in the account's junk folder |
| `Req07_SettingsSurviveRestart` | REQ-07 | settings written through the add-in survive an Outlook restart |
| `Req12_RestoreFromJunkIntact` | REQ-12 | restored message is back in the inbox with an identical content fingerprint and is not re-quarantined by the next scan |
| `Req14_RepeatedSyncDoesNotReprocess` | REQ-14 | repeated Send/Receive and scans leave the decision and processed count unchanged |
| `Req15_ReconciliationFindsMissedMessages` | REQ-15 | with event intake suspended, the reconciliation scan finds the new message |
| `Req17_AuditModeDoesNotMove` | REQ-17 | spam in audit mode is recorded as AuditOnly and stays in the inbox |
