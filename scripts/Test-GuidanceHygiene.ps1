<#
.SYNOPSIS
  Mechanical hygiene checks for CLAUDE.md, the memory directory and docs/current/TODO.md.

.DESCRIPTION
  Read-only. Prints findings grouped by file and exits 0 always (it is a report, not a gate).
  Used by the tidy-guidance skill; judgement calls (is an item done? is a memory stale?) stay
  with the audit subagents - this script only finds what a parser can prove.

  Checks:
    SIZE         byte/line counts for CLAUDE.md, TODO.md, CLOSED.md, MEMORY.md, MEMORY_CLOSED.md
    SIZE-OVER    CLAUDE.md larger than its 15 KB budget
    CLAUDE       backticked repo paths in CLAUDE.md that do not exist
    MEM-INDEX    index links (MEMORY.md / MEMORY_CLOSED.md) pointing at a missing file
    MEM-ORPHAN   memory files in neither index
    MEM-WIKILINK [[wikilinks]] whose target is neither a memory file nor a doc
    MEM-FRONT    missing/misplaced frontmatter, missing name/description/type, description > 300 chars
    MEM-DUP      memory files that also exist under docs/current (any depth)
    TODO-LINK    relative markdown links in TODO.md whose target does not exist
    TODO-FORMAT  TODO.md entries longer than 12 lines (candidates to shrink to a link)
    TRAILER      git commit trailers `Plan:`/`Closes:` naming no doc under docs; open docs with a `Closes:` commit
    LINK-FORM    reference-style (`[x]: path`) or angle-bracket (`](<path>)`) markdown links in docs/current
                 (not closed/), CLAUDE.md and the memory directory; `DocTrailerEngine.RewriteLinks` (doc close)
                 does not rewrite these forms, so a moved doc would leave them dead. Code spans and fences are skipped.
    TEST-FULL    a line in CLAUDE.md, .claude/agents, .claude/skills or docs/current/references naming a full
                 test run (`suite: "full"`, `-Suite full`) without the `<!-- full-run-ok -->` marker. Fences are skipped.

