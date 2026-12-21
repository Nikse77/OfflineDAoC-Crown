# One installation step for the server, the dashboard, the client-only program and Armor Set Studio (owner 2026-11-23;
# client component 2026-12-02, studio component 2026-12-12).
#
# The owner says "installa"; the assistant decides which components changed (see -Detect) and runs:
#   .\install.ps1 -Components server
#   .\install.ps1 -Components dashboard
#   .\install.ps1 -Components client
#   .\install.ps1 -Components studio    # Armor Set Studio alone: leaves the server and the dashboard as they are
#   .\install.ps1 -Components both      # server and dashboard
#   .\install.ps1 -Components all       # server, dashboard, client and studio
#
# What it does, in order:
#   1. requires a clean working tree (the change being installed is committed);
#   2. bumps the counters of the components being installed and commits the version;
#   3. stops the server when the server is being installed, and closes the dashboard when the dashboard is being installed (a dashboard
#      install leaves a running server alone; a client-only install leaves both running, since the dashboard serves the client files;
#      a studio install leaves both running and stops when Armor Set Studio is open);
#   4. builds the server and runs the tests that the changed files can affect (all of them with -AllTests, or when the mapping from
#      files to tests cannot be trusted; -Detect prints the choice), runs the dashboard's own tests (source/tools/OfflineDaoc.Dashboard.Tests,
#      before anything is closed) for a dashboard or client install, and builds the dashboard and/or the client;
#   5. copies the build (server dll/pdb to the three folders, plus CoreBase/CoreDatabase/CoreServer when their source
#      changed; dashboard and/or client), never over a running process; a server install also copies the four text files of the
#      repository root that the playable folder carries (QUICK COMMANDS.txt, ALL SERVER COMMANDS.txt, THIRD_PARTY.md, LICENSE);
#   6. checks the product version and the hashes of every copy;
#   7. reopens the dashboard and starts the server for a server/dashboard/all install, unless -NoStart is given;
#   8. pushes main (unless -NoPush).
#
# -Detect is read-only: it compares the installed builds with HEAD and prints a recommendation, then exits.
#
# The build number is never typed by hand: version.ps1 adds one to VERSION.SERVER / VERSION.DASHBOARD / VERSION.CLIENT / VERSION.STUDIO
# and Version.props turns it into 0.2.<counter>. A failed build keeps the number (owner 2026-11-23): skipped
# numbers are accepted, simpler than reverting a commit.
#
# Exit codes: 0 ok, 2 usage, 10 dirty tree, 11 process state, 12 build, 13 tests, 14 version,
#             15 copy/hash, 16 dashboard, 17 server start, 18 push.

[CmdletBinding()]
param(
    [ValidateSet('server', 'dashboard', 'client', 'studio', 'both', 'all')]
    [string]$Components,

    [switch]$Detect,
    [switch]$NoStart,
    [switch]$NoPush,
    [switch]$AllTests,

    [string]$Playable
)

$ErrorActionPreference = 'Stop'
$Repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
if ($Playable) { $Play = $Playable } else { $Play = Join-Path (Split-Path $Repo -Parent) 'playable' }

$ServerDir = Join-Path $Play 'runtime/server'
$DashboardDir = Join-Path $Play 'runtime/dashboard'
$ClientDir = Join-Path $Play 'runtime/dashboard-client'
# Owner 2026-12-12: Armor Set Studio, its own component "studio" with its own version (VERSION.STUDIO).
$ArmorStudioDir = Join-Path $Play 'runtime/armor-set-studio'
$VersionScript = Join-Path $PSScriptRoot 'version.ps1'

# The text files at the root of the playable folder (owner 2026-11-25): the repository copy is the current one, the playable copy is
# only a delivery of it, so a server install overwrites them. Account, ruleset and server-address files are not here: they are the
# player's own settings.
$PlayableDocuments = @('QUICK COMMANDS.txt', 'ALL SERVER COMMANDS.txt', 'THIRD_PARTY.md', 'LICENSE')

# Files of the dashboard project that the client-only project compiles or embeds (see its .csproj). A change
# here needs the client rebuilt and installed too, even though it lives under the dashboard folder.
$ClientSharedDesktopPaths = @(
    'source/tools/OfflineDaoc.Dashboard.Desktop/app.manifest',
    'source/tools/OfflineDaoc.Dashboard.Desktop/app.ico',
    'source/tools/OfflineDaoc.Dashboard.Desktop/Theme.xaml',
    'source/tools/OfflineDaoc.Dashboard.Desktop/logo.png',
    'source/tools/OfflineDaoc.Dashboard.Desktop/Core/Install.cs',
    'source/tools/OfflineDaoc.Dashboard.Desktop/Core/ClientLauncher.cs',
    'source/tools/OfflineDaoc.Dashboard.Desktop/Core/ServerAddress.cs',
    'source/tools/OfflineDaoc.Dashboard.Desktop/Core/ClientCredentials.cs',
    'source/tools/OfflineDaoc.Dashboard.Desktop/Shared/PortableCredentials.cs',
    'source/tools/OfflineDaoc.Dashboard.Desktop/Shared/ClientSessionDiagnostics.cs',
    'source/tools/OfflineDaoc.Dashboard.Desktop/Shared/GameExecutable.cs',
    'source/tools/OfflineDaoc.Dashboard.Desktop/Shared/AppVersion.cs',
    'source/tools/OfflineDaoc.Dashboard.Desktop/Shared/ClientUpdate.cs',
    'source/tools/OfflineDaoc.Dashboard.Desktop/Shared/GameClientUpdate.cs',
    'source/tools/OfflineDaoc.Dashboard.Desktop/Shared/SingleInstanceGuard.cs'
)

