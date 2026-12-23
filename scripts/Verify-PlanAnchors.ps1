<#
.SYNOPSIS
    Checks the "## Anchors" table of a plan against the current tree and a private RoslynSentinel server.

.DESCRIPTION
    Parses the first Markdown table under the first "## Anchors" heading of the plan (columns Kind | Target | Expect;
    extra whitespace and backtick-quoted cells are tolerated) and verifies each row. Mechanical claims in a plan (does
    this symbol exist, is it public, how many references does it have, does this tool take that parameter) become one
    script run instead of a reviewer's reading. Judgement stays with the reviewer.

    Row kinds and results (MATCH, MISS = not found or the expectation fails outright, CHANGED = found but different,
    SKIP = not checked, with the reason):
      symbol   Target: doc comment ID or qualified name. Expect: exists | public | internal | visible to <project>.
               A miss shows the server's not-found candidates.
      type     Same as symbol, but the target must be a type.
      path     Target: repo-relative path. Expect: exists | absent | not git-ignored (clauses combine).
      tool     Target: Tool or Tool.param. The tool must be served and have the parameter.
               Expect: on toolset <name> (checked against the Shipped toolset JSON files).
      refs     Target: symbol. Expect: a reference count (tests excluded unless Expect says "tests"). Different = CHANGED.
      snippet  Target: path: exact text (text may be backtick-quoted). Expect: N match(es), default 1.
      slice    Target: counts, for example "Step 2: 3 files, 4 edits". Expect: within tier D<n> | S<n>. Each count is compared
               with that row of .claude\implementer-tiers.json; a tier above the lane's current one is CHANGED.
      number   Target: a PowerShell command that returns one number, run in the repo root (write a pipe as \|).
               Expect: the value, or <= / >= a value. Only read-only cmdlets and property reads run; anything else is SKIP.
      probe    Not automated yet: SKIP.
    An unknown kind is SKIP.

    The server is a private one on the newest committed build (see scripts\roslynsentinel-playbook.ps1); it is started
    and the solution loaded once, and only when a row needs it. It is always stopped at the end. Nothing is written
    to the repo: the report goes under <scratch root>\plan-anchors\<plan-slug>-<time>\report.md with the server logs.

    Exit code: 0 = no MISS or CHANGED row; 1 = at least one; 2 = the plan has no readable Anchors table or the run
    failed before any row was checked.

.PARAMETER Plan
    Path of the plan Markdown file (relative to the current directory, or absolute).

.PARAMETER SolutionPath
    Solution to load. Default: RoslynSentinel.slnx in this repo.

.PARAMETER ServerDir
    Another server build's Advanced folder. Default: the newest committed build.

.EXAMPLE
    .\scripts\Verify-PlanAnchors.ps1 -Plan docs\current\plans\plan_foo.md
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Plan,
    [string]$SolutionPath,
    [string]$ServerDir
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Net.Http
. (Join-Path $PSScriptRoot 'roslynsentinel-playbook.ps1')

$repoRoot = (Split-Path $PSScriptRoot -Parent)
if (-not $SolutionPath) { $SolutionPath = Join-Path $repoRoot 'RoslynSentinel.slnx' }
$planFull = (Resolve-Path -LiteralPath $Plan).Path

# ---------- parsing ----------

function Remove-Quote([string]$Text) {
    $t = $Text.Trim()
    if ($t.Length -ge 2 -and $t.StartsWith('`') -and $t.EndsWith('`')) { $t = $t.Substring(1, $t.Length - 2).Trim() }
    $t
}

function Split-Row([string]$Line) {
    $inner = $Line.Trim()
    if ($inner.StartsWith('|')) { $inner = $inner.Substring(1) }
    if ($inner.EndsWith('|') -and -not $inner.EndsWith('\|')) { $inner = $inner.Substring(0, $inner.Length - 1) }
    # Split on pipes that are not escaped; a pipe inside a backtick span is not handled (write \| in the cell).
    @([regex]::Split($inner, '(?<!\\)\|') | ForEach-Object { $_.Replace('\|', '|').Trim() })
}

