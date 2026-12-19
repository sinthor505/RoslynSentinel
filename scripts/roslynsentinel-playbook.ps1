<#
.SYNOPSIS
    Library for the playbook runners that scripts\New-PlaybookScript.ps1 generates: starts a private HTTP server,
    runs the steps against it (dry run, then real) and stops it. Dot-source it; do not run it.
.DESCRIPTION
    The server is the newest committed build under <instances root>\builds (what a restart serves), with
    --tools=*,CodeTransformTools so gated tools are on, and its own working directory under the scratch root. Each step's
    raw response and a summary CSV go to the run directory under the scratch root.
    A stopgap for the in-process playbook runner (docs/current/proposals/proposal_playbook_runner.md); the input
    uses that proposal's {name, steps:[{id, tool, args}]} shape.
#>

. (Join-Path $PSScriptRoot 'roslynsentinel-scratch.ps1')
. (Join-Path $PSScriptRoot 'roslynsentinel-wireshape.ps1')

# The one definition of the tools a playbook file may name. Required = argument names checked before anything runs.
$script:MoveTools = @{
    ExtractClassWithForwarders = @{ DryRun = $true; Required = 'filePath', 'className', 'methodNames', 'targetClassName' }
    MoveMember                 = @{ DryRun = $true; Required = 'sourceFilePath', 'sourceClassName', 'memberNames', 'targetClassName' }
    MoveType                   = @{ DryRun = $true; Required = 'filePath', 'typeName', 'destination' }
    MoveFile                   = @{ DryRun = $true; Required = @('moves') }
    ChangeNamespace            = @{ DryRun = $true; Required = @('filePath') }
    UsingDirective             = @{ DryRun = $true; Required = 'filePath', 'operation' }
    UnwrapResultEnvelope       = @{ DryRun = $true; Required = 'filePath', 'className' }
    Build                      = @{ DryRun = $false; Required = @() }
    Git                        = @{ DryRun = $false; Required = @('operation') }
    UndoChange                 = @{ DryRun = $false; Required = @('changeId') }
}

# Returns the parsed playbook file, or throws with every problem found.
function Read-PlaybookFile([string]$Json) {
    $playbook = $Json | ConvertFrom-Json -AsHashtable
    $problems = [System.Collections.Generic.List[string]]::new()
    foreach ($key in $playbook.Keys) { if ($key -notin 'name', 'steps') { $problems.Add("unknown top-level key '$key' (supported: name, steps)") } }
    if (-not $playbook.name) { $problems.Add("'name' is missing") }
    if (-not $playbook.steps) { $problems.Add("'steps' is missing or empty") }
    $seen = @{}
    $n = 0
    foreach ($step in $playbook.steps) {
        $n++
        $label = if ($step.id) { "step '$($step.id)'" } else { "step #$n" }
        foreach ($key in $step.Keys) { if ($key -notin 'id', 'tool', 'args') { $problems.Add("$label has unsupported key '$key' (supported: id, tool, args)") } }
        if (-not $step.id) { $problems.Add("$label has no 'id'") }
        elseif ($seen.ContainsKey($step.id)) { $problems.Add("$label appears twice") }
        else { $seen[$step.id] = $true }
        $spec = if ($step.tool) { $script:MoveTools[[string]$step.tool] } else { $null }
        if (-not $spec) { $problems.Add("$label has unsupported tool '$($step.tool)' (supported: $(($script:MoveTools.Keys | Sort-Object) -join ', '))"); continue }
        if ($step.args -isnot [System.Collections.IDictionary]) { $problems.Add("$label has no 'args' object"); continue }
        foreach ($name in $spec.Required) { if (-not $step.args.Contains($name)) { $problems.Add("$label ($($step.tool)) lacks argument '$name'") } }
        if ($step.args.Contains('dryRun')) { $problems.Add("$label sets 'dryRun'; the runner controls it") }
    }
    if ($problems.Count) { throw "Playbook file rejected:`n  " + ($problems -join "`n  ") }
    $playbook
}

