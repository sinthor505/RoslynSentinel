<#
.SYNOPSIS
  Collects TODO markers from tracked code files into docs/generated/todo_markers.md.

.DESCRIPTION
  Scans git-tracked *.cs, *.ps1, *.psm1, *.csproj, *.props and *.targets files for comment markers
  (a TODO word after a double slash, a hash sign or an HTML comment opener) and writes a Markdown list grouped by file. In C# and PowerShell files
  a match inside a string literal is skipped. Only tracked files are
  scanned, so PlanStepRunner */Worktree/ clones, bin/obj and ModelTestingResults are excluded.
  The inline markers stay the source of truth (CLAUDE.md, Deferred issues); this list is a regenerated
  view and is never edited by hand.

.PARAMETER OutFile
  Output path. Default: docs/generated/todo_markers.md under the repo root.

.PARAMETER PassThru
  Also return the markers as objects (Id, File, Line, Text; with -Format Grouped or Json also Project,
  Tag, Cluster, Hint, Signals).

.PARAMETER Format
  Markdown (default): write the Markdown file only. Grouped: also print the markers grouped by project
  and cluster, each with mechanical signals and a hint. Json: also print the enriched markers as JSON.
  The Markdown file always lists every marker; -PathFilter only narrows the printed view and -PassThru.

.PARAMETER PathFilter
  Keep only markers whose file path contains this text (for example Engines.Basic). Ids (T<n>) stay
  the ones of the full list.

.PARAMETER MaxText
  Grouped view: cut each marker's text to this many characters (default 200).

.NOTES
  Signals are hints, never verdicts: DocOpen/DocClosed/DocMissing (a plan, proposal, finding, issue or
  idea named in the text), RefMissing/LineOutOfRange (a named .cs file or line), IdentMissing (a
  PascalCase name no tracked .cs file contains), Dirty (file has uncommitted edits), InInbox/InTodo
  (INBOX.md or TODO.md names the marker's file). Hint: DEFERRED (dirty file), CHECK-STALE (a linked doc
  is closed, or a named file or every named identifier is gone), PLANNED (a linked doc is open),
  TRACKED (named in INBOX.md or TODO.md), DECISION (the wording asks for a choice). Cluster: markers that
  share a linked doc, or a tag plus a referenced file, are judged once.

.EXAMPLE
  pwsh -NoProfile -File scripts/Get-TodoMarkers.ps1
  pwsh -NoProfile -File scripts/Get-TodoMarkers.ps1 -Format Grouped -PathFilter Engines.Basic
