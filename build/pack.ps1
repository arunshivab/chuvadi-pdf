<#
.SYNOPSIS
    Builds and packs every public Chuvadi NuGet package at a given version.

.DESCRIPTION
    Chuvadi is a general-purpose PDF library published for public consumption.
    This script produces the full set of NuGet packages (one per module, plus
    the Chuvadi.Pdf meta-package) into an output folder, ready to publish.

    Only packable projects are packed: the src/ libraries. Tests, examples,
    tools, and benchmarks are marked IsPackable=false and are skipped.
    Chuvadi.Pdf.Rendering.Wpf targets net10.0-windows and only packs on Windows.

.PARAMETER Version
    The package version, e.g. 2.8.4. Applied uniformly to every package
    (mono-versioning), so inter-package dependencies line up automatically.

.PARAMETER OutputDir
    Where the .nupkg files are written. Default: artifacts\nupkg.

.PARAMETER NoTest
    Skip the test run. By default the full test suite must pass before packing.

.PARAMETER BaselineVersion
    The previous release, e.g. 3.31.1 (3.31.2, D-221). With -BaselineDir, the
    SDK package validation compares every package against that release and
    fails the pack on any public API removed or changed since. Both must be
    given together.

.PARAMETER BaselineDir
    The folder holding the -BaselineVersion .nupkg files, normally
    C:\Users\aruns\Documents\local-nuget. Every package being packed must
    have its baseline there, or the script stops before building.

.PARAMETER AllowUntagged
    Pack from any commit, including a working tree with uncommitted changes
    (a local trial pack). Without it (3.34.0), the script packs only a clean
    working tree whose HEAD is the commit of the tag v<Version>, so every
    package names the released commit and its SourceLink points at the
    released source.

.EXAMPLE
    .\build\pack.ps1 -Version 2.8.4 -AllowUntagged

.EXAMPLE
    .\build\pack.ps1 -Version 3.31.2 -BaselineVersion 3.31.1 -BaselineDir C:\Users\aruns\Documents\local-nuget
#>
param(
    [Parameter(Mandatory = $true)] [string] $Version,
    [string] $OutputDir = "artifacts\nupkg",
    [switch] $NoTest,
    [string] $BaselineVersion = "",
    [string] $BaselineDir = "",
    [switch] $AllowUntagged
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

if (-not (Test-Path (Join-Path $root "Chuvadi.slnx"))) {
    throw "Chuvadi.slnx not found. Run from the repository (script lives in build\)."
}

if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') {
    throw "Version '$Version' is not a valid SemVer (e.g. 2.8.4 or 2.9.0-rc1)."
}

if (($BaselineVersion -eq "") -ne ($BaselineDir -eq "")) {
    throw "Give -BaselineVersion and -BaselineDir together, or neither."
}

$packArgs = @()
if ($BaselineVersion -ne "") {
    if ($BaselineVersion -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') {
        throw "Baseline version '$BaselineVersion' is not a valid SemVer."
    }

    # D-743 (F-2): ChuvadiBrandNewPackage is an internal per-project property set
    # only by a project-name condition in Directory.Build.props. If it leaks in as an
    # ambient environment variable it would (absent the props default) switch off
    # baseline comparison for EVERY package and hide real API breaks. The props now
    # default it to false so an env var cannot win, but refuse here too so a
    # baseline pack never runs with it set either way.
    if (-not [string]::IsNullOrEmpty($env:ChuvadiBrandNewPackage)) {
        throw "ChuvadiBrandNewPackage is set in the environment ('$($env:ChuvadiBrandNewPackage)'). It is an internal per-project property (Directory.Build.props), not a global switch; setting it globally would disable baseline validation for packages that have a baseline. Clear it and re-run."
    }

    $BaselineDir = (Resolve-Path $BaselineDir).Path

    # Packages introduced in this release have no previous-release baseline.
    # They opt out of baseline comparison via a project-name condition in
    # Directory.Build.props (ChuvadiBrandNewPackage=true); keep the same list here
    # so the check below does not demand a baseline file for them (D-535). Keep
    # this in step with the Directory.Build.props list. Empty since 3.37.1
    # (D-1029): every package shipped in 3.37.0, so every one has a baseline.
    $brandNewPackages = @()

    # Every packable src/ project needs its baseline package; a missing one
    # would otherwise skip that package's comparison without a word. Brand-new
    # packages are exempt (there is no previous release to compare against), and
    # so are projects held out of the release (IsPackable=false, e.g.
    # Chuvadi.Pdf.Fonts.Cjk per A1/D-815) — they are not packed, so there is
    # nothing to validate against a baseline.
    $missing = @()
    foreach ($proj in Get-ChildItem (Join-Path $root "src") -Recurse -Filter *.csproj) {
        if ($brandNewPackages -contains $proj.BaseName) { continue }
        if ((Get-Content -Raw $proj.FullName) -match '<IsPackable>\s*false\s*</IsPackable>') { continue }
        $baseline = Join-Path $BaselineDir "$($proj.BaseName).$BaselineVersion.nupkg"
        if (-not (Test-Path $baseline)) { $missing += $baseline }
    }
    if ($missing.Count -gt 0) {
        throw "Baseline packages not found:`n  $($missing -join "`n  ")"
    }
    $packArgs = @("-p:ChuvadiBaselineDir=$BaselineDir", "-p:ChuvadiBaselineVersion=$BaselineVersion")
}

# 3.34.0: a release pack comes from the tagged commit of a clean tree. The
# packages record the commit they were built from (nuspec <repository
# commit>, SourceLink); packing before the commit named the previous release.
$head = (git rev-parse HEAD).Trim()
if (-not $AllowUntagged) {
    $dirty = @(git status --porcelain)
    if ($dirty.Count -gt 0) {
        throw "The working tree has uncommitted changes. Release packs come from a clean checkout of the tag v$Version (or pass -AllowUntagged for a trial pack).`n  $($dirty -join "`n  ")"
    }
    $tagCommit = (git rev-parse -q --verify "refs/tags/v$Version^{commit}" 2>$null)
    if ([string]::IsNullOrWhiteSpace($tagCommit)) {
        throw "Tag v$Version does not exist here. Merge, tag and check out the tag first (or pass -AllowUntagged for a trial pack)."
    }
    if ($tagCommit.Trim() -ne $head) {
        throw "HEAD ($head) is not the commit of tag v$Version ($($tagCommit.Trim())). Run: git checkout v$Version"
    }
}

