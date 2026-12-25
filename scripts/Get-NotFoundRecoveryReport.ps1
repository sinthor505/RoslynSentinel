<#
.SYNOPSIS
  Reports not-found style tool failures (NotFound, NoMatches, Ambiguous, ...) in Claude Code transcripts:
  how often, with what message, whether the message carried a next step, and what the model did next.

.DESCRIPTION
  Input is the *.jsonl transcripts under ~\.claude\projects. A failed MCP call appears as a tool_result whose
  content is the server's JSON envelope: errorData.{errorCode,message}, or a top-level errorCode when there is
  no errorData (see Get-ResponseErrorCode). The tool name and arguments come from the tool_use line with the
  same id; the envelope's toolCall echo is only a fallback.
  For every such failure whose errorCode matches -CodePattern the script records the message and then looks
  at the NEXT tool_use in the same transcript and its result:

    recovered   - the next call was the same tool and did not fail
    retried     - the next call was the same tool and failed again (a loop)
    other-mcp   - the next call was a different MCP tool
    shell       - the next call was Bash/PowerShell/Grep/Glob/Read/Edit/Write (the model gave up on the tool)
    none        - no further tool call in the transcript

  A message counts as "guided" when it contains a next-step marker (Did you mean, Try, Rerun, pass, call,
  Verify, omit, ...), or when the response envelope carries a non-empty root hints array (next-call advice
  kept outside the message). Messages with neither are dead-end candidates. Messages are grouped by a template
  (quoted names, numbers and paths replaced) so one defect shows as one row.

  Heuristic only: "next call" ignores parallel calls and sub-agent interleaving. Read the example messages
  before concluding anything. See docs/current/references/reference_not_found_recovery_ladder.md.

.PARAMETER ProjectsRoot  Transcript root. Default: ~\.claude\projects
.PARAMETER Since         Only transcript files modified on/after this date.
.PARAMETER Tool          Only this tool name (exact, case-insensitive), e.g. Search.
.PARAMETER CodePattern   Regex on the response's error code. Default covers the not-found family.
.PARAMETER Top           Message templates to print per tool+code group. Default 3.
.PARAMETER CsvPath       Also write every occurrence to this CSV.
.PARAMETER Detail        Also list every occurrence (session, time, args, full message).
.PARAMETER AllErrors     Ignore -CodePattern and report every errorData failure (InvalidArgument, Exception, ...),
                         e.g. to see which codes the not-found family is missing.
.PARAMETER ErrorsOnly   Skip zero-result SUCCESSES. By default a success envelope (isError false) whose
                         note (successData.otherData, or statusMessage in older transcripts) says
                         "No matches / 0 results / not found ..." is reported with
                         Code = ZeroResult, because that is where a misleading "0 matches" can hide.
                         Its "Recov%" is "next call was the same tool and ok" -- a retried query, not proof
                         the first answer was wrong.

.PARAMETER AgentLogRoot  Folder searched recursively for model-eval agent.log files (the runner's transcript of a
                         model under test). Each file is parsed by scripts\Parse-AgentLog.ps1 and its tool results are
                         checked the same way: a failed call whose error code matches -CodePattern, or a successful call
                         whose note / warning reports "no matches / 0 results / not found". Rows join the same
                         report (Session = test name + run timestamp). When -AgentLogRoot or -AgentLog is given the
                         Claude Code transcripts are NOT scanned unless -ProjectsRoot is also passed explicitly.
.PARAMETER AgentLog      One agent.log file (same handling as -AgentLogRoot). May be combined with it.

.EXAMPLE
  <scratch> is ROSLYNSENTINEL_SCRATCH_ROOT, or ..\RoslynSentinel-ScratchDir next to the repo.
  .\scripts\Get-NotFoundRecoveryReport.ps1 -AgentLogRoot <scratch>\ModelTestingResults\113\Model_FixesWholeFileRewriteBug_MinimalGuidance
  .\scripts\Get-NotFoundRecoveryReport.ps1 -AgentLog <scratch>\ModelTestingResults\113\Some_Test\20261107-080949-313\agent.log -Detail
  .\scripts\Get-NotFoundRecoveryReport.ps1 -Since 2026-10-01
  .\scripts\Get-NotFoundRecoveryReport.ps1 -Tool ReplaceSnippet -Top 6
  .\scripts\Get-NotFoundRecoveryReport.ps1 -CsvPath $env:TEMP\notfound.csv
