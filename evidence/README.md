# Verification status and evidence

Captured on 2026-11-30/12-01 in a Linux container (Ubuntu 24.04, .NET SDK 10.0.404) and on GitHub-hosted Windows
runners (Windows Server 2025, Visual Studio Enterprise 2026 with the Office workload). No machine with Outlook was
available, so nothing below claims that the add-in has been loaded by Outlook or that the MSI has been installed.

## Executed here

| Evidence | File | Result |
|---|---|---|
| Acceptance + unit tests, net8.0 (156 tests: 106 frozen acceptance, 50 unit) | `test-run-linux-net8.log`, `test-results/spamfilter-tests-net8.trx` | **156 passed, 0 failed, 0 skipped** |
| Frozen corpus scores (rules-only and trained) | `corpus-scores.md` | all 16 test messages match `tests/Fixtures/corpus/expected.json` |
| Frozen contract integrity | `contract-integrity.txt` | 69/69 frozen files unchanged; only the freeze commit touched them |
| Build of Core, Storage, UI (WPF/BAML), tests, integration-test project, compile check | `build-portable-linux.log` | succeeded, 0 errors |
| Outlook add-in sources compiled against Outlook/Office PIAs | `outlook-compile-check-linux.log` | succeeded, 0 warnings, 0 errors (VSTO host item excluded) |
| WiX MSI build attempt | `wix-linux-attempt.log` | **not possible here**: WiX 5 refuses to run on non-Windows hosts |
| Commit → file → requirement map | `implementation-map.md` | generated from git |
| Toolchain | `environment.txt` | |

## Executed on Windows (GitHub Actions, run 46562303730)

Log: `windows-ci-run-46562303730.log`; MSI and decompiled package are attached to the run as artifact `spamfilter-windows`.

| Evidence | Result |
|---|---|
| Acceptance + unit tests, net8.0 | **156 passed, 0 failed** |
| Acceptance + unit tests, net48 (.NET Framework, as hosted by Outlook) | **155 passed, 0 failed** (REQ-10's runtime network listener is .NET 8 only) |
| Outlook integration tests | build; **8 skipped** (no Outlook on the runner — not counted as passed) |
| VSTO add-in build with signed `.vsto` / `.dll.manifest` (MSBuild, VS 2026) | succeeded; build script verified add-in, manifests, all assemblies and x86/x64 native SQLite |
| WiX 5 MSI build | succeeded (`SpamFilterForOutlook-1.0.0.msi`); validation warnings ICE80 (intentional 64-bit registry searches from a 32-bit package) and ICE60 (no language on DLL file entries) |
| Decompiled MSI | perUser scope; HKCU-only registry writes (add-in registration LoadBehavior=3 + vstolocal manifest, inclusion list with signing key, install info); 3 launch conditions; MajorUpgrade; 19 files |

## Not executed (requires Windows with Outlook)

| Evidence | How to produce it | Requirement levels waiting on it |
|---|---|---|
| Install / upgrade / uninstall on 32-bit **and** 64-bit Outlook | `build\Test-Installation.ps1` | REQ-13, REQ-22 (level I) |
| Live Outlook + IMAP tests | `docs/INTEGRATION_TESTING.md` | REQ-01, -02, -04, -07, -12, -14, -15, -17 (level O) |

Windows CI defects found and fixed on the way to the green run (each is a separate commit):
1. net48: 59 failures because the test host shadow-copies assemblies and SQLitePCLRaw's bundle only searched next to
   the copy for `e_sqlite3.dll`. Fixed in Storage (`SqliteBootstrap`), since Office hosts can shadow-copy as well.
2. NuGet NU1903: `SQLitePCLRaw.lib.e_sqlite3` 2.1.6 has a known high-severity vulnerability. Upgraded to
   Microsoft.Data.Sqlite.Core 10.0.15 / SQLitePCLRaw 2.1.14; `dotnet list package --vulnerable` reports none.
3. net48: a unit test (not product code) built a path containing NUL, which .NET Framework rejects.
4. VSTO manifest task needs the VSTO runtime on the build machine (installed in CI; see docs/BUILD.md).
5. WiX WIX0091: duplicate SetProperty action ids in Package.wxs.

## Deviations and notes recorded during implementation

* **Frozen REQ-10/20 test used an API that does not exist** (`MetadataReader.ModuleReferences`). The frozen file was
  not edited. A C# 14 extension property in test support (`TestSupport/MetadataReaderCompatibility.cs`) supplies the
  member by enumerating the ModuleRef metadata table, which is what the assertion intends. Consequence: building the
  tests requires the .NET 10 SDK (`global.json`).
* **REQ-10 runtime listener and the test host.** The process-wide network event listener also observed the test host's
  own result-reporting sockets when test collections ran in parallel (the test passed alone). Test collections now run
  sequentially (`xunit.runner.json`); the assertion is unchanged.
* **REQ-19 first failed** because the Bayesian evidence saturated numerically (chi-square ≈ 1 and a hard log-odds clamp
  plus score rounding), so training a further spam example did not change a high score. Fixed in the engine:
  log-odds are computed from both chi-square tails without cancellation, a logarithmic soft cap replaces the clamp, and
  scores are no longer rounded internally.
* The Ribbon originally used `getEnabled`; it was removed because Office caches the result and the add-in did not
  invalidate it on selection changes. Commands validate the selection instead.
* `tools/OutlookCompileCheck` references the `MicrosoftOfficeCore` NuGet package (office.dll PIA, community upload) for
  compilation only; the shipped add-in references the Office PIA installed with Visual Studio's Office workload.