# CI=true turns on ContinuousIntegrationBuild (Directory.Build.props): source
# paths in the embedded PDBs become /_/... instead of this machine's folders.
$previousCi = $env:CI
$env:CI = "true"
try {

Write-Host "Chuvadi pack" -ForegroundColor Cyan
Write-Host "  Version : $Version" -ForegroundColor Gray
Write-Host "  Output  : $OutputDir" -ForegroundColor Gray
Write-Host "  Commit  : $head$(if ($AllowUntagged) { ' (untagged trial pack)' } else { " (tag v$Version)" })" -ForegroundColor Gray
if ($BaselineVersion -ne "") {
    Write-Host "  Baseline: $BaselineVersion from $BaselineDir" -ForegroundColor Gray
} else {
    Write-Host "  Baseline: none (each package is validated on its own)" -ForegroundColor Gray
}
Write-Host ""

# Chuvadi.Fonts and Chuvadi.Fonts.Liberation come from the monorepo releases,
# checked by SHA-256 (D-147, D-311).
& (Join-Path $PSScriptRoot "fetch-fonts.ps1")

# Clean build artifacts so nothing stale leaks into the packages.
# No-delete rule (D-830/D-840): this script never deletes; it moves bin/obj and any
# previous output folder aside into a _to_delete folder and prints the path, so
# they can be cleared by hand. dotnet pack recompiles regardless. The _to_delete
# folder is placed OUTSIDE the clone (in the scaffold parent, where section P
# already moves things) so it is never an untracked file inside the repo that would
# make `git status` dirty and refuse a second pack.
$trash = Join-Path (Split-Path $root -Parent) ("_to_delete\pack-" + (Get-Date -Format "yyyyMMdd-HHmmss"))
New-Item -ItemType Directory -Force -Path $trash | Out-Null

Write-Host "Moving bin/obj aside into $trash ..." -ForegroundColor Gray
Get-ChildItem -Recurse -Directory -Include bin, obj | ForEach-Object {
    Move-Item -LiteralPath $_.FullName -Destination (Join-Path $trash ([IO.Path]::GetRandomFileName()))
}

# Move any previous output directory aside (not delete it).
if (Test-Path $OutputDir) {
    Move-Item -LiteralPath $OutputDir -Destination (Join-Path $trash ("nupkg-" + [IO.Path]::GetRandomFileName()))
}
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
Write-Host "Moved aside into $trash - delete it yourself when ready." -ForegroundColor Gray

Write-Host "Building (Release)..." -ForegroundColor Gray
dotnet build Chuvadi.slnx -c Release
if ($LASTEXITCODE -ne 0) { throw "Build failed." }

if (-not $NoTest) {
    Write-Host "Testing..." -ForegroundColor Gray
    dotnet test Chuvadi.slnx -c Release --no-build
    if ($LASTEXITCODE -ne 0) { throw "Tests failed. Not packing a red build." }
}

Write-Host "Packing..." -ForegroundColor Gray
dotnet pack Chuvadi.slnx -c Release -p:Version=$Version -o $OutputDir @packArgs
if ($LASTEXITCODE -ne 0) { throw "Pack failed." }

# Consumers restore the font packages from the same feed as the Chuvadi
# packages, so the verified files are copied next to them (D-147, D-311).
Copy-Item -Path (Join-Path $root ".fonts-feed\Chuvadi.Fonts.1.2.0.nupkg") -Destination $OutputDir -Force
Copy-Item -Path (Join-Path $root ".fonts-feed\Chuvadi.Fonts.Liberation.1.0.0.nupkg") -Destination $OutputDir -Force

}
finally {
    # Restore the caller's session, even when a step above throws.
    $env:CI = $previousCi
}

$packages = Get-ChildItem $OutputDir -Filter *.nupkg
Write-Host ""
Write-Host "Produced $($packages.Count) package(s):" -ForegroundColor Green
$packages | ForEach-Object { Write-Host "  $($_.Name)" -ForegroundColor White }
Write-Host ""
Write-Host "Next: copy the packages to local-nuget, then run .\build\release-assets.ps1 -Version $Version (D-240)." -ForegroundColor Cyan
