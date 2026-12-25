<#
.SYNOPSIS
    Run RoslynSentinel.Tools.PlanStepRunner against a chosen LM Studio host, without needing to
    remember the --plan-dir/--repo/--llm-* incantation.

.DESCRIPTION
    Front door for driving plan-eval-defect-remediation-v2-steps-runner one step file at a time,
    each in its own git worktree, against a real model - the automated equivalent of starting a
    new LM Studio chat per step with "Load the solution. Review <step>.md. Implement the plan."
    (see RoslynSentinel.Tools.PlanStepRunner's own doc comments for the full per-step flow: fresh
    worktree off -Branch's tip, isolated `dotnet build` of that worktree's own Server.Advanced,
    stdio MCP connection started on that solution, ModelAgentRunner to convergence, build+test snapshot,
    then commit-and-advance or halt-and-leave-the-worktree).

    Uses plan-eval-defect-remediation-v2-steps-runner (not the non-runner
    plan-eval-defect-remediation-v2-steps directory) - that copy's prompts omit the load-solution
    instruction, since the worktree's solution is already loaded before the model gets a turn.

    Everything for one run lives under one folder: <scratch>\TestRuns\PlanStepRunner\<timestamp>\,
    where <scratch> is ROSLYNSENTINEL_SCRATCH_ROOT when set, else ..\RoslynSentinel-ScratchDir next to
    the repo (see roslynsentinel-scratch.ps1),
    with each step getting its own <step-name>\ subfolder containing Worktree\ (only for a step
    currently in progress or halted - a successful step's worktree is removed once committed) and
    Logs\ (transcript + agent.log, kept regardless of outcome) - so a run, and each step within
    it, is easy to find and review as a single tree. A halted/failed step leaves its worktree in
    place under that step's Worktree\ for inspection - re-run with -ExistingRun <timestamp> (and
    -StartStep/-EndStep or -Step set to just that step number) to continue the same run rather
    than starting a new timestamp folder; add -Clean to have the runner discard that step's
    leftover worktree automatically instead of requiring a manual `git worktree remove` first.

.PARAMETER HostAddress
    LM Studio host to target: an alias from scripts/eval-hosts.json (for example 85u or 85lms), a
    machine key (its default endpoint) or a base URL (e.g. http://localhost:1234/v1). Any value not
    in the table is used verbatim as the full base URL - matches roslynsentinel-modeleval.ps1's
    -HostAddress convention.

.PARAMETER StartStep
    First plan step number to run (inclusive), 0-11 (tab-completable). Default: 1
    (step 0/01-baseline.md). Mutually exclusive with -Step.

.PARAMETER EndStep
    Last plan step number to run (inclusive), 0-11 (tab-completable). Default: 11 (the
    final-verification step). Mutually exclusive with -Step.

.PARAMETER Step
    Run (or retry) exactly this one step number, 0-11 (tab-completable) — shorthand for passing
    the same value to both -StartStep and -EndStep. Mutually exclusive with -StartStep/-EndStep.

.PARAMETER Model
    ROSLYNSENTINEL_LLM_MODEL. Default: qwen/qwen3.6-35b-a3b (the model used for the manual
    steps 00-04 runs this tool automates the rest of).

.PARAMETER ImplRepo
    Path to the RoslynSentinel checkout PlanStepRunner should branch/worktree from. Default: the
    sibling RoslynSentinel-eval-defect-remediation-v2-impl checkout is deliberately NOT used here
    - PlanStepRunner creates its own branch (-Branch) off this repo's current HEAD and never
    touches -impl's own in-progress branch/worktree, so the two stay fully independent. Default:
    this script's own repo root (the RoslynSentinel checkout this script lives in).

.PARAMETER PlanDir
    Path to plan-eval-defect-remediation-v2-steps-runner. Default:
    docs\current\evals\closed\eval_defect_remediation_v2_steps_runner under this script's own repo root —
    the canonical copy, kept independent of the sibling -impl checkout's own in-progress work.

.PARAMETER Branch
    In -BranchMode Shared (default): the one git branch every step commits onto, created off
    -ImplRepo's current HEAD if it doesn't already exist. Default:
    eval-defect-remediation-v2-auto-<run timestamp> - unique per run (not one fixed shared name)
    so two runs, or an old halted run left over from a previous invocation, never contend over
    git's one-worktree-per-branch limit. -ExistingRun resumes onto the same default automatically;
    pass -Branch explicitly to override either way.
    In -BranchMode Stacked: used as a branch-name prefix instead - each step gets its own branch
    (<Branch>/<step-name>), stacked off the previous step's tip.

.PARAMETER BranchMode
    Shared (default): every step in the run commits onto one branch in place - matches how a
    manual per-step LM Studio session would look, and how every run before this flag existed
    worked. Stacked: each step gets its own branch off the previous step's tip
    (<Branch>/01-baseline, <Branch>/02-..., ...) - removes the shared branch's implicit
    one-worktree-per-branch contention and keeps each step's history separately inspectable, at
    the cost of one branch left behind per step instead of one per run.

.PARAMETER ExistingRun
    Timestamp (e.g. 20260909-171952-844) of an existing <scratch>\TestRuns\PlanStepRunner\<timestamp>
    run folder to continue, instead of starting a new one. New steps in this invocation get their
    own fresh worktree/logs under that same folder, same as any run - this only controls which
    run folder they land in, so a halted step from an earlier invocation can be retried (typically
    with -Step) without scattering its output across two timestamps. Combine with -Clean to also
    discard that step's leftover halted worktree first.

.PARAMETER Clean
    Before creating each requested step's worktree, remove that step's existing worktree under
    the run folder if one is already there (git worktree remove --force) - lets a halted step be
    retried without first running `git worktree remove` by hand. Only touches worktrees for steps
    in this invocation's -StartStep/-EndStep/-Step range; other steps' worktrees/logs already in
    the run folder are left alone.

.PARAMETER TurnCap
    Max model turns per step before giving up without converging. Default: 40.

.PARAMETER WallClockCapMinutes
    Max wall-clock minutes per step before giving up without converging. Default: 30.

.PARAMETER ToolSet
    Toolset each step's server instance starts with (passed through as --toolset; a comma list of
    toolset names serves their union). The model
    sees what that server serves. Default: planstep-runner (applied by the runner when neither
    -ToolSet nor -Tools is given). Mutually exclusive with -Tools.