function Log([string]$Message) {
    Write-Host ("[{0:HH:mm:ss}] {1}" -f (Get-Date), $Message)
}

function Die([int]$Code, [string]$Message) {
    Write-Host ("[{0:HH:mm:ss}] ERROR: {1}" -f (Get-Date), $Message)
    exit $Code
}

function Read-Text([string]$Path) {
    return [System.IO.File]::ReadAllText($Path).Trim()
}

function Get-ProductVersion([string]$Path) {
    if (-not (Test-Path $Path)) { return $null }
    return [System.Diagnostics.FileVersionInfo]::GetVersionInfo($Path).ProductVersion
}

function Get-ProductCommit([string]$Path) {
    $product = Get-ProductVersion $Path
    if (-not $product) { return $null }
    $plus = $product.IndexOf('+')
    if ($plus -lt 0 -or $plus -ge $product.Length - 1) { return $null }
    $commit = $product.Substring($plus + 1)
    $dot = $commit.IndexOf('.')
    if ($dot -ge 0) { $commit = $commit.Substring(0, $dot) }
    if ($commit.Length -gt 8) { $commit = $commit.Substring(0, 8) }
    return $commit
}

function Assert-ProductVersion([string]$Path, [string]$Expected, [string]$What) {
    $product = Get-ProductVersion $Path
    if (-not $product -or -not $product.StartsWith($Expected + '+', [System.StringComparison]::Ordinal)) {
        Die 14 ("{0} reports '{1}', expected {2}+<commit>" -f $What, $product, $Expected)
    }
    Log ("{0}: {1}" -f $What, $product)
}

function Get-ChangedFiles([string]$Commit) {
    if (-not $Commit) { return $null }
    $output = & git -C $Repo diff --name-only "$Commit..HEAD" 2>$null
    if ($LASTEXITCODE -ne 0) { return $null }
    # The comma keeps an empty list from collapsing to $null, which the caller reads as "commit not in this history".
    if (-not $output) { return ,@() }
    return ,@($output)
}

function Test-RelevantPath([string]$Component, [string]$Path) {
    $p = $Path -replace '\\', '/'
    # The version base and the shared props affect every component; each build counter only its own component
    # (a server install bumps VERSION.SERVER and must not make the dashboard look out of date).
    if ($p -eq 'Version.props' -or $p -eq 'VERSION') {
        return $true
    }
    if ($p -eq 'VERSION.SERVER') { return ($Component -eq 'server') }
    if ($p -eq 'VERSION.DASHBOARD') { return ($Component -eq 'dashboard') }
    if ($p -eq 'VERSION.CLIENT') { return ($Component -eq 'client') }
    if ($p -eq 'VERSION.STUDIO') { return ($Component -eq 'studio') }
    # Text files for people and the tests are not part of what is installed (owner 2026-11-24): changing them is no reason to install.
    # (A test change is still run when the server is installed for another reason.)
    if ($p -like '*.md') { return $false }
    if ($Component -eq 'server') {
        return $p.StartsWith('source/server/', [System.StringComparison]::Ordinal) -and
               -not $p.StartsWith('source/server/Tests/', [System.StringComparison]::Ordinal)
    }
    if ($Component -eq 'client') {
        return $p.StartsWith('source/tools/OfflineDaoc.Dashboard.Client/', [System.StringComparison]::Ordinal) -or
               $ClientSharedDesktopPaths -contains $p
    }
    if ($Component -eq 'dashboard') {
        return $p.StartsWith('source/tools/OfflineDaoc.Dashboard.Desktop/', [System.StringComparison]::Ordinal)
    }
    if ($Component -eq 'studio') {
        return $p.StartsWith('source/tools/OfflineDaoc.ArmorSets/', [System.StringComparison]::Ordinal) -or
               $p.StartsWith('source/tools/OfflineDaoc.ArmorSets.Core/', [System.StringComparison]::Ordinal)
    }
    return $false
}

function Test-ComponentNeedsInstall([string]$Component, [string]$InstalledVersion, [string]$SourceVersion) {
    if ($Component -eq 'server') {
        $dll = Join-Path $ServerDir 'GameServer.dll'
    }
    elseif ($Component -eq 'client') {
        $dll = Join-Path $ClientDir 'OfflineDaoc.Dashboard.Desktop.Client.dll'
    }
    elseif ($Component -eq 'studio') {
        $dll = Join-Path $ArmorStudioDir 'ArmorSetStudio.dll'
    }
    else {
        $dll = Join-Path $DashboardDir 'OfflineDaoc.Dashboard.Desktop.dll'
    }

    $commit = Get-ProductCommit $dll
    if (-not $commit) {
        return @{ Needed = $true; Reason = 'installed build unknown' }
    }

    $files = Get-ChangedFiles $commit
    if ($null -eq $files) {
        return @{ Needed = $true; Reason = "commit $commit not in this history" }
    }

    $relevant = @($files | Where-Object { Test-RelevantPath $Component $_ })
    if ($relevant.Count -gt 0) {
        return @{ Needed = $true; Reason = "$($relevant.Count) changed file(s) since $commit" }
    }
    if ($InstalledVersion -ne $SourceVersion) {
        return @{ Needed = $true; Reason = "installed $InstalledVersion, source $SourceVersion" }
    }
    return @{ Needed = $false; Reason = "up to date at $commit" }
}

