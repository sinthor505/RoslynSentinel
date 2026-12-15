# Tests for the direct-run marker in roslynsentinel-queueguard.ps1 (direct.lock) and the test -> project mapping of
# the queue worker.
#
# Run:  pwsh -NoProfile -File scripts\roslynsentinel-queueguard.Tests.ps1
#       (exit code 0 = all passed, 1 = at least one failure)
#
# Throwaway queue root under the temp folder; no worker, no model, no eval run.

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'roslynsentinel-queueguard.ps1')

$script:failures = 0
function Assert-That([bool]$Condition, [string]$Name) {
    if ($Condition) { Write-Host "PASS  $Name" }
    else { Write-Host "FAIL  $Name"; $script:failures++ }
}

$tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('rs-queueguard-' + [guid]::NewGuid().ToString('N'))
$savedRoot = $env:ROSLYNSENTINEL_EVALQUEUE_ROOT
$savedJob = $env:ROSLYNSENTINEL_EVALQUEUE_JOB
$env:ROSLYNSENTINEL_EVALQUEUE_ROOT = $tempRoot
Remove-Item Env:\ROSLYNSENTINEL_EVALQUEUE_JOB -ErrorAction SilentlyContinue
$child = $null
try {
    $hostDir = Join-Path $tempRoot 'M'
    Assert-That (-not (Test-EvalDirectRunActive $hostDir)) 'No machine folder: no direct run active'

    $marker = Enter-EvalDirectRun -Machine 'M'
    Assert-That ($null -ne $marker -and (Test-Path -LiteralPath (Join-Path $hostDir 'direct.lock'))) 'Enter creates direct.lock under <root>\<machine>'
    Assert-That (Test-EvalDirectRunActive $hostDir) 'Marker held: the worker-side check reports a direct run active'

    $second = Enter-EvalDirectRun -Machine 'M'
    Assert-That ($null -ne $second) 'A second direct run can hold the marker too'
    Exit-EvalDirectRun $marker
    Assert-That (Test-EvalDirectRunActive $hostDir) 'One of two holders released: still active'
    Exit-EvalDirectRun $second
    Assert-That (-not (Test-EvalDirectRunActive $hostDir)) 'All released: free although the file still exists'
    Assert-That (Test-Path -LiteralPath (Join-Path $hostDir 'direct.lock')) 'The stale file is left behind and does not block'

    $env:ROSLYNSENTINEL_EVALQUEUE_JOB = 'job1'
    Assert-That ($null -eq (Enter-EvalDirectRun -Machine 'M')) 'A queue job (ROSLYNSENTINEL_EVALQUEUE_JOB set) takes no marker'
    Remove-Item Env:\ROSLYNSENTINEL_EVALQUEUE_JOB
    Assert-That ($null -eq (Enter-EvalDirectRun -Machine 'M' -IgnoreQueue)) '-IgnoreQueue takes no marker'
    Assert-That (-not (Test-EvalDirectRunActive $hostDir)) 'Skipped entries left nothing held'

    # A holder that dies (here: killed) frees the marker with no cleanup.
    $holder = Join-Path $tempRoot 'holder.ps1'
    Set-Content -LiteralPath $holder -Value @'
param([string]$Path)
$s = [System.IO.File]::Open($Path, 'OpenOrCreate', 'Write', 'ReadWrite')
Start-Sleep -Seconds 120
'@
    $child = Start-Process -FilePath (Get-Process -Id $PID).Path -PassThru -WindowStyle Hidden `
        -ArgumentList @('-NoProfile', '-NonInteractive', '-File', "`"$holder`"", "`"$(Join-Path $hostDir 'direct.lock')`"")
    $deadline = (Get-Date).AddSeconds(30)
    while ((Get-Date) -lt $deadline -and -not (Test-EvalDirectRunActive $hostDir)) { Start-Sleep -Milliseconds 200 }
    Assert-That (Test-EvalDirectRunActive $hostDir) 'Marker held by another process: reported active'
    & taskkill.exe /PID $child.Id /T /F *> $null
    [void]$child.WaitForExit(10000)
    Assert-That (-not (Test-EvalDirectRunActive $hostDir)) 'Holder killed: free with no cleanup'

    # The worker's test -> project mapping (function pulled out of the queue script; the script itself runs a command).
    $ast = [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot 'roslynsentinel-evalqueue.ps1'), [ref]$null, [ref]$null)
    $fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Get-EvalTestProject' }, $true)
    Assert-That ($null -ne $fn) 'Get-EvalTestProject exists in the queue script'
    . ([scriptblock]::Create($fn.Extent.Text))
    Assert-That ((Get-EvalTestProject 'ScoreTranscript') -eq 'RoslynSentinel.Tests.Harness') 'ScoreTranscript maps to Tests.Harness'
    Assert-That ((Get-EvalTestProject 'LiteralSteps') -eq 'RoslynSentinel.Tests.ModelEval.Live') 'Other tests keep the ModelEval.Live default'
}
finally {
    if ($child -and -not $child.HasExited) { & taskkill.exe /PID $child.Id /T /F *> $null }
    if ($null -eq $savedRoot) { Remove-Item Env:\ROSLYNSENTINEL_EVALQUEUE_ROOT -ErrorAction SilentlyContinue } else { $env:ROSLYNSENTINEL_EVALQUEUE_ROOT = $savedRoot }
    if ($null -eq $savedJob) { Remove-Item Env:\ROSLYNSENTINEL_EVALQUEUE_JOB -ErrorAction SilentlyContinue } else { $env:ROSLYNSENTINEL_EVALQUEUE_JOB = $savedJob }
    Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host ''
if ($script:failures -gt 0) { Write-Host "$script:failures FAILED"; exit 1 }
Write-Host 'All passed'
exit 0
