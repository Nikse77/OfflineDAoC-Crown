# Version counter helper (owner 2026-11-23).
#
# The product version is VERSION (base, e.g. 0.2) plus the component's build counter:
#   server     -> 0.2.<VERSION.SERVER>
#   dashboard  -> 0.2.<VERSION.DASHBOARD>   (the web dashboard)
#   client     -> 0.2.<VERSION.CLIENT>      (the client-only program, independent since owner 2026-12-02)
#   studio     -> 0.2.<VERSION.STUDIO>      (Armor Set Studio, independent since owner 2026-12-12)
#
# Every installation bumps the installed component's counter by one:
#   .\version.ps1 bump -Component server
#   .\version.ps1 bump -Component dashboard
#   .\version.ps1 bump -Component client
#   .\version.ps1 bump -Component studio
#   .\version.ps1 bump -Component both      # server and dashboard
#   .\version.ps1 bump -Component all       # server, dashboard, client and studio
#
# When the owner says to increase or set the version to a new number, close the current version:
#   .\version.ps1 increase                 # next minor, e.g. 0.1 -> 0.2
#   .\version.ps1 set -Next 1.0            # explicit new base
# The close creates the git tag v<current base> at HEAD (the last commit of the closed version),
# resets all the counters to 0 and writes the new base. Commit the version change afterwards and
# push the branch and the tag.
[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [ValidateSet('show', 'bump', 'set', 'increase')]
    [string]$Action = 'show',

    [ValidateSet('server', 'dashboard', 'client', 'studio', 'both', 'all')]
    [string]$Component = 'both',

    [string]$Next
)

$ErrorActionPreference = 'Stop'
$Repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$VersionFile = Join-Path $Repo 'VERSION'
$ServerFile = Join-Path $Repo 'VERSION.SERVER'
$DashboardFile = Join-Path $Repo 'VERSION.DASHBOARD'
$ClientFile = Join-Path $Repo 'VERSION.CLIENT'
$StudioFile = Join-Path $Repo 'VERSION.STUDIO'

function Read-Text([string]$Path) { [System.IO.File]::ReadAllText($Path).Trim() }
function Write-Text([string]$Path, [string]$Text) { [System.IO.File]::WriteAllText($Path, $Text + [Environment]::NewLine) }

function Read-Counter([string]$Path) {
    $raw = Read-Text $Path
    $value = 0
    if (-not [int]::TryParse($raw, [ref]$value) -or $value -lt 0) {
        throw "Invalid build counter in $Path`: '$raw'"
    }
    return $value
}

function Show-Versions {
    $base = Read-Text $VersionFile
    $server = Read-Counter $ServerFile
    $dashboard = Read-Counter $DashboardFile
    $client = Read-Counter $ClientFile
    $studio = Read-Counter $StudioFile
    "base        $base"
    "server      $base.$server"
    "dashboard   $base.$dashboard"
    "client      $base.$client"
    "studio      $base.$studio"
}

function Assert-CleanWorkingTree {
    $dirty = & git -C $Repo status --porcelain
    if ($dirty) {
        throw "The working tree is not clean. Commit the current change before closing the version."
    }
}

function Bump-Counter([string]$Name) {
    switch ($Name) {
        'server' {
            $value = (Read-Counter $ServerFile) + 1
            Write-Text $ServerFile $value
        }
        'dashboard' {
            $value = (Read-Counter $DashboardFile) + 1
            Write-Text $DashboardFile $value
        }
        'client' {
            $value = (Read-Counter $ClientFile) + 1
            Write-Text $ClientFile $value
        }
        'studio' {
            $value = (Read-Counter $StudioFile) + 1
            Write-Text $StudioFile $value
        }
        default { throw "Unknown component '$Name'." }
    }
}

function Close-Version([string]$NewBase) {
    if ($NewBase -notmatch '^\d+\.\d+$') {
        throw "The new version must be major.minor, for example 0.2 or 1.0."
    }
    $base = Read-Text $VersionFile
    if ($NewBase -eq $base) {
        throw "Version $NewBase is already the current base."
    }

    Assert-CleanWorkingTree
    $server = Read-Counter $ServerFile
    $dashboard = Read-Counter $DashboardFile
    $client = Read-Counter $ClientFile
    $studio = Read-Counter $StudioFile
    $tag = "v$base"
    $existing = & git -C $Repo tag --list $tag
    if ($existing) {
        throw "Tag $tag already exists."
    }

    & git -C $Repo tag -a $tag -m "Closed version $base (server $base.$server, dashboard $base.$dashboard, client $base.$client, studio $base.$studio)"
    if ($LASTEXITCODE -ne 0) {
        throw "git tag failed with exit code $LASTEXITCODE."
    }

    Write-Text $VersionFile $NewBase
    Write-Text $ServerFile 0
    Write-Text $DashboardFile 0
    Write-Text $ClientFile 0
    Write-Text $StudioFile 0
    "Tagged $tag at HEAD (server $base.$server, dashboard $base.$dashboard, client $base.$client, studio $base.$studio)."
    "Base is now $NewBase; build counters reset to 0."
    "Commit the version change, then push the branch and the tag."
}

switch ($Action) {
    'show' { Show-Versions }
    'bump' {
        switch ($Component) {
            'all' {
                Bump-Counter 'server'
                Bump-Counter 'dashboard'
                Bump-Counter 'client'
                Bump-Counter 'studio'
            }
            'both' {
                Bump-Counter 'server'
                Bump-Counter 'dashboard'
            }
            default { Bump-Counter $Component }
        }
        Show-Versions
    }
    'set' {
        if (-not $Next) { throw "The set action needs -Next <major.minor>." }
        Close-Version $Next
    }
    'increase' {
        $base = Read-Text $VersionFile
        $parts = $base.Split('.')
        $next = "$($parts[0]).$([int]$parts[1] + 1)"
        Close-Version $next
    }
}
