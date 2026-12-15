<#
.SYNOPSIS
    Runs every *.Tests.ps1 plain assert script under scripts\ and .claude\hooks\, each in its own pwsh child process.

.DESCRIPTION
    The *.Tests.ps1 files are plain assert scripts (no Pester): each exits 0 when all checks pass and non-zero
    otherwise. This runner finds them (Get-ChildItem -Recurse -Filter *.Tests.ps1 over the two roots), runs each as
    `pwsh -NoProfile -File <test>` with a per-file timeout, writes each file's stdout+stderr to
    <OutputRoot>\<name>.log, prints one line per file (PASS / FAIL / TIMEOUT, seconds) and a summary, and writes
    <OutputRoot>\summary.json. Hook tests that need Windows PowerShell 5.1 start powershell.exe themselves, so every
    test file is launched from pwsh here.

    Exit code: 0 when every file passed, 1 when any failed or timed out.

    Dot-source this file to load the helper functions without running the body.

.PARAMETER Root
    Repo root to search (default: the repo this script lives in). A test copy can point it elsewhere.

.PARAMETER Filter
    Wildcard matched against the test file name (for example 'Nightly*').

.PARAMETER OutputRoot
    Folder for the per-file logs and summary.json (default: <scratch root>\script-tests\<timestamp>).

.PARAMETER TimeoutMinutes
    Per-file timeout (default 15). A file over the limit is killed (with its child processes) and reported TIMEOUT.

.PARAMETER ListOnly
    Print the file list and run nothing.
#>
param(
    [string]$Root,
    [string]$Filter = '*',
    [string]$OutputRoot,
    [int]$TimeoutMinutes = 15,
    [switch]$ListOnly
)

. (Join-Path $PSScriptRoot 'roslynsentinel-scratch.ps1')

# The two roots searched under -Root, relative.
$ScriptTestRoots = @('scripts', '.claude\hooks')

# Pure: every *.Tests.ps1 under the two roots whose name matches $Filter, sorted by full path.
function Get-ScriptTestFiles {
    param(
        [Parameter(Mandatory)][string]$Root,
        [string]$Filter = '*'
    )

    $found = @()
    foreach ($rel in $ScriptTestRoots) {
        $dir = Join-Path $Root $rel
        if (-not (Test-Path -LiteralPath $dir -PathType Container)) { continue }
        $found += @(Get-ChildItem -LiteralPath $dir -Recurse -File -Filter '*.Tests.ps1')
    }
    return @($found | Where-Object { $_.Name -like $Filter } | Sort-Object FullName)
}

# Pure: 'TIMEOUT' when the file timed out, 'PASS' on exit code 0, otherwise 'FAIL' (also a null exit code).
function Get-ScriptTestOutcome {
    param(
        $ExitCode,
        [bool]$TimedOut
    )

    if ($TimedOut) { return 'TIMEOUT' }
    if ($null -ne $ExitCode -and [int]$ExitCode -eq 0) { return 'PASS' }
    return 'FAIL'
}

# Pure: the runner's exit code for a list of outcomes (0 when all PASS, else 1; an empty list is 1: nothing ran).
function Get-ScriptTestsExitCode {
    param([string[]]$Outcomes)

    $list = @($Outcomes)
    if ($list.Count -eq 0) { return 1 }
    if (@($list | Where-Object { $_ -ne 'PASS' }).Count -eq 0) { return 0 }
    return 1
}

function Stop-ProcessTree {
    param([int]$ProcessId)

    & taskkill.exe /F /T /PID $ProcessId 2>&1 | Out-Null
}

