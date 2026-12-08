<#
.SYNOPSIS
    Deletes stale folders of the prod-instances layout. Started detached by roslynsentinel-mcp-launch.ps1 on every
    launch, so the deletes never delay the server's first answer.

.DESCRIPTION
    Waits -DelaySeconds (the server starts meanwhile), then removes, with one minimum age for everything:
      - instances\<id> whose process is gone (matched on --working-dir in the Win32_Process command line, because the
        exe is shared); each one's server-telemetry_*.json is saved to telemetry\ first;
      - builds\<sha8> with no process whose ExecutablePath is under it (never the build in use or the newest
        'complete' one), and abandoned builds\<sha8>.<token>;
      - wt\* leftovers of a launch that died mid-build;
      - the dev repo's .roslynsentinel\build\<id> for dead instance ids;
      - tabstate\ folders of closed tabs (Invoke-TabStateSweep).

    Logs to the launching instance's launch.log. Never throws and always exits 0: whatever it could not remove is
    retried by the next launch. Several windows may sweep at once; a folder another sweep already removed is fine.

    The process table is read after the delay, so it includes the server this launch started.

    Windows PowerShell 5.1: no PowerShell 7-only syntax.

.PARAMETER InstancesRoot
    The prod-instances root.

.PARAMETER DevRepo
    The dev repo whose .roslynsentinel\build\<id> folders are swept.

.PARAMETER InstanceId
    The instance of the launch that started this sweep; its folders are never removed.

.PARAMETER SelectedBuildDir
    The builds\<sha8> folder that launch runs from; never removed.

.PARAMETER MinimumAgeSeconds
    Minimum age of a folder before it may be removed (see the launcher's sweep settings for why it is an hour).

.PARAMETER DelaySeconds
    Seconds to wait before sweeping.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$InstancesRoot,
    [Parameter(Mandatory)][string]$DevRepo,
    [Parameter(Mandatory)][string]$InstanceId,
    [Parameter(Mandatory)][string]$SelectedBuildDir,
    [int]$MinimumAgeSeconds = 3600,
    [int]$DelaySeconds = 15
)

$ErrorActionPreference = 'Stop'

$buildsRoot = Join-Path $InstancesRoot 'builds'
$wtRoot = Join-Path $InstancesRoot 'wt'
$sourceDir = Join-Path $InstancesRoot 'source'
$instancesDirRoot = Join-Path $InstancesRoot 'instances'
# A SIBLING of instances\ (not under it) and created lazily by Save-StaleInstanceTelemetry, so no sweep loop enumerates it.
$telemetryRoot = Join-Path $InstancesRoot 'telemetry'
$tabStateRoot = Join-Path $InstancesRoot 'tabstate'
$logPath = Join-Path (Join-Path $instancesDirRoot $InstanceId) 'launch.log'
$minimumAgeForSweep = [TimeSpan]::FromSeconds($MinimumAgeSeconds)

function Write-SweepLog {
    param([string]$Message)
    try { Add-Content -Path $logPath -Value "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') $Message" -ErrorAction Stop } catch { }
}