# Which server tests a change needs (owner 2026-11-24). The tests run for the files changed since the installed build, not all of them:
#   - every changed .cs file gives the names of the types it declares (and its file name);
#   - every test file under Tests\UnitTests that mentions one of those names is selected, and so are the classes it declares.
# A full run is chosen, and the reason is printed, when the mapping cannot be trusted: -AllTests, an installed build that is unknown or not in
# this history, a project/props/resource file or a foundation project (CoreBase, CoreDatabase, Pathing) changed, a Tests file other than a
# UnitTests .cs changed, a source file was deleted, many files changed, or a name is used by more than $MaxSelectedTestFiles test files.
$MaxChangedFilesForSelection = 60
$MaxSelectedTestFiles = 80

function New-TestSelection([bool]$Full, [string]$Reason, [string[]]$Classes = @(), [int]$Files = 0) {
    $filter = (@($Classes | Sort-Object) | ForEach-Object { "FullyQualifiedName~$_" }) -join '|'
    return @{ Full = $Full; Reason = $Reason; Classes = @($Classes); Files = $Files; Filter = $filter }
}

function Get-TestSelection([string]$Commit, [bool]$All) {
    if ($All) { return New-TestSelection $true '-AllTests' }
    $files = Get-ChangedFiles $Commit
    if ($null -eq $files) { return New-TestSelection $true 'the installed build is unknown or not in this history' }

    $changed = @($files | ForEach-Object { $_ -replace '\\', '/' } | Where-Object { $_.StartsWith('source/', [System.StringComparison]::Ordinal) })
    foreach ($path in $changed) {
        if ($path -match '^source/server/(CoreBase|CoreDatabase|Pathing)/') { return New-TestSelection $true "a foundation project changed ($path)" }
        if ($path.StartsWith('source/server/', [System.StringComparison]::Ordinal) -and $path -notmatch '\.(cs|md)$') {
            return New-TestSelection $true "$path is not a plain source file"
        }
        if ($path.StartsWith('source/server/Tests/', [System.StringComparison]::Ordinal) -and $path -notmatch '^source/server/Tests/UnitTests/.*\.cs$') {
            return New-TestSelection $true "$path is a test helper or setting"
        }
    }

    $sources = @($changed | Where-Object { $_ -like '*.cs' })
    if ($sources.Count -eq 0) { return New-TestSelection $false 'no C# file changed since the installed build' }
    if ($sources.Count -gt $MaxChangedFilesForSelection) { return New-TestSelection $true "$($sources.Count) C# files changed" }

    $names = New-Object 'System.Collections.Generic.HashSet[string]'
    foreach ($path in $sources) {
        $full = Join-Path $Repo $path
        if (-not (Test-Path $full)) { return New-TestSelection $true "$path was deleted or renamed" }
        $text = [System.IO.File]::ReadAllText($full)
        foreach ($m in [regex]::Matches($text, '\b(?:class|record|struct|enum|interface)\s+([A-Z]\w*)')) { [void]$names.Add($m.Groups[1].Value) }
        $stem = [System.IO.Path]::GetFileNameWithoutExtension($path)
        if ($stem -match '^[A-Za-z_]\w*$') { [void]$names.Add($stem) }
    }
    if ($names.Count -eq 0) { return New-TestSelection $true 'the changed files declare no type name to look for' }

    $usage = [regex]::new('\b(?:' + (($names | ForEach-Object { [regex]::Escape($_) }) -join '|') + ')\b', 'Compiled')
    $classes = New-Object 'System.Collections.Generic.HashSet[string]'
    $matched = 0
    foreach ($testFile in Get-ChildItem (Join-Path $Repo 'source/server/Tests/UnitTests') -Filter '*.cs' -Recurse) {
        $text = [System.IO.File]::ReadAllText($testFile.FullName)
        if (-not $usage.IsMatch($text)) { continue }
        $matched++
        # Test classes are named UT_*; a file with none of that name (helpers only, or another convention) contributes all of its classes.
        $declared = @([regex]::Matches($text, '\bclass\s+([A-Z]\w*)') | ForEach-Object { $_.Groups[1].Value })
        $tests = @($declared | Where-Object { $_ -like 'UT_*' })
        foreach ($name in $(if ($tests.Count -gt 0) { $tests } else { $declared })) { [void]$classes.Add($name) }
    }
    if ($matched -gt $MaxSelectedTestFiles) { return New-TestSelection $true "the changed names are used by $matched test files" }
    if ($matched -eq 0) { return New-TestSelection $false "$($sources.Count) C# file(s) changed and no test mentions them" -Files 0 }
    return New-TestSelection $false "$($sources.Count) C# file(s) changed" ([string[]]@($classes)) $matched
}

function Write-TestSelection($Selection) {
    if ($Selection.Full) { Log ("tests: all of them ({0})" -f $Selection.Reason) }
    elseif ($Selection.Classes.Count -eq 0) { Log ("tests: none needed ({0})" -f $Selection.Reason) }
    else { Log ("tests: {0} class(es) from {1} test file(s) ({2}); -AllTests runs everything" -f $Selection.Classes.Count, $Selection.Files, $Selection.Reason) }
}