# Returns the data rows ({Kind; Target; Expect}) of the first Anchors table, or throws.
function Read-AnchorRows([string]$PlanPath) {
    $lines = @(Get-Content -LiteralPath $PlanPath)
    $start = -1
    for ($i = 0; $i -lt $lines.Count; $i++) { if ($lines[$i] -match '^##\s+Anchors\b') { $start = $i; break } }
    if ($start -lt 0) { throw "No '## Anchors' heading in $PlanPath." }
    $rows = [System.Collections.Generic.List[object]]::new()
    $inTable = $false
    for ($i = $start + 1; $i -lt $lines.Count; $i++) {
        $line = $lines[$i]
        if ($line -match '^\s*\|') {
            $inTable = $true
            if ($line -match '^\s*\|[\s:|\-]+\|\s*$') { continue }   # separator row
            $cells = @(Split-Row $line)
            if ($cells.Count -lt 2) { continue }
            if ((Remove-Quote $cells[0]) -ieq 'Kind') { continue }   # header row
            $rows.Add([pscustomobject]@{ Kind = (Remove-Quote $cells[0]); Target = $cells[1]; Expect = $(if ($cells.Count -ge 3) { $cells[2] } else { '' }) })
        }
        elseif ($inTable) { break }
        elseif ($line -match '^#{1,2}\s') { break }   # next section before any table
    }
    if (-not $rows.Count) { throw "The Anchors section of $PlanPath has no table rows (columns: Kind | Target | Expect)." }
    $rows.ToArray()
}

# ---------- result helpers ----------

function New-Clause([string]$Result, [string]$Detail) { [pscustomobject]@{ Result = $Result; Detail = $Detail } }

# MISS beats CHANGED beats MATCH; all SKIP is SKIP. Skipped clauses are noted after a MATCH.
function Join-Clauses($Clauses) {
    $all = @($Clauses)
    foreach ($r in 'MISS', 'CHANGED') {
        $hit = @($all | Where-Object Result -eq $r)
        if ($hit) { return New-Clause $r (($hit | ForEach-Object Detail) -join '; ') }
    }
    $matched = @($all | Where-Object Result -eq 'MATCH')
    $skipped = @($all | Where-Object Result -eq 'SKIP')
    if (-not $matched) { return New-Clause 'SKIP' (($skipped | ForEach-Object Detail) -join '; ') }
    $detail = ($matched | ForEach-Object Detail | Where-Object { $_ }) -join '; '
    if ($skipped) { $detail += ' (skipped: ' + (($skipped | ForEach-Object Detail) -join '; ') + ')' }
    New-Clause 'MATCH' $detail
}

# ---------- server calls ----------

$script:Server = $null

# The kinds Search takes as a query; a namespace ID (N:) is not a symbol lookup.
$docIdPattern = '^[TMPFE]:[^\s\\/]'

# Calls a tool and returns { Ok; Data (parsed response or $null); Message (error text) }.
function Invoke-Tool([string]$Tool, [hashtable]$Arguments) {
    $r = Invoke-McpTool $script:Server $Tool $Arguments
    $data = $null
    try { $data = $r.Raw | ConvertFrom-Json } catch { }
    $message = if ($data.errorData.message) { $data.errorData.message } elseif ($r.Message) { $r.Message } else { '' }
    [pscustomobject]@{ Ok = ($r.Ok -and -not $data.isError); Data = $data; Message = $message }
}

# Not-found text of a Search/LocateSymbol response: error message, or the otherData notes minus the "tests excluded" boilerplate.
function Get-NotFoundText($Call) {
    $text = $Call.Message
    if (-not $text) {
        $text = (@($Call.Data.successData.otherData | Where-Object { $_.message -and $_.message -notmatch '^\d+ test project\(s\) were excluded' } | ForEach-Object message)) -join ' '
    }
    $text = ($text -replace '\s+', ' ').Trim()
    if ($text.Length -gt 700) { $text = $text.Substring(0, 700) + '...' }
    $text
}

# Resolves a doc comment ID (one exact declaration) or a qualified name. Returns { Matches; Text (not-found text when no match); Name }.
function Resolve-Symbol([string]$Target, [string]$SymbolKind) {
    $t = Remove-Quote $Target
    if ($t -cmatch $docIdPattern) {
        $call = Invoke-Tool 'Search' @{ reason = 'verify plan anchor symbol'; mode = 'symbol'; includeTests = $true; symbolKind = $SymbolKind; query = $t }
        $found = @($call.Data.successData.matches | Where-Object { $_ })
        return [pscustomobject]@{ Matches = $found; Text = $(if ($found) { '' } else { Get-NotFoundText $call }); Name = $t }
    }
    $bare = $t -replace '\(.*$', ''
    $segments = $bare.Split('.')
    $attempts = [System.Collections.Generic.List[hashtable]]::new()
    $attempts.Add(@{ query = $bare })
    if ($segments.Count -ge 2) { $attempts.Add(@{ query = $segments[-1]; containerName = $segments[-2] }) }
    $text = ''
    foreach ($a in $attempts) {
        $callArgs = @{ reason = 'verify plan anchor symbol'; mode = 'symbol'; includeTests = $true; symbolKind = $SymbolKind } + $a
        $call = Invoke-Tool 'Search' $callArgs
        $found = @($call.Data.successData.matches)
        # A loose second attempt must still end with the qualified name asked for.
        $found = @($found | Where-Object {
                $fqn = ([string]$_.fullyQualifiedName) -replace '\(.*$', ''
                $fqn -ceq $bare -or $fqn.EndsWith('.' + $bare, [StringComparison]::Ordinal)
            })
        if ($found.Count -gt 1) {
            $prod = @($found | Where-Object { $_.projectName -notmatch '\.Tests?(\.|$)' })
            if ($prod) { $found = $prod }
        }
        if ($found) { return [pscustomobject]@{ Matches = $found; Text = ''; Name = $bare } }
        if (-not $text) { $text = Get-NotFoundText $call }
    }
    [pscustomobject]@{ Matches = @(); Text = $text; Name = $bare }
}