.PARAMETER MemoryDir
  Defaults to the Claude project memory directory derived from the repo root. The default resolves via the
  main checkout (git --git-common-dir), so running from a git worktree finds the same memory dir. All other
  checks use -RepoRoot (the worktree's own files).
#>
[CmdletBinding()]
param(
    [string]$RepoRoot,
    [string]$MemoryDir
)

if (-not $RepoRoot) { $RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path }

$ErrorActionPreference = 'Stop'

if (-not $MemoryDir) {
    # Claude keys the memory dir by the main checkout, not by a git worktree; --git-common-dir points at <main>\.git.
    $mainRoot = $RepoRoot
    $common = & git -C $RepoRoot rev-parse --path-format=absolute --git-common-dir 2>$null
    if ($LASTEXITCODE -eq 0 -and $common) { $mainRoot = Split-Path -Parent ($common | Select-Object -First 1).Trim() }
    $slug = $mainRoot -replace '[^A-Za-z0-9]', '-'
    $projects = Join-Path $env:USERPROFILE '.claude\projects'
    $hit = Get-ChildItem $projects -Directory | Where-Object { $_.Name -ieq $slug } | Select-Object -First 1
    if (-not $hit) { throw "No memory dir found for slug '$slug' under $projects; pass -MemoryDir." }
    $MemoryDir = Join-Path $hit.FullName 'memory'
}

$findings = New-Object System.Collections.Generic.List[string]
function Add-Finding([string]$Code, [string]$Msg) { $script:findings.Add(("{0,-12} {1}" -f $Code, $Msg)) }

# ---- SIZE
Write-Host '== SIZE'
foreach ($f in @(
        (Join-Path $RepoRoot 'CLAUDE.md'),
        (Join-Path $RepoRoot 'docs\current\TODO.md'),
        (Join-Path $RepoRoot 'docs\current\CLOSED.md'),
        (Join-Path $MemoryDir 'MEMORY.md'),
        (Join-Path $MemoryDir 'MEMORY_CLOSED.md'))) {
    if (Test-Path $f) {
        $i = Get-Item $f
        Write-Host ('{0,-20} {1,7} lines {2,8} bytes' -f $i.Name, (Get-Content $f).Count, $i.Length)
    }
    else { Add-Finding 'SIZE' "missing: $f" }
}
# CLAUDE.md "What belongs in this file" sets a 15 KB budget and names this script as its check.
$claudeBudget = 15KB
$claudeFile = Join-Path $RepoRoot 'CLAUDE.md'
if ((Test-Path $claudeFile) -and (Get-Item $claudeFile).Length -gt $claudeBudget) {
    Add-Finding 'SIZE-OVER' ("CLAUDE.md is {0} bytes, over the {1}-byte budget" -f (Get-Item $claudeFile).Length, $claudeBudget)
}
$memFiles = Get-ChildItem $MemoryDir -Filter *.md -File | Where-Object { $_.Name -notin 'MEMORY.md', 'MEMORY_CLOSED.md' }
Write-Host "memory files: $($memFiles.Count) ($([math]::Round(($memFiles | Measure-Object Length -Sum).Sum / 1KB)) KB)"

# ---- CLAUDE.md path references
$claude = Get-Content (Join-Path $RepoRoot 'CLAUDE.md') -Raw
$seen = @{}
foreach ($m in [regex]::Matches($claude, '`([A-Za-z0-9_.\-/\\]+\.(?:md|ps1|json|slnx|csproj|cs))`')) {
    $p = $m.Groups[1].Value
    if ($seen[$p] -or $p -match '\.local\.|\.\.\.') { continue }; $seen[$p] = $true
    if ($p -match '^(docs|scripts|\.claude|src)/' -or $p -match '^[A-Za-z_.]+\.(slnx)$') {
        if (-not (Test-Path (Join-Path $RepoRoot $p))) { Add-Finding 'CLAUDE' "referenced path not found: $p" }
    }
}

# ---- Memory indexes
$memNames = @{}
$memFiles | ForEach-Object { $memNames[$_.BaseName] = $_ }
$indexed = @{}
foreach ($idx in 'MEMORY.md', 'MEMORY_CLOSED.md') {
    $text = Get-Content (Join-Path $MemoryDir $idx) -Raw
    foreach ($m in [regex]::Matches($text, '\]\(([^)\s]+\.md)\)')) {
        $target = $m.Groups[1].Value
        if ($target -match '^(https?:|/|\.\.)') { continue }
        $name = [IO.Path]::GetFileNameWithoutExtension($target)
        if ($name -in 'MEMORY', 'MEMORY_CLOSED') { continue }
        $indexed[$name] = $true
        if (-not $memNames.ContainsKey($name)) { Add-Finding 'MEM-INDEX' "$idx links missing file: $target" }
    }
}

# ---- Wikilinks, frontmatter
$docNames = @{}
Get-ChildItem (Join-Path $RepoRoot 'docs') -Recurse -Filter *.md -File -ErrorAction SilentlyContinue |
    ForEach-Object { $docNames[$_.BaseName] = $true }
$linked = @{}
foreach ($f in $memFiles) {
    $lines = Get-Content $f.FullName
    $raw = $lines -join "`n"

    foreach ($m in [regex]::Matches($raw, '\[\[([^\]\|#]+)')) {
        $t = $m.Groups[1].Value.Trim()
        if ($t -ne $f.BaseName) { $linked[$t] = $true }
        if ($t -in 'name', 'wikilink') { continue }
        if (-not $memNames.ContainsKey($t) -and -not $docNames.ContainsKey($t)) {
            Add-Finding 'MEM-WIKILINK' "$($f.Name): broken [[${t}]]"
        }
    }

    if ($lines.Count -eq 0 -or $lines[0].Trim() -ne '---') {
        Add-Finding 'MEM-FRONT' "$($f.Name): frontmatter not at line 1"
        continue
    }
    $fmEnd = [array]::IndexOf(($lines | ForEach-Object { $_.Trim() }), '---', 1)
    if ($fmEnd -lt 0) { Add-Finding 'MEM-FRONT' "$($f.Name): frontmatter never closed"; continue }
    $fm = ($lines[1..($fmEnd - 1)]) -join "`n"
    if ($fm -notmatch '(?m)^name:\s*\S') { Add-Finding 'MEM-FRONT' "$($f.Name): no name" }
    if ($fm -notmatch '(?m)^description:\s*\S') { Add-Finding 'MEM-FRONT' "$($f.Name): no description" }
    elseif ([regex]::Match($fm, '(?m)^description:\s*(.+)$').Groups[1].Value.Length -gt 300) {
        Add-Finding 'MEM-FRONT' "$($f.Name): description > 300 chars"
    }
    if ($fm -notmatch '(?m)^\s*type:\s*(user|feedback|project|reference)\b') { Add-Finding 'MEM-FRONT' "$($f.Name): no/invalid metadata.type" }
}

foreach ($f in $memFiles) {
    if (-not $indexed[$f.BaseName]) {
        $how = if ($linked[$f.BaseName]) { 'wikilink only' } else { 'no inbound reference' }
        Add-Finding 'MEM-ORPHAN' "$($f.Name): not in MEMORY.md / MEMORY_CLOSED.md ($how)"
    }
}

# ---- Duplicates under docs/current
$docsCurrent = Join-Path $RepoRoot 'docs\current'
$docFiles = Get-ChildItem $docsCurrent -Recurse -Filter *.md -File | Where-Object { $_.FullName -notmatch '\\(Worktree|upstream|obsolete)\\' }
$docByName = @{}
$docFiles | ForEach-Object { $k = $_.Name -replace '^(project_|reference_|feedback_)', ''; $docByName[$k] = $_ }
foreach ($f in $memFiles) {
    $k = $f.Name -replace '^(project_|reference_|feedback_)', ''
    if ($docByName.ContainsKey($k)) {
        $d = $docByName[$k]
        Add-Finding 'MEM-DUP' ("{0}: also {1} ({2} vs {3} bytes)" -f $f.Name, $d.FullName.Substring($RepoRoot.Length + 1), $f.Length, $d.Length)
    }
}

# ---- TODO.md
$todoPath = Join-Path $docsCurrent 'TODO.md'
$todo = Get-Content $todoPath
foreach ($m in [regex]::Matches(($todo -join "`n"), '\]\(([^)\s#]+?)(?:#[^)]*)?\)')) {
    $t = $m.Groups[1].Value
    if ($t -match '^(https?:|mailto:)') { continue }
    $abs = if ([IO.Path]::IsPathRooted($t)) { $t } else { Join-Path $docsCurrent $t }
    if (-not (Test-Path $abs)) { Add-Finding 'TODO-LINK' "dead link: $t" }
}
$start = $null
for ($i = 0; $i -lt $todo.Count; $i++) {
    if ($todo[$i] -match '^(#{2,3}\s|- \*\*|- \[)') {
        if ($null -ne $start -and ($i - $start) -gt 12) { Add-Finding 'TODO-FORMAT' ("lines {0}-{1} ({2} lines): '{3}'" -f ($start + 1), $i, ($i - $start), $todo[$start].Trim().Substring(0, [math]::Min(60, $todo[$start].Trim().Length))) }
        $start = $i
    }
}

# ---- Link forms that DocTrailerEngine.RewriteLinks does not rewrite on doc close.
# Fenced blocks and inline code spans are stripped first (TODO.md quotes both forms in backticks).
$linkFormFiles = @($docFiles | Where-Object { $_.FullName -notmatch '\\closed\\' }) +
    @(Get-Item (Join-Path $RepoRoot 'CLAUDE.md')) +
    @(Get-ChildItem $MemoryDir -Filter *.md -File)
foreach ($f in $linkFormFiles) {
    $inFence = $false
    $n = 0
    foreach ($line in (Get-Content $f.FullName)) {
        $n++
        if ($line -match '^\s*(```|~~~)') { $inFence = -not $inFence; continue }
        if ($inFence) { continue }
        $plain = $line -replace '`[^`]*`', ''
        $rel = if ($f.FullName.StartsWith($RepoRoot)) { $f.FullName.Substring($RepoRoot.Length + 1) } else { "memory\$($f.Name)" }
        if ($plain -match '^\s{0,3}\[[^\]]+\]:\s*\S') { Add-Finding 'LINK-FORM' "${rel}:${n}: reference-style link definition" }
        if ($plain -match '\]\(<[^>]*>') { Add-Finding 'LINK-FORM' "${rel}:${n}: angle-bracket link target" }
    }
}

# ---- Full-suite mentions in guidance: a line naming a full test run must carry the exempt marker.
# Policy: docs/current/references/reference_autonomous_run_conventions.md, "Which tests to run".
# Fenced blocks are skipped, as in LINK-FORM; the exemption is per line.
$testFullRegex = 'suite:\s*\\?"?full|-Suite\s+full'
$testFullExempt = '<!-- full-run-ok -->'
$testFullFiles = @(
    Get-Item (Join-Path $RepoRoot 'CLAUDE.md')
    Get-ChildItem (Join-Path $RepoRoot '.claude\agents') -Recurse -Filter *.md -File -ErrorAction SilentlyContinue
    Get-ChildItem (Join-Path $RepoRoot '.claude\skills') -Recurse -Filter *.md -File -ErrorAction SilentlyContinue
    Get-ChildItem (Join-Path $RepoRoot 'docs\current\references') -Filter *.md -File -ErrorAction SilentlyContinue
)
foreach ($f in $testFullFiles) {
    $inFence = $false
    $n = 0
    foreach ($line in (Get-Content $f.FullName)) {
        $n++
        if ($line -match '^\s*(```|~~~)') { $inFence = -not $inFence; continue }
        if ($inFence) { continue }
        if ($line -match $testFullRegex -and -not $line.Contains($testFullExempt)) {
            $rel = $f.FullName.Substring($RepoRoot.Length + 1)
            Add-Finding 'TEST-FULL' "${rel}:${n}: names a full test run without the full-run-ok marker; policy: reference_autonomous_run_conventions.md, Which tests to run"
        }
    }
}

# ---- Commit trailers (Plan:/Closes:) vs docs; convention: docs/current/templates/README.md rule 11.
# A doc ID is a filename without extension. Only `Closes:` counts as done; `Plan:` alone is in progress
# and is never reported. Report-only: any git failure is swallowed (this script always exits 0).
try {
    $raw = & git -C $RepoRoot log '--format=%H%x1f%B%x1e' 2>$null
    if ($LASTEXITCODE -eq 0 -and $raw) {
        $closedBy = @{}   # doc id -> first short hash of a Closes: commit
        $unknown = @{}    # "Kind: id" -> short hash
        foreach ($rec in (($raw -join "`n") -split [char]0x1e)) {
            $parts = $rec -split [char]0x1f, 2
            if ($parts.Count -lt 2) { continue }
            $sha = $parts[0].Trim()
            if ($sha.Length -lt 7) { continue }
            $sha = $sha.Substring(0, 8)
            foreach ($line in ($parts[1] -split "`r?`n")) {
                $tm = [regex]::Match($line, '^(Plan|Closes):\s*([A-Za-z0-9_.\-]+(?:\s*,\s*[A-Za-z0-9_.\-]+)*)\s*$')
                if (-not $tm.Success) { continue }
                foreach ($id in ($tm.Groups[2].Value -split '\s*,\s*')) {
                    if (-not $docNames.ContainsKey($id)) { $unknown["$($tm.Groups[1].Value): $id"] = $sha }
                    elseif ($tm.Groups[1].Value -eq 'Closes' -and -not $closedBy.ContainsKey($id)) { $closedBy[$id] = $sha }
                }
            }
        }
        foreach ($k in $unknown.Keys) { Add-Finding 'TRAILER' "trailer '$k' (commit $($unknown[$k])) matches no doc under docs/" }
        foreach ($d in $docFiles) {
            if ($d.FullName -match '\\closed\\' -or -not $closedBy.ContainsKey($d.BaseName)) { continue }
            $status = (Select-String -Path $d.FullName -Pattern '^\*\*Status:?\*\*:?\s*(.*)$' -List | ForEach-Object { $_.Matches[0].Groups[1].Value }) | Select-Object -First 1
            if (-not $status) { $status = '(no Status line)' }
            Add-Finding 'TRAILER' ("closure candidate: {0} has Closes: commit {1} but is not in closed/; Status: '{2}' - confirm, then move" -f $d.FullName.Substring($RepoRoot.Length + 1), $closedBy[$d.BaseName], $status.Substring(0, [math]::Min(60, $status.Length)))
        }
    }
}
catch { Write-Host "TRAILER check skipped: $($_.Exception.Message)" }

Write-Host ''
$unique = $findings | Sort-Object -Unique
Write-Host "== FINDINGS ($(@($unique).Count))"
$unique | ForEach-Object { Write-Host $_ }
exit 0
