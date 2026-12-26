<#
.SYNOPSIS
    Disabled: Chuvadi is distributed commercially and is not published to
    nuget.org (D-727).

.DESCRIPTION
    This script previously pushed the packed Chuvadi NuGet packages to a public
    feed (nuget.org by default). Chuvadi is now a commercial product with no
    public-feed distribution, so public pushing is disabled. Running this script
    refuses and does nothing.

    Distribution is instead:
      * local folder feeds — build\pack.ps1 produces the .nupkg files, then
        they are flat-copied into the local feeds (see docs\DISTRIBUTION.md);
      * GitHub release assets — build\release-assets.ps1.

    The file is kept (rather than removed) so the change is visible in history.
    Do not re-enable a public push without an explicit decision from Arun.
#>
param(
    [string] $ApiKey,
    [string] $Source,
    [string] $PackageDir,
    [switch] $DryRun
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

throw "build\publish.ps1 is disabled (D-727): Chuvadi is distributed commercially and is not published to nuget.org. Use build\pack.ps1 for the local feeds and build\release-assets.ps1 for the GitHub release assets (see docs\DISTRIBUTION.md)."