#>
[CmdletBinding()]
param(
    [string]$ProjectsRoot = (Join-Path $env:USERPROFILE '.claude\projects'),
    [datetime]$Since,
    [string]$Tool,
    [string]$CodePattern = 'NotFound|NoMatch|Ambiguous|Missing|Unresolved|NotMatched|DoesNotExist|Empty',
    [int]$Top = 3,
    [string]$CsvPath,
    [switch]$Detail,
    [switch]$ErrorsOnly,
    [switch]$AllErrors,
    [string]$AgentLogRoot,
    [string]$AgentLog
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'roslynsentinel-transcriptmetrics.ps1')
. (Join-Path $PSScriptRoot 'roslynsentinel-wireshape.ps1')
# Claude Code transcripts stay the default input; agent-log input replaces them unless -ProjectsRoot is explicit.
$useTranscripts = $PSBoundParameters.ContainsKey('ProjectsRoot') -or -not ($AgentLogRoot -or $AgentLog)
if ($useTranscripts) {
    if (-not (Test-Path $ProjectsRoot)) { throw "Transcript root not found: $ProjectsRoot" }
    $files = @(Get-ChildItem -Path $ProjectsRoot -Recurse -Filter *.jsonl -File)
    if ($Since) { $files = @($files | Where-Object { $_.LastWriteTime -ge $Since }) }
} else {
    $files = @()
}

$guideRx = [regex]'(?i)Did you mean|\bTry\b|Re-?run|\bpass\b|\bcall\b|\bVerify\b|\bomit\b|\buse\b|\bcheck\b|\bsee\b|\bMUST\b|Re-?read|\bcopy\b|\bSupply\b|\bretry\b|\bSelect one\b|\bNarrow\b|NOT a confirmed'
$zeroRx = [regex]'(?i)\bno (matches|results|references|callers|implementations|symbols|members|files|usages|candidates|findings|declarations)\b|\b0 (matches|results|references|callers|hits|usages)\b|\bzero\b|\bnothing\b|\bnone found\b|\bnot found\b'
$shellTools ='Bash', 'PowerShell', 'Grep', 'Glob', 'Read', 'Edit', 'Write', 'NotebookEdit'
$useRx = [regex]'"type":"tool_use","id":"(?<id>toolu_[^"]+)","name":"(?<n>[^"]+)"'
$idRx = [regex]'"tool_use_id":"(?<id>toolu_[^"]+)"'
$tsRx = [regex]'"timestamp":"(?<ts>[^"]+)"'

# Guidance is a next-step marker in the message, or a root hints entry on the envelope.
function Test-Guided([string]$message, $envelope) {
    if ($guideRx.IsMatch($message)) { return $true }
    return [bool]($envelope.PSObject.Properties['hints'] -and $envelope.hints)
}

# The text a result says about itself: statusMessage in older transcripts, the successData.otherData messages now.
function Get-ResultNote($envelope) {
    if ($envelope.PSObject.Properties['statusMessage'] -and $envelope.statusMessage) { return [string]$envelope.statusMessage }
    $data = $envelope.successData
    if ($data -and $data.PSObject.Properties['otherData']) { return (@($data.otherData | ForEach-Object { [string]$_.message }) -join ' ') }
    return ''
}

# Tool name (mcp prefix stripped) and arguments of the tool_use block with this id on a transcript line; $null if absent.
function Get-ToolUseCall([string]$line, [string]$id) {
    if (-not $line) { return $null }
    try {
        $obj = $line | ConvertFrom-Json
        $block = @($obj.message.content) | Where-Object { $_.type -eq 'tool_use' -and $_.id -eq $id } | Select-Object -First 1
    } catch { return $null }
    if (-not $block) { return $null }
    [pscustomobject]@{ name = ([string]$block.name -replace '^mcp__.*__', ''); arguments = $block.input }
}

function Get-Template([string]$m) {
    $t = $m -replace "'[^']*'", "'<x>'" -replace '"[^"]*"', '"<x>"' -replace '[A-Za-z]:\\[^\s,;)]*', '<path>' -replace '\d+', 'N'
    if ($t.Length -gt 400) { $t = $t.Substring(0, 400) }
    $t
}