function Send-McpMessage($Server, [hashtable]$Body) {
    $req = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Post, $Server.Url)
    $req.Content = [System.Net.Http.StringContent]::new(($Body | ConvertTo-Json -Depth 40 -Compress), [System.Text.Encoding]::UTF8, 'application/json')
    $req.Headers.Accept.ParseAdd('application/json')
    $req.Headers.Accept.ParseAdd('text/event-stream')
    if ($Server.SessionId) { $req.Headers.Add('Mcp-Session-Id', $Server.SessionId) }
    $resp = $Server.Http.SendAsync($req).GetAwaiter().GetResult()
    $text = $resp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
    if (-not $resp.IsSuccessStatusCode) { throw "HTTP $([int]$resp.StatusCode) from $($Server.Url): $text" }
    $values = $null
    if ($resp.Headers.TryGetValues('Mcp-Session-Id', [ref]$values)) { $Server.SessionId = @($values)[0] }
    if (-not $Body.ContainsKey('id')) { return }
    # The answer is either one JSON body or server-sent events, where other messages may precede it.
    $candidates = if ($resp.Content.Headers.ContentType.MediaType -eq 'text/event-stream') {
        $text -split "`n" | Where-Object { $_.StartsWith('data:') } | ForEach-Object { $_.Substring(5).Trim() }
    }
    else { $text }
    foreach ($candidate in $candidates) {
        if (-not $candidate) { continue }
        $message = $candidate | ConvertFrom-Json
        if ($message.id -eq $Body.id) { return $message }
    }
    throw "No response for request $($Body.id): $text"
}

function Invoke-McpTool($Server, [string]$Tool, [System.Collections.IDictionary]$Arguments) {
    $Server.RequestId++
    $message = Send-McpMessage $Server @{ jsonrpc = '2.0'; id = $Server.RequestId; method = 'tools/call'; params = @{ name = $Tool; arguments = $Arguments } }
    if ($message.error) { return [pscustomobject]@{ Ok = $false; Status = $null; ChangeId = $null; Code = "rpc $($message.error.code)"; Message = $message.error.message; Warnings = @(); Raw = ($message | ConvertTo-Json -Depth 40) } }
    $text = @($message.result.content | Where-Object { $_.type -eq 'text' })[0].text
    $data = $null
    try { $data = ConvertFrom-WireShape ($text | ConvertFrom-Json) } catch { }
    $success = $data.successData
    $applied = if ($success.applied) { $success.applied } else { $success }   # ExtractClassWithForwarders nests its result
    $code = if ($data.errorData.errorCode) { $data.errorData.errorCode } else { $data.errorCode }
    [pscustomobject]@{
        Ok       = (-not $message.result.isError) -and ($applied.status -ne 'not_written')
        Status   = $applied.status
        ChangeId = $applied.changeId
        Code     = $code
        Message  = if ($data.errorData.message) { $data.errorData.message } elseif ($message.result.isError) { $text } else { $null }
        Warnings = @($success.warnings | Where-Object { $_ })
        Mentions = $applied.residualMentions   # stale names a namespace change left in comments, strings and non-source files
        Raw      = $text
    }
}

# Prints the stale-name report of a namespace change and copies its full rows into the run directory. The inline
# report holds a few examples per bucket; the rest is a stored large result under the solution, which outlives the
# private server.
function Write-ResidualMentions($Mentions, [string]$RepoRoot, [string]$RowsFile) {
    $counts = @($Mentions.byBucket.PSObject.Properties | ForEach-Object { "$($_.Name) $($_.Value)" }) -join ', '
    Write-Host "       stale names left: $($Mentions.total) ($counts)"
    foreach ($bucket in $Mentions.examples.PSObject.Properties) {
        foreach ($example in $bucket.Value) { Write-Host "         $($example.path):$($example.line)  $($example.excerpt.Trim())" }
    }
    $id = [regex]::Match([string]@($Mentions.details.PSObject.Properties.Value)[0], '[0-9a-f]{32}').Value
    $stored = if ($id) { Get-Item -Path (Join-Path $RepoRoot ".roslynsentinel\largeresults\*_$id.json") -ErrorAction SilentlyContinue }
    if ($stored) {
        Copy-Item -LiteralPath $stored.FullName -Destination $RowsFile
        Write-Host "       all rows: $RowsFile"
    }
    else { Write-Host '       all rows: not stored; only the examples above and in the response file' }
}