#>
[CmdletBinding()]
param(
    [string]$OutFile,
    [switch]$PassThru,
    [ValidateSet('Markdown', 'Grouped', 'Json')][string]$Format = 'Markdown',
    [string]$PathFilter,
    [int]$MaxText = 200
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
if (-not $OutFile) { $OutFile = Join-Path $repoRoot 'docs/generated/todo_markers.md' }

$extensions = @('*.cs', '*.ps1', '*.psm1', '*.csproj', '*.props', '*.targets')
$files = & git -C $repoRoot ls-files -- @extensions
if ($LASTEXITCODE -ne 0) { throw "git ls-files failed in $repoRoot (exit $LASTEXITCODE)." }

# A marker is TODO directly after a comment opener; "TODO.md" and identifiers like "TodoItem" do not match.
$pattern = '(//|#|<!--)\s*TODO\b(?!\.md)'


# In C# and PowerShell only text the language treats as a comment counts: the same characters inside a
# string literal (code-generator templates, test fixtures) are not markers. Both parsers ship with pwsh.
Add-Type -Path (Join-Path $PSHOME 'Microsoft.CodeAnalysis.dll'), (Join-Path $PSHOME 'Microsoft.CodeAnalysis.CSharp.dll')

# Returns a test for "is this character offset inside a comment", or $null for file types with no parser.
function Get-CommentTest([string]$Path, [string]$Text) {
    switch ([System.IO.Path]::GetExtension($Path)) {
        '.cs' {
            $root = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($Text).GetRoot()
            return {
                param($offset)
                $kind = [Microsoft.CodeAnalysis.CSharp.CSharpExtensions]::Kind($root.FindTrivia($offset, $true))
                # DisabledText is an inactive #if branch: its comments are still source, so they count.
                "$kind" -match 'Comment|DisabledText'
            }.GetNewClosure()
        }
        { $_ -in '.ps1', '.psm1' } {
            $tokens = $null; $errors = $null
            [void][System.Management.Automation.Language.Parser]::ParseInput($Text, [ref]$tokens, [ref]$errors)
            $comments = @($tokens | Where-Object Kind -eq 'Comment' | ForEach-Object Extent)
            return {
                param($offset)
                foreach ($c in $comments) { if ($offset -ge $c.StartOffset -and $offset -lt $c.EndOffset) { return $true } }
                $false
            }.GetNewClosure()
        }
        default { return $null }
    }
}

$skipped = 0
$markers = foreach ($relative in $files) {
    $path = Join-Path $repoRoot $relative
    if (-not (Test-Path -LiteralPath $path)) { continue }   # deleted in the working tree
    $hits = @(Select-String -LiteralPath $path -Pattern $pattern -CaseSensitive -AllMatches)
    if (-not $hits) { continue }

    $text = [System.IO.File]::ReadAllText($path)
    $lineStarts = @(0) + @([regex]::Matches($text, '\r\n|\n|\r') | ForEach-Object { $_.Index + $_.Length })
    $isComment = Get-CommentTest $path $text

    foreach ($hit in $hits) {
        if ($isComment) {
            $inComment = $hit.Matches | Where-Object { & $isComment ($lineStarts[$hit.LineNumber - 1] + $_.Index) }
            if (-not $inComment) { $skipped++; continue }
        }
        [pscustomobject]@{
            File = $relative -replace '\\', '/'
            Line = $hit.LineNumber
            Text = $hit.Line.Trim()
        }
    }
}
$n = 0
$markers = @($markers | ForEach-Object { $n++; $_ | Add-Member -NotePropertyName Id -NotePropertyValue "T$n" -PassThru })

$sb =[System.Text.StringBuilder]::new()
[void]$sb.AppendLine('<!-- Generated by scripts/Get-TodoMarkers.ps1; DO NOT EDIT. Regenerate with: pwsh -NoProfile -File scripts/Get-TodoMarkers.ps1 -->')
[void]$sb.AppendLine()
[void]$sb.AppendLine('# Code TODO markers')
[void]$sb.AppendLine()
$fileCount = @($markers | Select-Object -ExpandProperty File -Unique).Count
[void]$sb.AppendLine("$($markers.Count) markers in $fileCount files. Links are relative to this file.")
foreach ($group in ($markers | Group-Object File | Sort-Object Name)) {
    [void]$sb.AppendLine()
    [void]$sb.AppendLine("## $($group.Name) ($($group.Count))")
    [void]$sb.AppendLine()
    foreach ($m in $group.Group) {
        # Backticks in the marker text would break the inline code span; swap them for quotes.
        $text = $m.Text -replace '`', "'"
        [void]$sb.AppendLine("- [$($m.Line)](../../$($m.File)#L$($m.Line)) ``$text``")
    }
}

$dir = Split-Path $OutFile -Parent
if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir | Out-Null }
# CRLF to match the repo's uniform line endings.
[System.IO.File]::WriteAllText($OutFile, ($sb.ToString() -replace "(?<!`r)`n", "`r`n"), [System.Text.UTF8Encoding]::new($false))
Write-Host "Wrote $($markers.Count) markers from $fileCount files to $OutFile ($skipped matches outside comments skipped)"

$view = if ($PathFilter) { @($markers | Where-Object { $_.File -like "*$PathFilter*" }) } else { $markers }