# ---------- row checkers ----------

$script:CsprojCache = $null
function Get-ProjectFile([string]$ProjectName) {
    if (-not $script:CsprojCache) {
        $script:CsprojCache = @(Get-ChildItem -LiteralPath $repoRoot -Recurse -Filter *.csproj -File | Where-Object FullName -notmatch '\\(bin|obj)\\')
    }
    $script:CsprojCache | Where-Object { $_.BaseName -ceq $ProjectName } | Select-Object -First 1
}

function Test-InternalsVisible([string]$ProjectName, [string]$Visitor) {
    $file = Get-ProjectFile $ProjectName
    if (-not $file) { return $null }
    $escaped = [regex]::Escape($Visitor)
    # The MSBuild item form: the project file, then each Directory.Build.props from the project folder up to the repo root.
    $itemPattern = '<InternalsVisibleTo\s+Include="' + $escaped + '"'
    $dir = $file.Directory
    $candidates = @($file.FullName)
    while ($dir -and $dir.FullName.StartsWith($repoRoot, [StringComparison]::OrdinalIgnoreCase)) {
        $props = Join-Path $dir.FullName 'Directory.Build.props'
        if (Test-Path -LiteralPath $props) { $candidates += $props }
        $dir = $dir.Parent
    }
    foreach ($c in $candidates) {
        if ([regex]::IsMatch([IO.File]::ReadAllText($c), $itemPattern)) { return $true }
    }
    # The attribute form: [assembly: InternalsVisibleTo("<Visitor>")], also with ", PublicKey=..." after the name.
    $attrPattern = 'InternalsVisibleTo\(\s*"' + $escaped + '["\s,]'
    foreach ($cs in Get-ChildItem -LiteralPath $file.DirectoryName -Recurse -Filter *.cs -File | Where-Object FullName -notmatch '\\(bin|obj)\\') {
        if ([regex]::IsMatch([IO.File]::ReadAllText($cs.FullName), $attrPattern)) { return $true }
    }
    $false
}

function Test-SymbolRow($Row, [string]$SymbolKind) {
    $res = Resolve-Symbol $Row.Target $SymbolKind
    if (-not $res.Matches) {
        $what = if ($SymbolKind -eq 'type') { 'type' } else { 'symbol' }
        return New-Clause 'MISS' "$what '$($res.Name)' not found. Server: $($res.Text)"
    }
    $m = $res.Matches
    $first = $m[0]
    $where = "$($first.filePath):$($first.line)"
    if ($m.Count -gt 1) { $where += " (+$($m.Count - 1) more declaration(s))" }
    $clauses = @(New-Clause 'MATCH' "$($first.accessibility) $($first.symbolKind) in $where")
    $expect = [string]$Row.Expect
    $recognized = $false
    if ($expect -match '\b(public|internal|private|protected)\b') {
        $recognized = $true
        $want = $Matches[1]
        if (@($m | Where-Object { $_.accessibility -ieq $want })) { }
        else { $clauses += New-Clause 'CHANGED' "expected $want, actual $(($m | ForEach-Object accessibility | Select-Object -Unique) -join '/')" }
    }
    if ($expect -match 'visible to\s+`?([A-Za-z0-9_.]+)`?') {
        $recognized = $true
        $visitor = $Matches[1]
        if ($SymbolKind -ne 'type') { $clauses += New-Clause 'SKIP' "visible-to clause is checked for kind 'type' only" }
        else {
            $acc = $first.accessibility
            if ($acc -ieq 'Public') { $clauses += New-Clause 'MATCH' "public, so visible to $visitor" }
            elseif ($acc -ieq 'Internal') {
                $ivt = Test-InternalsVisible $first.projectName $visitor
                if ($null -eq $ivt) { $clauses += New-Clause 'SKIP' "visible to ${visitor}: no project file for $($first.projectName)" }
                elseif ($ivt) { $clauses += New-Clause 'MATCH' "internal, InternalsVisibleTo $visitor in $($first.projectName)" }
                else { $clauses += New-Clause 'CHANGED' "internal and $($first.projectName) has no InternalsVisibleTo $visitor" }
            }
            else { $clauses += New-Clause 'CHANGED' "accessibility $acc is not visible to $visitor" }
        }
    }
    if ($expect -and $expect -notmatch '^\s*(exists?)?\s*$' -and -not $recognized) {
        $clauses += New-Clause 'SKIP' "Expect '$expect' not understood (supported: exists, public, internal, visible to <project>)"
    }
    Join-Clauses $clauses
}