function Start-PlaybookServer([string]$ServerDir, [string]$SolutionPath, [string]$RunDir) {
    $exe = Join-Path $ServerDir 'RoslynSentinel.Server.Advanced.exe'
    if (-not (Test-Path -LiteralPath $exe)) { throw "Server binary not found: $exe (pass -ServerDir)." }
    $workDir = Join-Path $RunDir 'wd'
    New-Item -ItemType Directory -Force -Path $workDir | Out-Null
    $out = Join-Path $RunDir 'server.out.log'
    $serverArgs = @('--transport=http', '--port=0', '--bind=loopback', '--respawn=none', '--tools=*,CodeTransformTools',"--solution=`"$SolutionPath`"", "--working-dir=`"$workDir`"")
    $process = Start-Process -FilePath $exe -ArgumentList $serverArgs -WindowStyle Hidden -PassThru -RedirectStandardOutput $out -RedirectStandardError (Join-Path $RunDir 'server.err.log')
    $url = $null
    $deadline = [DateTime]::UtcNow.AddSeconds(90)
    while (-not $url -and [DateTime]::UtcNow -lt $deadline -and -not $process.HasExited) {
        if ((Test-Path -LiteralPath $out) -and ((Get-Content -LiteralPath $out -Raw) -match 'listening:\s+(http://\S+/mcp)')) { $url = $Matches[1] }
        else { Start-Sleep -Milliseconds 300 }
    }
    if (-not $url) {
        if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force }
        throw "The server did not report a listening URL; see $RunDir."
    }
    $http = [System.Net.Http.HttpClient]::new()
    $http.Timeout = [TimeSpan]::FromMinutes(30)
    $server = [pscustomobject]@{ Process = $process; Url = $url; Http = $http; SessionId = $null; RequestId = 1 }
    Send-McpMessage $server @{ jsonrpc = '2.0'; id = 1; method = 'initialize'; params = @{ protocolVersion = '2025-03-26'; capabilities = @{}; clientInfo = @{ name = 'playbook-runner'; version = '1' } } } | Out-Null
    Send-McpMessage $server @{ jsonrpc = '2.0'; method = 'notifications/initialized' } | Out-Null
    $server
}

function Stop-PlaybookServer($Server) {
    if (-not $Server) { return }
    $Server.Http.Dispose()
    if (-not $Server.Process.HasExited) {
        Stop-Process -Id $Server.Process.Id -Force -ErrorAction SilentlyContinue
        $null = $Server.Process.WaitForExit(15000)
    }
}

<#
  Runs a playbook file. Returns the process exit code: 0 = every step ran, 1 = at least one failed.
  Real run: dry run then real per step, stop at the first failure, no rollback.
  -DryRunOnly: nothing is written and every step is tried; a step that depends on an earlier one can fail only
  because the earlier change was not applied.