if ($Format -ne 'Markdown') {
    # ---- Signals, hint and cluster per marker (hints only; the implementer confirms against the code) ----
    $docsRoot = Join-Path $repoRoot 'docs/current'
    $docIndex = @{}
    Get-ChildItem -LiteralPath $docsRoot -Recurse -Filter *.md -File | ForEach-Object {
        if (-not $docIndex.ContainsKey($_.Name)) { $docIndex[$_.Name] = $_ }
    }
    $csByName = @{}
    foreach ($f in $files) {
        if ($f -like '*.cs') { $csByName[[System.IO.Path]::GetFileName($f)] = $f }
    }
    $mentionFiles = @{}
    foreach ($name in 'INBOX', 'TODO') {
        $p = Join-Path $docsRoot "$name.md"
        $mentionFiles[$name] = if (Test-Path -LiteralPath $p) { [System.IO.File]::ReadAllLines($p) } else { @() }
    }
    $dirty = [System.Collections.Generic.HashSet[string]]::new()
    foreach ($l in (& git -C $repoRoot status --porcelain)) {
        if ($l.Length -lt 4) { continue }
        $rel = $l.Substring(3)
        if ($rel -match ' -> (.+)$') { $rel = $Matches[1] }
        [void]$dirty.Add($rel.Trim('"'))
    }
    $identCache = @{}
    $lineCountCache = @{}
    $docCache = @{}

    function Get-DocInfo([string]$Name) {
        if ($docCache.ContainsKey($Name)) { return $docCache[$Name] }
        if (-not $docIndex.ContainsKey($Name)) {
            $info = [pscustomobject]@{ Name = $Name; Exists = $false; Closed = $false; Status = $null }
        }
        else {
            $f = $docIndex[$Name]
            $head = Get-Content -LiteralPath $f.FullName -TotalCount 25
            $sl = $head | Where-Object { $_ -match '^(\*\*)?Status:(\*\*)?' } | Select-Object -First 1
            $word = if ($sl -cmatch '^(?:\*\*)?Status:(?:\*\*)?\s*([A-Z][A-Z -]*[A-Z])\b') { $Matches[1] } else { $null }
            $info = [pscustomobject]@{ Name = $Name; Exists = $true; Closed = ($f.FullName -match '[\\/]closed[\\/]'); Status = $word }
        }
        $docCache[$Name] = $info
        $info
    }

    function Test-IdentExists([string]$Name) {
        if ($identCache.ContainsKey($Name)) { return $identCache[$Name] }
        $found = $false
        # Methods are often written without the Async suffix; try both.
        foreach ($c in @($Name, "${Name}Async")) {
            & git -C $repoRoot grep -q -w -F -e $c -- '*.cs' 2>$null
            if ($LASTEXITCODE -eq 0) { $found = $true; break }
        }
        $identCache[$Name] = $found
        $found
    }

    $closedWords = 'CLOSED', 'IMPLEMENTED', 'DONE', 'SUPERSEDED'
    $decisionWords = '(?i)\b(consider|if the eval needs|split|owner|decide|which)\b|\bD\d+\b|\bQ\d+\b'

    $enriched = foreach ($m in $view) {
        $own = [System.IO.Path]::GetFileName($m.File)
        $signals = [System.Collections.Generic.List[string]]::new()
        $text = $m.Text
        $hint = ''

        $docs = @()
        foreach ($d in [regex]::Matches($text, '\b((?:plan|proposal|finding|issue|idea)_[A-Za-z0-9_]+)(?:\.md)?')) {
            $name = "$($d.Groups[1].Value).md"
            if ($docs.Name -contains $name) { continue }
            $docs += Get-DocInfo $name
        }
        $docClosed = $false; $docOpen = $false
        foreach ($d in $docs) {
            if (-not $d.Exists) { $signals.Add("DocMissing:$($d.Name)") }
            elseif ($d.Closed -or $d.Status -in $closedWords) { $docClosed = $true; $signals.Add("DocClosed:$($d.Name)($(if ($d.Status) { $d.Status } else { 'closed folder' }))") }
            else { $docOpen = $true; $signals.Add("DocOpen:$($d.Name)") }
        }

        $codeRefs = @(); $refGone = $false
        foreach ($r in [regex]::Matches($text, '\b([A-Za-z][A-Za-z0-9_]*\.cs)\b(?::(\d+))?')) {
            $leaf = $r.Groups[1].Value
            if ($leaf -eq $own -or $codeRefs -contains $leaf) { continue }
            $codeRefs += $leaf
            # Short names (A.cs, B.cs) are test-fixture files in the marker text, not tracked files.
            if (-not $csByName.ContainsKey($leaf)) { if ($leaf.Length -ge 8) { $signals.Add("RefMissing:$leaf"); $refGone = $true }; continue }
            if ($r.Groups[2].Success) {
                $rel = $csByName[$leaf]
                if (-not $lineCountCache.ContainsKey($rel)) { $lineCountCache[$rel] = [System.IO.File]::ReadAllLines((Join-Path $repoRoot $rel)).Count }
                if ([int]$r.Groups[2].Value -gt $lineCountCache[$rel]) { $signals.Add("LineOutOfRange:${leaf}:$($r.Groups[2].Value)") }
            }
        }

        $scrub = $text -replace '[A-Za-z0-9_]+\.(cs|md)\b', '' -replace '\b(?:plan|proposal|finding|issue|idea)_[A-Za-z0-9_]+', ''
        $idents = @([regex]::Matches($scrub, '\b[A-Z][a-z0-9]+(?:[A-Z][A-Za-z0-9]*)+\b') | ForEach-Object Value |
                Where-Object { $_.Length -ge 8 } | Select-Object -Unique -First 4)
        $missing = @($idents | Where-Object { -not (Test-IdentExists $_) })
        if ($missing.Count) { $signals.Add("IdentMissing:$($missing -join ',')") }
        $allIdentsGone = ($idents.Count -gt 0 -and $missing.Count -eq $idents.Count)

        $isDirty = $dirty.Contains($m.File)
        if ($isDirty) { $signals.Add('Dirty') }
        $tracked = $false
        foreach ($name in 'INBOX', 'TODO') {
            # A line counts only if it names the file AND one of the marker's identifiers (the file name alone is noise).
            $hits = @(for ($i = 0; $i -lt $mentionFiles[$name].Count; $i++) {
                    $ln = $mentionFiles[$name][$i]
                    if ($ln.Contains($own) -and ($idents | Where-Object { $ln.Contains($_) })) { $i + 1 }
                })
            if ($hits.Count) { $tracked = $true; $signals.Add("In$((Get-Culture).TextInfo.ToTitleCase($name.ToLower())):$((@($hits) | Select-Object -First 3) -join '/')") }
        }

        $tag = if ($text -cmatch 'TODO:?\s+(?<tag>[A-Z][A-Z]+(?:-[A-Z]+)+|Q\d+)') { $Matches['tag'] } else { '' }

        $hint = if ($isDirty) { 'DEFERRED' }
        elseif ($docClosed -or $refGone -or $allIdentsGone) { 'CHECK-STALE' }
        elseif ($docOpen) { 'PLANNED' }
        elseif ($tracked) { 'TRACKED' }
        elseif ($text -cmatch $decisionWords) { 'DECISION' }
        else { '' }

        $cluster = if ($docs.Count) { "doc:$($docs[0].Name)" }
        elseif ($tag -and $codeRefs.Count) { "$tag@$($codeRefs[0])" }
        elseif ($tag) { "tag:$tag" }
        elseif ($codeRefs.Count) { "ref:$($codeRefs[0])" }
        else { "file:$($m.File)" }

        $project = ($m.File -split '/')[0] -replace '^RoslynSentinel\.', ''
        [pscustomobject]@{
            Id = $m.Id; Project = $project; File = $m.File; Line = $m.Line; Text = $m.Text
            Tag = $tag; Cluster = $cluster; Hint = $hint; Signals = $signals.ToArray()
        }
    }
    $view = @($enriched)

    if ($Format -eq 'Json') { $view | ConvertTo-Json -Depth 4 }
    else {
        "$($view.Count) markers (of $($markers.Count)). Hints are mechanical guesses, never verdicts: DEFERRED dirty file, CHECK-STALE linked doc closed or refs gone, PLANNED linked doc open, TRACKED named in INBOX/TODO.md, DECISION wording asks for a choice."
        foreach ($pg in ($view | Group-Object Project | Sort-Object Name)) {
            ''
            "## $($pg.Name) ($($pg.Count))"
            $line = {
                param($m)
                $short = $m.File.Substring($m.File.IndexOf('/') + 1)
                $body = $m.Text -replace '^(//|#|<!--)\s*TODO:?\s*', ''
                if ($body.Length -gt $MaxText) { $body = $body.Substring(0, $MaxText) + '...' }
                $sig = if ($m.Signals.Count) { ' {' + ($m.Signals -join '; ') + '}' } else { '' }
                $h = if ($m.Hint) { " [$($m.Hint)]" } else { '' }
                "$($m.Id) ${short}:$($m.Line)$h$sig $body"
            }
            $singles = @()
            $groups = @($pg.Group | Group-Object Cluster | Sort-Object @{ Expression = { $_.Count }; Descending = $true }, Name)
            foreach ($cg in $groups) {
                if ($cg.Name -and $cg.Count -gt 1) {
                    "### $($cg.Name) ($($cg.Count))"
                    foreach ($m in $cg.Group) { & $line $m }
                }
                else { $singles += $cg.Group }
            }
            if ($singles.Count) {
                "### singles ($($singles.Count))"
                foreach ($m in $singles) { & $line $m }
            }
        }
    }
}

if ($PassThru) { $view }
