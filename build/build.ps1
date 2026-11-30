<#
.SYNOPSIS
  Builds, tests, signs and packages Spam Filter for Outlook on a Windows build machine.

.DESCRIPTION
  1. Runs the automated test suite (net8.0 and net48).
  2. Obtains the manifest signing certificate (existing thumbprint, a .pfx file, or a new self-signed
     code-signing certificate in Cert:\CurrentUser\My).
  3. Builds the VSTO add-in with MSBuild from Visual Studio (Office/SharePoint development workload) and signs the
     VSTO deployment and application manifests.
  4. Writes the certificate's public key for the VSTO inclusion list and builds the per-user MSI with WiX 5.
  5. Copies the MSI, SHA-256 checksum and build log to .\artifacts.

.EXAMPLE
  .\build\build.ps1
.EXAMPLE
  .\build\build.ps1 -CertificateThumbprint 0123456789ABCDEF0123456789ABCDEF01234567 -Version 1.0.1
#>
[CmdletBinding()]
param(
    [string] $Configuration = 'Release',
    [string] $Version = '1.0.0',
    [string] $CertificateThumbprint,
    [string] $CertificatePath,
    [SecureString] $CertificatePassword,
    [switch] $SkipTests
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $root 'artifacts'
New-Item -ItemType Directory -Force -Path $artifacts | Out-Null
$log = Join-Path $artifacts "build-$(Get-Date -Format yyyyMMdd-HHmmss).log"
Start-Transcript -Path $log | Out-Null

function Invoke-Checked([string] $File, [string[]] $Arguments) {
    Write-Host ">> $File $($Arguments -join ' ')"
    & $File @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$File failed with exit code $LASTEXITCODE" }
}

try {
    # --- Tools -------------------------------------------------------------------------------------------------
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (-not (Test-Path $vswhere)) { throw 'vswhere.exe not found. Install Visual Studio 2022/2026 or Build Tools with the Office/SharePoint development workload.' }
    $msbuild = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.Sharepoint.Tools -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
    if (-not $msbuild) {
        $msbuild = & $vswhere -latest -products * -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
        Write-Warning 'The Office/SharePoint development workload was not detected; the VSTO build may fail.'
    }
    if (-not $msbuild) { throw 'MSBuild.exe not found.' }
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'The .NET SDK (10.0 or later) is required: https://dotnet.microsoft.com/download' }

    # --- Tests -------------------------------------------------------------------------------------------------
    if (-not $SkipTests) {
        $results = Join-Path $artifacts 'test-results'
        Invoke-Checked dotnet @('test', (Join-Path $root 'tests\SpamFilter.Tests\SpamFilter.Tests.csproj'), '-c', $Configuration,
            '--logger', 'trx', '--logger', 'console;verbosity=normal', '--results-directory', $results)
    }

    # --- Signing certificate -----------------------------------------------------------------------------------
    $cert = $null
    if ($CertificatePath) {
        $flags = [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]'PersistKeySet,UserKeySet'
        $cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($CertificatePath, $CertificatePassword, $flags)
        $store = New-Object System.Security.Cryptography.X509Certificates.X509Store('My', 'CurrentUser')
        $store.Open('ReadWrite'); $store.Add($cert); $store.Close()
    } elseif ($CertificateThumbprint) {
        $cert = Get-Item "Cert:\CurrentUser\My\$CertificateThumbprint"
    } else {
        $cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert | Where-Object { $_.Subject -eq 'CN=SpamFilter for Outlook (manifest signing)' -and $_.NotAfter -gt (Get-Date).AddDays(30) } | Select-Object -First 1
        if (-not $cert) {
            Write-Host 'Creating a self-signed manifest signing certificate (trusted on clients through the VSTO inclusion list written by the installer).'
            $cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject 'CN=SpamFilter for Outlook (manifest signing)' `
                -CertStoreLocation Cert:\CurrentUser\My -KeyExportPolicy Exportable -KeySpec Signature -KeyLength 3072 `
                -HashAlgorithm SHA256 -NotAfter (Get-Date).AddYears(5)
        }
    }
    Write-Host "Manifest signing certificate: $($cert.Subject) [$($cert.Thumbprint)]"

    # --- VSTO add-in -------------------------------------------------------------------------------------------
    $addInProject = Join-Path $root 'src\SpamFilter.Outlook\SpamFilter.Outlook.csproj'
    Invoke-Checked $msbuild @($addInProject, '/restore', '/m', "/p:Configuration=$Configuration", "/p:ManifestCertificateThumbprint=$($cert.Thumbprint)",
        "/p:ApplicationVersion=$Version.0", '/v:minimal', '/nologo')
    $addInDir = Join-Path $root "src\SpamFilter.Outlook\bin\$Configuration"
    foreach ($required in 'SpamFilter.Outlook.dll', 'SpamFilter.Outlook.vsto', 'SpamFilter.Outlook.dll.manifest', 'SpamFilter.Core.dll', 'SpamFilter.Storage.dll', 'SpamFilter.UI.dll', 'Microsoft.Data.Sqlite.dll') {
        if (-not (Test-Path (Join-Path $addInDir $required))) { throw "Build output is missing $required" }
    }
    foreach ($rid in 'win-x86', 'win-x64') {
        if (-not (Test-Path (Join-Path $addInDir "runtimes\$rid\native\e_sqlite3.dll"))) { throw "Native SQLite for $rid is missing from the build output" }
    }

    # --- Installer ---------------------------------------------------------------------------------------------
    # Raw XML inside a processing instruction (entities are not decoded there); the RSA key XML contains no quotes.
    $publicKey = $cert.PublicKey.Key.ToXmlString($false)
    $wxi = @"
<?xml version="1.0" encoding="utf-8"?>
<Include>
  <?define ManifestPublicKey = "$publicKey" ?>
</Include>
"@
    Set-Content -Path (Join-Path $root 'src\SpamFilter.Installer\Generated\Signing.wxi') -Value $wxi -Encoding UTF8
    Invoke-Checked dotnet @('build', (Join-Path $root 'src\SpamFilter.Installer\SpamFilter.Installer.wixproj'), '-c', $Configuration,
        "-p:AddInDir=$addInDir", "-p:ProductVersion=$Version")
    $msi = Join-Path $root "src\SpamFilter.Installer\bin\$Configuration\SpamFilterForOutlook.msi"
    $target = Join-Path $artifacts "SpamFilterForOutlook-$Version.msi"
    Copy-Item $msi $target -Force
    $hash = (Get-FileHash $target -Algorithm SHA256).Hash
    Set-Content -Path "$target.sha256" -Value "$hash  $(Split-Path -Leaf $target)"
    Write-Host "Installer: $target"
    Write-Host "SHA-256:   $hash"
}
finally {
    Stop-Transcript | Out-Null
}
