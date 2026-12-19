<#
.SYNOPSIS
  Inventory for plan_tool_migration Step 1: every [McpServerTool] method, its return shape and body kind, the
  delegators that forward to it, and the test call sites per test project. Writes CSVs under the scratch root.

.DESCRIPTION
  Production side: every *.cs under RoslynSentinel.Tools.* is masked (comments, string and char literals blanked,
  offsets preserved) and scanned for [McpServerTool] methods inside [McpServerToolType] classes. Per method:
  project, class, method, tool name (Name = "..."), return-type shape (Envelope = SentinelCallToolResult<T> inside
  Task/ValueTask or bare, Plain = anything else; payload type T; flags for object/string payload) and body kind:
    ForwarderExpr      => ToolCall.Run/RunAsync(label, logger, () => expr)      (expression body, expression lambda)
    ForwarderReturn    { return ToolCall.Run/RunAsync(label, logger, () => expr); }
    ToolCallBlockLambda  a single ToolCall.Run* whose lambda is a block (or the call is not the only statement part)
    BlockUsesToolCall    block body with other statements around a ToolCall.Run*
    ExprOther / BlockOther  no ToolCall (already plain-returning, or hand-rolled)
  Delegators: a non-tool method (in any class of a Tools.* project) whose whole body is one call to a tool method
  of a tool class (e.g. the attribute-less WorkspaceTools.GetMethodSourceTool -> WorkspaceReadNavigationTools).

  Test side: every *.cs under RoslynSentinel.Tests* directories (bin/obj skipped). APPROXIMATION: a line counts as
  a call site of tool class C when the file mentions the identifier C AND the line (comments/strings masked) has
  ".<Name>(" or ".<Name><T>(" for a tool method or delegator Name of C. Overloads and same-named methods of other
  classes are NOT distinguished: a file that mentions two classes sharing a method name (e.g. Search) counts for
  both, and a call through a helper that never names the class is missed. Counts are by distinct file and line.
  Where this matters, take a Search(mode: references) export; the script runs standalone without it.

  Also reports, per test project, whether its csproj references Tests.Support.Basic (the TestCall home), directly
  and transitively through ProjectReference.

.PARAMETER OutDir
  Output folder. Default: <scratch root>\tool-migration-inventory (scratch root per scripts/roslynsentinel-scratch.ps1).

.PARAMETER Quiet
  Suppress the console summary (CSVs are still written).

.EXAMPLE
  pwsh -NoProfile -File scripts/Get-ToolMigrationInventory.ps1
#>
[CmdletBinding()]
param(
    [string]$OutDir,
    [switch]$Quiet
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'roslynsentinel-scratch.ps1')
$repoRoot = Get-RoslynSentinelRepoRootOrDefault
if (-not $OutDir) { $OutDir = Join-Path (Get-RoslynSentinelScratchRoot -RepoRoot $repoRoot) 'tool-migration-inventory' }
if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Force -Path $OutDir | Out-Null }

