# Verification status and evidence

Captured on 2026-11-30 in a Linux container (Ubuntu 24.04, .NET SDK 10.0.404, .NET runtime 8.0.34). No Windows
machine and no Outlook installation were available, so nothing below claims that the add-in has been loaded by Outlook
or that the MSI has been installed.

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

## Not executed (requires Windows)

| Evidence | How to produce it | Requirement levels waiting on it |
|---|---|---|
| net48 test run | `dotnet test tests/SpamFilter.Tests` on Windows (runs net8.0 and net48) or the CI workflow | REQ-10/20 on .NET Framework |
| VSTO build with signed manifests | `build\build.ps1` (Visual Studio Office workload) or `.github/workflows/windows-build.yml` | REQ-01, REQ-13 |
| MSI build and MSI table dump | same | REQ-13, REQ-22 |
| Install / upgrade / uninstall on 32-bit **and** 64-bit Outlook | `build\Test-Installation.ps1` | REQ-13, REQ-22 (level I) |
| Live Outlook + IMAP tests | `docs/INTEGRATION_TESTING.md` | REQ-01, -02, -04, -07, -12, -14, -15, -17 (level O) |

The Windows CI workflow was committed but could not be triggered: pushing the branch was refused because the Claude
GitHub App has no access to the repository in this session.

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
