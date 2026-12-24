<#
.SYNOPSIS
    One-off rewrite of the mechanical TestCall.Run sites of one test project. Delete it with TestCall.
.DESCRIPTION
    Reads each .cs file, rewrites every site whose result use it understands, and writes the file back through a
    private server's WriteFile, which rejects a write that adds a compiler error.
      success site: the call returns the payload; SuccessData reads the variable; IsError False becomes a payload
                    IsError assert, or ServiceError.IsError where the compiler says the payload has no IsError.
      failure site: TestCall.Run becomes ServiceError.Expect(Async); ErrorData reads the variable.
    Every other site is left alone and listed in <ReportDir>\skipped-<project>.csv. written-<project>.txt lists the
    files changed (commit those), removed-<project>.csv every assert removed.
    Needs RoslynSentinel.Tests.Support.Basic/ServiceError.cs. Safe to rerun.
.EXAMPLE
    ./scripts/rewrite-testcall.ps1 -Project RoslynSentinel.Tests.Services.Basic -ReportDir <scratch folder>
#>
param(
    [Parameter(Mandatory)][string]$Project,
    [Parameter(Mandatory)][string]$ReportDir,
    [string]$RepoRoot = (Split-Path $PSScriptRoot -Parent),
    [string]$ScriptsDir = $PSScriptRoot
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Net.Http
Add-Type -Path (Join-Path $PSHOME 'Microsoft.CodeAnalysis.dll')
Add-Type -Path (Join-Path $PSHOME 'Microsoft.CodeAnalysis.CSharp.dll')
. (Join-Path $ScriptsDir 'roslynsentinel-playbook.ps1')
New-Item -ItemType Directory -Force -Path $ReportDir | Out-Null

function Tn($n) { if ($n) { $n.GetType().Name -replace 'Syntax$', '' } }
function Up($n) { while ((Tn $n.Parent) -in 'PostfixUnaryExpression', 'ParenthesizedExpression') { $n = $n.Parent }; $n }

# The Assert call argument that holds the node: the subject, the constraint, or a message.
function Get-Role($node) {
    for ($n = $node; $n; $n = $n.Parent) {
        if ((Tn $n) -eq 'Argument' -and (Tn $n.Parent.Parent) -eq 'InvocationExpression') {
            $inv = $n.Parent.Parent
            $m = $inv.Expression.ToString()
            if ($m -match '^(Assert|ClassicAssert)\.') {
                $i = $inv.ArgumentList.Arguments.IndexOf($n)
                if ($i -eq 0) {
                    $c = if ($inv.ArgumentList.Arguments.Count -gt 1) { $inv.ArgumentList.Arguments[1].ToString() } else { '' }
                    return @{ role = 'subject'; method = $m; constraint = $c; subject = $n.Expression.ToString(); arg = $n; inv = $inv }
                }
                if ($m -match 'That$' -and $i -eq 1) { return @{ role = 'constraint' } }
                if ($m -match 'Are(Equal|Same)|AreNot' -and $i -eq 1) { return @{ role = 'constraint' } }
                return @{ role = 'message'; arg = $n; inv = $inv }
            }
        }
        if ((Tn $n) -match 'Statement$') { break }
    }
    @{ role = 'plain' }
}

$stats = @{ success = 0; failure = 0; skipped = 0; filesWritten = 0; filesRejected = 0; assertsRemoved = 0; messagesRemoved = 0; wrappersConverted = 0; wrapperCallers = 0; wrappersLeft = 0; isErrorKept = 0; isErrorViaHelper = 0 }
$skips = [System.Collections.Generic.List[object]]::new()
$rejects = [System.Collections.Generic.List[object]]::new()
$removed = [System.Collections.Generic.List[object]]::new()
$written = [System.Collections.Generic.List[string]]::new()
$wrapperReasons = @{}
# Appended to every payload IsError assert the script writes, so a rejected write can be traced back to them.
$marker = '/*testcall-rewrite*/'

# How one call whose result lands in a local is rewritten: a TestCall.Run call, or a call of a converted wrapper.
# Returns @{ reason = <why it is left> } or @{ mode; edits; removedA; removedM }.
function Get-Site($inv, [string]$text, [bool]$isWrapperCall) {
    $node = $inv; $awaited = $false
    while ((Tn $node.Parent) -in 'AwaitExpression', 'ParenthesizedExpression', 'PostfixUnaryExpression') {
        if ((Tn $node.Parent) -eq 'AwaitExpression') { $awaited = $true }
        $node = $node.Parent
    }
    if ((Tn $node.Parent) -ne 'EqualsValueClause' -or (Tn $node.Parent.Parent) -ne 'VariableDeclarator') { return @{ reason = 'not-a-local' } }
    $decl = $node.Parent.Parent
    $var = $decl.Identifier.ValueText
    $scope = $decl
    while ($scope -and (Tn $scope) -notin 'Block', 'CompilationUnit', 'SwitchSection') { $scope = $scope.Parent }

    $uses = [System.Collections.Generic.List[object]]::new()
    $polarity = ''; $succ = $false; $fail = $false; $nullSafeError = $false
    foreach ($id in $scope.DescendantNodes()) {
        if ((Tn $id) -ne 'IdentifierName' -or $id.Identifier.ValueText -ne $var -or $id.SpanStart -le $decl.Span.End) { continue }
        if ((Tn $id.Parent) -eq 'MemberAccessExpression' -and $id.Parent.Name -eq $id) { continue }
        $t = Up $id
        $p = $t.Parent
        if ((Tn $p) -eq 'MemberAccessExpression' -and $p.Expression -eq $t) { $member = $p.Name.Identifier.ValueText; $access = $p }
        elseif ((Tn $p) -eq 'ConditionalAccessExpression' -and $p.Expression -eq $t -and $p.WhenNotNull.ToString() -match '^\.(\w+)') { $member = $Matches[1]; $access = $p }
        else { return @{ reason = 'escapes' } }
        if ($member -notin 'IsError', 'SuccessData', 'ErrorData') { return @{ reason = 'envelope-member' } }
        if ((Tn $access) -eq 'ConditionalAccessExpression') { return @{ reason = 'conditional-on-result' } }
        $role = Get-Role $access
        $uses.Add(@{ member = $member; access = $access; role = $role })
        # A test that null-tests the error inside an expression (ErrorData?.X, ErrorData == null || ...) accepts either outcome.
        if ($member -eq 'ErrorData' -and ((Tn $access.Parent) -in 'ConditionalAccessExpression', 'IsPatternExpression' -or
                ((Tn $access.Parent) -eq 'BinaryExpression' -and $access.Parent.OperatorToken.ValueText -in '==', '!='))) { $nullSafeError = $true }
        if ($role.role -eq 'message') { continue }
        if ($member -eq 'SuccessData') { $succ = $true; continue }
        if ($member -eq 'ErrorData') {
            # Only a null check of ErrorData itself sets the polarity; an assert on something under it reads a failure.
            $whole = Test-Whole $role $var $member
            if ($whole -and $role.constraint -match '^Is\.Null$') { $polarity += 'S' }
            elseif ($whole -and $role.constraint -match '^Is\.Not\.Null$') { $polarity += 'F' }
            else { $fail = $true }
            continue
        }
        $truth = if ($role.constraint -match '^Is\.(Not\.True|False)\b') { $false }
        elseif ($role.constraint -match '^Is\.(Not\.False|True)\b') { $true }
        elseif ($role.method -match 'IsFalse|\.False$') { $false }
        elseif ($role.method -match 'IsTrue|\.True$') { $true }
        elseif ($role.role -eq 'subject' -and $role.constraint -notmatch '^(Is|Has|Does)\.') { $true }
        else { $null }
        if ($null -eq $truth) { return @{ reason = 'odd-iserror' } }
        if ($role.subject -match '^!') { $truth = -not $truth }
        $polarity += if ($truth) { 'F' } else { 'S' }
    }
    $isF = $polarity.Contains('F'); $isS = $polarity.Contains('S')
    if (($isS -and ($isF -or $fail)) -or ($isF -and $succ) -or ($succ -and $fail -and -not $isS -and -not $isF)) { return @{ reason = 'mixed' } }
    # No polarity assert and a null-safe error read: the test accepts either outcome, so a person rewrites it.
    if (-not $isF -and -not $isS -and $nullSafeError) { return @{ reason = 'either-outcome' } }
    $mode = if ($isS) { 'success' } elseif ($isF -or $fail) { 'failure' } elseif ($succ) { 'success' } elseif ($uses.Count -eq 0) { 'unused' } else { 'no-polarity' }
    if ($mode -in 'unused', 'no-polarity') { return @{ reason = $mode } }

    $local = [System.Collections.Generic.List[object]]::new()
    if ($isWrapperCall) {
        if ($mode -eq 'failure') {
            $name = if ($awaited) { 'ServiceError.ExpectAsync' } else { 'ServiceError.Expect' }
            $local.Add(@{ s = $inv.SpanStart; e = $inv.SpanStart; t = "$name(() => " })
            $local.Add(@{ s = $inv.Span.End; e = $inv.Span.End; t = ')' })
        }
    }
    elseif ($mode -eq 'failure') {
        $name = if ($awaited) { 'ServiceError.ExpectAsync' } else { 'ServiceError.Expect' }
        $target = $inv.Expression
        if ((Tn $target.Name) -eq 'GenericName') { $name += $target.Name.TypeArgumentList.ToString() }
        $local.Add(@{ s = $target.SpanStart; e = $target.Span.End; t = $name })
    }
    else {
        $strip = Get-Strip $inv $awaited
        if (-not $strip) { return @{ reason = 'success-block-or-method-group' } }
        $local.AddRange($strip)
    }
    if ((Tn $decl.Parent.Type) -ne 'IdentifierName' -or $decl.Parent.Type.ToString() -ne 'var') {
        $local.Add(@{ s = $decl.Parent.Type.SpanStart; e = $decl.Parent.Type.Span.End; t = 'var' })
    }

    $removedA = [System.Collections.Generic.List[object]]::new(); $removedM = 0; $keptIsError = $false
    foreach ($u in $uses) {
        $r = $u.role
        $own = if ($mode -eq 'success') { 'SuccessData' } else { 'ErrorData' }
        # An assert is removed only when its whole subject is the member the rewrite makes redundant.
        $whole = $r.role -eq 'subject' -and (Test-Whole $r $var $u.member)
        if ($r.role -eq 'subject' -and $u.member -eq 'IsError' -and -not $whole) { return @{ reason = 'compound-iserror' } }
        $redundantNullCheck = $u.member -eq 'ErrorData' -and (($mode -eq 'success' -and $r.constraint -match '^Is\.Null$') -or ($mode -eq 'failure' -and $r.constraint -match '^Is\.Not\.Null$'))
        $drop = $whole -and ($u.member -eq 'IsError' -or $redundantNullCheck)
        if ($drop) {
            $st = $r.inv.Parent
            if ((Tn $st) -ne 'ExpressionStatement' -or (Tn $st.Parent) -notin 'Block', 'SwitchSection') { return @{ reason = 'assert-not-a-statement' } }
            if ($mode -eq 'success' -and $u.member -eq 'IsError' -and -not $keptIsError) {
                $local.Add(@{ s = $st.SpanStart; e = $st.Span.End; t = "Assert.That($var.IsError, Is.False); $marker" })
                $keptIsError = $true
                continue
            }
            $s = $st.SpanStart; while ($s -gt 0 -and $text[$s - 1] -in ' ', "`t") { $s-- }
            $e = $st.Span.End; while ($e -lt $text.Length -and $text[$e] -in ' ', "`t", "`r") { $e++ }
            if ($e -lt $text.Length -and $text[$e] -eq "`n") { $e++ }
            $local.Add(@{ s = $s; e = $e; t = '' })
            $removedA.Add(@{ line = $st.GetLocation().GetLineSpan().StartLinePosition.Line + 1; text = $st.ToString() })
        }
        elseif ($u.member -eq $own) {
            $x = Up $u.access
            $local.Add(@{ s = $x.SpanStart; e = $x.Span.End; t = $var })
        }
        elseif ($r.role -eq 'message') {
            $arguments = $r.inv.ArgumentList.Arguments
            $i = $arguments.IndexOf($r.arg)
            $local.Add(@{ s = $arguments[$i - 1].Span.End; e = $r.arg.Span.End; t = '' }); $removedM++
        }
        else { return @{ reason = 'other-side-use' } }
    }
    @{ mode = $mode; edits = $local; removedA = $removedA; removedM = $removedM }
}

# True when the assert's whole subject is that member of the result, negated or null-forgiven at most.
function Test-Whole($role, [string]$var, [string]$member) {
    $role.role -eq 'subject' -and $role.subject -match "^!?\s*$([regex]::Escape($var))\s*\.\s*$member!?$"
}

# The two edits that reduce TestCall.Run(() => body) to body, or $null when the argument is not an expression lambda.
function Get-Strip($inv, [bool]$awaited) {
    $arg = $inv.ArgumentList.Arguments[0].Expression
    if ((Tn $arg) -ne 'ParenthesizedLambdaExpression' -or -not $arg.ExpressionBody) { return $null }
    $body = $arg.ExpressionBody
    if ($awaited -and (Tn $body) -eq 'AwaitExpression') { $body = $body.Expression }
    $paren = (Tn $body) -notin 'InvocationExpression', 'AwaitExpression'
    @{ s = $inv.SpanStart; e = $body.SpanStart; t = $(if ($paren) { '(' } else { '' }) }
    @{ s = $body.Span.End; e = $inv.Span.End; t = $(if ($paren) { ')' } else { '' }) }
}

function Test-TestCall($n) { (Tn $n) -eq 'InvocationExpression' -and $n.Expression.ToString() -match '^TestCall\s*\.\s*Run' }

# A private method that only returns TestCall.Run(() => x): the call, and the return type to reduce. Else $null.
function Get-Wrapper($method) {
    if ($method.Modifiers.ToString() -match '\b(public|internal|protected)\b') { return $null }
    if ($method.Parent.Modifiers.ToString() -match '\bpartial\b') { return $null }
    $value = if ($method.ExpressionBody) { $method.ExpressionBody.Expression }
    elseif ($method.Body -and $method.Body.Statements.Count -eq 1 -and (Tn $method.Body.Statements[0]) -eq 'ReturnStatement') { $method.Body.Statements[0].Expression }
    if (-not $value) { return $null }
    $awaited = (Tn $value) -eq 'AwaitExpression'
    if ($awaited) { $value = $value.Expression }
    if (-not (Test-TestCall $value)) { return $null }
    if ($method.ReturnType.ToString() -notmatch '^(Task<)?SentinelCallToolResult<(.+?)>(>)?$') { return $null }
    $inner = $Matches[2]
    $isTask = $method.ReturnType.ToString().StartsWith('Task<')
    @{ call = $value; awaited = $awaited; returns = $(if ($isTask) { "Task<$inner>" } else { $inner }) }
}

# Returns the rewritten text of one file, or $null when nothing changes. With -Wrappers, a private wrapper is converted
# together with all its callers, or not at all.
function Convert-File([string]$text, [string]$relative, [bool]$Wrappers) {
    $root = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($text).GetRoot()
    $nodes = @($root.DescendantNodes())
    $edits = [System.Collections.Generic.List[object]]::new()
    $done = @{}
    function LineOf($n) { $n.GetLocation().GetLineSpan().StartLinePosition.Line + 1 }
    function Count($site) {
        $script:stats[$site.mode]++; $script:stats.assertsRemoved += $site.removedA.Count; $script:stats.messagesRemoved += $site.removedM
        foreach ($a in $site.removedA) { $script:removed.Add([pscustomobject]@{ file = $relative; line = $a.line; text = $a.text }) }
    }
    function Skip($n, $why) { $script:stats.skipped++; $script:skips.Add([pscustomobject]@{ file = $relative; line = (LineOf $n); reason = $why }) }

    if ($Wrappers) {
        foreach ($method in @($nodes | Where-Object { (Tn $_) -eq 'MethodDeclaration' })) {
            $wrapper = Get-Wrapper $method
            if (-not $wrapper) { continue }
            $name = $method.Identifier.ValueText
            if (@($nodes | Where-Object { (Tn $_) -eq 'MethodDeclaration' -and $_.Identifier.ValueText -eq $name }).Count -gt 1) { continue }
            $refs = @($nodes | Where-Object { (Tn $_) -eq 'IdentifierName' -and $_.Identifier.ValueText -eq $name })
            $sites = [System.Collections.Generic.List[object]]::new()
            $why = $null
            foreach ($ref in $refs) {
                if ((Tn $ref.Parent) -ne 'InvocationExpression' -or $ref.Parent.Expression -ne $ref) { $why = 'method-group'; break }
                $site = Get-Site $ref.Parent $text $true
                if ($site.reason) { $why = $site.reason; break }
                $sites.Add($site)
            }
            $strip = @(Get-Strip $wrapper.call $wrapper.awaited | Where-Object { $_ })
            if ($why -or -not $sites.Count -or -not $strip.Count) { $script:stats.wrappersLeft++; if ($why) { $script:wrapperReasons[$why] = 1 + $script:wrapperReasons[$why] }; continue }
            foreach ($site in $sites) { $edits.AddRange($site.edits); Count $site }
            $edits.AddRange([object[]]$strip)
            $edits.Add(@{ s = $method.ReturnType.SpanStart; e = $method.ReturnType.Span.End; t = $wrapper.returns })
            $done[$wrapper.call.SpanStart] = $true
            $script:stats.wrappersConverted++
            $script:stats.wrapperCallers += $sites.Count
        }
    }
    foreach ($inv in $nodes) {
        if (-not (Test-TestCall $inv) -or $done[$inv.SpanStart]) { continue }
        $site = Get-Site $inv $text $false
        if ($site.reason) { Skip $inv $site.reason; continue }
        $edits.AddRange($site.edits); Count $site
    }
    if (-not $edits.Count) { return $null }
    # Outer edits win over edits inside them (a dropped assert swallows its message edits). Insertions have s = e.
    $kept = [System.Collections.Generic.List[object]]::new()
    $lastEnd = -1
    foreach ($ed in ($edits | Sort-Object @{ e = { $_.s } }, @{ e = { $_.e }; Descending = $true })) {
        if ($ed.s -lt $lastEnd) { continue }
        $kept.Add($ed); $lastEnd = $ed.e
    }
    $sb = [System.Text.StringBuilder]::new($text)
    for ($i = $kept.Count - 1; $i -ge 0; $i--) { $k = $kept[$i]; [void]$sb.Remove($k.s, $k.e - $k.s).Insert($k.s, $k.t) }
    $sb.ToString()
}

# A rejected IsError assert (CS1061 on a marked line): the payload type has no IsError property, so the check goes
# through ServiceError.IsError, which also fails a null payload as the envelope did. $null when no error is one of these.
function Repair-Marked([string]$content, $diagnostics) {
    $all = $content -split "(?<=`n)"
    $changed = $false
    $errors = @{}
    foreach ($d in $diagnostics) { if ($d.id -eq 'CS1061' -and $d.message -match "'IsError'") { $errors[[int]$d.startLine] = $true } }
    $out = for ($i = 0; $i -lt $all.Count; $i++) {
        if (-not $errors[$i + 1] -or -not $all[$i].Contains($marker)) { $all[$i]; continue }
        $changed = $true
        $script:stats.isErrorViaHelper++
        $all[$i] -replace 'Assert\.That\((\w+)\.IsError, Is\.False\); /\*testcall-rewrite\*/', 'Assert.That(ServiceError.IsError($1), Is.False);'
    }
    if ($changed) { -join $out }
}

$dir = Join-Path $RepoRoot $Project
$solution = Join-Path $RepoRoot 'RoslynSentinel.slnx'
$runDir = Join-Path $ReportDir ('run-{0}' -f (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Force -Path $runDir | Out-Null
$server = $null
# Without a restore the server's workspace lacks transitive references and rejects good code.
dotnet restore $solution | Out-Null
if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed for $solution." }
try {
    $server = Start-PlaybookServer '' $solution $runDir
    $null = Invoke-PlaybookTool $server 'load' 'LoadSolution' @{ reason = 'load for the TestCall rewrite'; solutionPath = $solution; timeoutSeconds = 600 }
    $files = Get-ChildItem $dir -Recurse -Filter *.cs -File | Where-Object { $_.FullName.Substring($dir.Length) -notmatch '[\\/](bin|obj)[\\/]' }
    foreach ($f in $files) {
        $text = [IO.File]::ReadAllText($f.FullName)
        if ($text -notmatch 'TestCall\s*\.\s*Run') { continue }
        $relative = $f.FullName.Substring($RepoRoot.Length).TrimStart('\', '/') -replace '\\', '/'
        foreach ($wrappers in $true, $false) {
            $snapshot = $stats.Clone(); $skipCount = $skips.Count; $removedCount = $removed.Count
            $content = Convert-File $text $relative $wrappers
            if ($null -eq $content) { break }
            $result = Invoke-McpTool $server 'WriteFile' @{ reason = 'TestCall rewrite'; operation = 'ReplaceFile'; filePath = $relative; content = $content }
            # The compiler reports a capped number of errors, so repair and retry until it accepts or nothing is repairable.
            for ($try = 0; -not $result.Ok -and $try -lt 10; $try++) {
                Set-Content -LiteralPath (Join-Path $runDir (($relative -replace '/', '_') + $(if ($wrappers) { '.wrappers' }) + '.rejected.json')) -Value $result.Raw
                $repaired = Repair-Marked $content ($result.Raw | ConvertFrom-Json -Depth 40).errorData.structuredDetail.diagnostics
                if ($null -eq $repaired) { break }
                $content = $repaired
                $result = Invoke-McpTool $server 'WriteFile' @{ reason = 'TestCall rewrite, repaired IsError asserts'; operation = 'ReplaceFile'; filePath = $relative; content = $content }
            }
            if ($result.Ok -and $content.Contains($marker)) {
                $stats.isErrorKept += [regex]::Matches($content, [regex]::Escape($marker)).Count
                $content = $content.Replace(" $marker", '')
                $result = Invoke-McpTool $server 'WriteFile' @{ reason = 'TestCall rewrite, remove the markers'; operation = 'ReplaceFile'; filePath = $relative; content = $content }
            }
            if ($result.Ok) { $stats.filesWritten++; $written.Add($relative); break }
            if ($wrappers) {
                # Roll the counters back and try again without converting wrappers.
                foreach ($key in @($stats.Keys)) { $stats[$key] = $snapshot[$key] }
                while ($skips.Count -gt $skipCount) { $skips.RemoveAt($skips.Count - 1) }
                while ($removed.Count -gt $removedCount) { $removed.RemoveAt($removed.Count - 1) }
                continue
            }
            $stats.filesRejected++
            $rejects.Add([pscustomobject]@{ file = $relative; code = $result.Code; message = $result.Message })
        }
    }
}
finally {
    Stop-PlaybookServer $server
    $skips | Export-Csv -LiteralPath (Join-Path $ReportDir "skipped-$Project.csv") -NoTypeInformation
    $rejects | Export-Csv -LiteralPath (Join-Path $ReportDir "rejected-$Project.csv") -NoTypeInformation
    $removed | Export-Csv -LiteralPath (Join-Path $ReportDir "removed-$Project.csv") -NoTypeInformation
    Set-Content -LiteralPath (Join-Path $ReportDir "written-$Project.txt") -Value $written
}
$stats.GetEnumerator() | Sort-Object Name | ForEach-Object { '{0}: {1}' -f $_.Name, $_.Value }
'--- skipped by reason'
$skips | Group-Object reason | Sort-Object Count -Descending | ForEach-Object { '{0,5}  {1}' -f $_.Count, $_.Name }
'--- wrappers left by first blocking caller'
$wrapperReasons.GetEnumerator() | Sort-Object Value -Descending | ForEach-Object { '{0,5}  {1}' -f $_.Value, $_.Name }
if ($rejects.Count) { '--- rejected files'; $rejects | ForEach-Object { $_.file } }