# ---- C# masker: blank comments and literal contents, keep length and newlines -------------------------------
if (-not ('InvMasker' -as [type])) {
Add-Type -TypeDefinition @'
using System;
using System.Text;
public static class InvMasker {
    public static string Mask(string s) {
        var o = s.ToCharArray(); int n = s.Length; int i = 0;
        while (i < n) {
            char c = s[i];
            if (c == '/' && i + 1 < n && s[i+1] == '/') { while (i < n && s[i] != '\n') { if (s[i] != '\r') o[i] = ' '; i++; } continue; }
            if (c == '/' && i + 1 < n && s[i+1] == '*') {
                o[i] = ' '; o[i+1] = ' '; i += 2;
                while (i < n && !(s[i] == '*' && i + 1 < n && s[i+1] == '/')) { if (s[i] != '\n' && s[i] != '\r') o[i] = ' '; i++; }
                if (i < n) { o[i] = ' '; if (i + 1 < n) o[i+1] = ' '; i += 2; }
                continue;
            }
            if (c == '\'') {
                int j = i + 1;
                while (j < n && s[j] != '\'' && s[j] != '\n') { if (s[j] == '\\') { o[j] = ' '; j++; } if (j < n) o[j] = ' '; j++; }
                i = j + 1; continue;
            }
            if (c == '"' || ((c == '@' || c == '$') && i + 1 < n && (s[i+1] == '"' || s[i+1] == '@' || s[i+1] == '$'))) {
                int j = i; bool verbatim = false, interp = false;
                while (j < n && (s[j] == '@' || s[j] == '$')) { if (s[j] == '@') verbatim = true; else interp = true; j++; }
                if (j >= n || s[j] != '"') { i++; continue; }
                int q = 0; int k = j; while (k < n && s[k] == '"') { q++; k++; }
                if (q >= 3 && !verbatim) {
                    // raw string: closes at a run of >= q quotes
                    int e = k;
                    while (e < n) { if (s[e] == '"') { int r = 0; int e2 = e; while (e2 < n && s[e2] == '"') { r++; e2++; } if (r >= q) { e = e2; break; } e = e2; } else { if (s[e] != '\n' && s[e] != '\r') o[e] = ' '; e++; } }
                    i = e; continue;
                }
                if (q == 2) { i = j + 2; continue; } // empty string ""
                int p = j + 1; int hole = 0;
                while (p < n) {
                    char d = s[p];
                    if (hole > 0) {
                        if (d == '{') hole++;
                        else if (d == '}') hole--;
                        else if (d == '"') { p++; while (p < n && s[p] != '"') { if (s[p] == '\\') p++; p++; } }
                        if (s[p < n ? p : n - 1] != '\n') { if (p < n && s[p] != '\r' && s[p] != '\n') o[p] = ' '; }
                        p++; continue;
                    }
                    if (verbatim) { if (d == '"') { if (p + 1 < n && s[p+1] == '"') { o[p] = ' '; o[p+1] = ' '; p += 2; continue; } break; } }
                    else { if (d == '\\') { o[p] = ' '; if (p + 1 < n && s[p+1] != '\n' && s[p+1] != '\r') o[p+1] = ' '; p += 2; continue; } if (d == '"') break; if (d == '\n') break; }
                    if (interp && d == '{') { if (p + 1 < n && s[p+1] == '{') { o[p] = ' '; o[p+1] = ' '; p += 2; continue; } hole = 1; o[p] = ' '; p++; continue; }
                    if (interp && d == '}' && p + 1 < n && s[p+1] == '}') { o[p] = ' '; o[p+1] = ' '; p += 2; continue; }
                    if (d != '\n' && d != '\r') o[p] = ' ';
                    p++;
                }
                i = p + 1; continue;
            }
            i++;
        }
        return new string(o);
    }
}
'@
}

function Get-MatchEnd {
    # index of the closer matching the opener at $open in masked text $m, or -1
    param([string]$m, [int]$open)
    $o = $m[$open]
    if ($o -ceq [char]'(') { $c = [char]')' } elseif ($o -ceq [char]'{') { $c = [char]'}' } elseif ($o -ceq [char]'[') { $c = [char]']' } else { throw "bad opener '$o' at $open" }
    $d = 0
    for ($i = $open; $i -lt $m.Length; $i++) {
        $ch = $m[$i]
        if ($ch -eq $o) { $d++ } elseif ($ch -eq $c) { $d--; if ($d -eq 0) { return $i } }
    }
    return -1
}

function Get-StatementEnd {
    # index of the first ';' at bracket depth 0 from $from
    param([string]$m, [int]$from)
    $d = 0
    for ($i = $from; $i -lt $m.Length; $i++) {
        $ch = $m[$i]
        if ($ch -eq '(' -or $ch -eq '{' -or $ch -eq '[') { $d++ }
        elseif ($ch -eq ')' -or $ch -eq '}' -or $ch -eq ']') { $d-- }
        elseif ($ch -eq ';' -and $d -le 0) { return $i }
    }
    return -1
}

$modifierRx = '\b(public|private|protected|internal|static|async|virtual|override|sealed|new|unsafe|partial|extern|abstract|readonly)\b'
$serverControlNames = @('McpServerStatus', 'McpToolSearch', 'McpToolsetControl', 'McpServerControl', 'GetLargeResult')
$neverConvertedClasses = @('CodeTransformTools', 'EditSnippetsTools', 'MigrationMetaTools')
$serverControlClasses = @('ServerStatusTools', 'McpToolSearchTools', 'ToolsetControlTools', 'ServerControlTools', 'LargeResultTools')   # RoslynSentinel.Server.Advanced/ServerControl

# ---- production scan ----------------------------------------------------------------------------------------
$toolProjDirs = Get-ChildItem $repoRoot -Directory -Filter 'RoslynSentinel.Tools.*' |
    Where-Object { $_.Name -notmatch '^RoslynSentinel\.Tools\.(PlanStepRunner)$' -and $_.Name -notmatch '^RoslynSentinel\.Tests' }
$toolProjDirs = @($toolProjDirs) + @(Get-Item (Join-Path $repoRoot 'RoslynSentinel.Server.Advanced/ServerControl'))   # server-control tool classes
$toolMethods = New-Object System.Collections.Generic.List[object]
$nonToolMethods = New-Object System.Collections.Generic.List[object]   # candidates for delegators
$toolClassFiles = @{}   # class -> set of files
$toolClassProject = @{}

