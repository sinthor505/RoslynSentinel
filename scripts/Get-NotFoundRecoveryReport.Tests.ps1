# Regression check for Get-NotFoundRecoveryReport.ps1: a failure is found when the tool result has NO toolCall echo,
# with the tool name and arguments taken from the transcript's tool_use line (matched by tool_use_id).
#
# Run:  pwsh -NoProfile -File scripts\Get-NotFoundRecoveryReport.Tests.ps1
#       (exit code 0 = all passed, 1 = at least one failure)
#
# Plain assert script, same style as Get-ScenarioSummary.Tests.ps1. Builds a tiny synthetic transcript in a
# THROWAWAY folder under the scratch root; no model and no host is used.

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'roslynsentinel-scratch.ps1')

$script:failures = 0
function Assert-That([bool]$Condition, [string]$Name) {
    if ($Condition) { Write-Host "PASS  $Name" }
    else { Write-Host "FAIL  $Name"; $script:failures++ }
}

$scratch = Get-RoslynSentinelScratchRoot
$tempRoot = Join-Path $scratch ("notfound-report-tests-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tempRoot -Force | Out-Null
try {
    $envelope = '{"isError":true,"errorData":{"errorCode":"NotFound","message":"Symbol Foo not found. Try Search."}}'
    # [ordered] because the script's tool_use regex expects the real key order: type, id, name.
    $lines = @(
        (@{ type = 'assistant'; timestamp = '2026-12-14T10:00:00.000Z'; message = @{ role = 'assistant'; content = @([ordered]@{ type = 'tool_use'; id = 'toolu_TEST1'; name = 'mcp__srv__Search'; input = [ordered]@{ mode = 'symbol'; query = 'Foo' } }) } } | ConvertTo-Json -Compress -Depth 8),
        (@{ type = 'user'; timestamp = '2026-12-14T10:00:01.000Z'; message = @{ role = 'user'; content = @(@{ type = 'tool_result'; tool_use_id = 'toolu_TEST1'; is_error = $true; content = $envelope }) } } | ConvertTo-Json -Compress -Depth 8)
    )
    Set-Content -LiteralPath (Join-Path $tempRoot 'session.jsonl') -Value $lines -Encoding UTF8

    $script = Join-Path $PSScriptRoot 'Get-NotFoundRecoveryReport.ps1'
    $csv = Join-Path $tempRoot 'out.csv'
    $printed = (& $script -ProjectsRoot $tempRoot -CsvPath $csv *>&1 | Out-String)
    Assert-That ($printed -notmatch 'No matching failures') 'a failure is found although the result has no toolCall echo'
    $rows = @(if (Test-Path -LiteralPath $csv) { Import-Csv -LiteralPath $csv })
    Assert-That ($rows.Count -eq 1) 'exactly one occurrence is written'
    if ($rows.Count -eq 1) {
        Assert-That ($rows[0].Tool -eq 'Search') 'tool name comes from the tool_use line (mcp prefix stripped)'
        Assert-That ($rows[0].Mode -eq 'symbol') 'mode comes from the tool_use input'
        Assert-That ($rows[0].Args -match '"query":"Foo"') 'arguments come from the tool_use input'
        Assert-That ($rows[0].Code -eq 'NotFound') 'error code is read from the result'
    }

    # A hint-only record: the message has no next-step marker, the advice is in the root hints array.
    $hintRoot = Join-Path $tempRoot 'hints'
    New-Item -ItemType Directory -Path $hintRoot -Force | Out-Null
    $hintEnvelope = '{"isError":true,"errorData":{"errorCode":"NotFound","message":"Symbol Bar not found."},"hints":[{"kind":"NextCall","text":"to look it up.","tool":"Search","arguments":{"mode":"symbol"}}]}'
    $bareEnvelope = '{"isError":true,"errorData":{"errorCode":"NotFound","message":"Symbol Baz not found."}}'
    $hintLines = @(foreach ($pair in @(@('toolu_HINT1', $hintEnvelope), @('toolu_BARE1', $bareEnvelope))) {
        @{ type = 'assistant'; timestamp = '2026-12-14T11:00:00.000Z'; message = @{ role = 'assistant'; content = @([ordered]@{ type = 'tool_use'; id = $pair[0]; name = 'mcp__srv__Search'; input = [ordered]@{ mode = 'symbol'; query = $pair[0] } }) } } | ConvertTo-Json -Compress -Depth 8
        @{ type = 'user'; timestamp = '2026-12-14T11:00:01.000Z'; message = @{ role = 'user'; content = @(@{ type = 'tool_result'; tool_use_id = $pair[0]; is_error = $true; content = $pair[1] }) } } | ConvertTo-Json -Compress -Depth 8
    })
    Set-Content -LiteralPath (Join-Path $hintRoot 'session.jsonl') -Value $hintLines -Encoding UTF8
    $hintCsv = Join-Path $tempRoot 'hints.csv'
    $null = (& $script -ProjectsRoot $hintRoot -CsvPath $hintCsv *>&1 | Out-String)
    $hintRows = @(if (Test-Path -LiteralPath $hintCsv) { Import-Csv -LiteralPath $hintCsv })
    Assert-That (@($hintRows | Where-Object { $_.Message -match 'Bar' -and $_.Guided -eq 'True' }).Count -eq 1) 'a hint-only record is classed guided'
    Assert-That (@($hintRows | Where-Object { $_.Message -match 'Baz' -and $_.Guided -eq 'False' }).Count -eq 1) 'the same record without hints is classed unguided'
}
finally {
    Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue
}

if ($script:failures -gt 0) {
    Write-Host "$($script:failures) assertion(s) failed."
    exit 1
}
Write-Host 'All Get-NotFoundRecoveryReport assertions passed.'
exit 0