.PARAMETER Tools
    Comma list of tool or class names each step's server instance serves instead of a toolset (passed
    through as --tools). The runner itself needs ListSolutionItems, Build and RunTest to be
    served. Mutually exclusive with -ToolSet.

.PARAMETER Temperature
    Sampling temperature sent on every request (omitted entirely if not passed, letting LM Studio
    apply its own default) - same semantics as roslynsentinel-modeleval.ps1's -Temperature.

.PARAMETER TopP
    Nucleus sampling top-p, sent and verified the same way as -Temperature.

.EXAMPLE
    .\roslynsentinel-planstep.ps1 -HostAddress 113
    Run every step (1 through 11) against the .113 RTX 4060 host using the default model.

.EXAMPLE
    .\roslynsentinel-planstep.ps1 113 5 5
    Run (or retry) just step 5 against .113, positional -StartStep/-EndStep args.

.EXAMPLE
    .\roslynsentinel-planstep.ps1 -HostAddress 113 -Step 5
    Equivalent shorthand for the previous example, using the -Step parameter set.

.EXAMPLE
    .\roslynsentinel-planstep.ps1 -HostAddress 112 -StartStep 7 -EndStep 11 -Model qwen/qwen3.6-35b-a3b
    Run the Phase 3 steps through final verification against .112 with an explicit model.