function Test-PathRow($Row) {
    $path = Remove-Quote $Row.Target
    $full = Join-Path $repoRoot $path
    $exists = Test-Path -LiteralPath $full
    $expect = ([string]$Row.Expect).ToLowerInvariant()
    $clauses = @()
    $wantAbsent = $expect -match '\babsent\b|\bnew\b|does not exist'
    if ($wantAbsent) { $clauses += $(if ($exists) { New-Clause 'MISS' 'expected absent, but it exists' } else { New-Clause 'MATCH' 'absent' }) }
    elseif (-not $expect -or $expect -match '\bexists?\b') { $clauses += $(if ($exists) { New-Clause 'MATCH' 'exists' } else { New-Clause 'MISS' 'does not exist' }) }
    if ($expect -match 'not\s+git-?ignored') {
        $null = & git -C $repoRoot check-ignore -q -- $path 2>&1
        switch ($LASTEXITCODE) {
            0 { $clauses += New-Clause 'MISS' 'is git-ignored' }
            1 { $clauses += New-Clause 'MATCH' 'not git-ignored' }
            default { $clauses += New-Clause 'SKIP' "git check-ignore failed (exit $LASTEXITCODE)" }
        }
    }
    if (-not $clauses) { $clauses += New-Clause 'SKIP' "Expect '$($Row.Expect)' not understood (supported: exists, absent, not git-ignored)" }
    Join-Clauses $clauses
}

$script:ToolsetFiles = $null
function Get-ToolsetsOfClass([string]$ClassName, [string]$ToolName) {
    if (-not $script:ToolsetFiles) {
        $script:ToolsetFiles = @(Get-ChildItem -Path (Join-Path $repoRoot '*\ToolSurface\Shipped\*.json') -File | ForEach-Object {
                $j = Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json
                [pscustomobject]@{ Name = $(if ($j.name) { $j.name } else { $_.BaseName }); Tools = @($j.tools) }
            })
    }
    @($script:ToolsetFiles | Where-Object { $_.Tools -contains $ClassName -or $_.Tools -contains $ToolName } | ForEach-Object Name)
}

# Resolves a constant used as a tool Name (an identifier or Type.Member) to its string literal by following
# `const string X = <literal or another constant>;` declarations (text search, at most 4 hops), or returns $null.
# A declaration in the file of the attribute wins; otherwise the name must be declared exactly once outside tests.
function Resolve-ToolNameConstant([string]$Expression, [string]$FilePath) {
    $expr = $Expression
    for ($hop = 0; $hop -lt 4; $hop++) {
        $ident = ($expr -split '\.')[-1]
        $call = Invoke-Tool 'Search' @{ reason = 'resolve a tool name constant'; mode = 'text'; query = ('const string ' + [regex]::Escape($ident) + '\s*=\s*[^;]+;') }
        $decls = @()
        foreach ($m in @($call.Data.successData.matches)) {
            if ($m.filePath -match 'Tests?[\\/.]') { continue }
            $dm = [regex]::Match([string]$m.preview, 'const string ' + [regex]::Escape($ident) + '\s*=\s*([^;]+);')
            if ($dm.Success) { $decls += [pscustomobject]@{ File = $m.filePath; Rhs = $dm.Groups[1].Value.Trim() } }
        }
        $same = @($decls | Where-Object File -eq $FilePath)
        $pick = if ($same.Count -eq 1) { $same } elseif ($decls.Count -eq 1) { $decls } else { @() }
        if ($pick.Count -ne 1) { return $null }
        $rhs = $pick[0].Rhs
        if ($rhs -match '^"([^"]*)"$') { return $Matches[1] }
        if ($rhs -notmatch '^[A-Za-z_][\w.]*$') { return $null }
        $expr = $rhs
        $FilePath = $pick[0].File
    }
    $null
}

