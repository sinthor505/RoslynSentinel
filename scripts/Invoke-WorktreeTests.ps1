<#
.SYNOPSIS
    Build and test a commit of this repo in a separate git worktree, so a test run never shares
    bin/ or obj/ with the main working tree (where implementers build and RunTest runs).

.DESCRIPTION
    Stopgap for the TODO.md TOOL-GAP "RunTest/Build cannot target a git worktree". Typical use: a
    background agent tests the last committed slice while implementation continues on the next one.

    1. Ensures -RepoPath is a git worktree of THIS repo (creates it detached at -Ref if missing;
       refuses the main working tree, which would defeat the point).
    2. With -Ref, moves the worktree to that commit (detached; refuses a dirty worktree).
    3. Builds RoslynSentinel.slnx once (no MSBuild node reuse, no build servers, so it cannot hold
       locks that the main tree's builds would trip over).
    4. Runs `dotnet test --no-build` per test project, one TRX each: concurrently for -Suite fast (unless
       -Sequential), one at a time for -Suite full (unless -Parallel). An unfiltered full run first runs
       the [Category("Ratchet")] tests and stops on a ratchet failure (see -NoFailFast).
    5. Prints a per-project summary plus each failed test's name and first message line, writes
       summary.json beside the TRX files, and exits 0 (all passed), 1 (test failures) or 2 (build
       failed or setup error).

    Does not stop or touch any running RoslynSentinel server (unlike build.ps1).

.PARAMETER RepoPath
    Absolute path of a reusable worktree, e.g. c:\tmp\rs-testtree-debug. Keep it outside the repo so
    searches and diffs of the main tree never see it. Two runs (or two sessions) on the same -RepoPath
    collide: prefer -WorktreeRoot, which gives every run its own worktree. Use -RepoPath only for a
    persistent worktree you debug in yourself. Exactly one of -RepoPath / -WorktreeRoot.

.PARAMETER WorktreeRoot
    Absolute parent folder for a fresh, unique worktree per run (e.g. c:\tmp\rs-testtrees), named
    <commit8>-<yyyyMMdd-HHmmss>-<pid>, so several runs (one per committed slice) never block each
    other on a folder. Results go to <WorktreeRoot>\_results\<name>\ (summary.json, TRX, logs) and
    the worktree is removed afterwards unless -KeepWorktree. At most -MaxConcurrent runs build and
    test at once (machine-wide slots); later runs wait for a slot, which keeps CPU contention from
    turning load-sensitive tests into timeouts.

.PARAMETER MaxConcurrent
    With -WorktreeRoot: number of runs allowed to build/test at the same time. Default 2.

.PARAMETER KeepWorktree
    With -WorktreeRoot: keep the worktree after the run (for debugging a failure in place).

.PARAMETER Ref
    Commit, branch or tag to test (checked out detached). Omit to test the worktree as it is.
    Default when the worktree has to be created: HEAD of the main repo.

.PARAMETER Projects
    Test project names (e.g. RoslynSentinel.Tests.Engines.Basic). Default: every RoslynSentinel.Tests*
    project except Support libraries and *.Live projects (live fixtures need a model host).

.PARAMETER Filter
    Passed to `dotnet test --filter` for every project (combined with -Suite).

.PARAMETER Suite
    Without -Suite: full when -Filter is given (so filtered runs keep their OutOfProcess tests), fast
    otherwise. full runs everything. fast excludes [Category("OutOfProcess")] fixtures, exactly as
    RunTest's default does (the filter mirrors TestSuiteFilter.Compose). build.ps1 -Fast and
    Test-Parallel.ps1 -Filter apply the same category filter to every project.

.PARAMETER WithRatchets
    Always adds RoslynSentinel.Tests.Ratchets (most source ratchets live there) to the selected
    projects, whatever -Projects names. With -Filter, also runs every test marked [Category("Ratchet")]
    in each selected project (the effective filter becomes
    "(<suite-composed filter>)|TestCategory=Ratchet", keyed on -Filter).
    Ratchets scan the source tree and have caught regressions that class-filtered runs missed.
    Without -Filter the filter is unchanged, since an unfiltered run already runs everything in a
    selected project.

.PARAMETER NoFailFast
    An unfiltered -Suite full run first runs every [Category("Ratchet")] test, concurrently per project.
    A ratchet failure stops the run, so it costs seconds instead of a whole full run.
    -NoFailFast skips this stage.
    Fast runs have no such stage, because they already finish in about 4-5 minutes.

.PARAMETER Parallel
    The projects run concurrently. This is the default for -Suite fast.
    Measured 2026-11-22 at cc990855, 3 runs each, all green, no load timeouts: fast sequential 548-563 s, fast parallel 258-294 s.
    For -Suite full it stays opt-in, because CPU contention makes the OutOfProcess build-timeout fixtures (BuildCascadeFixtureTests.FullBuild_* and similar) time out more often.

.PARAMETER Sequential
    Forces one project at a time for -Suite fast. Cannot be combined with -Parallel.

.PARAMETER HangTimeoutMinutes
    Optional per-project `--blame-hang-timeout`; a hung test is killed and reported.

.PARAMETER ProcessTimeLimitMinutes
    Wall-clock limit (default 30) for the test processes of one stage (ratchet stage, parallel set, or one
    sequential project). A process still alive then is killed with its tree (a leftover Roslyn BuildHost can
    hold a finished run open). A killed project whose trx exists counts by its trx and carries a note in
    summary.json; one without a trx is a failure.

.PARAMETER SkipBuild
    Reuse the worktree's existing build (only valid when -Ref did not move it).

.EXAMPLE
    pwsh -File scripts/Invoke-WorktreeTests.ps1 -WorktreeRoot c:\tmp\rs-testtrees -Ref HEAD -Projects RoslynSentinel.Tests.Engines.Basic,RoslynSentinel.Tests.Tools.Basic
    No -Suite and no -Filter, so the suite is fast.

.EXAMPLE
    pwsh -File scripts/Invoke-WorktreeTests.ps1 -RepoPath c:\tmp\rs-testtree-debug -Ref 3e4ed6fa -Filter "FullyQualifiedName~FoldPending"
    -Filter given and no -Suite, so the suite is full (OutOfProcess fixtures still run).

.EXAMPLE
    pwsh -File scripts/Invoke-WorktreeTests.ps1 -WorktreeRoot c:\tmp\rs-testtrees -Ref 1b7879d7 -Projects RoslynSentinel.Tests.Tools.Basic -Filter "FullyQualifiedName~GitCommitSeamParityTests"
    -Filter given and no -Suite, so the suite is full (OutOfProcess fixtures still run).

.EXAMPLE
    pwsh -File scripts/Invoke-WorktreeTests.ps1 -WorktreeRoot c:\tmp\rs-testtrees -Ref HEAD -Projects RoslynSentinel.Tests.Tools.Basic -Filter "FullyQualifiedName~GitCommitSeamParityTests" -WithRatchets
    -Filter given and no -Suite, so the suite is full (OutOfProcess fixtures still run).

.EXAMPLE
    pwsh -File scripts/Invoke-WorktreeTests.ps1 -WorktreeRoot c:\tmp\rs-testtrees -Ref HEAD -Suite fast
#>
[CmdletBinding()]
param(
    [string]$RepoPath,

    [string]$WorktreeRoot,

    [ValidateRange(1, 8)]
    [int]$MaxConcurrent = 2,

    [switch]$KeepWorktree,

    [string]$Ref,

    [string[]]$Projects,

    [string]$Filter,

    [ValidateSet('full', 'fast')]
    [string]$Suite,

    [switch]$WithRatchets,

    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',

    [switch]$Parallel,

    [switch]$Sequential,

    [int]$HangTimeoutMinutes = 0,

    [ValidateRange(0.01, 1440)]
    [double]$ProcessTimeLimitMinutes = 30,

    [switch]$SkipBuild,

    [switch]$NoFailFast
)

# No -Suite: full when -Filter is given (filtered runs keep their OutOfProcess tests), fast otherwise.
# Assigned before any $Suite use below; the ValidateSet accepts both values.
if (-not $PSBoundParameters.ContainsKey('Suite')) {
    $Suite = if ([string]::IsNullOrWhiteSpace($Filter)) { 'fast' } else { 'full' }
}

# Suite filter mirrors TestSuiteFilter.Compose (RoslynSentinel.Engines.Basic). -WithRatchets keys on the
# ORIGINAL -Filter: a fast unfiltered run already runs the ratchets, because the OutOfProcess exclusion
# does not exclude them. The union is parenthesised because `&` binds tighter than `|` in vstest filters.
$suiteFilter = if ($Suite -eq 'fast') {
    if ([string]::IsNullOrWhiteSpace($Filter)) { 'TestCategory!=OutOfProcess' } else { "($($Filter.Trim()))&TestCategory!=OutOfProcess" }
} else { $Filter }
$effectiveFilter = if ($WithRatchets -and $Filter) { "($suiteFilter)|TestCategory=Ratchet" } else { $suiteFilter }

$ErrorActionPreference = 'Stop'
$mainRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path.TrimEnd('\')
$excludedByDefault = @('Live')

$isolated = $false
$slot = $null

# Every exit after setup goes through here: release the concurrency slot and, for a -WorktreeRoot
# run, remove the per-run worktree (results live outside it).
function Finish([int]$code) {
    if ($script:slot) { try { $script:slot.ReleaseMutex() } catch { } ; $script:slot.Dispose(); $script:slot = $null }
    if ($script:isolated -and -not $KeepWorktree -and (Test-Path $script:RepoPath)) {
        & git -C $script:mainRoot worktree remove --force $script:RepoPath 2>&1 | Out-Null
        if (Test-Path $script:RepoPath) { Remove-Item $script:RepoPath -Recurse -Force -ErrorAction SilentlyContinue }
        & git -C $script:mainRoot worktree prune 2>&1 | Out-Null
    }
    exit $code
}

function Fail([string]$message) {
    Write-Host "ERROR: $message"
    Finish 2
}

if ([bool]$RepoPath -eq [bool]$WorktreeRoot) { Fail "pass exactly one of -RepoPath (reusable worktree) or -WorktreeRoot (fresh worktree per run)." }
if ($Parallel -and $Sequential) { Fail "pass at most one of -Parallel and -Sequential" }
$runParallel = $Parallel -or ($Suite -eq 'fast' -and -not $Sequential)
if ($WorktreeRoot) {
    if (-not [System.IO.Path]::IsPathRooted($WorktreeRoot)) { Fail "-WorktreeRoot must be absolute: $WorktreeRoot" }
    $WorktreeRoot = [System.IO.Path]::GetFullPath($WorktreeRoot).TrimEnd('\')
    $refToTest = if ($Ref) { $Ref } else { 'HEAD' }
    $commit = (& git -C $mainRoot rev-parse --verify "$refToTest^{commit}" 2>$null)
    if ($LASTEXITCODE -ne 0 -or -not $commit) { Fail "cannot resolve -Ref '$refToTest' in $mainRoot" }
    $Ref = $commit
    $runName = '{0}-{1:yyyyMMdd-HHmmss}-{2}' -f $commit.Substring(0, 8), (Get-Date), $PID
    New-Item -ItemType Directory -Path $WorktreeRoot -Force | Out-Null
    $RepoPath = Join-Path $WorktreeRoot $runName
    $isolated = $true
}

function Get-CommonDir([string]$path) {
    $dir = (& git -C $path rev-parse --path-format=absolute --git-common-dir 2>$null)
    if ($LASTEXITCODE -ne 0 -or -not $dir) { return $null }
    return ((Resolve-Path $dir).Path.TrimEnd('\'))
}

# --- 1. Worktree ---------------------------------------------------------------------------
if (-not [System.IO.Path]::IsPathRooted($RepoPath)) { Fail "-RepoPath must be absolute: $RepoPath" }
$RepoPath = [System.IO.Path]::GetFullPath($RepoPath).TrimEnd('\')
if ($RepoPath -ieq $mainRoot) { Fail "-RepoPath is the main working tree; use a separate worktree (prefer -WorktreeRoot c:\tmp\rs-testtrees)." }

$mainCommon = Get-CommonDir $mainRoot
if (-not $mainCommon) { Fail "cannot read the git common dir of $mainRoot" }

if (-not (Test-Path $RepoPath)) {
    $createAt = if ($Ref) { $Ref } else { 'HEAD' }
    Write-Host "Creating worktree $RepoPath at $createAt (detached)..."
    & git -C $mainRoot worktree add --quiet --detach $RepoPath $createAt 2>&1 | ForEach-Object { Write-Host "  $_" }
    if ($LASTEXITCODE -ne 0) { Fail "git worktree add failed" }
    $SkipBuild = $false
} else {
    $wtCommon = Get-CommonDir $RepoPath
    if (-not $wtCommon) { Fail "$RepoPath exists but is not a git worktree" }
    if ($wtCommon -ine $mainCommon) { Fail "$RepoPath is a worktree of a different repository ($wtCommon)" }

    # --- 2. Move to -Ref ---------------------------------------------------------------------
    if ($Ref) {
        $dirty = & git -C $RepoPath status --porcelain --untracked-files=no
        if ($dirty) { Fail "worktree $RepoPath has uncommitted changes; refusing to move it:`n$($dirty -join "`n")" }
        $target = (& git -C $mainRoot rev-parse --verify "$Ref^{commit}" 2>$null)
        if ($LASTEXITCODE -ne 0) { Fail "cannot resolve -Ref '$Ref' in $mainRoot" }
        $current = (& git -C $RepoPath rev-parse HEAD)
        if ($current -ne $target) {
            & git -C $RepoPath checkout --detach --quiet $target 2>&1 | ForEach-Object { Write-Host "  $_" }
            if ($LASTEXITCODE -ne 0) { Fail "checkout of $target in $RepoPath failed" }
            $SkipBuild = $false
        }
    }
}

# Some agent definitions under .claude/agents are git-ignored (local config), yet Tests.Server reads
# them (AgentFile_* tests). Mirror the main tree's copies so a worktree run matches a main-tree run.
$agentsSrc = Join-Path $mainRoot '.claude\agents'
if (Test-Path $agentsSrc) {
    $agentsDst = Join-Path $RepoPath '.claude\agents'
    New-Item -ItemType Directory -Path $agentsDst -Force | Out-Null
    # Only the untracked ones: overwriting a tracked file would test the main tree's version and
    # leave the worktree dirty (the next -Ref move refuses a dirty worktree).
    $tracked = @(& git -C $RepoPath ls-files .claude/agents | ForEach-Object { Split-Path $_ -Leaf })
    Get-ChildItem -Path $agentsSrc -Filter '*.md' |
        Where-Object { $tracked -notcontains $_.Name } |
        ForEach-Object { Copy-Item -Path $_.FullName -Destination $agentsDst -Force }
}

$head = (& git -C $RepoPath rev-parse HEAD)
$subject = (& git -C $RepoPath log -1 --format=%s HEAD)
Write-Host "Testing $head  $subject"
Write-Host "Worktree: $RepoPath"

# --- Projects --------------------------------------------------------------------------------
# Each 'RoslynSentinel.Tests*' folder holds one csproj (not recursive); its name may differ from the folder name.
$all = Get-ChildItem -Path $RepoPath -Directory -Filter 'RoslynSentinel.Tests*' |
    ForEach-Object { Get-ChildItem -LiteralPath $_.FullName -Filter '*.csproj' -File } |
    ForEach-Object { $_.FullName } |
    Where-Object { (Split-Path $_ -LeafBase) -notmatch '^RoslynSentinel\.Tests\.Support\.' }

if ($Projects) {
    # `pwsh -File` passes "A,B,C" as one string, not an array; accept both forms.
    $Projects = $Projects | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ }
    $selected = foreach ($name in $Projects) {
        $match = $all | Where-Object { (Split-Path $_ -LeafBase) -ieq $name }
        if (-not $match) { Fail "unknown test project '$name'. Known: $((($all | ForEach-Object { Split-Path $_ -LeafBase }) -join ', '))" }
        $match
    }
} else {
    # Default selection only takes projects listed in RoslynSentinel.slnx: a detached project
    # (e.g. Tests.Integration) is never built by the solution build, so it would report "no TRX".
    $slnxText = Get-Content (Join-Path $RepoPath 'RoslynSentinel.slnx') -Raw
    $selected = $all | Where-Object {
        $leaf = Split-Path $_ -LeafBase
        (-not ($excludedByDefault | Where-Object { $leaf -like "*.$_" })) -and
            $slnxText.Contains("$leaf.csproj")
    }
}

# -WithRatchets: the ratchet project runs even when -Projects does not name it (added once).
if ($WithRatchets) {
    $ratchetProject = $all | Where-Object { (Split-Path $_ -LeafBase) -ieq 'RoslynSentinel.Tests.Ratchets' }
    if (-not $ratchetProject) {
        Write-Host 'WARNING: -WithRatchets: this commit has no RoslynSentinel.Tests.Ratchets project.'
    } elseif (@($selected) -notcontains $ratchetProject) {
        $selected = @($selected) + $ratchetProject
    }
}

$resultsDir = if ($isolated) { Join-Path $WorktreeRoot "_results\$runName" } else { Join-Path $RepoPath 'TestResults\worktree-run' }
if (Test-Path $resultsDir) { Remove-Item $resultsDir -Recurse -Force }
New-Item -ItemType Directory -Path $resultsDir | Out-Null

# --- Concurrency slot (-WorktreeRoot runs) ------------------------------------------------------
# Named mutexes, one per slot: the OS releases a slot when its process dies (abandoned mutex), so a
# killed run never leaks one (a named semaphore would).
if ($isolated) {
    $waitStart = Get-Date
    $announced = $false
    while (-not $slot) {
        for ($i = 0; $i -lt $MaxConcurrent -and -not $slot; $i++) {
            $m = [System.Threading.Mutex]::new($false, "Global\RoslynSentinelWorktreeTests-slot$i")
            $got = $false
            try { $got = $m.WaitOne(0) } catch [System.Threading.AbandonedMutexException] { $got = $true }
            if ($got) { $slot = $m } else { $m.Dispose() }
        }
        if (-not $slot) {
            if (-not $announced) { Write-Host "Waiting for a test slot ($MaxConcurrent in use)..."; $announced = $true }
            Start-Sleep -Seconds 5
        }
    }
    if ($announced) { Write-Host ("Got a slot after {0:n0}s" -f ((Get-Date) - $waitStart).TotalSeconds) }
}

# Keep this run's MSBuild/compiler processes private to it, so they cannot lock files that the
# main tree's builds use, and do not outlive the run.
$env:MSBUILDDISABLENODEREUSE = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

$sw = [System.Diagnostics.Stopwatch]::StartNew()

# --- 3. Build --------------------------------------------------------------------------------
if (-not $SkipBuild) {
    $buildLog = Join-Path $resultsDir 'build.log'
    Write-Host "Building RoslynSentinel.slnx ($Configuration)..."
    & dotnet build (Join-Path $RepoPath 'RoslynSentinel.slnx') -c $Configuration --nologo -nodeReuse:false --disable-build-servers *> $buildLog
    if ($LASTEXITCODE -ne 0) {
        Write-Host "BUILD FAILED - see $buildLog"
        Get-Content $buildLog | Select-String -Pattern ': error ' | Select-Object -First 20 | ForEach-Object { Write-Host "  $($_.Line.Trim())" }
        Finish 2
    }
    Write-Host ("Build OK in {0:n0}s" -f $sw.Elapsed.TotalSeconds)
}

# --- 4. Test ---------------------------------------------------------------------------------
function Get-TestArgs([string]$project) {
    $leaf = Split-Path $project -LeafBase
    $testArgs = @('test', $project, '-c', $Configuration, '--no-build', '--nologo',
        '--results-directory', $resultsDir, '--logger', "trx;LogFileName=$leaf.trx")
    if ($effectiveFilter) { $testArgs += @('--filter', $effectiveFilter) }
    if ($HangTimeoutMinutes -gt 0) { $testArgs += @('--blame-hang', '--blame-hang-timeout', "$($HangTimeoutMinutes)m") }
    return $testArgs
}

# Last line of a test log that names a failure (error, fail, exception, teardown), else its last
# non-empty line. Empty when the file is missing.
function Get-FailureLogLine([string]$path) {
    if (-not (Test-Path $path)) { return '' }
    $lines = @(Get-Content $path -Tail 300 | Where-Object { $_.Trim() })
    if ($lines.Count -eq 0) { return '' }
    $named = @($lines | Where-Object { $_ -match '(?i)error|fail|exception|teardown' })
    $pick = if ($named.Count -gt 0) { $named[-1] } else { $lines[-1] }
    return $pick.Trim()
}

# Waits for the job processes ({ leaf; proc }) up to -ProcessTimeLimitMinutes (one shared deadline: the
# jobs are started together, or one at a time). A process still alive at the deadline is killed with its
# whole tree (a leftover Roslyn BuildHost can keep a finished test run alive); returns the killed jobs.
function Wait-ProcessLimited([object[]]$procJobs) {
    $deadline = (Get-Date).AddMinutes($ProcessTimeLimitMinutes)
    $killed = @()
    foreach ($j in $procJobs) {
        $remainingMs = [int][Math]::Max(0, ($deadline - (Get-Date)).TotalMilliseconds)
        if ($j.proc.WaitForExit($remainingMs)) { continue }
        try { $j.proc.Kill($true) } catch { }
        $null = $j.proc.WaitForExit(30000)
        $killed += $j
    }
    return $killed
}

# --- Ratchet-first stage (unfiltered -Suite full only) ---------------------------------------
# Every [Category("Ratchet")] test in every selected project runs concurrently before the project
# loop, so a red ratchet stops the run in seconds. Unlike the project loop below, a missing TRX
# counts as a pass here: a project with no ratchet tests matches zero tests and writes no TRX.
$ratchetStageSeconds = $null
if ($Suite -eq 'full' -and -not $Filter -and -not $NoFailFast) {
    $ratchetStart = Get-Date
    $ratchetDir = Join-Path $resultsDir 'ratchet-stage'
    New-Item -ItemType Directory -Path $ratchetDir -Force | Out-Null
    $ratchetJobs = foreach ($p in $selected) {
        $leaf = Split-Path $p -LeafBase
        $log = Join-Path $ratchetDir "$leaf.log"
        $proc = Start-Process -FilePath 'dotnet' -ArgumentList @('test', $p, '-c', $Configuration, '--no-build', '--nologo',
            '--results-directory', $ratchetDir, '--logger', "trx;LogFileName=$leaf.trx", '--filter', 'TestCategory=Ratchet') `
            -RedirectStandardOutput $log -RedirectStandardError "$log.err" -NoNewWindow -PassThru
        [pscustomobject]@{ leaf = $leaf; proc = $proc }
    }
    foreach ($j in (Wait-ProcessLimited $ratchetJobs)) { Write-Host "Ratchet stage: killed $($j.leaf) after the $ProcessTimeLimitMinutes-minute time limit" }
    $ratchetRows = @()
    foreach ($j in $ratchetJobs) {
        $row = [ordered]@{ project = $j.leaf; total = 0; passed = 0; failed = 0; failures = @() }
        $trx = Join-Path $ratchetDir "$($j.leaf).trx"
        if (Test-Path $trx) {
            [xml]$x = Get-Content $trx -Raw
            $ns = @{ t = 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010' }
            $c = (Select-Xml -Xml $x -XPath '//t:ResultSummary/t:Counters' -Namespace $ns).Node
            $row.total = [int]$c.total
            $row.passed = [int]$c.passed
            $row.failed = [int]$c.failed + [int]$c.error + [int]$c.timeout + [int]$c.aborted
            foreach ($r in (Select-Xml -Xml $x -XPath "//t:UnitTestResult[@outcome='Failed']" -Namespace $ns)) {
                $msg = $r.Node.Output.ErrorInfo.Message
                $first = if ($msg) { ($msg -split "`r?`n" | Where-Object { $_.Trim() } | Select-Object -First 1).Trim() } else { '' }
                $row.failures += [ordered]@{ test = $r.Node.testName; message = $first }
            }
        }
        $ratchetRows += $row
    }
    $ratchetStageSeconds = [int]((Get-Date) - $ratchetStart).TotalSeconds
    $ratchetCount = [int](($ratchetRows | ForEach-Object { $_.total } | Measure-Object -Sum).Sum)
    $ratchetFailCount = [int](($ratchetRows | ForEach-Object { $_.failed } | Measure-Object -Sum).Sum)
    Write-Host "Ratchet stage: $ratchetCount tests, $ratchetFailCount failed in $($ratchetStageSeconds)s"
    if ($ratchetFailCount -gt 0) {
        foreach ($row in @($ratchetRows | Where-Object { $_.failed -gt 0 })) {
            Write-Host ''
            Write-Host "Failed in $($row.project):"
            foreach ($f in $row.failures) { Write-Host "  $($f.test)`n      $($f.message)" }
        }
        $ratchetSummary = [ordered]@{
            commit   = $head
            subject  = $subject
            worktree = $RepoPath
            filter   = $effectiveFilter
            suite    = $Suite
            parallel = $runParallel
            stage    = 'ratchet'
            seconds  = $ratchetStageSeconds
            projects = @($ratchetRows)
        }
        $ratchetSummary | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $resultsDir 'summary.json') -Encoding utf8
        Write-Host 'Ratchet failure: stopping before the project loop (pass -NoFailFast to run everything)'
        Finish 1
    }
}

# project leaf name -> dotnet exit code (set for both the parallel and sequential paths)
$exitCodes = @{}
# project leaf names whose test process was killed at the time limit
$killedLeaves = @{}

if ($runParallel) {
    $jobs = foreach ($p in $selected) {
        $leaf = Split-Path $p -LeafBase
        $log = Join-Path $resultsDir "$leaf.log"
        $proc = Start-Process -FilePath 'dotnet' -ArgumentList (Get-TestArgs $p) -RedirectStandardOutput $log `
            -RedirectStandardError "$log.err" -NoNewWindow -PassThru
        [pscustomobject]@{ leaf = $leaf; proc = $proc }
    }
    foreach ($j in (Wait-ProcessLimited $jobs)) { $killedLeaves[$j.leaf] = $true }
    foreach ($j in $jobs) { $exitCodes[$j.leaf] = $j.proc.ExitCode }
} else {
    foreach ($p in $selected) {
        $leaf = Split-Path $p -LeafBase
        $log = Join-Path $resultsDir "$leaf.log"
        Write-Host "Testing $leaf..."
        $proc = Start-Process -FilePath 'dotnet' -ArgumentList (Get-TestArgs $p) -RedirectStandardOutput $log `
            -RedirectStandardError "$log.err" -NoNewWindow -PassThru
        $job = [pscustomobject]@{ leaf = $leaf; proc = $proc }
        foreach ($j in (Wait-ProcessLimited @($job))) { $killedLeaves[$j.leaf] = $true }
        $exitCodes[$leaf] = $proc.ExitCode
    }
}

# --- 5. Report -------------------------------------------------------------------------------
$summary = [ordered]@{
    commit   = $head
    subject  = $subject
    worktree = $RepoPath
    filter   = $effectiveFilter
    suite    = $Suite
    parallel = $runParallel
    seconds  = [int]$sw.Elapsed.TotalSeconds
    ratchetStageSeconds = $ratchetStageSeconds
    projects = @()
}
$anyFailed = $false

foreach ($p in $selected) {
    $leaf = Split-Path $p -LeafBase
    $trx = Join-Path $resultsDir "$leaf.trx"
    $row = [ordered]@{ project = $leaf; total = 0; passed = 0; failed = 0; skipped = 0; failures = @(); skippedTests = @(); note = $null; exitCode = $exitCodes[$leaf] }
    $wasKilled = $killedLeaves.ContainsKey($leaf)
    if (-not (Test-Path $trx)) {
        $row.note = if ($wasKilled) { "killed after the $ProcessTimeLimitMinutes-minute time limit and no TRX was written - see $leaf.log" }
                    else { "no TRX (crash, hang or no tests matched) - see $leaf.log" }
        $anyFailed = $true
    } else {
        # A project killed at the time limit after its trx was written is a finished run that hung afterwards
        # (typically an orphaned Roslyn BuildHost): it counts by its trx counts, and the kill exit code is ignored.
        if ($wasKilled) {
            $row.note = "killed after the $ProcessTimeLimitMinutes-minute time limit following its TRX (leftover child process); counted by the TRX"
            $row.exitCode = 0
        }
        [xml]$x = Get-Content $trx -Raw
        $ns = @{ t = 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010' }
        $c = (Select-Xml -Xml $x -XPath '//t:ResultSummary/t:Counters' -Namespace $ns).Node
        $row.total = [int]$c.total
        $row.passed = [int]$c.passed
        $row.failed = [int]$c.failed + [int]$c.error + [int]$c.timeout + [int]$c.aborted
        # The Counters element leaves notExecuted at 0 for NUnit Ignore/Assume skips (each result still says
        # outcome="NotExecuted"), so skips are counted from the results, with the first line of the reason.
        foreach ($r in (Select-Xml -Xml $x -XPath "//t:UnitTestResult[@outcome!='Passed' and @outcome!='Failed' and @outcome!='Error' and @outcome!='Timeout' and @outcome!='Aborted']" -Namespace $ns)) {
            $why = $r.Node.Output.ErrorInfo.Message
            if (-not $why) { $why = $r.Node.Output.StdOut }
            $first = if ($why) { ($why -split "`r?`n" | Where-Object { $_.Trim() } | Select-Object -First 1).Trim() } else { '' }
            $row.skippedTests += [ordered]@{ test = $r.Node.testName; outcome = $r.Node.outcome; reason = $first }
        }
        $row.skipped = $row.skippedTests.Count
        foreach ($r in (Select-Xml -Xml $x -XPath "//t:UnitTestResult[@outcome='Failed']" -Namespace $ns)) {
            $msg = $r.Node.Output.ErrorInfo.Message
            $first = if ($msg) { ($msg -split "`r?`n" | Where-Object { $_.Trim() } | Select-Object -First 1).Trim() } else { '' }
            $row.failures += [ordered]@{ test = $r.Node.testName; message = $first }
        }
        if ($row.failed -gt 0) { $anyFailed = $true }
    }
    # A non-zero dotnet exit with zero failed TRX tests (e.g. a failing OneTimeTearDown) is still a failure.
    if ($null -ne $row.exitCode -and $row.exitCode -ne 0) { $anyFailed = $true }
    $summary.projects += $row
}

$summary | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $resultsDir 'summary.json') -Encoding utf8

Write-Host ''
Write-Host ("{0,-40} {1,7} {2,7} {3,7} {4,7}" -f 'Project', 'Total', 'Passed', 'Failed', 'Skipped')
foreach ($row in $summary.projects) {
    Write-Host ("{0,-40} {1,7} {2,7} {3,7} {4,7}  {5}" -f $row.project, $row.total, $row.passed, $row.failed, $row.skipped, $row.note)
}
foreach ($row in $summary.projects | Where-Object { $_.failures.Count -gt 0 }) {
    Write-Host ''
    Write-Host "Failed in $($row.project):"
    foreach ($f in $row.failures) { Write-Host "  $($f.test)`n      $($f.message)" }
}
foreach ($row in @($summary.projects | Where-Object { $null -ne $_.exitCode -and $_.exitCode -ne 0 })) {
    $lastLine = Get-FailureLogLine (Join-Path $resultsDir "$($row.project).log.err")
    if (-not $lastLine) { $lastLine = Get-FailureLogLine (Join-Path $resultsDir "$($row.project).log") }
    $detail = if ($lastLine) { " - $lastLine" } else { '' }
    Write-Host ''
    Write-Host "FAILURES in $($row.project): dotnet exited $($row.exitCode)$detail"
}
Write-Host ''
Write-Host ("Commit {0} - {1} in {2:n0}s. Results: {3}" -f $head.Substring(0, 8), $(if ($anyFailed) { 'FAILURES' } else { 'all passed' }), $sw.Elapsed.TotalSeconds, $resultsDir)
Finish $(if ($anyFailed) { 1 } else { 0 })
