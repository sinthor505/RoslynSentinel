<#
Builds one test project and runs `dotnet test` on it with an explicit NUnit worker count, writing a TRX under the
scratch root. Use it when a run needs a setting RunTest cannot pass (NUnit runsettings arguments), for example a fully
serial run to compare each test's uncontended duration with a parallel run:

  pwsh scripts/Invoke-ProjectTests.ps1 -Project RoslynSentinel.Tests.Git -TestWorkers 1

-TestWorkers 0 (default) leaves NUnit's own default (one worker per logical processor). The TRX is named
<Project>.workers<N>.trx (workersDefault for 0) in <scratch root>\TestResults\project-run, so a serial and a parallel
run do not overwrite each other. Prints the summary line, wall time and the TRX path; exits non-zero on test failure.
#>
param(
    [Parameter(Mandatory = $true)][string]$Project,
    [int]$TestWorkers = 0,
    [string]$Configuration = "Debug",
    [string]$ResultsDirectory = '',
    # Passed to `dotnet test --filter`.
    [string]$Filter,
    [switch]$SkipBuild
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot 'roslynsentinel-scratch.ps1')
$repoRoot = Resolve-Path (Join-Path $PSScriptRoot "..")
if (-not $ResultsDirectory) {
    $ResultsDirectory = Join-Path (Get-RoslynSentinelScratchRoot -RepoRoot $repoRoot.Path) 'TestResults\project-run'
}
New-Item -ItemType Directory -Force -Path $ResultsDirectory | Out-Null

$proj = Get-ChildItem -Path $repoRoot -Recurse -Filter "$Project.csproj" |
    Where-Object { $_.FullName -notmatch '\\(bin|obj|Worktree)\\' } |
    Select-Object -First 1
if (-not $proj) {
    Write-Host "No project named $Project.csproj under $repoRoot"
    exit 2
}

$label = if ($TestWorkers -gt 0) { "workers$TestWorkers" } else { "workersDefault" }
$trxName = "$Project.$label.trx"
$logPath = Join-Path $ResultsDirectory "$Project.$label.log"

if ($SkipBuild) {
    Write-Host "Skipping build (-SkipBuild); assuming $Project is already built ($Configuration)."
} else {
    Write-Host "Building $Project ($Configuration)..."
    & dotnet build $proj.FullName -c $Configuration *> (Join-Path $ResultsDirectory "$Project.build.log")
    if ($LASTEXITCODE -ne 0) {
        Write-Host "Build failed - see $(Join-Path $ResultsDirectory "$Project.build.log")"
        exit 1
    }
}

$testArgs = @('test', $proj.FullName, '-c', $Configuration, '--no-build',
    '--logger', "trx;LogFileName=$trxName", '--results-directory', $ResultsDirectory)
if ($Filter) { $testArgs += @('--filter', $Filter) }
if ($TestWorkers -gt 0) { $testArgs += @('--', "NUnit.NumberOfTestWorkers=$TestWorkers") }

Write-Host "Running: dotnet $($testArgs -join ' ')"
$sw = [System.Diagnostics.Stopwatch]::StartNew()
& dotnet @testArgs *> $logPath
$exitCode = $LASTEXITCODE
$sw.Stop()

$summary = Select-String -Path $logPath -Pattern "^(Passed!|Failed!|Skipped!)" | Select-Object -Last 1
Write-Host "wall time: $([math]::Round($sw.Elapsed.TotalSeconds, 1))s ($label)"
Write-Host $summary.Line
Write-Host "TRX: $(Join-Path $ResultsDirectory $trxName)"
Write-Host "log: $logPath"
exit $exitCode