#>
[CmdletBinding(DefaultParameterSetName = 'Range')]
param(
    [Parameter(Position = 0, Mandatory)]
    [string]$HostAddress,

    [Parameter(ParameterSetName = 'Range', Position = 1)]
    [ValidateSet(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)]
    [int]$StartStep = 1,

    [Parameter(ParameterSetName = 'Range', Position = 2)]
    [ValidateSet(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)]
    [int]$EndStep = 11,

    [Parameter(ParameterSetName = 'Single', Mandatory)]
    [ValidateSet(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)]
    [int]$Step,

    [string]$Model = 'qwen/qwen3.6-35b-a3b',

    [string]$ImplRepo = (Split-Path $PSScriptRoot -Parent),

    [string]$PlanDir,

    [string]$Branch,

    [ValidateSet('Shared', 'Stacked')]
    [string]$BranchMode = 'Shared',

    [string]$ExistingRun,

    [switch]$Clean,

    [int]$TurnCap = 40,

    [int]$WallClockCapMinutes = 30,

    [string[]]$ToolSet,

    [string[]]$Tools,

    [double]$Temperature,

    [double]$TopP
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent

if ($PSCmdlet.ParameterSetName -eq 'Single') {
    $StartStep = $Step
    $EndStep = $Step
}

. (Join-Path $PSScriptRoot 'roslynsentinel-evalhosts.ps1')

$hostEntry = Resolve-EvalHostEntry -Address $HostAddress -Table (Read-EvalHostTable)
if ($hostEntry.Known) {
    $baseUrl = $hostEntry.BaseUrl
}
else {
    $baseUrl = $HostAddress
    Write-Warning "'$HostAddress' is not an alias, machine key or base URL in scripts\eval-hosts.json - using it verbatim as the base URL."
}

if (-not $PlanDir) {
    $PlanDir = Join-Path $repoRoot 'docs\current\evals\closed\eval_defect_remediation_v2_steps_runner'
}
if (-not (Test-Path $PlanDir)) {
    throw "Plan directory not found: $PlanDir. Pass -PlanDir explicitly if plan-eval-defect-remediation-v2-steps-runner lives somewhere other than the default docs\current\evals\closed location in this repo."
}

$runnerProject = Join-Path $repoRoot 'RoslynSentinel.Utilities.PlanStepRunner\RoslynSentinel.Utilities.PlanStepRunner.csproj'

. (Join-Path $PSScriptRoot 'roslynsentinel-scratch.ps1')
$testRunsRoot = Join-Path (Get-RoslynSentinelTestRunsRoot -RepoRoot $ImplRepo) 'PlanStepRunner'

if ($ExistingRun) {
    $runTimestamp = $ExistingRun
    $runDir = Join-Path $testRunsRoot $ExistingRun
    if (-not (Test-Path $runDir)) {
        throw "-ExistingRun '$ExistingRun' not found under $testRunsRoot\. Check the timestamp folder name (e.g. 20260909-171952-844)."
    }
}
else {
    # -AsUTC is PowerShell 7.1+ only; ToUniversalTime() works on both Windows PowerShell 5.1 and
    # pwsh, since this script is routinely invoked via either depending on the caller's shell.
    $runTimestamp = (Get-Date).ToUniversalTime().ToString('yyyyMMdd-HHmmss-fff')
    $runDir = Join-Path $testRunsRoot $runTimestamp
}

# Computed here (not left to PlanStepRunner's own --run-dir/--branch defaults) so -ExistingRun can
# reconstruct the exact same default branch name a prior invocation would have picked, without
# needing to separately record or look it up - both are derived from the one run timestamp.
if (-not $Branch) {
    $Branch = "eval-defect-remediation-v2-auto-$runTimestamp"
}

Write-Host ""
Write-Host "=== PlanStepRunner: steps $StartStep-$EndStep against $baseUrl (model=$Model) ===" -ForegroundColor Cyan
Write-Host "    --plan-dir $PlanDir" -ForegroundColor Cyan
Write-Host "    --repo $ImplRepo" -ForegroundColor Cyan
Write-Host "    --branch $Branch --branch-mode $BranchMode" -ForegroundColor Cyan
Write-Host "    --run-dir $runDir" -ForegroundColor Cyan
if ($Clean) {
    Write-Host "    --clean" -ForegroundColor Cyan
}
if ($PSBoundParameters.ContainsKey('Temperature')) {
    Write-Host "    --llm-temperature $Temperature" -ForegroundColor Cyan
}
if ($PSBoundParameters.ContainsKey('TopP')) {
    Write-Host "    --llm-top-p $TopP" -ForegroundColor Cyan
}
Write-Host ""

$runnerArgs = @(
    'run', '--project', $runnerProject, '--'
    '--plan-dir', $PlanDir
    '--repo', $ImplRepo
    '--branch', $Branch
    '--branch-mode', $BranchMode
    '--start-step', $StartStep
    '--end-step', $EndStep
    '--turn-cap', $TurnCap
    '--wall-clock-cap-minutes', $WallClockCapMinutes
    '--run-dir', $runDir
    '--llm-base-url', $baseUrl
    '--llm-model', $Model
)

if ($ToolSet) {
    # [string[]] plus -join: an interactive a,b binds as an array, pwsh -File passes the one string "a,b".
    $runnerArgs += @('--toolset', ($ToolSet -join ','))
}
if ($Tools) {
    $runnerArgs += @('--tools', ($Tools -join ','))
}
if ($Clean) {
    $runnerArgs += @('--clean')
}
if ($PSBoundParameters.ContainsKey('Temperature')) {
    $runnerArgs += @('--llm-temperature', $Temperature)
}
if ($PSBoundParameters.ContainsKey('TopP')) {
    $runnerArgs += @('--llm-top-p', $TopP)
}

# A halted step (non-convergence, blocked model, or a red build outside the known-build-optional
# steps) makes the runner exit non-zero - surface that as this script's own exit code rather than
# letting PowerShell's $ErrorActionPreference = 'Stop' promote it into a terminating exception,
# same reasoning as roslynsentinel-modeleval.ps1's dotnet-test exit-code handling.
$ErrorActionPreference = 'Continue'
& dotnet @runnerArgs
$exitCode = $LASTEXITCODE
$ErrorActionPreference = 'Stop'

if ($exitCode -ne 0) {
    Write-Warning "PlanStepRunner exited with code $exitCode - see the console output above for which step halted and why, and inspect its worktree before retrying."
}

exit $exitCode
