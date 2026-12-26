<#
.SYNOPSIS
    Live A/B timing of the background compilation warm-up (plan_background_compilation_warmup, Step 12).

.DESCRIPTION
    Starts throwaway HTTP servers from the PRODUCTION build (the newest build in <instances root>\builds,
    so the measured binary is the one a restart serves), one per measurement, each with
    --warmup-depth=<arm>, loads the RoslynSentinel solution over MCP (stateless streamable HTTP, POST /mcp),
    and times one tool call per restart. Arms: off, compilations, models. Plan Step 12 / Q17 schedule,
    17 restarts, interleaved across arms so slow drift (peer sessions building or testing) spreads over all arms:

      tc        first TypeConsumers(RoslynSentinel.Common): off waits 25 s after load, the others wait for
                the warm-up to report a final state, so the call lands within about a second of the end
      s8        first Search references on ReadSource, 8 s after load (stage 2 running in the models arm)
      b8        Build(level: quickBuild) 8 s after load (compilations and models arms)
      diag      Build(level: quickBuild) on project RoslynSentinel.Common right after load (off arm, one restart)
      tc-idle   models arm TypeConsumers after IdleMinutes (default 10) of idle: the instance is prepared
                (loaded, warm-up Completed) before the last three serial restarts so the idle gap overlaps
                them (an idle process uses no CPU) and its call is made last, alone on the machine.

    Per restart it waits for a quiet machine first (CPU under -QuietCpuPercent for three 2 s samples, up to
    -QuietMaxWaitSeconds) and records the CPU level; it also records the workspace version before and after
    the call (a changed version means a peer's edit was folded in: treat that row as contaminated and repeat it).
    One CSV row per measurement is appended to <OutDir>\results.csv at once. The script only reads the repo.

    Output goes under the scratch root (scripts\roslynsentinel-scratch.ps1), never in the repo.

.PARAMETER Only
    Regex over the run id (arm/measure#n, for example 'models/' or 'tc#1') to run a subset or repeat rows.
.PARAMETER Snapshot
    Measure a private copy of the working tree under the scratch root (refreshed with robocopy /MIR) instead of the shared
    tree, so peer sessions' edits cannot change the workspace mid-run. Run -Snapshot -Smoke once first to prime its restore.
.PARAMETER Smoke
    One cheap run (models arm): prints the raw wire format, the depth the server reports and a Search call; no timings kept.
.PARAMETER DryRun
    Print the run list and settings; start nothing.
.EXAMPLE
    .\scripts\Measure-CompilationWarmup.ps1 -Smoke
    .\scripts\Measure-CompilationWarmup.ps1
    .\scripts\Measure-CompilationWarmup.ps1 -Only 'models/tc#1'
#>
[CmdletBinding()]
param(
    [string]$ServerDir,
    [string]$SolutionPath,
    [string]$OutDir,
    [int]$BasePort = 5210,
    [int]$IdleMinutes = 10,
    [int]$OffWaitSeconds = 25,
    [int]$InWindowSeconds = 8,
    [int]$QuietCpuPercent = 25,
    [int]$QuietMaxWaitSeconds = 300,
    [int]$FinalStateTimeoutSeconds = 180,
    [string]$Only,
    [switch]$Snapshot,
    [switch]$Smoke,
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'roslynsentinel-scratch.ps1')
. (Join-Path $PSScriptRoot 'roslynsentinel-wireshape.ps1')

if (-not $SolutionPath) { $SolutionPath = Join-Path $repoRoot 'RoslynSentinel.slnx' }
if (-not $OutDir) {
    $OutDir = Join-Path (Get-RoslynSentinelScratchRoot -RepoRoot $repoRoot) ('warmup-ab\' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
}
if (-not $ServerDir) {
    $instancesRoot = if ($env:ROSLYNSENTINEL_INSTANCES_ROOT) { [Environment]::ExpandEnvironmentVariables($env:ROSLYNSENTINEL_INSTANCES_ROOT) } else { Join-Path $HOME 'RoslynSentinelInstances' }
    $latest = Get-Content -LiteralPath (Join-Path $instancesRoot 'builds\latest.json') -Raw | ConvertFrom-Json
    $ServerDir = Join-Path $instancesRoot ("builds\{0}\Advanced" -f $latest.buildSha8)
}
$exe = Join-Path $ServerDir 'RoslynSentinel.Server.Advanced.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw "Server binary not found: $exe (pass -ServerDir)." }

# -Snapshot: measure a private copy of the working tree (no .git, bin, obj of peers...) so peer sessions' edits to the
# shared tree cannot fold into the servers' workspaces mid-run. The copy keeps its own obj\ between runs (restore once).
if ($Snapshot) {
    $snapDir = Join-Path (Get-RoslynSentinelScratchRoot -RepoRoot $repoRoot) 'warmup-ab\snapshot'
    if (-not $DryRun) {
        New-Item -ItemType Directory -Force -Path $snapDir | Out-Null
        & robocopy $repoRoot $snapDir /MIR /XD .git bin obj .roslynsentinel bin-vscode .vs node_modules TestResults Worktree '_scratchbuild_*' /XF '*.log' /NFL /NDL /NJH /NJS /NP | Out-Null
        if ($LASTEXITCODE -ge 8) { throw "robocopy of the snapshot failed (exit $LASTEXITCODE)." }
    }
    $SolutionPath = Join-Path $snapDir 'RoslynSentinel.slnx'
}

# ---- run list (plan Step 12, Q17): 5 off + 6 compilations + 6 models = 17 restarts, interleaved ----
function New-Run([string]$Arm, [string]$Measure, [int]$N) {
    [pscustomobject]@{ Arm = $Arm; Measure = $Measure; N = $N; Id = "$Arm/$Measure#$N" }
}
$serial = New-Object System.Collections.Generic.List[object]
$idleRun = $null
foreach ($n in 1, 2) {
    foreach ($arm in 'off', 'compilations', 'models') {
        if ($arm -eq 'models' -and $n -eq 2) { $idleRun = New-Run $arm 'tc-idle' $n } else { $serial.Add((New-Run $arm 'tc' $n)) }
    }
    foreach ($arm in 'off', 'compilations', 'models') { $serial.Add((New-Run $arm 's8' $n)) }
    foreach ($arm in 'compilations', 'models') { $serial.Add((New-Run $arm 'b8' $n)) }
}
$serial.Add((New-Run 'off' 'diag' 1))
if ($Only) {
    $filtered = New-Object System.Collections.Generic.List[object]
    foreach ($r in $serial) { if ($r.Id -match $Only) { $filtered.Add($r) } }
    $serial = $filtered
    if ($idleRun -and $idleRun.Id -notmatch $Only) { $idleRun = $null }
}
$idlePrepareAt = if ($idleRun) { [Math]::Max(0, $serial.Count - 3) } else { -1 }

Write-Host "Server binary : $exe"
Write-Host "Solution      : $SolutionPath"
Write-Host "Output        : $OutDir"
Write-Host ("Runs          : {0} serial{1}" -f $serial.Count, $(if ($idleRun) { " + idle run $($idleRun.Id) (prepared before serial run $($idlePrepareAt + 1))" } else { '' }))
if ($DryRun) {
    $i = 0
    foreach ($r in $serial) { $i++; if ($i - 1 -eq $idlePrepareAt) { Write-Host "  -- prepare idle instance --" }; Write-Host ("  {0,2}. {1}" -f $i, $r.Id) }
    if ($idleRun) { Write-Host "  call $($idleRun.Id) after $IdleMinutes min idle, last, alone" }
    exit 0
}
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$csv = Join-Path $OutDir 'results.csv'

# ---- MCP over stateless streamable HTTP ----
Add-Type -AssemblyName System.Net.Http
$script:http = [System.Net.Http.HttpClient]::new()
$script:http.Timeout = [TimeSpan]::FromMinutes(30)
$script:rpcId = 0
$script:portCounter = 0

function Invoke-Rpc([string]$Url, [string]$Method, $Params) {
    $script:rpcId++
    $id = $script:rpcId
    $body = @{ jsonrpc = '2.0'; id = $id; method = $Method; params = $Params } | ConvertTo-Json -Depth 20 -Compress
    $req = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Post, $Url)
    $req.Content = [System.Net.Http.StringContent]::new($body, [System.Text.Encoding]::UTF8, 'application/json')
    $req.Headers.Accept.ParseAdd('application/json')
    $req.Headers.Accept.ParseAdd('text/event-stream')
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $resp = $script:http.SendAsync($req).GetAwaiter().GetResult()
    $text = $resp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
    $sw.Stop()
    $mediaType = if ($resp.Content.Headers.ContentType) { $resp.Content.Headers.ContentType.MediaType } else { '' }
    $msg = $null
    if ($mediaType -eq 'text/event-stream') {
        foreach ($line in ($text -split "`n")) {
            if ($line.StartsWith('data:')) {
                $candidate = $null
                try { $candidate = $line.Substring(5).Trim() | ConvertFrom-Json } catch { }
                if ($candidate -and $candidate.id -eq $id) { $msg = $candidate }
            }
        }
    }
    elseif ($text) { try { $msg = $text | ConvertFrom-Json } catch { } }
    [pscustomobject]@{ Ms = [Math]::Round($sw.Elapsed.TotalMilliseconds); HttpStatus = [int]$resp.StatusCode; MediaType = $mediaType; Raw = $text; Msg = $msg }
}

function Invoke-Tool([string]$Url, [string]$Name, [hashtable]$ToolArguments) {
    $r = Invoke-Rpc $Url 'tools/call' @{ name = $Name; arguments = $ToolArguments }
    $text = $null; $isError = $true; $data = $null
    if ($r.Msg -and $r.Msg.result) {
        $isError = [bool]$r.Msg.result.isError
        $first = @($r.Msg.result.content | Where-Object { $_.type -eq 'text' }) | Select-Object -First 1
        if ($first) { $text = $first.text; try { $data = ConvertFrom-WireShape ($text | ConvertFrom-Json) } catch { } }
    }
    elseif ($r.Msg -and $r.Msg.error) { $text = "rpc error: " + ($r.Msg.error | ConvertTo-Json -Compress -Depth 5) }
    else { $text = "no parsable response (HTTP $($r.HttpStatus), $($r.MediaType)): " + $r.Raw.Substring(0, [Math]::Min(300, $r.Raw.Length)) }
    [pscustomobject]@{ Ms = $r.Ms; IsError = $isError; Text = $text; Data = $data; Rpc = $r }
}

function Get-ServerStatus([string]$Url) {
    $t = Invoke-Tool $Url 'McpServerStatus' @{ reason = 'warm-up A/B harness status read' }
    if ($t.Data -and $t.Data.successData) {
        # workspaceVersion is only on the response's top level; copy it so callers read it from the status object.
        $t.Data.successData | Add-Member -NotePropertyName workspaceVersion -NotePropertyValue $t.Data.workspaceVersion -Force
        return $t.Data.successData
    }
    throw "McpServerStatus failed: $($t.Text)"
}

function Start-Instance([string]$Depth, [string]$Tag) {
    $script:portCounter++
    $port = $BasePort + $script:portCounter
    $wd = Join-Path $OutDir ("wd\" + $Tag)
    New-Item -ItemType Directory -Force -Path $wd | Out-Null
    $serverArgs = @('--transport=http', "--port=$port", '--bind=loopback', '--toolset=all',"--warmup-depth=$Depth", "--working-dir=$wd")
    $proc = Start-Process -FilePath $exe -ArgumentList $serverArgs -WindowStyle Hidden -PassThru `
        -RedirectStandardOutput (Join-Path $wd 'server.out.log') -RedirectStandardError (Join-Path $wd 'server.err.log')
    $url = "http://127.0.0.1:$port/mcp"
    $deadline = [DateTime]::UtcNow.AddSeconds(60)
    $up = $false
    while ([DateTime]::UtcNow -lt $deadline -and -not $proc.HasExited) {
        try { $null = Invoke-Rpc $url 'initialize' @{ protocolVersion = '2025-03-26'; capabilities = @{}; clientInfo = @{ name = 'warmup-ab'; version = '1' } }; $up = $true; break }
        catch { Start-Sleep -Milliseconds 300 }
    }
    if (-not $up) { if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force }; throw "Server for $Tag did not answer on $url (see $wd)." }
    [pscustomobject]@{ Proc = $proc; Url = $url; Depth = $Depth; Tag = $Tag; WorkDir = $wd }
}

function Stop-Instance($Instance) {
    if ($Instance -and $Instance.Proc -and -not $Instance.Proc.HasExited) {
        Stop-Process -Id $Instance.Proc.Id -Force -ErrorAction SilentlyContinue
        $null = $Instance.Proc.WaitForExit(15000)
    }
}

function Wait-QuietCpu {
    $deadline = [DateTime]::UtcNow.AddSeconds($QuietMaxWaitSeconds)
    while ($true) {
        $samples = (Get-Counter '\Processor(_Total)\% Processor Time' -SampleInterval 2 -MaxSamples 3).CounterSamples
        $avg = [Math]::Round(($samples | Measure-Object -Property CookedValue -Average).Average, 1)
        if ($avg -le $QuietCpuPercent -or [DateTime]::UtcNow -ge $deadline) { return $avg }
        Write-Host ("    machine busy ({0}% CPU), waiting for a quiet moment..." -f $avg)
    }
}

function Load-Instance($Instance) {
    $load = Invoke-Tool $Instance.Url 'LoadSolution' @{ reason = 'warm-up A/B harness load'; solutionPath = $SolutionPath; timeoutSeconds = 300 }
    if ($load.IsError) { throw "LoadSolution failed for $($Instance.Tag): $($load.Text)" }
    $deadline = [DateTime]::UtcNow.AddSeconds(120)
    $status = $null
    do {
        $status = Get-ServerStatus $Instance.Url
        if ($status.solutionLoadStatus -eq 'Loaded') { break }
        Start-Sleep -Milliseconds 250
    } while ([DateTime]::UtcNow -lt $deadline)
    if ($status.solutionLoadStatus -ne 'Loaded') { throw "Solution did not reach Loaded for $($Instance.Tag) (status $($status.solutionLoadStatus))." }
    $reported = if ($status.compilationWarmup) { [string]$status.compilationWarmup.depth } else { '' }
    if ($reported -ne $Instance.Depth -and $reported.ToLowerInvariant() -ne $Instance.Depth.ToLowerInvariant()) {
        throw "Instance $($Instance.Tag) reports warm-up depth '$reported', expected '$($Instance.Depth)': the --warmup-depth flag did not take effect."
    }
    [pscustomobject]@{ LoadMs = $load.Ms; Status = $status }
}

function Wait-WarmupFinal($Instance, [int]$TimeoutSeconds) {
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $status = $null
    do {
        $status = Get-ServerStatus $Instance.Url
        $state = if ($status.compilationWarmup) { [string]$status.compilationWarmup.state } else { '' }
        # NotRun right after a load is a race with the pass starting, so only depth off treats it as final.
        if ($state -in 'Completed', 'Cancelled', 'Failed') { return $status }
        if ($state -eq 'NotRun' -and $Instance.Depth -eq 'off') { return $status }
        Start-Sleep -Milliseconds 500
    } while ([DateTime]::UtcNow -lt $deadline)
    return $status
}

function Write-Row($Run, $Call, $Extra) {
    $w = $Extra.StatusAfter.compilationWarmup
    $res = if ($w) { $w.result } else { $null }
    $row = [ordered]@{
        Utc = [DateTime]::UtcNow.ToString('o'); Arm = $Run.Arm; Measure = $Run.Measure; Restart = $Run.N
        CallMs = $Call.Ms; IsError = $Call.IsError; LoadMs = $Extra.LoadMs; CpuBefore = $Extra.Cpu
        WarmupState = $(if ($w) { $w.state } else { '' })
        CompilationsMs = $(if ($res) { $res.compilationsMs } else { '' }); ModelsMs = $(if ($res) { $res.modelsMs } else { '' })
        ProjectsCompiled = $(if ($res) { $res.projectsCompiled } else { '' }); TreesBound = $(if ($res) { $res.treesBound } else { '' })
        SinceCompletedMs = $Extra.SinceCompletedMs
        VersionBefore = $Extra.VersionBefore; VersionAfter = $Extra.StatusAfter.workspaceVersion
        VersionChanged = ($Extra.VersionBefore -ne $Extra.StatusAfter.workspaceVersion)
        Note = (($Call.Text -replace '\s+', ' ') + ' ').Substring(0, [Math]::Min(140, (($Call.Text -replace '\s+', ' ') + ' ').Length))
    }
    [pscustomobject]$row | Export-Csv -LiteralPath $csv -Append -NoTypeInformation
    Write-Host ("    -> {0} {1}#{2}: call {3:N1} s, load {4:N1} s, cpu {5}%{6}{7}" -f $Run.Arm, $Run.Measure, $Run.N, ($Call.Ms / 1000), ($Extra.LoadMs / 1000), $Extra.Cpu,
        $(if ($Call.IsError) { ', ERROR' } else { '' }), $(if ($row.VersionChanged) { ', WORKSPACE VERSION CHANGED (contaminated)' } else { '' }))
}

function Invoke-MeasuredCall($Instance, [string]$Measure) {
    switch ($Measure) {
        { $_ -in 'tc', 'tc-idle' } { return Invoke-Tool $Instance.Url 'TypeConsumers' @{ reason = 'warm-up A/B first TypeConsumers'; project = 'RoslynSentinel.Common'; includeTests = $false; treatAsTestProjects = @('RoslynSentinel.Tests.Support.Basic', 'RoslynSentinel.Tests.Support.Advanced') } }
        's8' { return Invoke-Tool $Instance.Url 'Search' @{ reason = 'warm-up A/B first Search references'; mode = 'references'; query = 'ReadSource' } }
        'b8' { return Invoke-Tool $Instance.Url 'Build' @{ reason = 'warm-up A/B quick build'; level = 'quickBuild'; scope = 'solution' } }
        'diag' { return Invoke-Tool $Instance.Url 'Build' @{ reason = 'warm-up A/B cold diagnostics'; level = 'quickBuild'; scope = 'project'; scopeName = 'RoslynSentinel.Common' } }
    }
    throw "Unknown measure $Measure"
}

function Invoke-SerialRun($Run, [int]$Index, [int]$Total) {
    Write-Host ("[{0}/{1}] {2}" -f $Index, $Total, $Run.Id)
    $cpu = Wait-QuietCpu
    $inst = Start-Instance $Run.Arm ("run{0:00}-{1}-{2}{3}" -f $Index, $Run.Arm, $Run.Measure, $Run.N)
    try {
        $l = Load-Instance $inst
        $clock = [System.Diagnostics.Stopwatch]::StartNew()
        $versionBefore = $l.Status.workspaceVersion
        $sinceCompleted = ''
        switch ($Run.Measure) {
            'tc' {
                if ($Run.Arm -eq 'off') { while ($clock.Elapsed.TotalSeconds -lt $OffWaitSeconds) { Start-Sleep -Milliseconds 200 } }
                else {
                    $final = Wait-WarmupFinal $inst $FinalStateTimeoutSeconds
                    $versionBefore = $final.workspaceVersion
                    $mark = [System.Diagnostics.Stopwatch]::StartNew()
                }
            }
            { $_ -in 's8', 'b8' } { while ($clock.Elapsed.TotalSeconds -lt $InWindowSeconds) { Start-Sleep -Milliseconds 50 } }
        }
        $call = Invoke-MeasuredCall $inst $Run.Measure
        if ($Run.Measure -eq 'tc' -and $Run.Arm -ne 'off') { $sinceCompleted = [Math]::Round($mark.Elapsed.TotalMilliseconds - $call.Ms) }
        $after = if ($Run.Arm -eq 'off') { Get-ServerStatus $inst.Url } else { Wait-WarmupFinal $inst $FinalStateTimeoutSeconds }
        Write-Row $Run $call @{ LoadMs = $l.LoadMs; Cpu = $cpu; VersionBefore = $versionBefore; StatusAfter = $after; SinceCompletedMs = $sinceCompleted }
    }
    finally { Stop-Instance $inst }
}

function Invoke-Smoke {
    Write-Host 'Smoke: models arm, raw wire format and flag check (no timings kept)'
    $inst = Start-Instance 'models' 'smoke'
    try {
        $init = Invoke-Rpc $inst.Url 'initialize' @{ protocolVersion = '2025-03-26'; capabilities = @{}; clientInfo = @{ name = 'warmup-ab'; version = '1' } }
        Write-Host ("initialize: HTTP {0}, {1}, {2} ms; first 200 chars: {3}" -f $init.HttpStatus, $init.MediaType, $init.Ms, $init.Raw.Substring(0, [Math]::Min(200, $init.Raw.Length)))
        $l = Load-Instance $inst
        Write-Host ("LoadSolution ok in {0} ms; depth reported by the server: {1}" -f $l.LoadMs, $l.Status.compilationWarmup.depth)
        $final = Wait-WarmupFinal $inst $FinalStateTimeoutSeconds
        Write-Host ("warm-up: {0}" -f ($final.compilationWarmup | ConvertTo-Json -Compress -Depth 6))
        $s = Invoke-MeasuredCall $inst 's8'
        Write-Host ("Search references: {0} ms, isError={1}; {2}" -f $s.Ms, $s.IsError, $s.Text.Substring(0, [Math]::Min(300, $s.Text.Length)))
        $d = Invoke-MeasuredCall $inst 'diag'
        Write-Host ("Build quickBuild (project): {0} ms, isError={1}; {2}" -f $d.Ms, $d.IsError, $d.Text.Substring(0, [Math]::Min(300, $d.Text.Length)))
        $b = Invoke-MeasuredCall $inst 'b8'
        Write-Host ("Build quickBuild: {0} ms, isError={1}; {2}" -f $b.Ms, $b.IsError, $b.Text.Substring(0, [Math]::Min(300, $b.Text.Length)))
    }
    finally { Stop-Instance $inst }
}

# ---- main ----
$idle = $null
try {
    if ($Smoke) { Invoke-Smoke; return }
    $i = 0
    foreach ($r in $serial) {
        if ($i -eq $idlePrepareAt -and $idleRun -and -not $idle) {
            Write-Host "Preparing the idle instance ($($idleRun.Id)): load and wait for the warm-up to finish; then it idles while the remaining runs go."
            $idleCpu = Wait-QuietCpu
            $inst = Start-Instance 'models' 'idle-models'
            $l = Load-Instance $inst
            $final = Wait-WarmupFinal $inst $FinalStateTimeoutSeconds
            $idle = [pscustomobject]@{ Inst = $inst; LoadMs = $l.LoadMs; Cpu = $idleCpu; Clock = [System.Diagnostics.Stopwatch]::StartNew(); VersionBefore = $final.workspaceVersion }
            Write-Host ("  idle instance ready (warm-up {0}); its call is due in {1} min" -f $final.compilationWarmup.state, $IdleMinutes)
        }
        $i++
        Invoke-SerialRun $r $i $serial.Count
    }
    if ($idleRun -and -not $idle) {
        Write-Host "Preparing the idle instance ($($idleRun.Id)) (no serial runs left to overlap)."
        $idleCpu = Wait-QuietCpu
        $inst = Start-Instance 'models' 'idle-models'
        $l = Load-Instance $inst
        $final = Wait-WarmupFinal $inst $FinalStateTimeoutSeconds
        $idle = [pscustomobject]@{ Inst = $inst; LoadMs = $l.LoadMs; Cpu = $idleCpu; Clock = [System.Diagnostics.Stopwatch]::StartNew(); VersionBefore = $final.workspaceVersion }
    }
    if ($idle) {
        $remaining = [TimeSpan]::FromMinutes($IdleMinutes) - $idle.Clock.Elapsed
        if ($remaining.TotalSeconds -gt 0) { Write-Host ("Waiting {0:N0} s for the idle gap to reach {1} min..." -f $remaining.TotalSeconds, $IdleMinutes); Start-Sleep -Seconds ([int][Math]::Ceiling($remaining.TotalSeconds)) }
        $cpuNow = Wait-QuietCpu
        $sinceDone = [Math]::Round($idle.Clock.Elapsed.TotalMilliseconds)
        $call = Invoke-MeasuredCall $idle.Inst 'tc-idle'
        $after = Get-ServerStatus $idle.Inst.Url
        Write-Row $idleRun $call @{ LoadMs = $idle.LoadMs; Cpu = $cpuNow; VersionBefore = $idle.VersionBefore; StatusAfter = $after; SinceCompletedMs = $sinceDone }
    }
    Write-Host "Done. Results: $csv"
}
finally {
    if ($idle) { Stop-Instance $idle.Inst }
    $script:http.Dispose()
}