function Copy-ChangedServerLibraries([string]$PreviousCommit) {
    if (-not $PreviousCommit) {
        Log 'WARNING: the previous server commit is unknown; only GameServer.dll/pdb were copied'
        return
    }
    $files = Get-ChangedFiles $PreviousCommit
    if ($null -eq $files) {
        Log 'WARNING: the previous server commit is not in this history; only GameServer.dll/pdb were copied'
        return
    }

    $libraries = @(
        @{ Source = 'CoreBase'; File = 'CoreBase.dll' },
        @{ Source = 'CoreDatabase'; File = 'CoreDatabase.dll' },
        @{ Source = 'CoreServer'; File = 'CoreServer.dll' }
    )
    $built = Join-Path $Repo 'source/server/build/Tests/Release/lib'
    $any = $false
    foreach ($library in $libraries) {
        $changed = @($files | Where-Object {
            (($_ -replace '\\', '/') -like "source/server/$($library.Source)/*")
        })
        if ($changed.Count -eq 0) { continue }

        $any = $true
        $name = $library.File
        $sourceDll = Join-Path $built $name
        $sourcePdb = Join-Path $built ([System.IO.Path]::GetFileNameWithoutExtension($name) + '.pdb')
        if (-not (Test-Path $sourceDll)) { Die 15 "missing $sourceDll (needed by a $($library.Source) change)" }

        $targets = @($ServerDir)
        foreach ($sub in @('lib', 'win-x64')) {
            $folder = Join-Path $ServerDir $sub
            if (Test-Path (Join-Path $folder $name)) { $targets += $folder }
        }
        foreach ($target in $targets) {
            Copy-Item -Force $sourceDll (Join-Path $target $name)
            if (Test-Path $sourcePdb) {
                $targetPdb = Join-Path $target ([System.IO.Path]::GetFileNameWithoutExtension($name) + '.pdb')
                if (Test-Path $targetPdb) { Copy-Item -Force $sourcePdb $targetPdb }
            }
        }

        $hashes = @()
        $hashes += (Get-FileHash $sourceDll -Algorithm SHA256).Hash
        foreach ($target in $targets) { $hashes += (Get-FileHash (Join-Path $target $name) -Algorithm SHA256).Hash }
        if (@($hashes | Sort-Object -Unique).Count -ne 1) { Die 15 "the $name copies differ" }
        Log ("{0}: {1} ({2} folder(s), source changed)" -f $name, $hashes[0], $targets.Count)
    }
    if (-not $any) { Log 'no other server library changed' }
}

function Mirror([string]$Source, [string]$Destination) {
    Log ("mirror {0} -> {1}" -f $Source, $Destination)
    & robocopy $Source $Destination /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { Die 15 ("robocopy failed with exit code {0}" -f $LASTEXITCODE) }
}

function Stop-ServerIfRunning {
    $server = @(Get-Process -Name 'CoreServer' -ErrorAction SilentlyContinue)
    if ($server.Count -eq 0) { Log 'the server is not running'; return }
    if (@(Get-Process -Name 'OfflineDaoc.Dashboard.Desktop' -ErrorAction SilentlyContinue).Count -ne 1) {
        Die 11 'CoreServer is running without exactly one dashboard; stop it manually first'
    }

    Log 'stopping the server...'
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'stop_server.ps1')
    if ($LASTEXITCODE -ne 0) { Die 11 ("stop_server.ps1 failed with exit code {0}" -f $LASTEXITCODE) }
}