foreach ($pd in $toolProjDirs) {
    $proj = ($pd.FullName.Substring($repoRoot.Length + 1) -split '[\\/]')[0] -replace '^RoslynSentinel\.', ''
    $files = Get-ChildItem $pd.FullName -Recurse -Filter *.cs -File | Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' }
    foreach ($f in $files) {
        $orig = [System.IO.File]::ReadAllText($f.FullName)
        if ($orig.IndexOf('McpServerToolType', [StringComparison]::Ordinal) -lt 0 -and $orig.IndexOf('McpServerTool', [StringComparison]::Ordinal) -lt 0) { }
        $m = [InvMasker]::Mask($orig)
        $rel = $f.FullName.Substring($repoRoot.Length + 1).Replace('\', '/')

        # classes and ranges
        $classes = @()
        foreach ($cm in [regex]::Matches($m, '\b(?:class|record|struct)\s+(\w+)')) {
            $brace = $m.IndexOf('{', $cm.Index)
            $semi = $m.IndexOf(';', $cm.Index)
            if ($brace -lt 0 -or ($semi -ge 0 -and $semi -lt $brace)) { continue }
            $end = Get-MatchEnd $m $brace
            if ($end -lt 0) { continue }
            $classes += [pscustomobject]@{ Name = $cm.Groups[1].Value; Start = $brace; End = $end; Decl = $cm.Index }
        }
        # tool types: [McpServerToolType] then next class
        $toolTypeNames = @{}
        foreach ($tm in [regex]::Matches($m, '\[\s*McpServerToolType\b[^\]]*\]')) {
            $next = $classes | Where-Object { $_.Decl -gt $tm.Index } | Sort-Object Decl | Select-Object -First 1
            if ($next) { $toolTypeNames[$next.Name] = $true }
        }
        foreach ($n in $toolTypeNames.Keys) {
            $toolClassProject[$n] = $proj
            if (-not $toolClassFiles.ContainsKey($n)) { $toolClassFiles[$n] = New-Object 'System.Collections.Generic.HashSet[string]' }
            [void]$toolClassFiles[$n].Add($rel)
        }

        # all methods: header regex, filtered to class-member depth
        $toolPositions = @{}
        foreach ($am in [regex]::Matches($m, '\[\s*McpServerTool\s*[(\]]')) {
            $attrOpen = $am.Index
            $cls = $classes | Where-Object { $_.Start -lt $attrOpen -and $_.End -gt $attrOpen } | Sort-Object Start -Descending | Select-Object -First 1
            # skip remaining attribute groups
            $attrEnd = Get-MatchEnd $m $attrOpen
            $p = $attrEnd + 1
            while ($true) {
                $ws = ([regex]'\G\s*\[').Match($m, $p)
                if (-not $ws.Success) { break }
                $p = (Get-MatchEnd $m ($ws.Index + $ws.Length - 1)) + 1
            }
            # the decl header up to the first '(' (generic methods: '<..>' before it)
            $paren = $m.IndexOf('(', $p)
            $header = $m.Substring($p, $paren - $p)
            $hm = [regex]::Match($header, '(\w+)\s*(<[^()]*>)?\s*$')
            $name = $hm.Groups[1].Value
            $retText = ($header.Substring(0, $hm.Index) -replace $modifierRx, ' ' -replace '\s+', ' ').Trim()
            $pend = Get-MatchEnd $m $paren
            $rest = $m.Substring($pend + 1, [Math]::Min(400, $m.Length - $pend - 1))
            $bm = [regex]::Match($rest, '^(\s*where\s[^={;]*?)?\s*(=>|\{)')
            $bodyStart = $pend + 1 + $bm.Index + $bm.Length - ($bm.Groups[2].Length)
            if ($bm.Groups[2].Value -eq '=>') {
                $bodyEnd = Get-StatementEnd $m $bodyStart
                $bodyText = $m.Substring($bodyStart + 2, $bodyEnd - $bodyStart - 2).Trim()
                $isExpr = $true
            } else {
                $bodyEnd = Get-MatchEnd $m $bodyStart
                $bodyText = $m.Substring($bodyStart + 1, $bodyEnd - $bodyStart - 1).Trim()
                $isExpr = $false
            }
            $toolPositions[$p] = $true
            $attrText = $orig.Substring($attrOpen, $attrEnd - $attrOpen + 1)
            $tn = [regex]::Match($attrText, 'Name\s*=\s*"([^"]*)"')
            $toolName = if ($tn.Success) { $tn.Groups[1].Value } else { '' }

            # return shape
            $shape = 'Plain'; $payload = $retText; $wrap = ''
            $inner = $retText
            $w = [regex]::Match($inner, '^(Task|ValueTask)<(.*)>$')
            if ($w.Success) { $wrap = $w.Groups[1].Value; $inner = $w.Groups[2].Value } elseif ($inner -eq 'Task' -or $inner -eq 'ValueTask') { $wrap = $inner; $inner = '' }
            $e = [regex]::Match($inner, '^SentinelCallToolResult<(.*)>$')
            if ($e.Success) { $shape = 'Envelope'; $payload = $e.Groups[1].Value } else { $payload = $inner }
            $flag = if ($payload -eq 'object' -or $payload -eq 'object?') { 'object' } elseif ($payload -eq 'string' -or $payload -eq 'string?') { 'string' } else { '' }

            # body kind
            $kind = 'BlockOther'
            $blockLambda = [regex]::IsMatch($bodyText, '=>\s*\{')
            if ($isExpr) {
                if ($bodyText -match '^ToolCall\s*\.\s*Run(Async)?\b') { $kind = if ($blockLambda) { 'ToolCallBlockLambda' } else { 'ForwarderExpr' } } else { $kind = 'ExprOther' }
            } else {
                $rm = [regex]::Match($bodyText, '^return\s+(ToolCall\s*\.\s*Run(?:Async)?\s*\()')
                if ($rm.Success) {
                    $open = $rm.Length - 1
                    $close = Get-MatchEnd $bodyText $open
                    $after = if ($close -ge 0) { $bodyText.Substring($close + 1).Trim() } else { 'x' }
                    if ($after -eq ';' -and -not $blockLambda) { $kind = 'ForwarderReturn' } elseif ($after -eq ';') { $kind = 'ToolCallBlockLambda' } else { $kind = 'BlockUsesToolCall' }
                } elseif ($bodyText -match 'ToolCall\s*\.\s*Run(Async)?\b') { $kind = 'BlockUsesToolCall' }
            }
            $origBody = $orig.Substring($bodyStart, [Math]::Max(0, [Math]::Min($bodyEnd - $bodyStart, 4000)))
            $innerCall = ''
            $lm = [regex]::Match($origBody, '=>\s*(?:await\s+)?([\w\.\?\!]+\s*(?:<[^>()]*>)?\s*\()')
            if ($lm.Success -and $kind -like 'Forwarder*') {
                $im = [regex]::Matches($origBody, '=>\s*(?:await\s+)?([\w\.\?\!]+)\s*(?:<[^>()]*>)?\s*\(')
                if ($im.Count -gt 0) { $innerCall = $im[$im.Count - 1].Groups[1].Value }
            }
            $line = ($orig.Substring(0, $p).Split("`n")).Count
            $toolMethods.Add([pscustomobject]@{
                Project = $proj; Class = if ($cls) { $cls.Name } else { '' }; Method = $name; ToolName = $toolName
                ReturnType = $retText; Shape = $shape; Wrapper = $wrap; Payload = $payload; PayloadFlag = $flag
                BodyKind = $kind; InnerCall = $innerCall
                IsToolType = [bool]($cls -and $toolTypeNames.ContainsKey($cls.Name))
                File = $rel; Line = $line
            })
        }

        # non-tool public/internal methods inside any class, class-member depth (candidate delegators)
        foreach ($mm in [regex]::Matches($m, '(?m)^[ \t]*(?:public|internal|protected)\s+(?:static\s+|async\s+|virtual\s+|override\s+|new\s+)*[\w<>\[\]\?\.,\s]+?\s+(\w+)\s*(?:<[^()]*>)?\s*\(')) {
            $nm = $mm.Groups[1].Value
            $paren = $mm.Index + $mm.Length - 1
            $cls = $classes | Where-Object { $_.Start -lt $paren -and $_.End -gt $paren } | Sort-Object Start -Descending | Select-Object -First 1
            if (-not $cls) { continue }
            # direct member of the class: nothing but whitespace/attributes between the preceding ; { } and the match
            $before = $m.Substring($cls.Start + 1, $mm.Index - $cls.Start - 1)
            $depth = 0; foreach ($ch in $before.ToCharArray()) { if ($ch -eq '{') { $depth++ } elseif ($ch -eq '}') { $depth-- } }
            if ($depth -ne 0) { continue }
            # attribute on previous lines?
            $pre = $m.Substring([Math]::Max(0, $mm.Index - 400), [Math]::Min(400, $mm.Index))
            $isTool = $false
            if ($toolMethods | Where-Object { $_.File -eq $rel -and $_.Method -eq $nm }) { $isTool = $true }
            if ($isTool) { continue }
            $pend = Get-MatchEnd $m $paren
            if ($pend -lt 0) { continue }
            $rest = $m.Substring($pend + 1, [Math]::Min(300, $m.Length - $pend - 1))
            $bm = [regex]::Match($rest, '^(\s*where\s[^={;]*?)?\s*(=>|\{)')
            if (-not $bm.Success) { continue }
            $bs = $pend + 1 + $bm.Index + $bm.Length - $bm.Groups[2].Length
            if ($bm.Groups[2].Value -eq '=>') { $be = Get-StatementEnd $m $bs; $bt = $m.Substring($bs + 2, $be - $bs - 2).Trim() }
            else { $be = Get-MatchEnd $m $bs; $bt = $m.Substring($bs + 1, $be - $bs - 1).Trim() }
            $nonToolMethods.Add([pscustomobject]@{ Project = $proj; Class = $cls.Name; Method = $nm; File = $rel; Body = $bt; FileMasked = $m })
        }
    }
}

# keep only methods in real tool types (report others)
$orphans = @($toolMethods | Where-Object { -not $_.IsToolType })
$tools = @($toolMethods | Where-Object { $_.IsToolType })
$classNames = @($tools | Select-Object -ExpandProperty Class -Unique | Sort-Object)
$toolMethodNames = @{}
foreach ($t in $tools) { if (-not $toolMethodNames.ContainsKey($t.Method)) { $toolMethodNames[$t.Method] = New-Object System.Collections.Generic.List[string] }; $toolMethodNames[$t.Method].Add($t.Class) }

# ---- delegators ---------------------------------------------------------------------------------------------
$delegators = New-Object System.Collections.Generic.List[object]
foreach ($c in $nonToolMethods) {
    $b = $c.Body -replace '\bawait\s+', '' -replace '^return\s+', ''
    $b = $b.Trim()
    if ($b.TrimEnd(';') -match ';') { continue }
    $cm = [regex]::Match($b, '^([\w\.\?\!]+?)\.(\w+)\s*(?:<[^()]*>)?\s*\(')
    if (-not $cm.Success) { continue }
    $callee = $cm.Groups[2].Value
    if (-not $toolMethodNames.ContainsKey($callee)) { continue }
    $prefix = ($cm.Groups[1].Value -split '\.')[0]
    $targets = @($toolMethodNames[$callee] | Select-Object -Unique)
    $target = ''
    $tm = [regex]::Match($c.FileMasked, '\b(' + (($classNames | ForEach-Object { [regex]::Escape($_) }) -join '|') + ')\s+' + [regex]::Escape($prefix) + '\b')
    if ($tm.Success -and $targets -contains $tm.Groups[1].Value) { $target = $tm.Groups[1].Value }
    elseif ($targets.Count -eq 1) { $target = $targets[0] }
    else { $target = '?(' + ($targets -join '|') + ')' }
    if ($target -eq $c.Class -and $callee -eq $c.Method) { continue }
    $delegators.Add([pscustomobject]@{ Project = $c.Project; Class = $c.Class; Method = $c.Method; File = $c.File; TargetClass = $target; TargetMethod = $callee })
}
foreach ($d in $delegators) {
    if ($toolClassFiles.ContainsKey($d.TargetClass)) { }
}
$delegators = @($delegators | Sort-Object Class, Method)
# distinct delegator files per target class
$delegFilesByTarget = @{}
foreach ($d in $delegators) {
    if (-not $delegFilesByTarget.ContainsKey($d.TargetClass)) { $delegFilesByTarget[$d.TargetClass] = New-Object 'System.Collections.Generic.HashSet[string]' }
    [void]$delegFilesByTarget[$d.TargetClass].Add($d.File)
}

# ---- test projects ------------------------------------------------------------------------------------------
$testDirs = Get-ChildItem $repoRoot -Directory -Filter 'RoslynSentinel.Tests*'
$refs = @{}   # project dir name -> direct ProjectReference names
foreach ($td in $testDirs) {
    $cs = Get-ChildItem $td.FullName -Filter *.csproj -File | Select-Object -First 1
    $list = @()
    if ($cs) { foreach ($rm in [regex]::Matches([System.IO.File]::ReadAllText($cs.FullName), 'ProjectReference\s+Include="[^"]*?([\w\.]+)\.csproj"')) { $list += $rm.Groups[1].Value } }
    $refs[$td.Name] = $list
}
function Test-ReferencesTransitively {
    param([string]$From, [string]$Target, [hashtable]$Seen)
    if (-not $refs.ContainsKey($From)) { return $false }
    foreach ($r in $refs[$From]) {
        if ($r -eq $Target) { return $true }
        if (-not $Seen.ContainsKey($r)) { $Seen[$r] = $true; if (Test-ReferencesTransitively $r $Target $Seen) { return $true } }
    }
    return $false
}
$supportBasic = 'RoslynSentinel.Tests.Support.Basic'
$testProjInfo = @()
foreach ($td in $testDirs) {
    $direct = $refs[$td.Name] -contains $supportBasic
    $trans = $direct -or (Test-ReferencesTransitively $td.Name $supportBasic @{})
    $testProjInfo += [pscustomobject]@{ TestProject = ($td.Name -replace '^RoslynSentinel\.', ''); DirectSupportBasicRef = $direct; TransitiveSupportBasicRef = $trans; HasCsproj = [bool](Get-ChildItem $td.FullName -Filter *.csproj -File) }
}

# per class method-name regex (tool methods + delegators)
$classRx = @{}
foreach ($cn in $classNames) {
    $names = @($tools | Where-Object Class -eq $cn | ForEach-Object Method) + @($delegators | Where-Object Class -eq $cn | ForEach-Object Method) | Select-Object -Unique
    $classRx[$cn] = [regex]::new('\.(' + (($names | ForEach-Object { [regex]::Escape($_) }) -join '|') + ')\s*(?:<[^<>()]*>)?\s*\(', 'Compiled')
}
$callSites = New-Object System.Collections.Generic.List[object]
foreach ($td in $testDirs) {
    $tp = $td.Name -replace '^RoslynSentinel\.', ''
    $files = Get-ChildItem $td.FullName -Recurse -Filter *.cs -File | Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' }
    foreach ($f in $files) {
        $orig = [System.IO.File]::ReadAllText($f.FullName)
        $hit = @($classNames | Where-Object { $orig.IndexOf($_, [StringComparison]::Ordinal) -ge 0 })
        if ($hit.Count -eq 0) { continue }
        $lines = [InvMasker]::Mask($orig).Split("`n")
        $rel = $f.FullName.Substring($repoRoot.Length + 1).Replace('\', '/')
        foreach ($cn in $hit) {
            $rx = $classRx[$cn]
            for ($i = 0; $i -lt $lines.Length; $i++) {
                $mt = $rx.Match($lines[$i])
                if ($mt.Success) { $callSites.Add([pscustomobject]@{ Class = $cn; TestProject = $tp; File = $rel; Line = $i + 1; Method = $mt.Groups[1].Value }) }
            }
        }
    }
}

# ---- slices -------------------------------------------------------------------------------------------------
$groups = [ordered]@{
    'S-A' = @('CoreRefactoringTools', 'RefactoringExtractionDocsTools', 'RefactoringSignatureTools', 'RefactoringStructuralTools', 'DeclarationTools', 'ParameterEditTools', 'TypedMemberTools', 'TypePlacementTools', 'NamedArgumentsTools', 'QualifyCrefsTools', 'SemanticFindReplaceTools', 'TestCategoryTaggingTools', 'DocumentationTools')
    'S-B' = @('WorkspaceReadNavigationTools', 'WorkspaceTools', 'SymbolNavigationTools', 'SymbolRelationshipTools', 'WholeFileWriteTools', 'GitTools', 'GitRemoteTools', 'AdminTools')
    'S-C' = @('AdvancedRefactoringTools', 'IntelligenceTools', 'QualityTools', 'ScanTools', 'GenerationTools', 'SubAgentTools', 'SubAgentEvalTools')
    'S-D' = @('CommentingTools', 'AsyncifyTools')
}
function Get-GroupOf([string]$cn) {
    foreach ($g in $groups.Keys) { if ($groups[$g] -contains $cn) { return $g } }
    if ($neverConvertedClasses -contains $cn) { return 'never-converted' }
    if ($serverControlClasses -contains $cn) { return 'server-control' }
    return 'unassigned'
}
function Test-ServerControl($t) { return ($serverControlNames -contains $t.ToolName) -or ($serverControlNames -contains ($t.Method -replace 'Tool$', '')) }

$classRows = @()
foreach ($cn in $classNames) {
    $tm = @($tools | Where-Object Class -eq $cn)
    $cs = @($callSites | Where-Object Class -eq $cn)
    $dl = @($delegators | Where-Object Class -eq $cn)
    $csFiles = @($cs | Select-Object -ExpandProperty File -Unique)
    $csLines = @($cs | ForEach-Object { $_.File + ':' + $_.Line } | Select-Object -Unique)
    $row = [ordered]@{
        Class = $cn; Project = $toolClassProject[$cn]; Group = (Get-GroupOf $cn); ToolMethods = $tm.Count
        ServerControlTools = @($tm | Where-Object { Test-ServerControl $_ }).Count
        Envelope = @($tm | Where-Object Shape -eq 'Envelope').Count; Plain = @($tm | Where-Object Shape -eq 'Plain').Count
        ForwarderExpr = @($tm | Where-Object BodyKind -eq 'ForwarderExpr').Count; ForwarderReturn = @($tm | Where-Object BodyKind -eq 'ForwarderReturn').Count
        ToolCallBlockLambda = @($tm | Where-Object BodyKind -eq 'ToolCallBlockLambda').Count; BlockUsesToolCall = @($tm | Where-Object BodyKind -eq 'BlockUsesToolCall').Count
        ExprOther = @($tm | Where-Object BodyKind -eq 'ExprOther').Count; BlockOther = @($tm | Where-Object BodyKind -eq 'BlockOther').Count
        DelegatorsToThis = @($delegators | Where-Object TargetClass -eq $cn).Count; DelegatorsIn = $dl.Count
        CallSiteFiles = $csFiles.Count; CallSiteLines = $csLines.Count
    }
    foreach ($tp in ($testProjInfo | Sort-Object TestProject)) {
        $pcs = @($cs | Where-Object TestProject -eq $tp.TestProject)
        $row['F:' + $tp.TestProject] = @($pcs | Select-Object -ExpandProperty File -Unique).Count
        $row['L:' + $tp.TestProject] = @($pcs | ForEach-Object { $_.File + ':' + $_.Line } | Select-Object -Unique).Count
    }
    $classRows += [pscustomobject]$row
}

# per-class sets for slicing
function Get-ClassSets([string]$cn) {
    $files = New-Object 'System.Collections.Generic.HashSet[string]'
    $lines = New-Object 'System.Collections.Generic.HashSet[string]'
    $projs = New-Object 'System.Collections.Generic.HashSet[string]'
    if ($toolClassFiles.ContainsKey($cn)) { foreach ($x in $toolClassFiles[$cn]) { [void]$files.Add($x) } }
    if ($delegFilesByTarget.ContainsKey($cn)) { foreach ($x in $delegFilesByTarget[$cn]) { [void]$files.Add($x) } }
    foreach ($d in ($delegators | Where-Object { $_.TargetClass -eq $cn -or $_.Class -eq $cn })) { [void]$files.Add($d.File); [void]$projs.Add($d.Project) }
    [void]$projs.Add($toolClassProject[$cn])
    $convert = @($tools | Where-Object { $_.Class -eq $cn -and -not (Test-ServerControl $_) }).Count
    foreach ($s in ($callSites | Where-Object Class -eq $cn)) { [void]$files.Add($s.File); [void]$lines.Add($s.File + ':' + $s.Line); [void]$projs.Add($s.TestProject) }
    return [pscustomobject]@{ Class = $cn; Files = $files; Lines = $lines; Projects = $projs; Convert = $convert }
}
$groupRows = @(); $sliceRows = @()
$limits = @{ Files = 25; CallSites = 100; Projects = 3 }
foreach ($g in $groups.Keys) {
    $present = @($groups[$g] | Where-Object { $classNames -contains $_ })
    $sets = @($present | ForEach-Object { Get-ClassSets $_ })
    $uf = New-Object 'System.Collections.Generic.HashSet[string]'; $ul = New-Object 'System.Collections.Generic.HashSet[string]'; $up = New-Object 'System.Collections.Generic.HashSet[string]'; $tpOnly = New-Object 'System.Collections.Generic.HashSet[string]'
    $conv = 0; $tmCount = 0; $testFiles = New-Object 'System.Collections.Generic.HashSet[string]'
    foreach ($s in $sets) {
        $uf.UnionWith($s.Files); $ul.UnionWith($s.Lines); $up.UnionWith($s.Projects); $conv += $s.Convert
        foreach ($l in $s.Lines) { [void]$testFiles.Add(($l -split ':')[0]) }
        foreach ($cs in ($callSites | Where-Object Class -eq $s.Class)) { [void]$tpOnly.Add($cs.TestProject) }
    }
    $tmCount = @($tools | Where-Object { $present -contains $_.Class }).Count
    $groupRows += [pscustomobject]@{ Group = $g; Classes = $present.Count; ToolMethods = $tmCount; ToMigrate = $conv; TestFiles = $testFiles.Count; TestLines = $ul.Count; TestProjects = $tpOnly.Count; ProjectsTouched = $up.Count; TotalFiles = $uf.Count; Missing = (($groups[$g] | Where-Object { $classNames -notcontains $_ }) -join ',') }
    # first-fit decreasing by call sites
    $slices = New-Object System.Collections.Generic.List[object]
    foreach ($s in ($sets | Sort-Object { $_.Lines.Count + $_.Convert } -Descending)) {
        $placed = $false
        foreach ($sl in $slices) {
            $f = New-Object 'System.Collections.Generic.HashSet[string]' (,$sl.Files); $f.UnionWith($s.Files)
            $l = New-Object 'System.Collections.Generic.HashSet[string]' (,$sl.Lines); $l.UnionWith($s.Lines)
            $p = New-Object 'System.Collections.Generic.HashSet[string]' (,$sl.Projects); $p.UnionWith($s.Projects)
            if ($f.Count -le $limits.Files -and ($l.Count + $sl.Convert + $s.Convert) -le $limits.CallSites -and $p.Count -le $limits.Projects) {
                $sl.Files = $f; $sl.Lines = $l; $sl.Projects = $p; $sl.Convert += $s.Convert; $sl.Classes += $s.Class; $placed = $true; break
            }
        }
        if (-not $placed) {
            $slices.Add([pscustomobject]@{ Files = New-Object 'System.Collections.Generic.HashSet[string]' (,$s.Files); Lines = New-Object 'System.Collections.Generic.HashSet[string]' (,$s.Lines); Projects = New-Object 'System.Collections.Generic.HashSet[string]' (,$s.Projects); Convert = $s.Convert; Classes = @($s.Class) })
        }
    }
    $k = 0
    foreach ($sl in $slices) {
        $k++
        $over = ($sl.Files.Count -gt $limits.Files) -or (($sl.Lines.Count + $sl.Convert) -gt $limits.CallSites) -or ($sl.Projects.Count -gt $limits.Projects)
        $sliceRows += [pscustomobject]@{ Slice = "$g$k"; Classes = ($sl.Classes -join ' '); Files = $sl.Files.Count; CallSites = $sl.Lines.Count + $sl.Convert; Projects = $sl.Projects.Count; ProjectList = ($sl.Projects | Sort-Object) -join ' '; ExceedsTier = $over }
    }
}

# ---- write ---------------------------------------------------------------------------------------------------
$tools | Select-Object Project, Class, Method, ToolName, ReturnType, Shape, Wrapper, Payload, PayloadFlag, BodyKind, InnerCall, File, Line |
    Sort-Object Project, Class, Line | Export-Csv (Join-Path $OutDir 'tool-methods.csv') -NoTypeInformation -Encoding UTF8
$delegators | Export-Csv (Join-Path $OutDir 'delegators.csv') -NoTypeInformation -Encoding UTF8
$callSites | Sort-Object Class, TestProject, File, Line | Export-Csv (Join-Path $OutDir 'test-call-sites.csv') -NoTypeInformation -Encoding UTF8
$classRows | Export-Csv (Join-Path $OutDir 'class-summary.csv') -NoTypeInformation -Encoding UTF8
$groupRows | Export-Csv (Join-Path $OutDir 'group-summary.csv') -NoTypeInformation -Encoding UTF8
$sliceRows | Export-Csv (Join-Path $OutDir 'proposed-slices.csv') -NoTypeInformation -Encoding UTF8
$testProjInfo | Export-Csv (Join-Path $OutDir 'test-projects.csv') -NoTypeInformation -Encoding UTF8

if (-not $Quiet) {
    "Tool methods: $($tools.Count)  (orphans outside [McpServerToolType]: $($orphans.Count))"
    "By shape:"; $tools | Group-Object Shape | ForEach-Object { "  $($_.Name): $($_.Count)" }
    "By body kind:"; $tools | Group-Object BodyKind | ForEach-Object { "  $($_.Name): $($_.Count)" }
    "Payload flags:"; $tools | Where-Object PayloadFlag | Group-Object PayloadFlag | ForEach-Object { "  $($_.Name): $($_.Count)" }
    "Delegators: $($delegators.Count)"
    "Per class (class, project, group, tools, delegators-to, call-site files, call-site lines):"
    $classRows | Sort-Object Group, Class | Format-Table Class, Project, Group, ToolMethods, DelegatorsToThis, CallSiteFiles, CallSiteLines -AutoSize | Out-String -Width 200
    "Groups:"; $groupRows | Format-Table -AutoSize | Out-String -Width 250
    "Test projects without Tests.Support.Basic reference (direct / transitive):"
    $testProjInfo | Where-Object { -not $_.DirectSupportBasicRef } | Format-Table TestProject, DirectSupportBasicRef, TransitiveSupportBasicRef -AutoSize | Out-String -Width 200
    "Proposed slices (limits: $($limits.Files) files, $($limits.CallSites) call sites, $($limits.Projects) projects):"
    $sliceRows | Format-Table Slice, Classes, Files, CallSites, Projects, ExceedsTier -AutoSize -Wrap | Out-String -Width 250
    "CSVs in $OutDir"
}