$rows = [System.Collections.Generic.List[object]]::new()
$seenIds = [System.Collections.Generic.HashSet[string]]::new()
if ($useTranscripts) { Write-Host "Scanning $($files.Count) transcript file(s)..." -ForegroundColor DarkGray }

foreach ($f in $files) {
    $pending = [System.Collections.Generic.List[object]]::new()   # failures awaiting their next tool_use
    $awaiting = @{}                                               # next tool_use id -> failures
    $useLines = @{}                                               # tool_use id -> the transcript line holding it
    foreach ($line in [System.IO.File]::ReadLines($f.FullName)) {
        if ($line.Contains('"type":"tool_use"')) {
            foreach ($um in $useRx.Matches($line)) { $useLines[$um.Groups['id'].Value] = $line }
            $u = $useRx.Match($line)
            if ($u.Success -and $pending.Count -gt 0) {
                $name = $u.Groups['n'].Value -replace '^mcp__.*__', ''
                foreach ($r in $pending) { $r.NextTool = $name; $awaiting[$u.Groups['id'].Value] = @($awaiting[$u.Groups['id'].Value]) + $r }
                $pending.Clear()
            }
            continue
        }
        if (-not $line.Contains('"type":"tool_result"')) { continue }

        $idm = $idRx.Match($line)
        if ($idm.Success -and $awaiting.ContainsKey($idm.Groups['id'].Value)) {
            $failed = $line.Contains('"is_error":true')
            foreach ($r in $awaiting[$idm.Groups['id'].Value]) { if ($r) { $r.NextFailed = $failed } }
            $awaiting.Remove($idm.Groups['id'].Value)
        }

        # Resumed sessions and sub-agent copies repeat whole lines; count each tool_use_id once.
        if ($idm.Success -and -not $seenIds.Add($idm.Groups['id'].Value)) { continue }
        # Cheap text pre-filter; it matches a nested and a top-level errorCode alike.
        $isErr = $line.Contains('errorCode\":\"')
        $maybeZero = -not $ErrorsOnly -and $line.Contains('isError\":false') -and ($line.Contains('statusMessage\":\"') -or $line.Contains('otherData\":['))
        if (-not $isErr -and -not $maybeZero) { continue }
        try {
            $obj = $line | ConvertFrom-Json
            $block = $obj.message.content | Where-Object { $_.type -eq 'tool_result' } | Select-Object -First 1
            $env = $block.content
            if ($env -isnot [string]) { $env = ($env | ForEach-Object { $_.text }) -join '' }
            $e = ConvertFrom-WireShape ($env | ConvertFrom-Json)
        } catch { continue }
        # Name and arguments come from the transcript's tool_use line (matched by tool_use_id); the toolCall echo
        # inside the result is only a fallback because current transcripts rarely carry it.
        $call = if ($idm.Success) { Get-ToolUseCall $useLines[$idm.Groups['id'].Value] $idm.Groups['id'].Value } else { $null }
        if (-not $call -and $e.toolCall) { $call = [pscustomobject]@{ name = [string]$e.toolCall.name; arguments = $e.toolCall.arguments } }
        if (-not $call) { continue }
        $code = [string](Get-ResponseErrorCode $e)
        if ($e.errorData -or $code) {
            if (-not $AllErrors -and $code -notmatch $CodePattern) { continue }
            # A failure without errorData describes itself in its payload note.
            $msg = if ($e.errorData) { [string]$e.errorData.message } else { Get-ResultNote $e }
        } else {
            # Success envelope (isError false) whose note reports an empty result.
            $msg = Get-ResultNote $e
            if ($e.isError -or -not $zeroRx.IsMatch($msg)) { continue }
            $code = 'ZeroResult'
        }
        $tool = [string]$call.name
        if ($Tool -and $tool -ine $Tool) { continue }
        $args0 = $call.arguments
        $mode = if ($args0.PSObject.Properties['mode']) { [string]$args0.mode } elseif ($args0.PSObject.Properties['operation']) { [string]$args0.operation } else { '' }
        $row = [pscustomobject]@{
            Tool = $tool; Mode = $mode; Code = $code
            Guided = Test-Guided $msg $e
            Template = Get-Template $msg
            Message = $msg
            Args = (($args0 | ConvertTo-Json -Compress -Depth 3) -replace '"reason":"[^"]*",?', '')
            Session = $f.BaseName
            Time = $tsRx.Match($line).Groups['ts'].Value
            NextTool = ''; NextFailed = $null
        }
        $rows.Add($row); $pending.Add($row)
    }
}

