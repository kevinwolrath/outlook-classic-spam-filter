<#
.SYNOPSIS
  REQ-13 / REQ-22 installation evidence: installs, verifies, optionally upgrades, and uninstalls the MSI on a Windows
  workstation with classic Outlook, and writes a log to .\evidence.

.DESCRIPTION
  Steps (each recorded as PASS/FAIL):
    1. Detect classic Outlook and its architecture (x86/x64).
    2. Silent per-user install (msiexec /i /qn).
    3. Verify files, HKCU add-in registration (LoadBehavior=3, Manifest) and VSTO inclusion-list entry.
    4. Start Outlook and verify COMAddIn "SpamFilter.Outlook" is connected and its automation object reports loaded.
    5. Seed a setting through the automation object, then (optional) upgrade with -UpgradeMsi and verify the setting
       and the data folder survived.
    6. Silent uninstall; verify registration and program files are gone and %LOCALAPPDATA%\SpamFilter is kept.
  Run once on 32-bit Outlook and once on 64-bit Outlook to cover both architectures.

.EXAMPLE
  .\build\Test-Installation.ps1 -Msi .\artifacts\SpamFilterForOutlook-1.0.0.msi -UpgradeMsi .\artifacts\SpamFilterForOutlook-1.0.1.msi
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Msi,
    [string] $UpgradeMsi,
    [int] $OutlookStartTimeoutSeconds = 180
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$evidence = Join-Path $root 'evidence'
New-Item -ItemType Directory -Force -Path $evidence | Out-Null
$stamp = Get-Date -Format yyyyMMdd-HHmmss
$logFile = Join-Path $evidence "installation-$stamp.log"
$results = New-Object System.Collections.Generic.List[string]

function Log([string] $message) {
    $line = "$(Get-Date -Format o) $message"
    Write-Host $line
    Add-Content -Path $logFile -Value $line
}

function Check([string] $name, [scriptblock] $test) {
    try {
        $ok = & $test
        if ($ok) { Log "PASS  $name"; $results.Add("PASS $name") } else { Log "FAIL  $name"; $results.Add("FAIL $name") }
    } catch {
        Log "FAIL  $name : $($_.Exception.Message)"; $results.Add("FAIL $name")
    }
}

function Get-OutlookPlatform {
    $c2r = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Office\ClickToRun\Configuration' -ErrorAction SilentlyContinue
    if ($c2r -and $c2r.Platform) { return "$($c2r.Platform) (Click-to-Run)" }
    foreach ($key in 'HKLM:\SOFTWARE\Microsoft\Office\16.0\Outlook', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Office\16.0\Outlook') {
        $p = Get-ItemProperty $key -ErrorAction SilentlyContinue
        if ($p -and $p.Bitness) { return "$($p.Bitness) (MSI)" }
    }
    return $null
}

function Stop-Outlook {
    $proc = Get-Process OUTLOOK -ErrorAction SilentlyContinue
    if ($proc) {
        try { [Runtime.InteropServices.Marshal]::GetActiveObject('Outlook.Application').Quit() } catch { }
        $proc | Wait-Process -Timeout 60 -ErrorAction SilentlyContinue
        Get-Process OUTLOOK -ErrorAction SilentlyContinue | Stop-Process -Force
    }
}

function Get-AddInAutomation {
    $deadline = (Get-Date).AddSeconds($OutlookStartTimeoutSeconds)
    if (-not (Get-Process OUTLOOK -ErrorAction SilentlyContinue)) { Start-Process outlook.exe }
    while ((Get-Date) -lt $deadline) {
        try {
            $app = [Runtime.InteropServices.Marshal]::GetActiveObject('Outlook.Application')
            $addin = $app.COMAddIns.Item('SpamFilter.Outlook')
            if ($addin.Connect -and $addin.Object) { return $addin }
        } catch { }
        Start-Sleep -Seconds 3
    }
    throw 'Outlook did not load the add-in in time (check File > Options > Add-ins > COM Add-ins and Disabled Items).'
}

$addinKey = 'HKCU:\Software\Microsoft\Office\Outlook\Addins\SpamFilter.Outlook'
$inclusionRoot = 'HKCU:\Software\Microsoft\VSTO\Security\Inclusion'
$dataDir = Join-Path $env:LOCALAPPDATA 'SpamFilter'

Log "Machine: $env:COMPUTERNAME  OS: $([Environment]::OSVersion.VersionString)  64-bit OS: $([Environment]::Is64BitOperatingSystem)"
$platform = Get-OutlookPlatform
Check "Classic Outlook detected ($platform)" { $null -ne $platform }

