# PreToolUse hook: refuses solution-wide unfiltered test runs in a session (main and subagents).
# The nightly run covers them. Policy: docs/current/references/reference_autonomous_run_conventions.md,
# "Which tests to run". Plan: docs/current/plans/closed/plan_session_test_run_policy.md (D5, D13, D15, D16).
#
# Refused: RunTest with scope solution/unset and no filter; Invoke-WorktreeTests -Suite full without
# -Projects or -Filter; Test-Parallel without -Filter; build.ps1 -Mode Test/Both without -Fast;
# dotnet test on an explicit .sln/.slnx without --filter.
#
# Shell commands are judged from the PowerShell parser's command nodes, so only an invocation counts: a
# command that reads, greps or prints a script name is allowed. Anything that cannot be judged (variable
# command names, splatting, unparseable text) is allowed. The hook never rewrites a command.
#
# Contract: stdin receives PreToolUse JSON; exit 2 refuses the call and feeds stderr back to the model.
# FAIL-OPEN BY DESIGN: empty or unparseable input, or an error in this hook, allows the call.
# Runs under Windows PowerShell 5.1.
#
# Tests: pwsh -NoProfile -File .claude/hooks/enforce-test-scope.Tests.ps1

$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path.TrimEnd('\', '/')

$policyName    = 'test-scope'
$approvalFile  = '.roslynsentinel/allow-full-run'
$approvalLabel = 'test-scope-approval'
$policyDoc     = 'docs/current/references/reference_autonomous_run_conventions.md'

$patternRunTest  = 'RunTest with scope solution (or unset) and no filter'
$patternWorktree = 'Invoke-WorktreeTests -Suite full without -Projects or -Filter'
$patternParallel = 'Test-Parallel without -Filter'
$patternBuild    = 'build.ps1 -Mode Test/Both without -Fast'
$patternDotnet   = 'dotnet test on a .sln/.slnx without --filter'

# --- Command text --------------------------------------------------------------------

# Removes here-string / heredoc bodies (copied from enforce-dogfood.ps1) and joins continued lines.
function Get-ScanText([string]$cmd) {
    $o = [System.Text.RegularExpressions.RegexOptions]::Singleline
    $cmd = [regex]::Replace($cmd, "@'[ \t]*\r?\n.*?\r?\n'@", "''", $o)
    $cmd = [regex]::Replace($cmd, '@"[ \t]*\r?\n.*?\r?\n"@', '""', $o)
    $cmd = [regex]::Replace($cmd, '<<-?\s*[''"]?(\w+)[''"]?[^\r\n]*\r?\n.*?\r?\n\s*\1\b', '', $o)
    # A Bash backslash continuation parses as two PowerShell statements, which would separate a filter from its command.
    return [regex]::Replace($cmd, '(?<=\s)[\\`]\r?\n', ' ')
}

# Splits at ; && || and newlines outside quotes and (...) / {...} (copied from enforce-dogfood.ps1).
function Get-ShellStatements([string]$s) {
    $result = New-Object 'System.Collections.Generic.List[string]'
    $n = $s.Length; $start = 0; $depth = 0; $i = 0
    while ($i -lt $n) {
        $ch = $s[$i]
        if ($ch -eq [char]39 -or $ch -eq [char]34) {
            $end = $s.IndexOf($ch, $i + 1)
            if ($end -gt $i) { $i = $end + 1 } else { $i++ }
            continue
        }
        if ($ch -eq [char]40 -or $ch -eq [char]123) { $depth++ }
        elseif ($ch -eq [char]41 -or $ch -eq [char]125) { if ($depth -gt 0) { $depth-- } }
        elseif ($depth -eq 0) {
            $sepLen = 0
            if ($ch -eq [char]59 -or $ch -eq [char]10) { $sepLen = 1 }
            elseif (($ch -eq [char]38 -or $ch -eq [char]124) -and ($i + 1) -lt $n -and $s[$i + 1] -eq $ch) { $sepLen = 2 }
            if ($sepLen -gt 0) {
                $result.Add($s.Substring($start, $i - $start))
                $i += $sepLen; $start = $i
                continue
            }
        }
        $i++
    }
    $result.Add($s.Substring($start))
    return $result.ToArray()
}

# The whole command when it parses; otherwise (Bash or PowerShell 7 && / ||) each statement that parses alone.
function Get-CommandAsts([string]$text) {
    $tk = $null; $er = $null
    $asts = @([System.Management.Automation.Language.Parser]::ParseInput($text, [ref]$tk, [ref]$er))
    if ($er -and @($er).Count -gt 0) {
        $asts = @()
        foreach ($st in @(Get-ShellStatements $text)) {
            if (-not $st.Trim()) { continue }
            $tk = $null; $er = $null
            $a = [System.Management.Automation.Language.Parser]::ParseInput($st, [ref]$tk, [ref]$er)
            if (-not $er -or @($er).Count -eq 0) { $asts += $a }
        }
    }
    foreach ($a in $asts) {
        $a.FindAll({ param($x) $x -is [System.Management.Automation.Language.CommandAst] }, $true)
    }
}

# --- Command nodes -------------------------------------------------------------------

function Get-ElementText($e) {
    if ($null -eq $e) { return '' }
    if ($e -is [System.Management.Automation.Language.StringConstantExpressionAst]) { return [string]$e.Value }
    if ($e -is [System.Management.Automation.Language.ExpandableStringExpressionAst]) { return [string]$e.Value }
    return [string]$e.Extent.Text
}

function Get-Leaf([string]$p) { return ($p.Trim().Trim('"', "'") -split '[\\/]')[-1].ToLowerInvariant() }

# Named parameters of a script call (lower-case name -> value text, '' for none). Splat = an @var argument.
function Get-ScriptArgs($els, [int]$from) {
    $params = @{}; $splat = $false
    for ($i = $from; $i -lt $els.Count; $i++) {
        $e = $els[$i]
        if ($e -is [System.Management.Automation.Language.VariableExpressionAst] -and $e.Splatted) { $splat = $true; continue }
        if ($e -isnot [System.Management.Automation.Language.CommandParameterAst]) { continue }
        $v = $e.Argument
        if (-not $v -and ($i + 1) -lt $els.Count -and $els[$i + 1] -isnot [System.Management.Automation.Language.CommandParameterAst]) { $v = $els[$i + 1] }
        $params[$e.ParameterName.ToLowerInvariant()] = Get-ElementText $v
    }
    return @{ Params = $params; Splat = $splat }
}

# Value of the parameter $full, accepting PowerShell prefix abbreviations of at least $min characters; $null if absent.
function Get-ParamValue($scriptArgs, [string]$full, [int]$min) {
    foreach ($k in $scriptArgs.Params.Keys) {
        if ($k.Length -ge $min -and $full.StartsWith($k)) { return [string]$scriptArgs.Params[$k] }
    }
    return $null
}

# The matched pattern when $leaf with these arguments is a refused script run, else $null.
function Test-ScriptRun([string]$leaf, $els, [int]$from) {
    if ($leaf -notmatch '^(invoke-worktreetests(\.ps1)?|test-parallel(\.ps1)?|build\.ps1)$') { return $null }
    $a = Get-ScriptArgs $els $from
    if ($a.Splat) { return $null }
    if ($leaf -like 'invoke-worktreetests*') {
        if ((Get-ParamValue $a 'suite' 2) -ne 'full') { return $null }
        if ($null -ne (Get-ParamValue $a 'projects' 3) -or (Get-ParamValue $a 'filter' 2)) { return $null }
        return $patternWorktree
    }
    if ($leaf -like 'test-parallel*') {
        if (Get-ParamValue $a 'filter' 1) { return $null }
        return $patternParallel
    }
    if ((Get-ParamValue $a 'mode' 1) -notmatch '^(test|both)$') { return $null }
    if ($null -ne (Get-ParamValue $a 'fast' 3)) { return $null }
    return $patternBuild
}

# powershell/pwsh: the script behind -File or the first positional, or the text behind -Command.
function Test-NestedPowerShell($els, [int]$depth) {
    for ($i = 1; $i -lt $els.Count; $i++) {
        $e = $els[$i]
        if ($e -is [System.Management.Automation.Language.CommandParameterAst]) {
            $p = $e.ParameterName.ToLowerInvariant()
            if ('file'.StartsWith($p)) {
                if ($e.Argument) { return Test-ScriptRun (Get-Leaf (Get-ElementText $e.Argument)) $els ($i + 1) }
                if (($i + 1) -ge $els.Count) { return $null }
                return Test-ScriptRun (Get-Leaf (Get-ElementText $els[$i + 1])) $els ($i + 2)
            }
            if ('command'.StartsWith($p)) {
                $rest = @(for ($j = $i + 1; $j -lt $els.Count; $j++) { $els[$j] })
                if ($rest.Count -eq 0) { return $null }
                $inner = if ($rest.Count -eq 1) { Get-ElementText $rest[0] } else { ($rest | ForEach-Object { $_.Extent.Text }) -join ' ' }
                return Test-ShellCommand $inner ($depth + 1)
            }
            if ($p -match '^(ex|ep|executionpolicy|wd|workingdirectory|version|windowstyle|w|inputformat|outputformat|configurationname)' -and -not $e.Argument) { $i++ }
            continue
        }
        $t = Get-ElementText $e
        if ($t -match '\s') { return Test-ShellCommand $t ($depth + 1) }
        return Test-ScriptRun (Get-Leaf $t) $els ($i + 1)
    }
    return $null
}

function Test-DotnetTest($els) {
    if ($els.Count -lt 2 -or (Get-ElementText $els[1]) -ne 'test') { return $null }
    $solution = $false
    for ($i = 2; $i -lt $els.Count; $i++) {
        if ($els[$i].Extent.Text -match '^--filter($|[=:])') { return $null }
        if ((Get-ElementText $els[$i]) -match '\.slnx?$') { $solution = $true }
    }
    if ($solution) { return $patternDotnet }
    return $null
}

# The matched pattern of the first refused invocation in a shell command, else $null.
function Test-ShellCommand([string]$command, [int]$depth = 0) {
    if ($depth -gt 3 -or [string]::IsNullOrWhiteSpace($command)) { return $null }
    foreach ($c in @(Get-CommandAsts (Get-ScanText $command))) {
        $els = $c.CommandElements
        $name = [string]$c.GetCommandName()
        if (-not $name) { $name = Get-ElementText $els[0] }
        $leaf = Get-Leaf $name
        $hit = $null
        switch -regex ($leaf) {
            '^(powershell|pwsh)(\.exe)?$' { $hit = Test-NestedPowerShell $els $depth }
            '^(bash|sh)(\.exe)?$' {
                for ($i = 1; $i -lt ($els.Count - 1); $i++) {
                    if ($els[$i].Extent.Text -match '^-[il]?c$') { $hit = Test-ShellCommand (Get-ElementText $els[$i + 1]) ($depth + 1); break }
                }
            }
            '^cmd(\.exe)?$' {
                if ($els.Count -gt 2 -and $els[1].Extent.Text -match '^//?[ck]$') {
                    $rest = @(for ($j = 2; $j -lt $els.Count; $j++) { $els[$j] })
                    $inner = if ($rest.Count -eq 1) { Get-ElementText $rest[0] } else { ($rest | ForEach-Object { $_.Extent.Text }) -join ' ' }
                    $hit = Test-ShellCommand $inner ($depth + 1)
                }
            }
            '^dotnet(\.exe)?$' { $hit = Test-DotnetTest $els }
            default { $hit = Test-ScriptRun $leaf $els 1 }
        }
        if ($hit) { return $hit }
    }
    return $null
}

# --- Logs, approval and refusal ------------------------------------------------------

# Copied from enforce-dogfood.ps1 Write-BypassLog, with the log directory resolved as Write-BlockLog does.
function Write-BypassLog([string]$source, [string]$target, [string]$reason) {
    try {
        $dir = if ($env:ROSLYNSENTINEL_JOURNAL_DIR) { $env:ROSLYNSENTINEL_JOURNAL_DIR } else { Join-Path $repoRoot '.claude\journal' }
        if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
        $entry = [ordered]@{
            ts = (Get-Date).ToUniversalTime().ToString('o'); session = [string]$payload.session_id
            tool = $toolName; source = $source; target = $target; reason = $reason
        } | ConvertTo-Json -Compress
        [System.IO.File]::AppendAllText((Join-Path $dir 'hook-bypass.jsonl'), $entry + "`n", (New-Object System.Text.UTF8Encoding($false)))
    }
    catch { }
    [Console]::Error.WriteLine("enforce-test-scope.ps1: owner approval consumed ($source): $reason")
}

# Copied from enforce-dogfood.ps1 (read by scripts/Get-HookBlockReport.ps1). Fails open.
function Write-BlockLog([string]$reason) {
    try {
        $dir = if ($env:ROSLYNSENTINEL_JOURNAL_DIR) { $env:ROSLYNSENTINEL_JOURNAL_DIR } else { Join-Path $repoRoot '.claude\journal' }
        if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }

        # Policy and headline come from the first line only: "BLOCKED by <policy> policy: <headline>".
        $firstLine = ([string]$reason -split "`r?`n")[0]
        $policy = 'unknown'
        $pm = [regex]::Match($firstLine, '^BLOCKED by (.+?) policy:')
        if ($pm.Success) { $policy = $pm.Groups[1].Value }
        $headline = $firstLine
        $hm = [regex]::Match($firstLine, 'policy: (.*)$')
        if ($hm.Success) { $headline = $hm.Groups[1].Value }
        $headline = $headline.Trim()
        if ($headline.Length -gt 200) { $headline = $headline.Substring(0, 200) }

        $target = ''
        $ti = $toolInput
        if ($ti) {
            if ($ti.file_path)   { $target = [string]$ti.file_path }
            elseif ($ti.command) { $target = [string]$ti.command }
            elseif ($ti.pattern) { $target = [string]$ti.pattern }
            elseif ($ti.prompt)  { $pr = [string]$ti.prompt; $target = $pr.Substring(0, [Math]::Min(100, $pr.Length)) }
        }
        $target = ($target -replace '\s+', ' ').Trim()
        if ($target.Length -gt 400) { $target = $target.Substring(0, 400) }

        $agent = 'main'
        if ($payload.agent_id) { $agent = '{0}:{1}' -f $payload.agent_type, $payload.agent_id }
        $entry = [ordered]@{
            ts = (Get-Date).ToUniversalTime().ToString('o'); session = [string]$payload.session_id
            agent = $agent; tool = [string]$toolName; policy = $policy; headline = $headline; target = $target
        } | ConvertTo-Json -Compress
        [System.IO.File]::AppendAllText((Join-Path $dir 'hook-blocks.jsonl'), $entry + "`n", (New-Object System.Text.UTF8Encoding($false)))
    }
    catch { }
}

