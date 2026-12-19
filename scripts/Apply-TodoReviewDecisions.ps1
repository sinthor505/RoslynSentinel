<#
.SYNOPSIS
    Applies the owner-confirmed outcomes of a todo review to TODO.md, CLOSED.md, INBOX.md and the
    linked docs in one step.

.DESCRIPTION
    Reads a JSON array of decisions (see the todo-review skill, "Decisions file"). Every entry is
    validated first (prefix matches exactly one TODO.md line, docs exist, text is ASCII); nothing is
    written when any entry fails. Supports -WhatIf. Per entry, in this order:
      decisionsDoc + decisionsText : append a dated bullet to the doc's "## Decisions" section
                                     (the section is created at the end when missing)
      action = rewrite             : replace the TODO.md line starting with prefix by newLine
      action = add                 : insert newLine at the end of the TODO.md section named in 'section'
      action = close               : scripts/Close-TodoItem.ps1 -Prefix -Title -Evidence
      inboxPrefix                  : delete the INBOX.md line starting with it
    Each file keeps its own line endings and is written as UTF-8 without BOM.

.PARAMETER DecisionsFile
    JSON file: [{ "id": 12, "action": "close|rewrite|add|none", "prefix": "- [OPEN] Title start",
    "title": "CLOSED.md heading", "evidence": "commit, test or reason", "newLine": "- [READY] ...",
    "decisionsDoc": "plans/plan_x.md", "decisionsText": "Q: ... Chose ... because ... Check: ...",
    "inboxPrefix": "- 2026-12-16 11:45 ..." }]

.PARAMETER Date
    Date for the Decisions bullet; defaults to today.

.EXAMPLE
    pwsh -NoProfile -File scripts/Apply-TodoReviewDecisions.ps1 -DecisionsFile "$env:TEMP\decisions.json" -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)][string]$DecisionsFile,
    [string]$Date = (Get-Date -Format 'yyyy-MM-dd')
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$docs = Join-Path $repo 'docs\current'
$enc = New-Object System.Text.UTF8Encoding($false)
$decisions = @(Get-Content -Raw -LiteralPath $DecisionsFile | ConvertFrom-Json)

function Get-Nl([string]$Text) { if ($Text.Contains("`r`n")) { "`r`n" } else { "`n" } }
function Get-Prop($Obj, [string]$Name) { if ($Obj.PSObject.Properties.Name -contains $Name) { $Obj.$Name } else { $null } }
function Assert-Ascii([string]$Text, [string]$What) {
    if ($Text -and $Text -match '[^\x00-\x7F]') { throw "$What contains non-ASCII characters (CLAUDE.md: ASCII only): $Text" }
}
function Find-Lines([string]$Path, [string]$Prefix) {
    @([IO.File]::ReadAllText($Path) -split "`r?`n" | Where-Object { $_.StartsWith($Prefix) })
}

$todoPath = Join-Path $docs 'TODO.md'
$inboxPath = Join-Path $docs 'INBOX.md'