if ($MyInvocation.InvocationName -ne '.') {
    $ErrorActionPreference = 'Stop'
    if (-not $Root) { $Root = Split-Path -Parent $PSScriptRoot }
    $Root = [IO.Path]::GetFullPath($Root).TrimEnd('\')

    $files = @(Get-ScriptTestFiles -Root $Root -Filter $Filter)
    if ($ListOnly) {
        foreach ($f in $files) { Write-Host $f.FullName }
        Write-Host ("{0} file(s)" -f $files.Count)
        exit 0
    }

    if (-not $OutputRoot) {
        $stamp = [DateTime]::Now.ToString('yyyyMMdd-HHmmss', [Globalization.CultureInfo]::InvariantCulture)
        $OutputRoot = Join-Path (Join-Path (Get-RoslynSentinelScratchRoot) 'script-tests') $stamp
    }
    New-Item -ItemType Directory -Path $OutputRoot -Force | Out-Null

    $pwshPath = (Get-Process -Id $PID).Path
    $rows = @()
    $runStart = [DateTime]::UtcNow
    foreach ($f in $files) {
        $rel = $f.FullName.Substring($Root.Length).TrimStart('\')
        $logName = ($rel -replace '[\\/:]', '__') + '.log'
        $log = Join-Path $OutputRoot $logName
        $err = $log + '.err'
        $start = [DateTime]::UtcNow
        $timedOut = $false
        $exit = $null
        try {
            $p = Start-Process -FilePath $pwshPath -ArgumentList @('-NoProfile', '-File', ('"' + $f.FullName + '"')) `
                -WorkingDirectory $Root -PassThru -NoNewWindow -RedirectStandardOutput $log -RedirectStandardError $err
            if (-not $p.WaitForExit([int]([Math]::Min([double]$TimeoutMinutes * 60000, [double][int]::MaxValue)))) {
                $timedOut = $true
                Stop-ProcessTree -ProcessId $p.Id
                $p.WaitForExit(10000) | Out-Null
            }
            else {
                $p.WaitForExit()
                $exit = $p.ExitCode
            }
        }
        catch {
            Add-Content -LiteralPath $log -Value ('runner error: ' + $_.Exception.Message)
        }
        if (Test-Path -LiteralPath $err -PathType Leaf) {
            $errText = Get-Content -LiteralPath $err -Raw
            if ($errText) { Add-Content -LiteralPath $log -Value ([Environment]::NewLine + '--- stderr ---' + [Environment]::NewLine + $errText) }
            Remove-Item -LiteralPath $err -Force -ErrorAction SilentlyContinue
        }
        $outcome = Get-ScriptTestOutcome -ExitCode $exit -TimedOut $timedOut
        $secs = [int][Math]::Round(([DateTime]::UtcNow - $start).TotalSeconds)
        Write-Host ('{0,-7} {1,5} s  {2}' -f $outcome, $secs, $rel)
        $rows += [pscustomobject]@{ file = $rel; outcome = $outcome; seconds = $secs; exitCode = $exit; log = $log }
    }

    $outcomes = @($rows | ForEach-Object { $_.outcome })
    $failedRows = @($rows | Where-Object { $_.outcome -ne 'PASS' })
    $total = [int][Math]::Round(([DateTime]::UtcNow - $runStart).TotalSeconds)
    Write-Host ('{0} file(s): {1} passed, {2} failed or timed out, {3} s. Output: {4}' -f
        $rows.Count, ($rows.Count - $failedRows.Count), $failedRows.Count, $total, $OutputRoot)
    foreach ($r in $failedRows) { Write-Host ('  {0}  {1}  log: {2}' -f $r.outcome, $r.file, $r.log) }

    $summary = [ordered]@{
        total   = $rows.Count
        passed  = $rows.Count - $failedRows.Count
        failed  = [string[]]@($failedRows | ForEach-Object { $_.file })
        seconds = $total
        files   = $rows
    }
    [IO.File]::WriteAllText((Join-Path $OutputRoot 'summary.json'), ($summary | ConvertTo-Json -Depth 4),
        [Text.UTF8Encoding]::new($false))

    exit (Get-ScriptTestsExitCode -Outcomes $outcomes)
}