# Returns when the owner's one-shot approval file covers this call; otherwise refuses it.
function Deny-UnlessApproved([string]$pattern) {
    $approval = Join-Path $repoRoot $approvalFile
    if (Test-Path -LiteralPath $approval -PathType Leaf) {
        $consumed = $false
        # An approval that cannot be deleted would not be one-shot, so it does not approve.
        try { Remove-Item -LiteralPath $approval -Force; $consumed = $true } catch { }
        if ($consumed) {
            $target = if ($toolInput.command) { [string]$toolInput.command } else { [string]$toolInput.scope }
            Write-BypassLog $approvalLabel $target $pattern
            return
        }
    }

    $reason = @"
BLOCKED by $policyName policy: solution-wide unfiltered test run; the nightly run (06:00) covers it.

Matched: $pattern

Options:
  RunTest(scope: project, scopeName: <test project>) for each changed project
  add a filter (RunTest filter, -Filter, --filter)
  owner approval: the owner creates $approvalFile (consumed by one refused run)

Which tests to run: $policyDoc
"@
    Write-BlockLog $reason
    [Console]::Error.WriteLine($reason)
    exit 2
}

# --- Main ----------------------------------------------------------------------------

try {
    $raw = [Console]::In.ReadToEnd()
    if ([string]::IsNullOrWhiteSpace($raw)) { exit 0 }

    try { $payload = $raw | ConvertFrom-Json }
    catch {
        [Console]::Error.WriteLine("enforce-test-scope.ps1: could not parse hook payload; test-scope check SKIPPED for this call.")
        exit 0
    }

    $toolName  = [string]$payload.tool_name
    $toolInput = $payload.tool_input

    $pattern = $null
    if ($toolName -eq 'RunTest' -or $toolName -match '__RunTest$') {
        $scope = [string]$toolInput.scope
        if ((-not $scope -or $scope -eq 'solution') -and [string]::IsNullOrWhiteSpace([string]$toolInput.filter)) { $pattern = $patternRunTest }
    }
    elseif ($toolName -in @('Bash', 'PowerShell')) {
        $pattern = Test-ShellCommand ([string]$toolInput.command)
    }

    if ($pattern) { Deny-UnlessApproved $pattern }
    exit 0
}
catch {
    [Console]::Error.WriteLine("enforce-test-scope.ps1: $($_.Exception.Message); test-scope check SKIPPED for this call.")
    exit 0
}