# Pass 1: validate everything, write nothing.
foreach ($d in $decisions) {
    $id = Get-Prop $d 'id'
    $action = Get-Prop $d 'action'
    $prefix = Get-Prop $d 'prefix'
    if ($action -in 'close', 'rewrite') {
        if (-not $prefix) { throw "Item ${id}: action '$action' needs prefix" }
        $hits = Find-Lines $todoPath $prefix
        if ($hits.Count -ne 1) { throw "Item ${id}: prefix matched $($hits.Count) TODO.md lines (need exactly 1): $prefix" }
    }
    if ($action -eq 'add') {
        $nl = Get-Prop $d 'newLine'
        if (-not $nl -or $nl -notmatch '^- \[(OPEN|READY|IN-PROGRESS|BLOCKED|PARKED)\] ') { throw "Item ${id}: add needs newLine starting with a status tag" }
        Assert-Ascii $nl "Item $id newLine"
        $sec = Get-Prop $d 'section'
        if (-not $sec -or [IO.File]::ReadAllText($todoPath) -notmatch "(?m)^## $([regex]::Escape($sec))\s*$") { throw "Item ${id}: add needs section naming a TODO.md '## ' heading (e.g. 'P2 Next')" }
    }
    if ($action -eq 'close') {
        if (-not (Get-Prop $d 'title') -or -not (Get-Prop $d 'evidence')) { throw "Item ${id}: close needs title and evidence" }
        Assert-Ascii (Get-Prop $d 'title') "Item $id title"; Assert-Ascii (Get-Prop $d 'evidence') "Item $id evidence"
    }
    if ($action -eq 'rewrite') {
        $nl = Get-Prop $d 'newLine'
        if (-not $nl -or $nl -notmatch '^- \[(OPEN|READY|IN-PROGRESS|BLOCKED|PARKED)\] ') { throw "Item ${id}: rewrite needs newLine starting with a status tag" }
        Assert-Ascii $nl "Item $id newLine"
    }
    $doc = Get-Prop $d 'decisionsDoc'
    if ($doc) {
        if (-not (Test-Path -LiteralPath (Join-Path $docs ($doc -replace '/', '\')))) { throw "Item ${id}: decisionsDoc not found: $doc" }
        if (-not (Get-Prop $d 'decisionsText')) { throw "Item ${id}: decisionsDoc needs decisionsText" }
        Assert-Ascii (Get-Prop $d 'decisionsText') "Item $id decisionsText"
    }
    $inbox = Get-Prop $d 'inboxPrefix'
    if ($inbox -and (Find-Lines $inboxPath $inbox).Count -ne 1) { throw "Item ${id}: inboxPrefix did not match exactly one INBOX.md line: $inbox" }
}

# Pass 2: apply.
foreach ($d in $decisions) {
    $id = Get-Prop $d 'id'
    $doc = Get-Prop $d 'decisionsDoc'
    if ($doc) {
        $path = Join-Path $docs ($doc -replace '/', '\')
        if ($PSCmdlet.ShouldProcess($path, "Append Decisions bullet (item $id)")) {
            $text = [IO.File]::ReadAllText($path); $nl = Get-Nl $text
            $bullet = "- $Date (todo review): $(Get-Prop $d 'decisionsText')"
            $m = [regex]::Match($text, '(?m)^## Decisions[^\r\n]*\r?\n')
            if ($m.Success) {
                $next = [regex]::Match($text.Substring($m.Index + $m.Length), '(?m)^## ')
                $end = if ($next.Success) { $m.Index + $m.Length + $next.Index } else { $text.Length }
                $before = $text.Substring(0, $end).TrimEnd("`r", "`n")
                $text = $before + $nl + $bullet + $nl + $(if ($next.Success) { $nl + $text.Substring($end) } else { '' })
            }
            else {
                $text = $text.TrimEnd("`r", "`n") + $nl + $nl + '## Decisions' + $nl + $nl + $bullet + $nl
            }
            [IO.File]::WriteAllText($path, $text, $enc)
        }
    }
    $action = Get-Prop $d 'action'
    if ($action -eq 'rewrite') {
        if ($PSCmdlet.ShouldProcess($todoPath, "Rewrite line (item $id)")) {
            $text = [IO.File]::ReadAllText($todoPath); $nl = Get-Nl $text
            $out = ($text -split "`r?`n") | ForEach-Object { if ($_.StartsWith((Get-Prop $d 'prefix'))) { Get-Prop $d 'newLine' } else { $_ } }
            [IO.File]::WriteAllText($todoPath, ($out -join $nl), $enc)
        }
    }
    elseif ($action -eq 'add') {
        if ($PSCmdlet.ShouldProcess($todoPath, "Add line (item $id)")) {
            $text = [IO.File]::ReadAllText($todoPath); $nl = Get-Nl $text
            $lines = [System.Collections.Generic.List[string]]($text -split "`r?`n")
            $start = $lines.FindIndex({ param($l) $l -match "^## $([regex]::Escape((Get-Prop $d 'section')))\s*$" })
            $end = $start + 1
            while ($end -lt $lines.Count -and $lines[$end] -notmatch '^## ') { $end++ }
            $last = $end - 1
            while ($last -gt $start -and [string]::IsNullOrWhiteSpace($lines[$last])) { $last-- }
            $lines.Insert($last + 1, (Get-Prop $d 'newLine'))
            [IO.File]::WriteAllText($todoPath, ($lines -join $nl), $enc)
        }
    }
    elseif ($action -eq 'close') {
        if ($PSCmdlet.ShouldProcess($todoPath, "Close item $id")) {
            & (Join-Path $PSScriptRoot 'Close-TodoItem.ps1') -Prefix (Get-Prop $d 'prefix') -Title (Get-Prop $d 'title') -Evidence (Get-Prop $d 'evidence')
        }
    }
    $inbox = Get-Prop $d 'inboxPrefix'
    if ($inbox -and $PSCmdlet.ShouldProcess($inboxPath, "Delete INBOX line (item $id)")) {
        $text = [IO.File]::ReadAllText($inboxPath); $nl = Get-Nl $text
        $kept = ($text -split "`r?`n") | Where-Object { -not $_.StartsWith($inbox) }
        [IO.File]::WriteAllText($inboxPath, ($kept -join $nl), $enc)
    }
}
"Applied $($decisions.Count) decision(s)."
