# Regression check for Invoke-ScriptTests.ps1 (file discovery, outcome mapping, exit codes of the real runner).
#
# Run:  pwsh -NoProfile -File scripts\Invoke-ScriptTests.Tests.ps1
#       (exit code 0 = all passed, 1 = at least one failure)
#
# Plain assert script, same style as Invoke-NightlyFullRun.Tests.ps1. The end-to-end checks run the runner against
# a throwaway copy of a tiny test under the scratch root (-Root points at it), removed at the end.

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Invoke-ScriptTests.ps1')

$script:failures = 0
function Assert-That([bool]$Condition, [string]$Name) {
    if ($Condition) { Write-Host "PASS  $Name" }
    else { Write-Host "FAIL  $Name"; $script:failures++ }
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$runner = Join-Path $PSScriptRoot 'Invoke-ScriptTests.ps1'
$pwshPath = (Get-Process -Id $PID).Path

# ---------------------------------------------------------------- discovery equals the glob
$expected = @()
foreach ($rel in @('scripts', '.claude\hooks')) {
    $expected += @(Get-ChildItem -LiteralPath (Join-Path $repoRoot $rel) -Recurse -File -Filter '*.Tests.ps1' |
        ForEach-Object { $_.FullName })
}
$actual = @(Get-ScriptTestFiles -Root $repoRoot | ForEach-Object { $_.FullName })
Assert-That ((@($expected | Sort-Object) -join '|') -eq (@($actual | Sort-Object) -join '|')) 'discovery: file list equals the glob over scripts and .claude\hooks'
Assert-That ($actual.Count -gt 0) 'discovery: finds at least one file'

$filtered = @(Get-ScriptTestFiles -Root $repoRoot -Filter 'NightlyResult*')
Assert-That ($filtered.Count -eq 1 -and $filtered[0].Name -eq 'NightlyResult.Tests.ps1') 'discovery: -Filter narrows by file name'

$listOut = @(& $pwshPath -NoProfile -File $runner -Root $repoRoot -ListOnly)
$listed = @($listOut | Where-Object { $_ -like '*.Tests.ps1' })
Assert-That ((@($listed | Sort-Object) -join '|') -eq (@($actual | Sort-Object) -join '|')) 'ListOnly: printed list equals the glob'
Assert-That ($LASTEXITCODE -eq 0) 'ListOnly: exits 0'

# ---------------------------------------------------------------- outcome mapping
Assert-That ((Get-ScriptTestOutcome -ExitCode 0 -TimedOut $false) -eq 'PASS') 'outcome: exit 0 is PASS'
Assert-That ((Get-ScriptTestOutcome -ExitCode 1 -TimedOut $false) -eq 'FAIL') 'outcome: exit 1 is FAIL'
Assert-That ((Get-ScriptTestOutcome -ExitCode $null -TimedOut $false) -eq 'FAIL') 'outcome: null exit is FAIL'
Assert-That ((Get-ScriptTestOutcome -ExitCode $null -TimedOut $true) -eq 'TIMEOUT') 'outcome: timed out is TIMEOUT'
Assert-That ((Get-ScriptTestsExitCode -Outcomes @('PASS', 'PASS')) -eq 0) 'exit code: all PASS is 0'
Assert-That ((Get-ScriptTestsExitCode -Outcomes @('PASS', 'FAIL')) -eq 1) 'exit code: a FAIL is 1'
Assert-That ((Get-ScriptTestsExitCode -Outcomes @('TIMEOUT')) -eq 1) 'exit code: a TIMEOUT is 1'
Assert-That ((Get-ScriptTestsExitCode -Outcomes @()) -eq 1) 'exit code: nothing ran is 1'

# ---------------------------------------------------------------- end to end on a temp tree
$scratch = Get-RoslynSentinelScratchRoot
$tempRoot = Join-Path $scratch ('script-tests-selftest-' + [guid]::NewGuid().ToString('N'))
try {
    $passRoot = Join-Path $tempRoot 'pass'
    $failRoot = Join-Path $tempRoot 'fail'
    foreach ($r in @($passRoot, $failRoot)) {
        New-Item -ItemType Directory -Path (Join-Path $r 'scripts') -Force | Out-Null
    }
    [IO.File]::WriteAllText((Join-Path $passRoot 'scripts\Tiny.Tests.ps1'), "Write-Host 'PASS  tiny'`r`nexit 0`r`n")
    [IO.File]::WriteAllText((Join-Path $failRoot 'scripts\Tiny.Tests.ps1'), "Write-Host 'FAIL  tiny'`r`nexit 1`r`n")

    $null = & $pwshPath -NoProfile -File $runner -Root $passRoot -OutputRoot (Join-Path $tempRoot 'out-pass')
    Assert-That ($LASTEXITCODE -eq 0) 'run: a passing test gives exit 0'
    Assert-That (Test-Path -LiteralPath (Join-Path $tempRoot 'out-pass\summary.json')) 'run: writes summary.json'

    $null = & $pwshPath -NoProfile -File $runner -Root $failRoot -OutputRoot (Join-Path $tempRoot 'out-fail')
    Assert-That ($LASTEXITCODE -eq 1) 'run: a deliberately failing test gives exit 1'
    $summary = Get-Content -LiteralPath (Join-Path $tempRoot 'out-fail\summary.json') -Raw | ConvertFrom-Json
    Assert-That (@($summary.failed).Count -eq 1 -and $summary.failed[0] -eq 'scripts\Tiny.Tests.ps1') 'run: summary.json names the failing file'
}
finally {
    Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue
}

if ($script:failures -gt 0) {
    Write-Host "$($script:failures) check(s) FAILED"
    exit 1
}
Write-Host 'All checks passed'
exit 0