Stop-Outlook
Log "Installing $Msi"
$p = Start-Process msiexec.exe -ArgumentList @('/i', "`"$((Resolve-Path $Msi).Path)`"", '/qn', '/l*v', "`"$evidence\msi-install-$stamp.log`"") -Wait -PassThru
Check 'msiexec install exit code 0' { $p.ExitCode -eq 0 }

$installInfo = Get-ItemProperty 'HKCU:\Software\SpamFilterForOutlook' -ErrorAction SilentlyContinue
$installDir = if ($installInfo) { $installInfo.InstallFolder } else { $null }
Check "Install folder recorded ($installDir)" { $installDir -and (Test-Path $installDir) }
Check 'Add-in files present' { (Test-Path (Join-Path $installDir 'SpamFilter.Outlook.dll')) -and (Test-Path (Join-Path $installDir 'SpamFilter.Outlook.vsto')) -and (Test-Path (Join-Path $installDir 'runtimes\win-x64\native\e_sqlite3.dll')) -and (Test-Path (Join-Path $installDir 'runtimes\win-x86\native\e_sqlite3.dll')) }
Check 'HKCU add-in registration LoadBehavior=3' { (Get-ItemProperty $addinKey).LoadBehavior -eq 3 }
Check 'HKCU add-in Manifest uses vstolocal' { (Get-ItemProperty $addinKey).Manifest -like 'file:///*SpamFilter.Outlook.vsto|vstolocal' }
Check 'VSTO inclusion-list entry present' { @(Get-ChildItem $inclusionRoot -ErrorAction SilentlyContinue | Where-Object { (Get-ItemProperty $_.PSPath).Url -like '*SpamFilter.Outlook.vsto' }).Count -eq 1 }
Check 'No machine-wide add-in registration' { -not (Test-Path 'HKLM:\Software\Microsoft\Office\Outlook\Addins\SpamFilter.Outlook') }

$addin = $null
Check 'Outlook loads add-in (COMAddIn.Connect)' { $script:addin = Get-AddInAutomation; $script:addin.Connect }
if ($addin) {
    $status = $addin.Object.GetStatus() | ConvertFrom-Json
    Log "Add-in status: $($addin.Object.GetStatus())"
    Check "Add-in started in $(if ($status.process64Bit) { '64' } else { '32' })-bit Outlook" { $status.loaded }
    Check 'Ribbon loaded' { $status.ribbonLoaded }
    $addin.Object.SetSpamThreshold(86)
}

if ($UpgradeMsi) {
    Stop-Outlook
    Log "Upgrading with $UpgradeMsi"
    $p = Start-Process msiexec.exe -ArgumentList @('/i', "`"$((Resolve-Path $UpgradeMsi).Path)`"", '/qn', '/l*v', "`"$evidence\msi-upgrade-$stamp.log`"") -Wait -PassThru
    Check 'msiexec upgrade exit code 0' { $p.ExitCode -eq 0 }
    Check 'Data folder kept after upgrade' { Test-Path (Join-Path $dataDir 'spamfilter.db') }
    Check 'Settings kept after upgrade (spam threshold 86)' { $script:addin = Get-AddInAutomation; ($script:addin.Object.GetStatus() | ConvertFrom-Json).spamThreshold -eq 86 }
}
if ($addin) { $addin.Object.SetSpamThreshold(85) }

Stop-Outlook
Log 'Uninstalling'
$p = Start-Process msiexec.exe -ArgumentList @('/x', "`"$((Resolve-Path ($(if ($UpgradeMsi) { $UpgradeMsi } else { $Msi }))).Path)`"", '/qn', '/l*v', "`"$evidence\msi-uninstall-$stamp.log`"") -Wait -PassThru
Check 'msiexec uninstall exit code 0' { $p.ExitCode -eq 0 }
Check 'Add-in registration removed' { -not (Test-Path $addinKey) }
Check 'Inclusion-list entry removed' { @(Get-ChildItem $inclusionRoot -ErrorAction SilentlyContinue | Where-Object { (Get-ItemProperty $_.PSPath).Url -like '*SpamFilter.Outlook.vsto' }).Count -eq 0 }
Check 'Program files removed' { -not (Test-Path (Join-Path $installDir 'SpamFilter.Outlook.dll')) }
Check 'User data kept (%LOCALAPPDATA%\SpamFilter)' { Test-Path (Join-Path $dataDir 'spamfilter.db') }

$failed = @($results | Where-Object { $_ -like 'FAIL*' }).Count
Log "Summary: $($results.Count - $failed) passed, $failed failed. Outlook platform: $platform"
if ($failed -gt 0) { exit 1 }