function Close-Dashboard {
    $dashboard = @(Get-Process -Name 'OfflineDaoc.Dashboard.Desktop' -ErrorAction SilentlyContinue)
    if ($dashboard.Count -eq 0) { Log 'the dashboard is not running'; return }
    if ($dashboard.Count -ne 1) { Die 16 'more than one dashboard is running; close them manually first' }

    Log 'closing the dashboard...'
    if (-not $dashboard[0].CloseMainWindow()) { Die 16 'the dashboard has no main window to close; close it manually' }
    $deadline = (Get-Date).AddSeconds(60)
    while ((Get-Process -Id $dashboard[0].Id -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 500
    }
    if (Get-Process -Id $dashboard[0].Id -ErrorAction SilentlyContinue) {
        Die 16 'the dashboard did not close within 60 s; close it manually and run again'
    }
}

function Start-DashboardIfClosed {
    $dashboard = @(Get-Process -Name 'OfflineDaoc.Dashboard.Desktop' -ErrorAction SilentlyContinue)
    if ($dashboard.Count -gt 1) { Die 16 'more than one dashboard is running' }
    if ($dashboard.Count -eq 1) {
        $deadline = (Get-Date).AddSeconds(60)
        while ((Get-Date) -lt $deadline) {
            $dashboard = @(Get-Process -Name 'OfflineDaoc.Dashboard.Desktop' -ErrorAction SilentlyContinue)
            if ($dashboard.Count -eq 0) { break }
            if ($dashboard.Count -gt 1) { Die 16 'more than one dashboard is running' }
            if ($dashboard[0].MainWindowHandle -ne 0) {
                Log ("the dashboard is running, pid {0}" -f $dashboard[0].Id)
                return
            }
            Start-Sleep -Milliseconds 500
        }
        if ($dashboard.Count -gt 0) { Die 16 'the dashboard is running but has no window' }
    }

    Log 'starting the dashboard...'
    Start-Process -FilePath (Join-Path $DashboardDir 'OfflineDaoc.Dashboard.Desktop.exe') -WorkingDirectory $DashboardDir
    $deadline = (Get-Date).AddSeconds(60)
    while ((Get-Date) -lt $deadline) {
        $dashboard = @(Get-Process -Name 'OfflineDaoc.Dashboard.Desktop' -ErrorAction SilentlyContinue)
        if ($dashboard.Count -eq 1 -and $dashboard[0].MainWindowHandle -ne 0) {
            Log ("dashboard started, pid {0}" -f $dashboard[0].Id)
            return
        }
        Start-Sleep -Milliseconds 500
    }
    Die 16 'the dashboard did not show its window within 60 s'
}

function Copy-Server {
    $built = Join-Path $Repo 'source/server/build/Tests/Release/lib'
    $sourceDll = Join-Path $built 'GameServer.dll'
    $sourcePdb = Join-Path $built 'GameServer.pdb'
    if (-not (Test-Path $sourceDll)) { Die 15 "missing $sourceDll" }
    if (-not (Test-Path $sourcePdb)) { Die 15 "missing $sourcePdb" }

    $targets = @($ServerDir, (Join-Path $ServerDir 'lib'), (Join-Path $ServerDir 'win-x64'))
    foreach ($target in $targets) {
        Copy-Item -Force $sourceDll (Join-Path $target 'GameServer.dll')
        Copy-Item -Force $sourcePdb (Join-Path $target 'GameServer.pdb')
    }

    foreach ($name in @('GameServer.dll', 'GameServer.pdb')) {
        $hashes = @()
        $hashes += (Get-FileHash (Join-Path $built $name) -Algorithm SHA256).Hash
        foreach ($target in $targets) { $hashes += (Get-FileHash (Join-Path $target $name) -Algorithm SHA256).Hash }
        if (@($hashes | Sort-Object -Unique).Count -ne 1) { Die 15 "the $name copies differ" }
        Log ("{0}: {1} (all four copies)" -f $name, $hashes[0])
    }
}

function Copy-PlayableDocuments {
    foreach ($name in $PlayableDocuments) {
        $source = Join-Path $Repo $name
        if (-not (Test-Path $source)) { Die 15 "missing $source" }
        $target = Join-Path $Play $name
        Copy-Item -Force $source $target
        if ((Get-FileHash $source -Algorithm SHA256).Hash -ne (Get-FileHash $target -Algorithm SHA256).Hash) {
            Die 15 "the $name copy differs"
        }
    }
    Log ("{0} text file(s) copied to {1}" -f $PlayableDocuments.Count, $Play)
}

function Copy-Dashboard {
    $source = Join-Path $Repo 'source/tools/OfflineDaoc.Dashboard.Desktop'
    $built = Join-Path $source 'bin/Release/net10.0-windows'
    if (-not (Test-Path $built)) { Die 15 "missing $built" }

    foreach ($file in @('OfflineDaoc.Dashboard.Desktop.exe', 'OfflineDaoc.Dashboard.Desktop.dll',
            'OfflineDaoc.Dashboard.Desktop.pdb', 'OfflineDaoc.Dashboard.Desktop.deps.json',
            'OfflineDaoc.Dashboard.Desktop.runtimeconfig.json', 'System.Data.SQLite.dll')) {
        Copy-Item -Force (Join-Path $built $file) (Join-Path $DashboardDir $file)
    }
    foreach ($arch in @('win-x64', 'win-x86')) {
        $native = Join-Path $built "runtimes/$arch"
        if (Test-Path $native) { Mirror $native (Join-Path $DashboardDir "runtimes/$arch") }
    }
    Mirror (Join-Path $source 'Web/app') (Join-Path $DashboardDir 'web')

    $start = Join-Path $source 'START DASHBOARD.cmd'
    if (Test-Path $start) { Copy-Item -Force $start (Join-Path $DashboardDir 'START DASHBOARD.cmd') }

    foreach ($file in @('OfflineDaoc.Dashboard.Desktop.exe', 'OfflineDaoc.Dashboard.Desktop.dll',
            'OfflineDaoc.Dashboard.Desktop.pdb')) {
        $a = (Get-FileHash (Join-Path $built $file) -Algorithm SHA256).Hash
        $b = (Get-FileHash (Join-Path $DashboardDir $file) -Algorithm SHA256).Hash
        if ($a -ne $b) { Die 15 "$file copy differs" }
        Log ("{0}: {1}" -f $file, $a)
    }
}

# Owner 2026-12-12: Armor Set Studio (source/tools/OfflineDaoc.ArmorSets), component "studio": built and copied, started from
# playable\ARMOR SET STUDIO.cmd or its desktop shortcut. The Bounty Reskin Master's file of the owner's sets is written once,
# when it is missing, so the owner's sets stay offered from the first start of a server that reads it.
function Install-ArmorSetStudio {
    $source = Join-Path $Repo 'source/tools/OfflineDaoc.ArmorSets'
    Log 'building Armor Set Studio...'
    Push-Location $source
    & dotnet build -c Release --nologo -v q -nodeReuse:false
    $buildCode = $LASTEXITCODE
    Pop-Location
    if ($buildCode -ne 0) { Die 12 ("Armor Set Studio build failed with exit code {0}" -f $buildCode) }

    $built = Join-Path $source 'bin/Release/net10.0-windows'
    Assert-ProductVersion (Join-Path $built 'ArmorSetStudio.dll') $studioVersion 'ArmorSetStudio.dll'
    Mirror $built $ArmorStudioDir
    $exe = Join-Path $ArmorStudioDir 'ArmorSetStudio.exe'
    if ((Get-FileHash (Join-Path $built 'ArmorSetStudio.dll') -Algorithm SHA256).Hash -ne
        (Get-FileHash (Join-Path $ArmorStudioDir 'ArmorSetStudio.dll') -Algorithm SHA256).Hash) { Die 15 'ArmorSetStudio.dll copy differs' }

    $launcher = 'ARMOR SET STUDIO.cmd'
    Copy-Item -Force (Join-Path $source $launcher) (Join-Path $Play $launcher)

    $desktop = [Environment]::GetFolderPath('Desktop')
    if ($desktop) {
        $shell = New-Object -ComObject WScript.Shell
        $link = $shell.CreateShortcut((Join-Path $desktop 'Armor Set Studio.lnk'))
        if ($link.TargetPath -ne $exe -or $link.IconLocation -ne "$exe,0") {
            $link.TargetPath = $exe
            $link.WorkingDirectory = $ArmorStudioDir
            $link.IconLocation = "$exe,0"
            $link.Description = 'Armor Set Studio: your own Catacombs armor sets'
            $link.Save()
            Log 'desktop shortcut "Armor Set Studio" written'
        }
    }

    $looks = Join-Path $Play 'runtime/data/armor_set_looks.csv'
    if (-not (Test-Path $looks)) {
        $client = Join-Path $Play 'runtime/client-opendaoc'
        $run = Start-Process -FilePath $exe -ArgumentList @('--write-reskin-file', '--client', "`"$client`"") -Wait -PassThru
        if ($run.ExitCode -ne 0 -or -not (Test-Path $looks)) { Die 15 ("Armor Set Studio could not write {0} (exit code {1})" -f $looks, $run.ExitCode) }
        Log ("{0} written ({1} rows)" -f $looks, (@(Get-Content $looks).Count - 1))
    }
    Log ("Armor Set Studio installed in {0}" -f $ArmorStudioDir)
}

function Copy-Client {
    $built = Join-Path $Repo 'source/tools/OfflineDaoc.Dashboard.Client/bin/Release/net10.0-windows/win-x64'
    if (-not (Test-Path $built)) { Die 15 "missing $built" }
    Mirror $built $ClientDir

    $file = 'OfflineDaoc.Dashboard.Desktop.Client.dll'
    $a = (Get-FileHash (Join-Path $built $file) -Algorithm SHA256).Hash
    $b = (Get-FileHash (Join-Path $ClientDir $file) -Algorithm SHA256).Hash
    if ($a -ne $b) { Die 15 "$file copy differs" }
    Log ("{0}: {1}" -f $file, $a)
}

if ($Detect) {
    $base = Read-Text (Join-Path $Repo 'VERSION')
    $serverCounter = [int](Read-Text (Join-Path $Repo 'VERSION.SERVER'))
    $dashboardCounter = [int](Read-Text (Join-Path $Repo 'VERSION.DASHBOARD'))
    $clientCounter = [int](Read-Text (Join-Path $Repo 'VERSION.CLIENT'))
    $studioCounter = [int](Read-Text (Join-Path $Repo 'VERSION.STUDIO'))
    $sourceServer = "$base.$serverCounter"
    $sourceDashboard = "$base.$dashboardCounter"
    $sourceClient = "$base.$clientCounter"
    $sourceStudio = "$base.$studioCounter"

    $recommendation = @()
    foreach ($component in @('server', 'dashboard', 'client', 'studio')) {
        switch ($component) {
            'server' {
                $dll = Join-Path $ServerDir 'GameServer.dll'
                $sourceVersion = $sourceServer
            }
            'dashboard' {
                $dll = Join-Path $DashboardDir 'OfflineDaoc.Dashboard.Desktop.dll'
                $sourceVersion = $sourceDashboard
            }
            'client' {
                $dll = Join-Path $ClientDir 'OfflineDaoc.Dashboard.Desktop.Client.dll'
                $sourceVersion = $sourceClient
            }
            'studio' {
                $dll = Join-Path $ArmorStudioDir 'ArmorSetStudio.dll'
                $sourceVersion = $sourceStudio
            }
        }
        $installedVersion = Get-ProductVersion $dll
        $installedDisplay = if ($installedVersion) {
            $plus = $installedVersion.IndexOf('+')
            if ($plus -gt 0) { $installedVersion.Substring(0, $plus) } else { $installedVersion }
        }
        else { '?' }
        $commit = Get-ProductCommit $dll
        $result = Test-ComponentNeedsInstall $component $installedDisplay $sourceVersion
        $state = if ($result.Needed) { 'INSTALL' } else { 'up to date' }
        Log ("{0,-10} installed {1,-8} commit {2,-8} source {3}: {4} ({5})" -f $component,
            $installedDisplay,
            $(if ($commit) { $commit } else { '?' }), $sourceVersion, $state, $result.Reason)
        if ($result.Needed) { $recommendation += $component }
    }

    if ($recommendation -contains 'server') {
        Write-TestSelection (Get-TestSelection (Get-ProductCommit (Join-Path $ServerDir 'GameServer.dll')) $AllTests.IsPresent)
    }

    # Armor Set Studio is independent of the others: it is recommended on its own, after them ("both, then studio").
    $studio = $recommendation -contains 'studio'
    $main = @($recommendation | Where-Object { $_ -ne 'studio' })
    $mainText = if ($main.Count -eq 0) { $null }
    elseif ($main.Count -eq 3) { 'all' }
    elseif ($main.Count -eq 2 -and $main -contains 'server' -and $main -contains 'dashboard') { 'both' }
    elseif ($main.Count -eq 1) { $main[0] }
    else { 'all (a client change is installed with all, or with client plus the other component)' }
    if ($main.Count -eq 3 -and $studio) { Log 'recommendation: all' }
    elseif ($mainText -and $studio) { Log ("recommendation: {0}, then studio" -f $mainText) }
    elseif ($mainText) { Log ("recommendation: {0}" -f $mainText) }
    elseif ($studio) { Log 'recommendation: studio' }
    else { Log 'recommendation: nothing to install' }
    exit 0
}

if (-not $Components) {
    Log 'usage: install.ps1 -Components server|dashboard|client|studio|both|all [-NoStart] [-NoPush]'
    Log '       install.ps1 -Detect'
    exit 2
}

$doServer = $Components -eq 'server' -or $Components -eq 'both' -or $Components -eq 'all'
$doDashboard = $Components -eq 'dashboard' -or $Components -eq 'both' -or $Components -eq 'all'
$doClient = $Components -eq 'client' -or $Components -eq 'all'
$doStudio = $Components -eq 'studio' -or $Components -eq 'all'

foreach ($folder in @($ServerDir, (Join-Path $ServerDir 'lib'), (Join-Path $ServerDir 'win-x64'),
        $DashboardDir, $ClientDir)) {
    if (-not (Test-Path $folder)) { Die 11 "missing $folder" }
}

$dirty = & git -C $Repo status --porcelain
if ($LASTEXITCODE -ne 0) { Die 11 'git status failed' }
if ($dirty) {
    Log 'the working tree is not clean:'
    $dirty | ForEach-Object { Write-Host "  $_" }
    Die 10 'commit the change before installing'
}

Log ("installing: {0}" -f $Components)
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $VersionScript bump -Component $Components
if ($LASTEXITCODE -ne 0) { Die 11 'version bump failed' }

$base = Read-Text (Join-Path $Repo 'VERSION')
$serverVersion = "$base.$([int](Read-Text (Join-Path $Repo 'VERSION.SERVER')))"
$dashboardVersion = "$base.$([int](Read-Text (Join-Path $Repo 'VERSION.DASHBOARD')))"
$clientVersion = "$base.$([int](Read-Text (Join-Path $Repo 'VERSION.CLIENT')))"
$studioVersion = "$base.$([int](Read-Text (Join-Path $Repo 'VERSION.STUDIO')))"

$parts = @()
if ($doServer) { $parts += "server $serverVersion" }
if ($doDashboard) { $parts += "dashboard $dashboardVersion" }
if ($doClient) { $parts += "client $clientVersion" }
if ($doStudio) { $parts += "studio $studioVersion" }
$message = if ($doServer -and $doDashboard -and $doClient -and $doStudio -and
        $serverVersion -eq $dashboardVersion -and $serverVersion -eq $clientVersion -and $serverVersion -eq $studioVersion) {
    "Version $serverVersion`: server, dashboard, client and studio"
}
elseif ($doServer -and $doDashboard -and $serverVersion -eq $dashboardVersion -and -not $doClient) {
    "Version $serverVersion`: server and dashboard"
}
elseif ($parts.Count -eq 1) {
    "Version $($parts[0])"
}
else {
    "Versions: $($parts -join ', ')"
}
& git -C $Repo add -- VERSION.SERVER VERSION.DASHBOARD VERSION.CLIENT VERSION.STUDIO
if ($LASTEXITCODE -ne 0) { Die 11 'git add failed' }
& git -C $Repo commit -m $message
if ($LASTEXITCODE -ne 0) { Die 11 'git commit failed' }
Log ("version committed: {0}" -f $message)

# The dashboard's own tests (owner 2026-11-24) are a small project that builds nothing of the server, so they run first, with everything
# still open and the server left as it is: a failure then leaves nothing closed.
if ($doDashboard -or $doClient) {
    Log 'running the dashboard tests...'
    Push-Location (Join-Path $Repo 'source/tools/OfflineDaoc.Dashboard.Tests')
    & dotnet test -c Release --nologo -v q --logger 'console;verbosity=minimal'
    $dashboardTestCode = $LASTEXITCODE
    Pop-Location
    if ($dashboardTestCode -ne 0) { Die 13 ("dashboard tests failed with exit code {0}" -f $dashboardTestCode) }
}

# Owner 2026-12-12: Armor Set Studio's tests (read-only on the client files) run before anything is closed, and an open Armor Set
# Studio stops the install: it may be in the middle of installing a set.
if ($doStudio) {
    if (@(Get-Process -Name 'ArmorSetStudio' -ErrorAction SilentlyContinue).Count -gt 0) {
        Die 11 'Armor Set Studio is open: close it first'
    }
    Log 'running the Armor Set Studio tests...'
    Push-Location (Join-Path $Repo 'source/tools/OfflineDaoc.ArmorSets.Tests')
    & dotnet test -c Release --nologo -v q --logger 'console;verbosity=minimal'
    $armorTestCode = $LASTEXITCODE
    Pop-Location
    if ($armorTestCode -ne 0) { Die 13 ("Armor Set Studio tests failed with exit code {0}" -f $armorTestCode) }
}

# The server is stopped only when the server itself is installed (owner 2026-11-24): the dashboard is no longer tied to it, so a dashboard
# install closes and replaces the dashboard and leaves a running server alone.
if ($doServer) { Stop-ServerIfRunning }
if ($doDashboard) { Close-Dashboard }

if ($doServer) {
    $source = Join-Path $Repo 'source/server'
    Log 'building the server and the tests...'
    Push-Location $source
    & dotnet build 'Tests\Tests.csproj' -c Release --nologo -v q -nodeReuse:false
    $buildCode = $LASTEXITCODE
    Pop-Location
    if ($buildCode -ne 0) { Die 12 ("server build failed with exit code {0}" -f $buildCode) }

    # Only the tests that the changed files can affect, unless -AllTests or the mapping cannot be trusted (see Get-TestSelection).
    $previousServerCommit = Get-ProductCommit (Join-Path $ServerDir 'GameServer.dll')
    $selection = Get-TestSelection $previousServerCommit $AllTests.IsPresent
    Write-TestSelection $selection
    if ($selection.Full -or $selection.Classes.Count -gt 0) {
        Log 'running the tests...'
        Push-Location $source
        if ($selection.Full) {
            & dotnet test 'Tests\Tests.csproj' -c Release --no-build --nologo --logger 'console;verbosity=minimal'
        }
        else {
            Log ("test classes: {0}" -f ($selection.Classes -join ', '))
            & dotnet test 'Tests\Tests.csproj' -c Release --no-build --nologo --logger 'console;verbosity=minimal' --filter $selection.Filter
        }
        $testCode = $LASTEXITCODE
        Pop-Location
        if ($testCode -ne 0) { Die 13 ("tests failed with exit code {0}" -f $testCode) }
    }

    Assert-ProductVersion (Join-Path $Repo 'source/server/build/Tests/Release/lib/GameServer.dll') $serverVersion 'GameServer.dll'
    Copy-Server
    Copy-ChangedServerLibraries $previousServerCommit
    Copy-PlayableDocuments
}

if ($doDashboard) {
    $dashboardSource = Join-Path $Repo 'source/tools/OfflineDaoc.Dashboard.Desktop'
    Log 'building the dashboard...'
    Push-Location $dashboardSource
    & dotnet build -c Release --nologo -v q -nodeReuse:false
    $buildCode = $LASTEXITCODE
    Pop-Location
    if ($buildCode -ne 0) { Die 12 ("dashboard build failed with exit code {0}" -f $buildCode) }

    Assert-ProductVersion (Join-Path $dashboardSource 'bin/Release/net10.0-windows/OfflineDaoc.Dashboard.Desktop.dll') $dashboardVersion 'OfflineDaoc.Dashboard.Desktop.dll'
    Copy-Dashboard
}

if ($doClient) {
    $clientSource = Join-Path $Repo 'source/tools/OfflineDaoc.Dashboard.Client'
    Log 'building the client-only program...'
    Push-Location $clientSource
    & dotnet build -c Release --nologo -v q -nodeReuse:false
    $buildCode = $LASTEXITCODE
    Pop-Location
    if ($buildCode -ne 0) { Die 12 ("client build failed with exit code {0}" -f $buildCode) }

    Assert-ProductVersion (Join-Path $clientSource 'bin/Release/net10.0-windows/win-x64/OfflineDaoc.Dashboard.Desktop.Client.dll') $clientVersion 'OfflineDaoc.Dashboard.Desktop.Client.dll'
    Copy-Client
}

if ($doStudio) { Install-ArmorSetStudio }

# A client-only install replaces the files the dashboard serves; it does not start, stop or reopen the
# server or the dashboard. Server/dashboard installs keep the established start-up sequence.
if ($doServer -or $doDashboard) {
    Start-DashboardIfClosed

    if (@(Get-Process -Name 'CoreServer' -ErrorAction SilentlyContinue).Count -gt 0) {
        Log 'the server is running and was left alone'
    }
    elseif ($NoStart) {
        Log 'the server was not started (-NoStart)'
    }
    else {
        Log 'starting the server...'
        & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'start_server.ps1')
        if ($LASTEXITCODE -ne 0) { Die 17 ("start_server.ps1 failed with exit code {0}" -f $LASTEXITCODE) }

        if ($doServer) {
            $deadline = (Get-Date).AddSeconds(60)
            $seen = $false
            while ((Get-Date) -lt $deadline) {
                $buildFile = Join-Path $ServerDir 'server-build.json'
                if (Test-Path $buildFile) {
                    try {
                        $build = Get-Content $buildFile -Raw | ConvertFrom-Json
                        if ($build.Version -eq $serverVersion) { $seen = $true; break }
                    }
                    catch { }
                }
                Start-Sleep -Seconds 2
            }
            if ($seen) { Log ("server-build.json reports {0}" -f $serverVersion) }
            else { Log ("WARNING: server-build.json does not report {0} yet" -f $serverVersion) }
        }
    }
}
else {
    Log 'client/studio-only install: the server and the dashboard were left as they are'
}

$head = (& git -C $Repo rev-parse --short HEAD).Trim()
$serverProcess = @(Get-Process -Name 'CoreServer' -ErrorAction SilentlyContinue)
$dashboardProcess = @(Get-Process -Name 'OfflineDaoc.Dashboard.Desktop' -ErrorAction SilentlyContinue)
Log '=== installed ==='
Log ("commit     {0}" -f $head)
if ($doServer) { Log ("server     {0}" -f $serverVersion) }
if ($doDashboard) { Log ("dashboard  {0}" -f $dashboardVersion) }
if ($doClient) { Log ("client     {0}" -f $clientVersion) }
if ($doStudio) { Log ("studio     {0}" -f $studioVersion) }
if ($serverProcess.Count -eq 1) { Log ("CoreServer pid {0}" -f $serverProcess[0].Id) } else { Log 'CoreServer not running' }
if ($dashboardProcess.Count -eq 1) { Log ("dashboard pid {0}" -f $dashboardProcess[0].Id) }

if ($NoPush) {
    Log 'push skipped (-NoPush)'
}
else {
    Log 'pushing main...'
    $env:GIT_TERMINAL_PROMPT = '0'
    & git -C $Repo push origin main
    if ($LASTEXITCODE -ne 0) { Die 18 ("git push failed with exit code {0}" -f $LASTEXITCODE) }
}

exit 0