# --- Model-eval agent.log input (reuses Parse-AgentLog.ps1; the parser is called, not copied) ---
if ($AgentLogRoot -or $AgentLog) {
    $parser = Join-Path $PSScriptRoot 'Parse-AgentLog.ps1'
    if (-not (Test-Path -LiteralPath $parser)) { throw "Parse-AgentLog.ps1 not found next to this script: $parser" }
    $logInputs = @()
    if ($AgentLogRoot) {
        if (-not (Test-Path -LiteralPath $AgentLogRoot -PathType Container)) { throw "Agent log root not found (expected a folder): $AgentLogRoot" }
        $logInputs += $AgentLogRoot
    }
    if ($AgentLog) {
        if (-not (Test-Path -LiteralPath $AgentLog -PathType Leaf)) { throw "Agent log not found (expected a file): $AgentLog" }
        $logInputs += $AgentLog
    }
    $runs = [System.Collections.Generic.List[object]]::new()
    foreach ($li in $logInputs) { foreach ($run in @(& $parser -LogPath $li)) { if ($run) { $runs.Add($run) } } }
    Write-Host "Parsed $($runs.Count) agent.log run(s), $(($runs | ForEach-Object { @($_.Turns).Count } | Measure-Object -Sum).Sum) turn(s)." -ForegroundColor DarkGray

    foreach ($run in $runs) {
        $calls = @($run.Turns | ForEach-Object { $_.ToolCalls })   # call order = log order
        $session = "$($run.TestName)/$($run.RunTimestamp)" + $(if ($run.Phase) { "/$($run.Phase)" } else { '' })
        for ($ci = 0; $ci -lt $calls.Count; $ci++) {
            $c = $calls[$ci]
            $o = ConvertFrom-WireShape $c.ResultOrError
            if ($null -eq $o) { continue }   # no result line (run killed) - nothing to judge
            $msg = $null
            $code = Get-ResponseErrorCode $o
            $raw = if ($o.PSObject.Properties['RawUnparsedText']) { [string]$o.RawUnparsedText } else { $null }
            $errObj = if ($o.PSObject.Properties['errorData']) { $o.errorData } elseif ($o.PSObject.Properties['error']) { $o.error } else { $null }
            if ($errObj -is [string]) { $msg = $errObj }
            elseif ($errObj -and $errObj.PSObject.Properties['errorCode']) {
                if (-not $code) { $code = [string]$errObj.errorCode }   # older envelopes carry it under 'error'
                $msg = [string]$errObj.message
            }
            elseif ($code) { $msg = [string]$(if ($o.PSObject.Properties['message']) { $o.message } else { Get-ResultNote $o }) }
            elseif ($o.PSObject.Properties['message'] -and $c.Success -eq $false) { $msg = [string]$o.message }
            elseif ($raw -and $c.Success -eq $false) { $msg = $raw }   # plain-text refusals (e.g. orientation breaker)

            if ($null -ne $msg) {
                # Failure. Without an errorCode only a zero-result sounding message counts as not-found.
                if (-not $code) {
                    if (-not ($AllErrors -or $zeroRx.IsMatch($msg))) { continue }
                    $code = 'ZeroResult'
                } elseif (-not $AllErrors -and $code -notmatch $CodePattern) { continue }
            } elseif ($c.Success -ne $false -and -not $ErrorsOnly) {
                # Success whose note (see Get-ResultNote) or warning (older envelopes) reports an empty result.
                $note = Get-ResultNote $o
                $msg = if ($note) { $note }
                       elseif ($o.PSObject.Properties['warning'] -and $o.warning) { [string]$o.warning }
                       else { $null }
                if (-not $msg -or $o.isError -or -not $zeroRx.IsMatch($msg)) { continue }
                $code = 'ZeroResult'
            } else { continue }

            $tool = [string]$c.ToolName
            if ($Tool -and $tool -ine $Tool) { continue }
            $a0 = $c.Args
            $mode = ''
            if ($a0 -and $a0.PSObject.Properties['mode']) { $mode = [string]$a0.mode }
            elseif ($a0 -and $a0.PSObject.Properties['operation']) { $mode = [string]$a0.operation }
            $nextTool = ''; $nextFailed = $null
            if ($ci + 1 -lt $calls.Count) { $nextTool = [string]$calls[$ci + 1].ToolName; $nextFailed = ($calls[$ci + 1].Success -eq $false) }
            $argsText = ($a0 | ConvertTo-Json -Compress -Depth 3) -replace '"reason":"[^"]*",?', '' -replace ',\}', '}'
            $rows.Add([pscustomobject]@{
                Tool = $tool; Mode = $mode; Code = $code
                Guided = Test-Guided $msg $o
                Template = Get-Template $msg
                Message = $msg
                Args = $argsText
                Session = $session
                Time = $run.RunTimestamp
                NextTool = $nextTool; NextFailed = $nextFailed
            })
        }
    }
}

