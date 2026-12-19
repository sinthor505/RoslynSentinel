---
name: run-playbook
description: Run a repetitive, mechanical C# job (many moves, renames, signature changes, the same edit across files) as one script against a private RoslynSentinel server, instead of looping on tool calls in the session or on a subagent. Use when the steps are known up front, or a plain PowerShell loop can decide them, and every write can go through a server tool.
---

# Run a playbook

Use it for many similar semantic operations. A few calls: just make them. No tool does the operation: report
`TOOL-GAP:`. Writes go only through server tools. There is no rollback: applied steps stay on disk.

The server is the newest committed build (not uncommitted or unbuilt server changes), started with gated tools
on. Tool names: `McpToolSearch(mode: showList)`; schemas: `McpToolSearch(mode: showSchemas, toolNames: "A,B")`.
A playbook may not call `McpServerControl` or `McpToolsetControl`.

## Playbook file

Only `name` and `steps`; each step only `id` (unique), `tool`, `args`. `args` are the tool's own, with paths
relative to the solution. Do not set `dryRun`; `reason` is filled in when the tool takes it and it is absent.

```json
{ "name": "move-thing",
  "steps": [
    { "id": "move", "tool": "MoveFile",
      "args": { "moves": [ { "sourcePath": "Proj/Old/Thing.cs", "destinationPath": "Proj/New/Thing.cs" } ],
                "namespaceHandling": "update" } },
    { "id": "build", "tool": "Build", "args": {} } ] }
```

## Generate and run

```powershell
.\scripts\New-PlaybookScript.ps1 -PlaybookFile moves.json   # optional -OutFile; prints the runner's path
& <runner> -DryRunOnly                                      # writes no source; a step without dryRun is skipped
& <runner>                                                  # dry run then apply per step, stop at first failure
```

- `-DryRunOnly` tries every step; a later step may fail only because an earlier one was not applied.
- `-StartAt <id> -AllowDirty`: resume after a failure. Without `-AllowDirty` a real run refuses uncommitted
  `*.cs`, `*.csproj` or `*.slnx` changes.
- `-SolutionPath`: another solution, for example a worktree's. Default: this repo's `RoslynSentinel.slnx`.
- `-ServerDir`: another server build's `Advanced` folder.
- Exit code 0 or 1. Responses, `results.csv` and server logs are in `<scratch root>\playbook\<name>-<time>\`.
- Change the playbook file and generate again; do not edit the runner.

## Hand-written script (loops, fallbacks)

Call tools only through `Invoke-PlaybookTool`, so a failure throws and names the step. Catch it for a fallback.
The library does none of this for you: load the solution, check for a clean tree, dry run, add `reason`, check
steps (`Test-PlaybookSteps`), save responses (`.Raw`) or print warnings. Run it from the repo root.

```powershell
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Net.Http
. .\scripts\roslynsentinel-playbook.ps1
$repo = (Get-Location).Path
$runDir = Join-Path (Get-RoslynSentinelScratchRoot -RepoRoot $repo) "playbook\hand-$(Get-Date -Format yyyyMMdd-HHmmss)"
New-Item -ItemType Directory -Force -Path $runDir | Out-Null
$solution = Join-Path $repo 'RoslynSentinel.slnx'
$server = $null
try {
    $server = Start-PlaybookServer '' $solution $runDir     # '' = newest committed build
    $null = Invoke-PlaybookTool $server 'load' 'LoadSolution' @{ reason = 'load for playbook'; solutionPath = $solution; timeoutSeconds = 600 }
    foreach ($name in 'First', 'Second') {
        $moveArgs = @{ reason = "move $name"; namespaceHandling = 'update'
            moves = @(@{ sourcePath = "Proj/Old/$name.cs"; destinationPath = "Proj/New/$name.cs" }) }
        foreach ($dry in $true, $false) {
            $moveArgs['dryRun'] = $dry
            $null = Invoke-PlaybookTool $server "move-$name" 'MoveFile' $moveArgs
        }
    }
    $null = Invoke-PlaybookTool $server 'build' 'Build' @{ reason = 'verify the moves' }
}
finally { Stop-PlaybookServer $server }
```

`Get-PlaybookTools $server` returns the served tools with their input schemas.