#>
function Invoke-PlaybookRun {
    param(
        [Parameter(Mandatory)][string]$PlaybookJson,
        [Parameter(Mandatory)][string]$SolutionPath,
        [string]$ServerDir,
        [switch]$DryRunOnly,
        [switch]$AllowDirty,
        [string]$StartAt
    )
    $ErrorActionPreference = 'Stop'
    Add-Type -AssemblyName System.Net.Http
    $playbook = Read-PlaybookFile $PlaybookJson
    $SolutionPath = (Resolve-Path -LiteralPath $SolutionPath).Path
    $repoRoot = Split-Path $SolutionPath -Parent

    $steps = @($playbook.steps)
    if ($StartAt) {
        $index = [array]::IndexOf([string[]]@($steps | ForEach-Object { $_.id }), $StartAt)
        if ($index -lt 0) { throw "-StartAt: no step with id '$StartAt'." }
        $steps = @($steps[$index..($steps.Count - 1)])
    }
    if (-not $DryRunOnly -and -not $AllowDirty) {
        $dirty = @(git -C $repoRoot status --porcelain -- '*.cs' '*.csproj' '*.slnx')
        if ($LASTEXITCODE -ne 0) { throw "git status failed in $repoRoot." }
        if ($dirty.Count) { throw "Uncommitted C# or project changes in $repoRoot (commit them, or pass -AllowDirty to resume a partial run):`n  " + ($dirty -join "`n  ") }
    }
    if (-not $ServerDir) {
        $instancesRoot = if ($env:ROSLYNSENTINEL_INSTANCES_ROOT) { [Environment]::ExpandEnvironmentVariables($env:ROSLYNSENTINEL_INSTANCES_ROOT) } else { Join-Path $HOME 'RoslynSentinelInstances' }
        $latest = Get-Content -LiteralPath (Join-Path $instancesRoot 'builds\latest.json') -Raw | ConvertFrom-Json
        $ServerDir = Join-Path $instancesRoot ("builds\{0}\Advanced" -f $latest.buildSha8)
    }
    # From this script's repo, not the target solution's: a worktree under the scratch root would nest a second one.
    $runDir = Join-Path (Get-RoslynSentinelScratchRoot -RepoRoot (Split-Path $PSScriptRoot -Parent))('playbook\{0}-{1}' -f ($playbook.name -replace '[^\w.-]', '_'), (Get-Date -Format 'yyyyMMdd-HHmmss'))
    New-Item -ItemType Directory -Force -Path $runDir | Out-Null
    Write-Host "Server   : $ServerDir"
    Write-Host "Solution : $SolutionPath"
    Write-Host "Run dir  : $runDir"

    $rows = [System.Collections.Generic.List[object]]::new()
    $failed = $false
    $server = $null
    try {
        $server = Start-PlaybookServer $ServerDir $SolutionPath $runDir
        $load = Invoke-McpTool $server 'LoadSolution' @{ reason = 'playbook runner loads the solution'; solutionPath = $SolutionPath; timeoutSeconds = 600 }
        if (-not $load.Ok) { throw "LoadSolution failed: $($load.Code) $($load.Message)" }

        foreach ($step in $steps) {
            $spec = $script:MoveTools[[string]$step.tool]
            # copyAndObsolete is the one MoveFile form that refuses a dry run.
            $canDryRun = $spec.DryRun -and $step.args['namespaceHandling'] -ne 'copyAndObsolete'
            $phases = @()
            if ($canDryRun) { $phases += 'dryRun' }
            if (-not $DryRunOnly) { $phases += 'apply' }
            if (-not $phases) { $rows.Add([pscustomobject]@{ Step = $step.id; Tool = $step.tool; Phase = 'skipped'; Ok = $true; Status = ''; ChangeId = ''; Code = ''; Message = 'no dry run for this step' }) }
            foreach ($phase in $phases) {
                $arguments = @{}
                foreach ($key in $step.args.Keys) { $arguments[$key] = $step.args[$key] }
                if (-not $arguments.ContainsKey('reason')) { $arguments['reason'] = "playbook step $($step.id)" }
                if ($canDryRun) { $arguments['dryRun'] = ($phase -eq 'dryRun') }
                $result = Invoke-McpTool $server $step.tool $arguments
                $responseFile = Join-Path $runDir ('{0}.{1}.json' -f ($step.id -replace '[^\w.-]', '_'), $phase)
                Set-Content -LiteralPath $responseFile -Value $result.Raw
                $rows.Add([pscustomobject]@{ Step = $step.id; Tool = $step.tool; Phase = $phase; Ok = $result.Ok; Status = $result.Status; ChangeId = $result.ChangeId; Code = $result.Code; Message = $result.Message })
                Write-Host ('{0,-4} {1} [{2}] {3} {4}' -f $(if ($result.Ok) { 'ok' } else { 'FAIL' }), $step.id, $phase, $step.tool, $result.Status)
                foreach ($warning in $result.Warnings) { Write-Host "       warning $($warning.kind) $($warning.memberName)" }
                if ($result.Mentions) { Write-ResidualMentions $result.Mentions $repoRoot ($responseFile -replace '\.json$', '.mentions.json') }
                if (-not $result.Ok) {
                    Write-Host "       $($result.Code): $($result.Message)"
                    Write-Host "       full response: $responseFile"
                    $failed = $true
                    break
                }
            }
            if ($failed -and -not $DryRunOnly) { break }
        }
    }
    finally {
        Stop-PlaybookServer $server
        if ($rows.Count) { $rows | Export-Csv -LiteralPath (Join-Path $runDir 'results.csv') -NoTypeInformation }
    }
    $rows | Format-Table Step, Tool, Phase, Ok, Status, ChangeId -AutoSize | Out-String | Write-Host
    if ($failed -and -not $DryRunOnly) {
        Write-Host "Stopped at the first failure; applied steps stay on disk. Review with git status in $repoRoot, fix, then rerun with -StartAt <id> -AllowDirty."
    }
    if ($failed) { 1 } else { 0 }
}