if ($rows.Count -eq 0) { Write-Host 'No matching failures found.'; return }

foreach ($r in $rows) {
    $r | Add-Member -NotePropertyName Outcome -NotePropertyValue $(
        if (-not $r.NextTool) { 'none' }
        elseif ($r.NextTool -in $shellTools) { 'shell' }
        elseif ($r.NextTool -ieq $r.Tool) { if ($r.NextFailed) { 'retried' } else { 'recovered' } }
        else { 'other-mcp' })
}

Write-Host ''
Write-Host "$($rows.Count) not-found style failures, $(@($rows | Where-Object Guided).Count) with a next-step marker, $(@($rows | Where-Object { -not $_.Guided }).Count) without." -ForegroundColor Cyan
Write-Host ''
Write-Host 'By tool + code (Guided% = message has a next-step marker; Recov% = next call same tool and ok; Shell% = gave up to shell/Read/Grep):'
$rows | Group-Object Tool, Code | ForEach-Object {
    $g = $_.Group; $n = $g.Count
    [pscustomobject]@{
        Tool = $g[0].Tool; Code = $g[0].Code; Count = $n
        'Guided%' = [int](100 * @($g | Where-Object Guided).Count / $n)
        'Recov%' = [int](100 * @($g | Where-Object { $_.Outcome -eq 'recovered' }).Count / $n)
        'Retry%' = [int](100 * @($g | Where-Object { $_.Outcome -eq 'retried' }).Count / $n)
        'Shell%' = [int](100 * @($g | Where-Object { $_.Outcome -eq 'shell' }).Count / $n)
    }
} | Sort-Object Count -Descending | Format-Table -AutoSize | Out-String | Write-Host

Write-Host "Top message templates per tool + code (first example verbatim; * = no next-step marker):"
foreach ($grp in ($rows | Group-Object Tool, Code | Sort-Object Count -Descending)) {
    Write-Host ''
    Write-Host "== $($grp.Group[0].Tool) / $($grp.Group[0].Code) ($($grp.Count))" -ForegroundColor Yellow
    foreach ($t in ($grp.Group | Group-Object Template | Sort-Object Count -Descending | Select-Object -First $Top)) {
        $ex = $t.Group[0]
        $rec = @($t.Group | Where-Object { $_.Outcome -eq 'recovered' }).Count
        $mark = if ($ex.Guided) { ' ' } else { '*' }
        Write-Host ("{0} x{1} (recovered {2}) {3}" -f $mark, $t.Count, $rec, $ex.Message.Substring(0, [Math]::Min(420, $ex.Message.Length)))
        Write-Host ("      e.g. args: {0}" -f $ex.Args.Substring(0, [Math]::Min(200, $ex.Args.Length))) -ForegroundColor DarkGray
    }
}

if ($Detail) {
    Write-Host ''
    $rows | Select-Object Session, Time, Tool, Mode, Code, Outcome, NextTool, Args, Message | Format-List | Out-String | Write-Host
}
if ($CsvPath) {
    $rows | Select-Object Session, Time, Tool, Mode, Code, Guided, Outcome, NextTool, Args, Message | Export-Csv -Path $CsvPath -NoTypeInformation -Encoding UTF8
    Write-Host "Wrote $CsvPath"
}
