<#
.SYNOPSIS
    Emits one JSON record per docs/current/TODO.md entry with the mechanical staleness and groundedness
    signals the todo-review skill's assessors start from.

.DESCRIPTION
    Parses every "- [TAG] ..." line of TODO.md. Per entry: line number, section, tag, title, date, age,
    effort tag, linked docs (exists? lives in a closed/ folder? its Status line), backticked paths (exist?
    last commit date), backticked identifiers (still found in tracked .cs files?), and for PARKED entries
    the unpark signals (a linked plan or doc already closed or implemented). Scope is "review" for OPEN,
    READY and BLOCKED, "parked-check" for PARKED (only the signals are examined) and "skip" for
    IN-PROGRESS. The signals are hints for the assessor, never verdicts.

.PARAMETER OutFile
    Write the JSON here instead of stdout (use the scratch root, never the repo).

.PARAMETER MaxIdentifiers
    Cap on identifiers checked per entry (default 6).

.EXAMPLE
    pwsh -NoProfile -File scripts/Get-TodoReviewInput.ps1 -OutFile "$env:TEMP\todo_review_input.json"
#>
param(
    [string]$OutFile,
    [int]$MaxIdentifiers = 6
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$docs = Join-Path $repo 'docs\current'
$lines = [IO.File]::ReadAllText((Join-Path $docs 'TODO.md')) -split "`r?`n"
$today = (Get-Date).Date

# Tracked .cs file contents are searched with git grep (fast, ignores bin/obj).
function Test-IdentifierExists([string]$Name) {
    Push-Location $repo
    try {
        # Methods are often written without the Async suffix in TODO lines; try both.
        foreach ($n in @($Name, "${Name}Async")) {
            & git grep -q -w -F -e $n -- '*.cs' 2>$null
            if ($LASTEXITCODE -eq 0) { return $true }
        }
        return $false
    }
    finally { Pop-Location }
}

function Get-LastCommitDate([string]$RelPath) {
    Push-Location $repo
    try { $d = & git log -1 --format=%cs -- $RelPath 2>$null; return ($d | Select-Object -First 1) }
    finally { Pop-Location }
}

$section = ''
$items = New-Object System.Collections.Generic.List[object]
for ($i = 0; $i -lt $lines.Count; $i++) {
    $line = $lines[$i]
    if ($line -match '^## (.+)$') { $section = $Matches[1]; continue }
    if ($line -notmatch '^- \[(OPEN|READY|IN-PROGRESS|BLOCKED|PARKED)\] (.+)$') { continue }
    $tag = $Matches[1]; $rest = $Matches[2]

    $title = ($rest -split ' - ', 2)[0]
    $date = $null
    if ($title -match '\((\d{4}-\d{2}-\d{2})\)') { $date = $Matches[1] }
    $title = ($title -replace '\s*\(\d{4}-\d{2}-\d{2}\)\s*$', '').Trim()
    $age = if ($date) { [int]($today - [datetime]::ParseExact($date, 'yyyy-MM-dd', $null)).TotalDays } else { $null }
    $effort = if ($rest -match 'effort (S|M|L|DS)\b') { $Matches[1] } else { $null }

    # Linked docs (relative to docs/current)
    $links = @()
    foreach ($m in [regex]::Matches($rest, '\]\(([^)#\s]+?)(#[^)]*)?\)')) {
        $rel = $m.Groups[1].Value
        if ($rel -match '^https?:') { continue }
        $full = Join-Path $docs ($rel -replace '/', '\')
        $exists = Test-Path -LiteralPath $full
        $status = $null; $statusWord = $null
        if ($exists) {
            $head = Get-Content -LiteralPath $full -TotalCount 25 -ErrorAction SilentlyContinue
            $sl = $head | Where-Object { $_ -match '^(\*\*)?Status:(\*\*)?' } | Select-Object -First 1
            if ($sl) { $status = $sl.Trim() }
            # The leading status word only: "Steps 1-6 done" inside the sentence must not count.
            $statusWord = if ($status -cmatch '^(?:\*\*)?Status:(?:\*\*)?\s*([A-Z][A-Z -]*[A-Z])\b') { $Matches[1] } else { $null }
        }
        $links += [pscustomobject]@{
            path = $rel; exists = $exists
            inClosedFolder = ($rel -match '(^|/)closed/')
            status = $status
            statusWord = $statusWord
        }
    }

    # Backticked tokens: paths vs identifiers
    $paths = @(); $idents = @()
    foreach ($m in [regex]::Matches($rest, '`([^`]+)`')) {
        $tok = $m.Groups[1].Value.Trim()
        if ($tok -match '^[\w./\\-]+\.(cs|md|ps1|json|csproj|props|slnx?)$' -or $tok -match '^(scripts|docs|\.claude)[/\\]') {
            $rel = $tok -replace '\\', '/'
            $abs = Join-Path $repo ($rel -replace '/', '\')
            $ex = Test-Path -LiteralPath $abs
            $paths += [pscustomobject]@{ path = $rel; exists = $ex; lastCommit = if ($ex) { Get-LastCommitDate $rel } else { $null } }
        }
        elseif ($tok -match '^[A-Za-z_][A-Za-z0-9_]{5,}(\.[A-Za-z_][A-Za-z0-9_]*)*$' -and $idents.Count -lt $MaxIdentifiers) {
            # Qualified names: check the last segment (a member or type name).
            $name = ($tok -split '\.')[-1]
            if ($idents.name -notcontains $name) {
                $idents += [pscustomobject]@{ token = $tok; name = $name; foundInCs = (Test-IdentifierExists $name) }
            }
        }
    }

    $signals = @()
    if ($links | Where-Object { -not $_.exists }) { $signals += 'DeadLink' }
    if ($paths | Where-Object { -not $_.exists }) { $signals += 'MissingPath' }
    if ($idents | Where-Object { -not $_.foundInCs }) { $signals += 'IdentifierNotFound' }
    if ($tag -ne 'IN-PROGRESS' -and ($links | Where-Object { $_.inClosedFolder -and $_.path -match '^plans/' }) -and $tag -ne 'PARKED') { $signals += 'LinksClosedPlan' }
    if ($links | Where-Object { $_.statusWord -in 'CLOSED', 'IMPLEMENTED', 'DONE', 'SUPERSEDED' }) { $signals += 'LinkedDocClosedOrDone' }
    if ($null -ne $age -and $age -gt 30) { $signals += 'OlderThan30Days' }
    if (-not $effort -and $tag -in 'OPEN', 'READY') { $signals += 'NoEffort' }

    $scope = switch ($tag) { 'IN-PROGRESS' { 'skip' } 'PARKED' { 'parked-check' } default { 'review' } }
    $items.Add([pscustomobject]@{
        line = $i + 1; section = $section; tag = $tag; scope = $scope
        title = $title; date = $date; ageDays = $age; effort = $effort
        links = $links; paths = $paths; identifiers = $idents; signals = $signals
        text = $rest
    })
}

$json = [pscustomobject]@{
    generated = (Get-Date -Format 'yyyy-MM-dd HH:mm')
    head = (& git -C $repo rev-parse --short HEAD)
    counts = [pscustomobject]@{
        total = $items.Count
        review = @($items | Where-Object scope -eq 'review').Count
        parkedCheck = @($items | Where-Object scope -eq 'parked-check').Count
        skip = @($items | Where-Object scope -eq 'skip').Count
        withSignals = @($items | Where-Object { $_.signals.Count -gt 0 }).Count
    }
    items = $items
} | ConvertTo-Json -Depth 6

if ($OutFile) { [IO.File]::WriteAllText($OutFile, $json, (New-Object System.Text.UTF8Encoding($false))); "Wrote $OutFile" }
else { $json }
