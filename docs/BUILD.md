# Building

## What builds where

| Component | Linux / macOS (.NET 10 SDK) | Windows build machine |
|---|---|---|
| SpamFilter.Core, SpamFilter.Storage | ✔ | ✔ |
| SpamFilter.UI (WPF, net48) | ✔ (Microsoft-built SDK with `EnableWindowsTargeting`) | ✔ |
| SpamFilter.Tests | ✔ net8.0 | ✔ net8.0 + net48 |
| tools/OutlookCompileCheck (add-in sources vs. Outlook PIAs) | ✔ | ✔ |
| SpamFilter.Outlook (VSTO, signed manifests) | ✘ needs Office developer tools | ✔ |
| SpamFilter.Installer (WiX 5 MSI) | ✘ WiX is Windows-only | ✔ |
| SpamFilter.Outlook.IntegrationTests (live run) | ✘ | ✔ with Outlook + IMAP test account |

## Prerequisites (Windows build machine)

* Windows 10/11 x64.
* Visual Studio 2022 or 2026 (or Build Tools) with the **Office/SharePoint development** workload (provides the VSTO
  build targets, Office primary interop assemblies and VSTO runtime references) and **.NET desktop development**.
* The Visual Studio 2010 Tools for Office runtime (normally present wherever Office is installed; on a build server
  without Office install `vstor_redist.exe` — the VSTO manifest task loads `Microsoft.VisualStudio.Tools.Applications.Hosting`
  from it).
* .NET SDK 10.0 (the repository's `global.json` selects 10.0.100 or later; the frozen tests use a C# 14 extension member).
* .NET 8 runtime for running the net8.0 test target.
* PowerShell 5.1 or 7.

WiX 5 is restored from NuGet automatically (`WixToolset.Sdk`); no separate install is needed.

## One-command build

```powershell
.\build\build.ps1                       # tests, self-signed manifest certificate, VSTO build, MSI
.\build\build.ps1 -Version 1.0.1        # next version (MSI MajorUpgrade replaces the old one)
.\build\build.ps1 -CertificatePath .\codesign.pfx -CertificatePassword (Read-Host -AsSecureString)
```

Outputs in `artifacts\`: `SpamFilterForOutlook-<version>.msi`, `.sha256`, test results (`.trx`) and the build log.

### Manifest signing

VSTO requires signed deployment (`.vsto`) and application (`.dll.manifest`) manifests. `build.ps1`:

1. uses the certificate you pass, or creates `CN=SpamFilter for Outlook (manifest signing)` in
   `Cert:\CurrentUser\My` on the build machine (kept and reused for later builds — keep it, upgrades must be signed
   with the same key or the inclusion-list entry must be updated by the new MSI, which `build.ps1` does automatically);
2. passes its thumbprint to MSBuild (`ManifestCertificateThumbprint`);
3. writes the public key to `src\SpamFilter.Installer\Generated\Signing.wxi` so the MSI registers a per-user VSTO
   inclusion-list entry for exactly this add-in and key. Clients therefore need neither the certificate in a trusted
   store nor any change to Office trust settings.

With a certificate from a public CA you can additionally deploy the publisher certificate to *Trusted Publishers* by
group policy; the inclusion-list entry remains harmless.

## Manual steps

```powershell
dotnet test tests\SpamFilter.Tests -c Release
& "<VS>\MSBuild\Current\Bin\MSBuild.exe" src\SpamFilter.Outlook\SpamFilter.Outlook.csproj /restore /p:Configuration=Release /p:ManifestCertificateThumbprint=<thumbprint>
dotnet build src\SpamFilter.Installer -c Release -p:AddInDir=<repo>\src\SpamFilter.Outlook\bin\Release -p:ProductVersion=1.0.0
```

## Linux / CI without Office tools

```bash
dotnet test tests/SpamFilter.Tests
```

```bash
dotnet build SpamFilter.Portable.slnf
```

`SpamFilter.Portable.slnf` builds Core, Storage, UI, the tests and `tools/OutlookCompileCheck`, which compiles every
add-in source file except the VSTO host item against the Outlook PIA from NuGet. That proves the Outlook code compiles;
it is not evidence that the add-in loads in Outlook.

`.github/workflows/windows-build.yml` runs the Windows-only parts (net48 tests, VSTO build, MSI, MSI table dump) on a
GitHub-hosted Windows runner.

## Acceptance contract

The acceptance tests and fixtures are frozen. `ContractIntegrityTests` compares them with `acceptance/contract.lock`.
`build/update-contract-lock.py` exists only for the original freeze; running it to make a failing test pass is a
contract violation.
