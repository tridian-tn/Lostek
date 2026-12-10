<#
.SYNOPSIS
    Builds Lostek's release artefacts: the installer and the portable zip.

.DESCRIPTION
    Publishes Lostek as a NativeAOT exe, then packages it two ways. Both are just the one exe: it's
    self-contained, so there's no runtime to install alongside it.

    The version comes from -Version, which CI passes from the release tag. It's passed to dotnet
    publish as well, so the stamped exe, the two filenames and the release tag can't disagree. Left
    off, the build takes the 0.0.0 placeholder in Directory.Build.props: fine for checking the
    packaging works, and named so nobody mistakes it for a release.

.PARAMETER Version
    The version to build. Plain numbers, up to four parts (e.g. 1.2.3). Required for anything meant
    to be released.

.PARAMETER SkipTests
    Package without running the test suite first. For iterating on the packaging itself, and for CI,
    which runs the suite in a job of its own.

.PARAMETER RequireInstaller
    Fail rather than fall back to the zip alone when Inno Setup isn't installed. For CI and for
    building a release, where half the artefacts quietly going missing is worse than stopping.

.EXAMPLE
    ./packaging/build.ps1 -Version 0.1.0
#>
[CmdletBinding()]
param(
    [string]$Version,
    [switch]$SkipTests,
    [switch]$RequireInstaller
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $root 'artifacts'
$publish = Join-Path $artifacts 'publish'
$app = Join-Path $root 'Lostek.csproj'

function Get-ProductVersion {
    param([string]$Override)

    # Asked of MSBuild rather than parsed out of the props file, so this is the version that
    # actually stamps the exe.
    $version = if ($Override) { $Override } else { (dotnet msbuild $app -getProperty:Version -nologo).Trim() }
    if (-not $version) { throw 'Could not read <Version> from the project.' }

    # Caught here rather than by the installer compiler, which rejects a pre-release version with an
    # error pointing at a line in the .iss.
    if ($version -notmatch '^\d+(\.\d+){1,3}$') {
        throw "Version '$version' is not plain numbers; the installer cannot stamp it."
    }
    return $version
}

function Find-InnoSetup {
    $candidates = @(
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
    )
    foreach ($c in $candidates) {
        if (Test-Path -LiteralPath $c) { return $c }
    }
    return $null
}

$version = Get-ProductVersion -Override $Version
Write-Host "Lostek $version" -ForegroundColor Cyan

if ($version -eq '0.0.0') {
    Write-Warning 'No -Version given, so these are 0.0.0 dev builds. Pass -Version for anything meant to be released.'
}

if (-not $SkipTests) {
    Write-Host 'Running tests...' -ForegroundColor Cyan
    dotnet test (Join-Path $root 'Lostek.slnx')
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed; not packaging.' }
}

# The AOT linker finds the C++ build tools through vswhere, which the Visual Studio installer puts in
# its own folder and not always on PATH.
if (-not (Get-Command vswhere -ErrorAction SilentlyContinue)) {
    $installer = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer"
    if (Test-Path -LiteralPath (Join-Path $installer 'vswhere.exe')) { $env:PATH = "$installer;$env:PATH" }
}

# A stale publish directory silently ships whatever the last build left in it. -LiteralPath
# throughout, so a square bracket in a parent folder's name doesn't turn these into wildcards.
if (Test-Path -LiteralPath $publish) { Remove-Item -LiteralPath $publish -Recurse -Force }
New-Item -ItemType Directory -Path $publish -Force | Out-Null

Write-Host 'Publishing...' -ForegroundColor Cyan
$publishArgs = @('publish', $app, '-c', 'Release', '-r', 'win-x64', '-o', $publish, '--nologo', '--verbosity', 'quiet')
if ($Version) { $publishArgs += "-p:Version=$version" }

dotnet @publishArgs
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }

$exe = Join-Path $publish 'Lostek.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw "Publish succeeded but $exe is not there." }

# The portable zip: the exe, and the default highlight rules, settings and saved searches beside it.
# Config files next to the exe are the ones Lostek uses, so a portable copy keeps them with it rather
# than in %APPDATA%.
$portable = Join-Path $artifacts 'portable'
if (Test-Path -LiteralPath $portable) { Remove-Item -LiteralPath $portable -Recurse -Force }
New-Item -ItemType Directory -Path $portable -Force | Out-Null
Copy-Item -LiteralPath $exe -Destination $portable
foreach ($config in 'highlight.txt', 'settings.txt', 'searches.txt') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $config) -Destination $portable
}

$zip = Join-Path $artifacts "Lostek-$version-portable.zip"
if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }

# Through .NET rather than Compress-Archive, which takes its paths as wildcard patterns.
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($portable, $zip)
Write-Host "  portable  $zip" -ForegroundColor Green

$iscc = Find-InnoSetup
if (-not $iscc) {
    if ($RequireInstaller) {
        throw 'Inno Setup 6 not found and -RequireInstaller was given. Looked in Program Files, Program Files (x86) and LocalAppData.'
    }

    Write-Warning 'Inno Setup 6 not found, so only the portable zip was built.'
    Write-Warning 'Install it with:  winget install JRSoftware.InnoSetup'
    return
}

Write-Host 'Building the installer...' -ForegroundColor Cyan
$isccArgs = @("/DAppVersion=$version", "/DPublishDir=$publish", (Join-Path $PSScriptRoot 'Lostek.iss'))

& $iscc $isccArgs | Out-String -Stream |
    Where-Object { $_ -match 'error|warning' } | ForEach-Object { Write-Host $_ }
if ($LASTEXITCODE -ne 0) { throw 'Installer build failed.' }

# Asked for rather than assumed: a compiler that returns nought having written the installer
# somewhere else would leave a release with only a zip in it.
$setup = Join-Path $artifacts "Lostek-$version-setup.exe"
if (-not (Test-Path -LiteralPath $setup)) { throw "The installer compiled but $setup is not there." }
Write-Host "  installer $setup" -ForegroundColor Green

Get-Item -LiteralPath $zip, $setup | ForEach-Object {
    '{0,-32} {1,8:N0} KB' -f $_.Name, ($_.Length / 1KB)
}
