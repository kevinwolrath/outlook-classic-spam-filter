# Spam Filter for Classic Outlook

An installable VSTO add-in for **classic Microsoft Outlook** (2016, 2019, 2021, 2024, Microsoft 365; 32-bit and 64-bit)
that detects spam in **IMAP accounts**, quarantines it into each account's own server-side junk folder and learns from
your corrections. Everything runs locally: no cloud services, no telemetry, no changes to the mail server and no
separate IMAP credentials.

| | |
|---|---|
| Classification | Hybrid: explainable rule engine (authentication, links, sender, attachments, obfuscation, phrases) + adaptive Bayesian model (chi-square combining) |
| Outcomes | Legitimate (left alone) · Suspicious (categorised for review) · Spam (moved to the account's junk/quarantine folder) |
| Safety | Audit-only by default · never deletes · never moves between accounts · failures leave mail untouched · no content in logs |
| Learning | Mark as Spam / Not Spam, Trust / Block sender, supervised Train from Folder, exact correction of earlier training |
| Storage | SQLite in `%LOCALAPPDATA%\SpamFilter` (settings, hashed training tokens, decision ledger, quarantine index, statistics) |
| UI | Native Ribbon group **Spam Filter**, mail context menus, WPF Settings / Quarantine / Statistics / Train-from-Folder windows |
| Install | Per-user MSI, no admin rights, trust via a per-user VSTO inclusion-list entry bound to the signing key |

## Repository layout

```
src/SpamFilter.Core          classification engine, rules, Bayesian model, training, processing pipeline (netstandard2.0, no Outlook types)
src/SpamFilter.Storage       SQLite persistence and migrations (netstandard2.0)
src/SpamFilter.UI            WPF management windows (net48)
src/SpamFilter.Outlook       VSTO add-in: Ribbon, Outlook adapter, mail intake, automation object (net48, classic VSTO project)
src/SpamFilter.Installer     WiX 5 per-user MSI
tests/SpamFilter.Tests       acceptance (frozen) + unit tests (net8.0; net48 on Windows)
tests/SpamFilter.Outlook.IntegrationTests   live Outlook + IMAP tests (Windows workstation)
tests/Fixtures               frozen labelled .eml corpus, expected verdicts, v1 database snapshot
tools/OutlookCompileCheck    compiles the add-in sources without Visual Studio's Office tools (CI on any OS)
build/                       build.ps1, Test-Installation.ps1, contract lock generator
docs/                        acceptance contract, architecture, build, install, integration testing, troubleshooting, traceability
evidence/                    execution logs and generated reports
```

## Quick start

* **Users / administrators:** run `SpamFilterForOutlook-<version>.msi`, start Outlook, open **Home → Spam Filter →
  Settings**, review, then switch off audit-only mode. See [docs/INSTALL.md](docs/INSTALL.md).
* **Developers:** `dotnet test tests/SpamFilter.Tests` (any OS, .NET 10 SDK) and `.\build\build.ps1` on Windows to
  produce the signed add-in and MSI. See [docs/BUILD.md](docs/BUILD.md).

## Documentation

* [Acceptance contract (frozen)](docs/ACCEPTANCE_CONTRACT.md) and [requirement traceability](docs/TRACEABILITY.md)
* [Architecture, threading, security and privacy](docs/ARCHITECTURE.md)
* [Build](docs/BUILD.md) · [Install / upgrade / uninstall](docs/INSTALL.md) · [Troubleshooting](docs/TROUBLESHOOTING.md)
* [Live Outlook integration testing](docs/INTEGRATION_TESTING.md)
* [Verification status and evidence](evidence/README.md)