# Deletes $Path (a folder) after re-checking it lies strictly under $MustBeUnder and is not a reparse
# point (Remove-Item -Recurse on a junction can follow it on Windows PowerShell 5.1). Returns $true when
# the folder is gone afterwards.
function Remove-SweepFolder {
    param([string]$Path, [string]$MustBeUnder)

    $item = Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
    if (-not $item) { return $true }
    if (($Path.TrimEnd('\') -ieq $MustBeUnder.TrimEnd('\')) -or -not (Test-PathUnderRoot -Path $Path -Root $MustBeUnder)) {
        Write-SweepLog "Sweep: REFUSING to delete '$Path' - not strictly under '$MustBeUnder'. Treating as a bug and skipping."
        return $false
    }
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        Write-SweepLog "Sweep: REFUSING to delete '$Path' - it is a reparse point."
        return $false
    }
    Remove-Item -LiteralPath $Path -Recurse -Force -ErrorAction SilentlyContinue
    return (-not (Test-Path -LiteralPath $Path))
}

# Copies a stale instance folder's server-telemetry_*.json into $TelemetryRoot before the folder is deleted, so a rollup
# script can read them later. Never overwrites a copy that is newer than or as new as the source (LastWriteTimeUtc), so
# two folders yielding the same file name keep the newer one. A failure on any file only logs a warning: it must never
# block the delete. Returns the number of files copied; creates $TelemetryRoot only when there is a file.
function Save-StaleInstanceTelemetry {
    param([string]$Folder, [string]$TelemetryRoot)

    $copied = 0
    $files = @()
    try { $files = @(Get-ChildItem -LiteralPath $Folder -Filter 'server-telemetry_*.json' -File -ErrorAction Stop) }
    catch { return 0 }
    if ($files.Count -eq 0) { return 0 }

    try { New-Item -ItemType Directory -Path $TelemetryRoot -Force -ErrorAction Stop | Out-Null }
    catch {
        Write-SweepLog "Sweep: WARNING cannot create telemetry folder '$TelemetryRoot' ($($_.Exception.Message)) - telemetry of '$Folder' not saved."
        return 0
    }

    foreach ($file in $files) {
        try {
            $destination = Join-Path $TelemetryRoot $file.Name
            if (Test-Path -LiteralPath $destination) {
                $existing = Get-Item -LiteralPath $destination -ErrorAction Stop
                if ($existing.LastWriteTimeUtc -ge $file.LastWriteTimeUtc) { continue }
            }
            Copy-Item -LiteralPath $file.FullName -Destination $destination -Force -ErrorAction Stop
            $copied++
        }
        catch {
            Write-SweepLog "Sweep: WARNING could not save telemetry file '$($file.FullName)' ($($_.Exception.Message)) - deleting its folder anyway."
        }
    }
    return $copied
}

try {
    . (Join-Path $PSScriptRoot 'roslynsentinel-instances-common.ps1')
    if ($DelaySeconds -gt 0) { Start-Sleep -Seconds $DelaySeconds }

    $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
    Write-SweepLog "Sweep: starting in the background, PID=$PID (minimum age $([int]$minimumAgeForSweep.TotalSeconds)s)."
    $procs = @(Get-RoslynSentinelServerProcesses)
    Write-SweepLog "Sweep: found $($procs.Count) live RoslynSentinel.Server.Advanced.exe process(es) on this machine."
    $liveWorkingDirs = @($procs | Where-Object { $_.WorkingDir } | ForEach-Object { $_.WorkingDir })
    $liveExePaths = @($procs | Where-Object { $_.ExecutablePath } | ForEach-Object { $_.ExecutablePath })
    $liveInstanceIds = @($liveWorkingDirs | ForEach-Object { Split-Path $_ -Leaf })
    $instanceFolderPattern = '^[0-9a-f]{8}-[0-9a-f]{8}$'
    $swept = [System.Collections.Generic.List[string]]::new()
    $skippedYoung = 0
    $keptLive = 0
    $now = Get-Date

    # instances\<id> whose server process is gone. The telemetry folder is not under instances\ and its name does not
    # match $instanceFolderPattern, so it is never a candidate here.
    Get-ChildItem -LiteralPath $instancesDirRoot -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match $instanceFolderPattern -and $_.Name -ne $InstanceId } |
        ForEach-Object {
            if (($now - $_.CreationTime) -lt $minimumAgeForSweep) { $skippedYoung++; return }
            $folderPath = $_.FullName
            if (@($liveWorkingDirs | Where-Object { $_ -ieq $folderPath }).Count -gt 0) { $keptLive++; return }
            $staleMarker = Join-Path $folderPath 'stopped-by-script.marker'
            if (Test-Path -LiteralPath $staleMarker) {
                Write-SweepLog "Sweep: instance '$($_.Name)' had a stopped-by-script marker (never consumed by a relaunch): $(Get-Content -LiteralPath $staleMarker -Raw -ErrorAction SilentlyContinue)"
            }
            $telemetryCopied = Save-StaleInstanceTelemetry -Folder $folderPath -TelemetryRoot $telemetryRoot
            if ($telemetryCopied -gt 0) { Write-SweepLog "Sweep: saved $telemetryCopied telemetry file(s) of instance '$($_.Name)' to '$telemetryRoot'." }
            if (Remove-SweepFolder -Path $folderPath -MustBeUnder $instancesDirRoot) { $swept.Add("instances\$($_.Name)") }
            else { Write-SweepLog "Sweep: instance '$($_.Name)' still present after delete attempt - left in place, will retry next launch." }
        }

    # builds\<sha8> with no process running from it, plus abandoned builds\<sha8>.<token> partials. The build
    # this launch selected and the newest complete build (the "last good" fallback) are never swept.
    # Legacy 40-char folders ({8,40}) are still swept.
    $newestComplete = Get-NewestCompleteBuild -BuildsRoot $buildsRoot
    Get-ChildItem -LiteralPath $buildsRoot -Directory -ErrorAction SilentlyContinue |
        ForEach-Object {
            $folderPath = $_.FullName
            if ($_.Name -match '^[0-9a-f]{8,40}$') {
                if ($folderPath -ieq $SelectedBuildDir) { return }
                if ($newestComplete -and $folderPath -ieq $newestComplete.FullName) { return }
                $stampFile = Join-Path $folderPath 'lastused'
                $lastTouched = $_.CreationTime
                if (Test-Path -LiteralPath $stampFile) {
                    $stampTime = (Get-Item -LiteralPath $stampFile).LastWriteTime
                    if ($stampTime -gt $lastTouched) { $lastTouched = $stampTime }
                }
                if (($now - $lastTouched) -lt $minimumAgeForSweep) { $skippedYoung++; return }
                $prefix = $folderPath.TrimEnd('\') + '\'
                if (@($liveExePaths | Where-Object { $_.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase) }).Count -gt 0) { $keptLive++; return }
                if (Remove-SweepFolder -Path $folderPath -MustBeUnder $buildsRoot) { $swept.Add("builds\$($_.Name)") }
                else { Write-SweepLog "Sweep: build '$($_.Name)' still present after delete attempt - left in place, will retry next launch." }
            }
            elseif ($_.Name -match '^[0-9a-f]{8,40}\.[0-9a-f]{8}$') {
                if (($now - $_.CreationTime) -lt $minimumAgeForSweep) { $skippedYoung++; return }
                if (Remove-SweepFolder -Path $folderPath -MustBeUnder $buildsRoot) { $swept.Add("builds\$($_.Name)") }
            }
        }

    # wt\* worktree leftovers (a launch that died mid-build).
    $prunedWorktrees = $false
    Get-ChildItem -LiteralPath $wtRoot -Directory -ErrorAction SilentlyContinue |
        ForEach-Object {
            if (($now - $_.CreationTime) -lt $minimumAgeForSweep) { $skippedYoung++; return }
            $folderPath = $_.FullName
            $null = Invoke-NativeCaptured -File 'git' -Arguments @('-C', $sourceDir, 'worktree', 'remove', '--force', $folderPath)
            if (Remove-SweepFolder -Path $folderPath -MustBeUnder $wtRoot) { $swept.Add("wt\$($_.Name)"); $prunedWorktrees = $true }
        }
    if ($prunedWorktrees) { $null = Invoke-NativeCaptured -File 'git' -Arguments @('-C', $sourceDir, 'worktree', 'prune') }

    # The dev repo's .roslynsentinel\build\<id> (Build's throwaway output, keyed by ROSLYNSENTINEL_INSTANCE_ID)
    # for instance ids with no live process.
    $devBuildRoot = Join-Path $DevRepo '.roslynsentinel\build'
    Get-ChildItem -LiteralPath $devBuildRoot -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match $instanceFolderPattern -and $_.Name -ne $InstanceId -and ($liveInstanceIds -notcontains $_.Name) } |
        ForEach-Object {
            if (($now - $_.CreationTime) -lt $minimumAgeForSweep) { $skippedYoung++; return }
            if (Remove-SweepFolder -Path $_.FullName -MustBeUnder $devBuildRoot) { $swept.Add(".roslynsentinel\build\$($_.Name)") }
        }

    $procById = @{}
    Get-CimInstance Win32_Process -ErrorAction Stop | ForEach-Object { $procById[[int]$_.ProcessId] = $_ }
    Invoke-TabStateSweep -TabStateRoot $tabStateRoot -ProcessTable $procById -Log { param($m) Write-SweepLog $m }

    $sweptDisplay = if ($swept.Count -gt 0) { " ($($swept -join ', '))" } else { '' }
    Write-SweepLog "Sweep: removed $($swept.Count) item(s)$sweptDisplay, kept $keptLive live, skipped $skippedYoung too-young, in $($stopwatch.ElapsedMilliseconds) ms."
}
catch {
    Write-SweepLog "Sweep: aborted by an error (ignored): $($_.Exception.Message)"
}
exit 0
