# Regression check for roslynsentinel-playbook.ps1 (the parts that need no server).
#
# Run:  pwsh -NoProfile -File scripts\roslynsentinel-playbook.Tests.ps1
#       (exit code 0 = all passed, 1 = at least one failure)
#
# Plain assert script, same style as Get-SlipCounts.Tests.ps1. Uses a hand-written tools/list, a fake $CallTool and,
# for Invoke-PlaybookTool and Get-PlaybookTools, stand-ins for the two functions that talk HTTP.

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'roslynsentinel-playbook.ps1')

$script:failures = 0
function Assert-That([bool]$Condition, [string]$Name) {
    if ($Condition) { Write-Host "PASS  $Name" }
    else { Write-Host "FAIL  $Name"; $script:failures++ }
}

# Returns the message of the exception $Action throws, or $null.
function Get-ThrownMessage([scriptblock]$Action) {
    try { $null = & $Action; return $null } catch { return $_.Exception.Message }
}

# The tools/list entries in the shape Send-McpMessage yields them (PSCustomObject).
$tools = @((@'
[
  { "name": "MoveFile", "inputSchema": { "type": "object", "properties": { "reason": {}, "moves": {}, "namespaceHandling": {}, "dryRun": {} }, "required": [ "reason", "moves" ] } },
  { "name": "Build", "inputSchema": { "type": "object", "properties": { "reason": {} } } },
  { "name": "Plain", "inputSchema": { "type": "object" } }
]
'@) | ConvertFrom-Json)

function New-Playbook([object[]]$Steps) { Read-PlaybookFile (@{ name = 't'; steps = $Steps } | ConvertTo-Json -Depth 10) }
$move = @{ id = 'move'; tool = 'MoveFile'; args = @{ moves = @('a') } }
$build = @{ id = 'build'; tool = 'Build'; args = @{} }

# Structure.
Assert-That ((New-Playbook @($move, $build)).steps.Count -eq 2) 'structure: a valid file parses'
Assert-That ($null -ne (Get-ThrownMessage { New-Playbook @($move, $move) })) 'structure: duplicate id is rejected'
Assert-That ($null -ne (Get-ThrownMessage { New-Playbook @(@{ id = 'x'; args = @{} }) })) 'structure: missing tool is rejected'
Assert-That ($null -ne (Get-ThrownMessage { New-Playbook @(@{ id = 'x'; tool = 'Build' }) })) 'structure: missing args is rejected'
Assert-That ($null -ne (Get-ThrownMessage { New-Playbook @(@{ id = 'x'; tool = 'MoveFile'; args = @{ dryRun = $true } }) })) 'structure: dryRun in args is rejected'
Assert-That ($null -eq (Get-ThrownMessage { New-Playbook @(@{ id = 'x'; tool = 'NotATool'; args = @{} }) })) 'structure: tool names are not checked by the file reader'

# Tool checks.
Assert-That (@(Test-PlaybookSteps (New-Playbook @($move, $build)) $tools).Count -eq 0) 'check: served tools with required args (reason excluded) pass'
$problems = @(Test-PlaybookSteps (New-Playbook @(@{ id = 'u'; tool = 'Nope'; args = @{} }, @{ id = 'c'; tool = 'build'; args = @{} })) $tools)
Assert-That ($problems.Count -eq 2 -and $problems[0] -match "'u'.*'Nope'" -and $problems[1] -match "'c'") 'check: unserved tool and wrong case, all steps reported'
$problems = @(Test-PlaybookSteps (New-Playbook @(@{ id = 'm'; tool = 'MoveFile'; args = @{} })) $tools)
Assert-That ($problems.Count -eq 1 -and $problems[0] -match "'m'.*'moves'") 'check: missing required argument'
$problems = @(Test-PlaybookSteps (New-Playbook @(@{ id = 's'; tool = 'McpServerControl'; args = @{} }, @{ id = 't'; tool = 'McpToolsetControl'; args = @{} })) $tools)
Assert-That ($problems.Count -eq 2 -and $problems[0] -match "'s'.*may not" -and $problems[1] -match "'t'.*may not") 'check: refused tools'

# Phases from the schema.
function Get-PhaseText($Step, [switch]$DryRunOnly) {
    $tool = @($tools | Where-Object { $_.name -ceq $Step.tool })[0]
    @(Get-PlaybookPhases $Step $tool -DryRunOnly:$DryRunOnly) -join ','
}
$obsolete = @{ id = 'o'; tool = 'MoveFile'; args = @{ moves = @('a'); namespaceHandling = 'copyAndObsolete' } }
Assert-That ((Get-PhaseText $move) -eq 'dryRun,apply') 'phases: schema with dryRun'
Assert-That ((Get-PhaseText $move -DryRunOnly) -eq 'dryRun') 'phases: schema with dryRun, -DryRunOnly'
Assert-That ((Get-PhaseText $build) -eq 'apply') 'phases: schema without dryRun'
Assert-That ((Get-PhaseText $build -DryRunOnly) -eq '') 'phases: schema without dryRun, -DryRunOnly is skipped'
Assert-That ((Get-PhaseText @{ id = 'p'; tool = 'Plain'; args = @{} }) -eq 'apply') 'phases: schema without properties'
Assert-That ((Get-PhaseText $obsolete) -eq 'apply' -and (Get-PhaseText $obsolete -DryRunOnly) -eq '') 'phases: MoveFile copyAndObsolete has no dry run'

# Step loop. The fake fails the step named in $script:failStep and records every call.
$script:calls = [System.Collections.Generic.List[object]]::new()
$fake = {
    param($Step, $Phase, $Arguments)
    $script:calls.Add([pscustomobject]@{ Step = $Step.id; Phase = $Phase; Arguments = $Arguments })
    if ($Step.id -eq $script:throwStep) { throw 'boom' }
    [pscustomobject]@{ Ok = ($Step.id -ne $script:failStep); Status = 's'; ChangeId = ''; Code = $(if ($Step.id -eq $script:failStep) { 'Refused' }); Message = $null }
}
$steps = (New-Playbook @(
        @{ id = 'one'; tool = 'MoveFile'; args = @{ moves = @('a') } },
        @{ id = 'two'; tool = 'MoveFile'; args = @{ moves = @('b'); reason = 'mine' } },
        @{ id = 'three'; tool = 'Plain'; args = @{} })).steps

$script:failStep = $null; $script:throwStep = $null
$run = Invoke-PlaybookSteps $steps $tools $fake
Assert-That (-not $run.Failed -and $run.Rows.Count -eq 5) 'loop: all steps run'
Assert-That ($script:calls[0].Arguments.dryRun -eq $true -and $script:calls[1].Arguments.dryRun -eq $false) 'loop: dryRun set per phase'
Assert-That ($script:calls[0].Arguments.reason -eq 'playbook step one' -and $script:calls[2].Arguments.reason -eq 'mine') 'loop: reason filled in only when absent'
Assert-That (-not $script:calls[4].Arguments.ContainsKey('reason') -and -not $script:calls[4].Arguments.ContainsKey('dryRun')) 'loop: no reason or dryRun when the schema has neither'

$script:calls.Clear(); $script:failStep = 'two'
$run = Invoke-PlaybookSteps $steps $tools $fake
$last = $run.Rows[-1]
Assert-That ($run.Failed -and $run.Rows.Count -eq 3 -and $last.Step -eq 'two' -and $last.Phase -eq 'dryRun' -and -not $last.Ok -and $last.Code -eq 'Refused') 'loop: stops at the first failed step'
Assert-That (@($script:calls | Where-Object { $_.Step -eq 'three' }).Count -eq 0) 'loop: no call after the failure'

$run = Invoke-PlaybookSteps $steps $tools $fake -DryRunOnly
Assert-That ($run.Failed -and $run.Rows.Count -eq 3 -and $run.Rows[2].Step -eq 'three' -and $run.Rows[2].Phase -eq 'skipped') 'loop: -DryRunOnly tries every step'

$script:failStep = $null; $script:throwStep = 'one'
$run = Invoke-PlaybookSteps $steps $tools $fake -DryRunOnly
Assert-That ($run.Failed -and $run.Rows.Count -eq 1 -and $run.Rows[0].Step -eq 'one' -and $run.Rows[0].Code -eq 'exception') 'loop: an exception becomes a failed row and stops the run'

$script:calls.Clear(); $script:throwStep = $null
$run = Invoke-PlaybookSteps @(@{ id = 'x'; tool = 'Nope'; args = @{} }) $tools $fake
Assert-That ($run.Failed -and $run.Rows[0].Step -eq 'x' -and $script:calls.Count -eq 0) 'loop: a tool not in the list is not called'

# Stand-ins for the HTTP functions.
function Invoke-McpTool($Server, [string]$Tool, [System.Collections.IDictionary]$Arguments) {
    [pscustomobject]@{ Ok = ($Tool -eq 'Build'); Status = $null; Code = 'Refused'; Message = 'no' }
}
Assert-That ((Invoke-PlaybookTool $null 'b' 'Build' @{}).Ok) 'Invoke-PlaybookTool returns the result when ok'
Assert-That ((Get-ThrownMessage { Invoke-PlaybookTool $null 'm' 'MoveFile' @{} }) -eq "step 'm' failed: Refused no") 'Invoke-PlaybookTool throws naming the step'

function Send-McpMessage($Server, [hashtable]$Body) {
    $page = if ($Body.params.cursor) { '{"result":{"tools":[{"name":"B"}]}}' } else { '{"result":{"tools":[{"name":"A"}],"nextCursor":"2"}}' }
    $page | ConvertFrom-Json
}
$listed = @(Get-PlaybookTools ([pscustomobject]@{ RequestId = 1 }))
Assert-That (($listed.name -join ',') -eq 'A,B') 'Get-PlaybookTools follows nextCursor'

if ($script:failures -gt 0) {
    Write-Host "$($script:failures) assertion(s) failed."
    exit 1
}
Write-Host 'All playbook assertions passed.'
exit 0