function Test-ToolRow($Row, $ServedTools) {
    $t = Remove-Quote $Row.Target
    $toolName, $param = $t -split '\.', 2
    $tool = @($ServedTools | Where-Object { $_.name -ceq $toolName })[0]
    if (-not $tool -and $toolName -in $script:RefusedPlaybookTools) {
        return New-Clause 'SKIP' "tool '$toolName' is never served by the private playbook server (roslynsentinel-playbook.ps1 refuses it), so it cannot be checked here"
    }
    if (-not $tool) { return New-Clause 'MISS' "tool '$toolName' is not in the served tool list (names are case-sensitive)" }
    $clauses = @(New-Clause 'MATCH' 'tool served')
    if ($param) {
        if (Test-PlaybookToolProperty $tool $param) { $clauses += New-Clause 'MATCH' "has parameter '$param'" }
        else {
            $have = @($tool.inputSchema.properties.PSObject.Properties.Name) -join ', '
            $clauses += New-Clause 'MISS' "tool '$toolName' has no parameter '$param'. Parameters: $have"
        }
    }
    if ([string]$Row.Expect -match 'on toolsets?\s+(.+)$') {
        $wanted = @($Matches[1] -split '[,\s]+(?:and\s+)?' | ForEach-Object { Remove-Quote $_ } | Where-Object { $_ -and $_ -ne 'and' })
        # The toolset files list tool classes, not tools. The class is found from the [McpServerTool(Name = "<Tool>")]
        # attribute; by convention a class lives in the file of the same name. When no attribute carries the literal, the
        # attributes whose Name is a constant are resolved to their string literal (Resolve-ToolNameConstant).
        $call = Invoke-Tool 'Search' @{ reason = 'find the tool class for a plan anchor'; mode = 'text'; query = ('McpServerTool\(Name = "' + [regex]::Escape($toolName) + '"') }
        $cls = @($call.Data.successData.matches | Where-Object { $_.filePath -notmatch 'Tests?[\\/.]' } |
                ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_.filePath) } | Select-Object -Unique)
        $constNote = ''
        if (-not $cls) {
            $cc = Invoke-Tool 'Search' @{ reason = 'find tool classes whose Name is a constant'; mode = 'text'; query = 'McpServerTool\(Name = ([A-Za-z_][\w.]*)[,)]' }
            $seen = [System.Collections.Generic.List[string]]::new()
            $cls = @(@($cc.Data.successData.matches | Where-Object { $_.filePath -notmatch 'Tests?[\\/.]' }) | ForEach-Object {
                    if ($_.preview -match 'Name = ([A-Za-z_][\w.]*)[,)]') {
                        $expr = $Matches[1]
                        $seen.Add($expr)
                        if ((Resolve-ToolNameConstant $expr $_.filePath) -ceq $toolName) { [IO.Path]::GetFileNameWithoutExtension($_.filePath) }
                    }
                } | Select-Object -Unique)
            if (-not $cls -and $seen.Count) { $constNote = " (no [McpServerTool(Name = <constant>)] resolved to it; constants tried: $((($seen | Select-Object -Unique) -join ', ')))" }
        }
        if ($cls.Count -ne 1) { $clauses += New-Clause 'SKIP' "toolset clause: found $($cls.Count) tool class file(s) for [McpServerTool(Name = `"$toolName`")], need exactly 1$constNote" }
        else {
            $on = @(Get-ToolsetsOfClass $cls[0] $toolName)
            foreach ($w in $wanted) {
                if ($on -contains $w) { $clauses += New-Clause 'MATCH' "on toolset $w (class $($cls[0]))" }
                else { $clauses += New-Clause 'CHANGED' "not on toolset '$w'; class $($cls[0]) is on: $($on -join ', ')" }
            }
        }
    }
    Join-Clauses $clauses
}

function Test-RefsRow($Row) {
    $id = Remove-Quote $Row.Target
    if ($id -cnotmatch $docIdPattern) {
        $res = Resolve-Symbol $Row.Target 'any'
        if (-not $res.Matches) { return New-Clause 'MISS' "symbol '$($res.Name)' not found. Server: $($res.Text)" }
        $ids = @($res.Matches | ForEach-Object docCommentId | Select-Object -Unique)
        if ($ids.Count -ne 1) { return New-Clause 'MISS' "ambiguous: $($ids.Count) declarations; retry with the Target set to one doc comment ID: $($ids -join ' | ')" }
        $id = $ids[0]
    }
    $expectText = [string]$Row.Expect
    $call = Invoke-Tool 'Search' @{ reason = 'verify plan anchor refs count'; mode = 'references'; query = $id; includeTests = ($expectText -match 'test') }
    $count = $call.Data.successData.summary.totalCount
    if ($null -eq $count) { return New-Clause 'MISS' "references lookup returned no count. Server: $(Get-NotFoundText $call)" }
    if ($expectText -notmatch '(\d+)') { return New-Clause 'SKIP' "Expect '$expectText' has no number; actual count is $count" }
    $want = [int]$Matches[1]
    if ($count -eq $want) { New-Clause 'MATCH' "$count reference(s)" } else { New-Clause 'CHANGED' "expected $want, actual $count reference(s)" }
}

function Test-SnippetRow($Row) {
    $target = [string]$Row.Target
    $idx = $target.IndexOf(': ')
    if ($idx -lt 1) { return New-Clause 'MISS' "Target '$target' is not 'path: exact text'" }
    $path = Remove-Quote $target.Substring(0, $idx)
    $text = Remove-Quote $target.Substring($idx + 2)
    $full = Join-Path $repoRoot $path
    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { return New-Clause 'MISS' "file '$path' does not exist" }
    $content = [System.IO.File]::ReadAllText($full)
    $count = 0
    $pos = 0
    while (($pos = $content.IndexOf($text, $pos, [StringComparison]::Ordinal)) -ge 0) { $count++; $pos += [Math]::Max(1, $text.Length) }
    $want = if ([string]$Row.Expect -match '(\d+)') { [int]$Matches[1] } else { 1 }
    if ($count -eq $want) { New-Clause 'MATCH' "$count match(es) in $path" }
    elseif ($count -eq 0) { New-Clause 'MISS' "0 matches in $path (expected $want)" }
    else { New-Clause 'CHANGED' "expected $want, actual $count match(es) in $path" }
}

# Counts a slice row may state -> the limit key in implementer-tiers.json.
$sliceUnits = [ordered]@{ 'files?' = 'maxFiles'; 'edits?' = 'maxEdits'; 'projects?' = 'maxProjects'; 'call[ -]?sites?' = 'maxCallSites'; 'operations?' = 'maxOperations'; 'tool ?calls?' = 'maxToolCalls' }

function Test-SliceRow($Row) {
    $expect = Remove-Quote $Row.Expect
    if ($expect -notmatch '\b([DS])(\d+)\b') { return New-Clause 'SKIP' "Expect '$expect' names no tier (supported: within tier D<n> | S<n>); implementer-senior and test-writer slices have no tier limits" }
    $tierLabel = $Matches[0]
    $laneName = if ($Matches[1] -ceq 'D') { 'depth' } else { 'sweep' }
    $index = [int]$Matches[2]
    $lane = (Get-Content -LiteralPath (Join-Path $repoRoot '.claude\implementer-tiers.json') -Raw | ConvertFrom-Json).$laneName
    $tiers = @($lane.tiers)
    if ($index -ge $tiers.Count) { return New-Clause 'MISS' "tier $tierLabel does not exist; the $laneName lane has tiers 0..$($tiers.Count - 1)" }
    $clauses = @()
    if ($index -gt $lane.tier) { $clauses += New-Clause 'CHANGED' "tier $tierLabel is above the $laneName lane's current tier $($lane.tier)" }
    $stated = 0
    foreach ($unit in $sliceUnits.GetEnumerator()) {
        if ([string]$Row.Target -notmatch "(\d+)\s+$($unit.Key)\b") { continue }
        $stated++
        $count = [int]$Matches[1]
        $limit = $tiers[$index].($unit.Value)
        $name = $unit.Value.Substring(3).ToLowerInvariant()
        if ($null -eq $limit) { $clauses += New-Clause 'SKIP' "the $laneName lane has no $name limit" }
        elseif ($count -gt $limit) { $clauses += New-Clause 'CHANGED' "$count $name, tier $tierLabel allows $limit" }
        else { $clauses += New-Clause 'MATCH' "$count of $limit $name" }
    }
    if (-not $stated) { return New-Clause 'MISS' "Target '$($Row.Target)' states no count (for example: Step 2: 3 files, 4 edits)" }
    Join-Clauses $clauses
}

# Read-only cmdlets a number row may run. ForEach-Object is left out on purpose: '% Delete' calls a method.
$numberCommands = 'Get-Content', 'Get-ChildItem', 'Get-Item', 'Select-String', 'Select-Object', 'Where-Object', 'Sort-Object', 'Group-Object', 'Measure-Object', 'ConvertFrom-Json', 'Test-Path', 'Join-Path'

# Why a number command may not run, or $null. A plan is data: it must not be able to write, so only cmdlets on the list,
# property reads and operators pass; no method or type call, assignment, redirection, script file or native program.
function Get-NumberCommandRefusal([string]$Command) {
    $tokens = $null
    $errors = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseInput($Command, [ref]$tokens, [ref]$errors)
    if ($errors) { return "it does not parse: $($errors[0].Message)" }
    foreach ($node in $ast.FindAll({ $true }, $true)) {
        if ($node -is [System.Management.Automation.Language.CommandAst]) {
            $name = $node.GetCommandName()
            $alias = if ($name) { Get-Alias -Name ([WildcardPattern]::Escape($name)) -ErrorAction SilentlyContinue }
            if ($alias) { $name = $alias.Definition }
            if ($name -notin $numberCommands) { return "'$(if ($name) { $name } else { $node.Extent.Text })' is not one of: $($numberCommands -join ', ')" }
        }
        elseif ($node -is [System.Management.Automation.Language.InvokeMemberExpressionAst]) { return "it calls the method '$($node.Member)'" }
        # A cast or -as can run a constructor ([IO.StreamWriter]'x' creates the file), so no type may be named at all.
        elseif ($node -is [System.Management.Automation.Language.TypeExpressionAst] -or $node -is [System.Management.Automation.Language.TypeConstraintAst]) { return "it uses the type '$($node.TypeName)'" }
        elseif ($node -is [System.Management.Automation.Language.BinaryExpressionAst] -and $node.Operator -eq 'As') { return 'it converts with -as' }
        elseif ($node -is [System.Management.Automation.Language.AssignmentStatementAst] -or $node -is [System.Management.Automation.Language.RedirectionAst]) { return "it assigns or redirects ('$($node.Extent.Text)')" }
    }
    $null
}

function Test-NumberRow($Row) {
    $command = Remove-Quote $Row.Target
    $expect = Remove-Quote $Row.Expect
    if ($expect -notmatch '(<=|>=)?\s*(-?\d[\d,]*(?:\.\d+)?)') { return New-Clause 'MISS' "Expect '$expect' has no number (Target is the command, Expect the value it produces)" }
    $op = $Matches[1]
    $want = [double]::Parse($Matches[2].Replace(',', ''), [cultureinfo]::InvariantCulture)
    $refusal = Get-NumberCommandRefusal $command
    # A command that does not parse is a mistake in the plan; one the list does not cover is left to the reviewer.
    if ($refusal) { return New-Clause $(if ($refusal -like 'it does not parse*') { 'MISS' } else { 'SKIP' }) "command not run: $refusal" }
    Push-Location -LiteralPath $repoRoot
    try { $output = @(& ([scriptblock]::Create($command))) }
    catch { return New-Clause 'MISS' "command failed: $($_.Exception.Message)" }
    finally { Pop-Location }
    if ($output.Count -ne 1 -or $output[0] -isnot [ValueType] -or $output[0] -is [bool]) {
        return New-Clause 'MISS' "command returned $($output.Count) value(s)$(if ($output) { ", first of type $($output[0].GetType().Name)" }), need one number; end it with a property such as (...).Count"
    }
    $actual = [double]$output[0]
    $ok = switch ($op) { '<=' { $actual -le $want } '>=' { $actual -ge $want } default { $actual -eq $want } }
    if ($ok) { New-Clause 'MATCH' "$actual" } else { New-Clause 'CHANGED' "expected $op$want, actual $actual" }
}

# ---------- main ----------

$stopwatch = [Diagnostics.Stopwatch]::StartNew()
$rows = @()
try { $rows = @(Read-AnchorRows $planFull) }
catch { Write-Host "ERROR: $($_.Exception.Message)"; exit 2 }

$head = (& git -C $repoRoot rev-parse --short HEAD)
$slug = ([IO.Path]::GetFileNameWithoutExtension($planFull) -replace '[^\w.-]', '_')
$runDir = Join-Path (Get-RoslynSentinelScratchRoot -RepoRoot $repoRoot) ('plan-anchors\{0}-{1}' -f $slug, (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Force -Path $runDir | Out-Null

$serverKinds = 'symbol', 'type', 'refs', 'tool'
$needsServer = @($rows | Where-Object { $_.Kind -in $serverKinds }).Count -gt 0
$results = [System.Collections.Generic.List[object]]::new()
$startSeconds = $null
$exit = 0
try {
    $servedTools = @()
    if ($needsServer) {
        $script:Server = Start-PlaybookServer $ServerDir $SolutionPath $runDir
        $null = Invoke-PlaybookTool $script:Server 'load' 'LoadSolution' @{ reason = 'load solution to verify plan anchors'; solutionPath = $SolutionPath; timeoutSeconds = 600 }
        $servedTools = @(Get-PlaybookTools $script:Server)
        $startSeconds = [Math]::Round($stopwatch.Elapsed.TotalSeconds, 1)
    }
    foreach ($row in $rows) {
        try {
            $r = switch ($row.Kind.ToLowerInvariant()) {
                'symbol' { Test-SymbolRow $row 'any' }
                'type' { Test-SymbolRow $row 'type' }
                'path' { Test-PathRow $row }
                'tool' { Test-ToolRow $row $servedTools }
                'refs' { Test-RefsRow $row }
                'snippet' { Test-SnippetRow $row }
                'slice' { Test-SliceRow $row }
                # TODO: probe: check the probe record exists (re-run with dryRun only when the tool supports it).
                'probe' { New-Clause 'SKIP' 'not automated yet' }
                'number' { Test-NumberRow $row }
                default { New-Clause 'SKIP' "unknown kind '$($row.Kind)'" }
            }
        }
        catch { $r = New-Clause 'MISS' "checker failed: $($_.Exception.Message)" }
        $results.Add([pscustomobject]@{ Kind = $row.Kind; Target = $(if ($row.Kind -ieq 'snippet') { $row.Target.Trim() } else { Remove-Quote $row.Target }); Expect = $row.Expect; Result = $r.Result; Detail = $r.Detail })
    }
}
catch {
    Write-Host "ERROR: $($_.Exception.Message)"
    $exit = 2
}
finally { Stop-PlaybookServer $script:Server }

if ($exit -eq 2 -and -not $results.Count) { exit 2 }

# ---------- output ----------

function Format-Cell([string]$Text, [int]$Max) {
    $t = ($Text -replace '\s+', ' ').Trim()
    if ($Max -gt 0 -and $t.Length -gt $Max) { $t = $t.Substring(0, $Max - 3) + '...' }
    $t
}

$table = $results | ForEach-Object {
    [pscustomobject]@{ Kind = $_.Kind; Target = (Format-Cell $_.Target 60); Result = $_.Result; Detail = (Format-Cell $_.Detail 110) }
}
$table | Format-Table -AutoSize -Wrap | Out-String -Width 250 | Write-Host

$counts = $results | Group-Object Result | ForEach-Object { "$($_.Count) $($_.Name)" }
$summary = $counts -join ', '
$bad = @($results | Where-Object { $_.Result -in 'MISS', 'CHANGED' })

$md = [System.Text.StringBuilder]::new()
[void]$md.AppendLine('# Plan anchors report')
[void]$md.AppendLine()
[void]$md.AppendLine("- HEAD: ``$head``")
[void]$md.AppendLine("- Plan: ``$planFull``")
[void]$md.AppendLine("- Checked: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss'); server start and solution load: $(if ($null -ne $startSeconds) { "$startSeconds s" } else { 'not needed' })")
[void]$md.AppendLine("- Result: $summary")
[void]$md.AppendLine()
[void]$md.AppendLine('| Kind | Target | Expect | Result | Detail |')
[void]$md.AppendLine('| --- | --- | --- | --- | --- |')
foreach ($r in $results) {
    $cells = @($r.Kind, $r.Target, $r.Expect, $r.Result, (Format-Cell $r.Detail 0)) | ForEach-Object { ([string]$_).Replace('|', '\|') }
    [void]$md.AppendLine('| ' + ($cells -join ' | ') + ' |')
}
if ($bad) {
    [void]$md.AppendLine()
    [void]$md.AppendLine('## MISS and CHANGED (full detail)')
    foreach ($r in $bad) {
        [void]$md.AppendLine()
        [void]$md.AppendLine("### $($r.Result): $($r.Kind) ``$($r.Target)``")
        [void]$md.AppendLine('```text')
        [void]$md.AppendLine($r.Detail)
        [void]$md.AppendLine('```')
    }
}
$reportPath = Join-Path $runDir 'report.md'
Set-Content -LiteralPath $reportPath -Value $md.ToString() -Encoding utf8
Write-Host "Result: $summary (HEAD $head)"
Write-Host "Report: $reportPath"

if ($exit -eq 2) { exit 2 }
if ($bad) { exit 1 }
exit 0
