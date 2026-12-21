# Retargets tool-class tests onto services (plan_tool_tests_codemod_retarget): the text transforms (Step 2).
# The driver (backup, pre-pass, repair loop, restore) is Step 3 and is not written yet.
#
# Load the functions:  . .\scripts\Invoke-ToolTestRetarget.ps1
#
# The transforms take and return source text; they splice edits into the input, so line endings and a leading
# BOM survive. Read-SourceText / Write-SourceText do the file side. C# is judged on Roslyn syntax only:
# strings and comments are never rewritten.

# pwsh ships Roslyn next to itself.
if (-not ('Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree' -as [type])) {
    Add-Type -Path (Join-Path $PSHOME 'Microsoft.CodeAnalysis.dll'), (Join-Path $PSHOME 'Microsoft.CodeAnalysis.CSharp.dll')
}

$script:ServiceSetNamespace = 'RoslynSentinel.Tests.Support.Basic.ToolServiceSets'
$script:IdentifierTokenKind = 8508   # SyntaxKind.IdentifierToken

# ---------------------------------------------------------------- files and CSVs

function Read-SourceText {
    param([Parameter(Mandatory)][string]$Path)

    $bytes = [System.IO.File]::ReadAllBytes($Path)
    $hasBom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
    $skip = if ($hasBom) { 3 } else { 0 }
    $text = [System.Text.UTF8Encoding]::new($false, $true).GetString($bytes, $skip, $bytes.Length - $skip)
    return [pscustomobject]@{ Text = $text; HasBom = $hasBom }
}

function Write-SourceText {
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][AllowEmptyString()][string]$Text,
        [bool]$HasBom
    )

    [System.IO.File]::WriteAllText($Path, $Text, [System.Text.UTF8Encoding]::new($HasBom))
}

# The class's test files (paths relative to the source root) from class-tiers.csv.
function Get-InScopeFiles {
    param(
        [Parameter(Mandatory)][string]$ToolClass,
        [string]$TiersCsv
    )

    if (-not $TiersCsv) {
        . (Join-Path $PSScriptRoot 'roslynsentinel-scratch.ps1')
        $TiersCsv = Join-Path (Get-RoslynSentinelScratchRoot) 'tool-service-map\class-tiers.csv'
    }
    $row = @(Import-Csv -LiteralPath $TiersCsv | Where-Object { $_.ToolClass -ceq $ToolClass })
    if ($row.Count -ne 1) { throw "$TiersCsv has $($row.Count) rows for ToolClass '$ToolClass' (expected 1)." }
    if ($row[0].Notes -match 'SKIPPED-EXCLUDED') { throw "$ToolClass is excluded from retargeting: $($row[0].Notes)" }
    return @($row[0].InScopeFiles -split ';' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
}

# ---------------------------------------------------------------- syntax helpers

function Get-SyntaxRoot([string]$Text) {
    return [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($Text).GetRoot()
}

# Applies {Start, Length, Text} edits given as positions in $Source; edits must not overlap.
function Invoke-TextEdits([string]$Source, [object[]]$Edits) {
    $builder = [System.Text.StringBuilder]::new($Source)
    foreach ($edit in ($Edits | Sort-Object -Property Start -Descending -Stable)) {
        $null = $builder.Remove($edit.Start, $edit.Length).Insert($edit.Start, $edit.Text)
    }
    return $builder.ToString()
}

function New-TextEdit([int]$Start, [int]$Length, [string]$Text) {
    return [pscustomobject]@{ Start = $Start; Length = $Length; Text = $Text }
}

function Get-SimpleName([string]$TypeName) {
    $name = $TypeName.Trim().TrimEnd('?')
    $generic = $name.IndexOf('<')
    if ($generic -ge 0) { $name = $name.Substring(0, $generic) }
    return $name.Substring($name.LastIndexOfAny([char[]]'.:') + 1)
}

function Get-ClassBase([string]$ToolClass) {
    return $ToolClass -creplace 'Tools$', ''
}

# name -> text pairs of a ';'-separated 'name=text' list cell (split on the first '=').
function Get-PairList([string]$Cell, [char]$Separator = '=') {
    foreach ($entry in ($Cell -split ';')) {
        $at = $entry.IndexOf($Separator)
        if ($at -le 0) { continue }
        [pscustomobject]@{ Name = $entry.Substring(0, $at).Trim(); Value = $entry.Substring($at + 1).Trim() }
    }
}

# The arguments a map row says a service call must spell out: InsertDefaults, then InsertConstants.
function Get-RowInserts($Row) {
    Get-PairList $Row.InsertDefaults
    Get-PairList $Row.InsertConstants
}

function Get-NamedArgumentNames($Invocation) {
    foreach ($argument in $Invocation.ArgumentList.Arguments) {
        if ($argument.NameColon) { $argument.NameColon.Name.Identifier.ValueText }
    }
}

# Edit that appends 'name: value' pairs to an invocation's argument list.
function New-AppendArgumentEdit($Invocation, [string[]]$Pairs) {
    $arguments = $Invocation.ArgumentList.Arguments
    $joined = $Pairs -join ', '
    if ($arguments.Count -eq 0) { return New-TextEdit $Invocation.ArgumentList.OpenParenToken.Span.End 0 $joined }
    return New-TextEdit $arguments[$arguments.Count - 1].Span.End 0 ", $joined"
}

function Get-InvokedNameNode($Invocation) {
    $callee = $Invocation.Expression
    if ($callee -is [Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax]) { return $callee.Name }
    if ($callee -is [Microsoft.CodeAnalysis.CSharp.Syntax.SimpleNameSyntax]) { return $callee }
    return $null
}

# ---------------------------------------------------------------- receiver typing

# The simple type name an expression creates or returns, or $null when the file does not show it.
function Get-ExpressionTypeName($Expression, [string[]]$ToolClasses, [hashtable]$HelperTypes) {
    $node = $Expression
    while ($true) {
        if ($node -is [Microsoft.CodeAnalysis.CSharp.Syntax.AwaitExpressionSyntax]) { $node = $node.Expression }
        elseif ($node -is [Microsoft.CodeAnalysis.CSharp.Syntax.ParenthesizedExpressionSyntax]) { $node = $node.Expression }
        elseif ($node -is [Microsoft.CodeAnalysis.CSharp.Syntax.PostfixUnaryExpressionSyntax]) { $node = $node.Operand }
        else { break }
    }
    if ($node -is [Microsoft.CodeAnalysis.CSharp.Syntax.ObjectCreationExpressionSyntax]) { return Get-SimpleName $node.Type.ToString() }
    if ($node -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax]) { return $null }
    $name = Get-InvokedNameNode $node
    if ($null -eq $name) { return $null }
    if ($name -is [Microsoft.CodeAnalysis.CSharp.Syntax.GenericNameSyntax]) {
        foreach ($typeArgument in $name.TypeArgumentList.Arguments) {
            $simple = Get-SimpleName $typeArgument.ToString()
            if ($ToolClasses -ccontains $simple) { return $simple }
        }
    }
    $invoked = $name.Identifier.ValueText
    if ($HelperTypes.ContainsKey($invoked)) { return $HelperTypes[$invoked] }
    $named = @($ToolClasses | Where-Object { $invoked.Contains($_) })
    if ($named.Count -eq 1) { return $named[0] }
    return $null
}

# Simple type name of a declaration (field, local, parameter, property); 'var' is read from the initializer.
function Get-DeclaredTypeName($Declaration, [string[]]$ToolClasses, [hashtable]$HelperTypes) {
    if ($Declaration -is [Microsoft.CodeAnalysis.CSharp.Syntax.VariableDeclaratorSyntax]) {
        $type = $Declaration.Parent.Type
        if (-not $type.IsVar) { return Get-SimpleName $type.ToString() }
        if ($null -eq $Declaration.Initializer) { return $null }
        return Get-ExpressionTypeName $Declaration.Initializer.Value $ToolClasses $HelperTypes
    }
    if ($null -eq $Declaration.Type) { return $null }   # untyped lambda parameter
    return Get-SimpleName $Declaration.Type.ToString()
}

# Types of the nearest declaration of $Name seen from $From (more than one when a scope declares it twice).
function Get-NameTypes($From, [string]$Name, [string[]]$ToolClasses, [hashtable]$HelperTypes) {
    foreach ($scope in $From.Ancestors()) {
        $found = @()
        if ($scope -is [Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax]) {
            foreach ($member in $scope.Members) {
                if ($member -is [Microsoft.CodeAnalysis.CSharp.Syntax.BaseFieldDeclarationSyntax]) {
                    $found += @($member.Declaration.Variables | Where-Object { $_.Identifier.ValueText -ceq $Name })
                }
                elseif ($member -is [Microsoft.CodeAnalysis.CSharp.Syntax.PropertyDeclarationSyntax] -and $member.Identifier.ValueText -ceq $Name) {
                    $found += $member
                }
            }
            if ($scope.ParameterList) { $found += @($scope.ParameterList.Parameters | Where-Object { $_.Identifier.ValueText -ceq $Name }) }
        }
        elseif ($scope -is [Microsoft.CodeAnalysis.CSharp.Syntax.MemberDeclarationSyntax]) {
            foreach ($node in $scope.DescendantNodes()) {
                if (($node -is [Microsoft.CodeAnalysis.CSharp.Syntax.VariableDeclaratorSyntax] -or
                        $node -is [Microsoft.CodeAnalysis.CSharp.Syntax.ParameterSyntax]) -and $node.Identifier.ValueText -ceq $Name) {
                    $found += $node
                }
            }
        }
        if ($found.Count -gt 0) {
            return @($found | ForEach-Object { Get-DeclaredTypeName $_ $ToolClasses $HelperTypes } | Select-Object -Unique)
        }
    }
    return @()
}

# Types the file shows for a call's receiver. $MemberTypes: member name -> types, from the file's records and classes.
function Get-ReceiverTypes($Invocation, [string[]]$ToolClasses, [hashtable]$HelperTypes, [hashtable]$MemberTypes) {
    $receiver = $Invocation.Expression.Expression
    while ($receiver -is [Microsoft.CodeAnalysis.CSharp.Syntax.PostfixUnaryExpressionSyntax] -or
        $receiver -is [Microsoft.CodeAnalysis.CSharp.Syntax.ParenthesizedExpressionSyntax]) {
        $receiver = if ($receiver.Operand) { $receiver.Operand } else { $receiver.Expression }
    }
    if ($receiver -is [Microsoft.CodeAnalysis.CSharp.Syntax.IdentifierNameSyntax]) {
        return @(Get-NameTypes $Invocation $receiver.Identifier.ValueText $ToolClasses $HelperTypes)
    }
    if ($receiver -is [Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax]) {
        $member = $receiver.Name.Identifier.ValueText
        if ($receiver.Expression -is [Microsoft.CodeAnalysis.CSharp.Syntax.ThisExpressionSyntax]) {
            return @(Get-NameTypes $Invocation $member $ToolClasses $HelperTypes)
        }
        if ($MemberTypes.ContainsKey($member)) { return @($MemberTypes[$member]) }
        return @()
    }
    $type = Get-ExpressionTypeName $receiver $ToolClasses $HelperTypes
    if ($type) { return @($type) }
    return @()
}

# ---------------------------------------------------------------- transforms

# Writes InsertDefaults / InsertConstants into calls on a receiver the file types as the tool class.
# -Skipped (a List[object]) receives {Line, Column, Method, Receiver, Reason} for calls left to the hand fixes.
function Complete-CallArguments {
    param(
        [Parameter(Mandatory)][AllowEmptyString()][string]$Text,
        [Parameter(Mandatory)][object[]]$MapRows,
        [System.Collections.IList]$Skipped
    )

    $root = Get-SyntaxRoot $Text
    $fileTokens = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    foreach ($token in $root.DescendantTokens()) {
        if ($token.RawKind -eq $script:IdentifierTokenKind) { $null = $fileTokens.Add($token.ValueText) }
    }
    $rows = @($MapRows | Where-Object { $fileTokens.Contains($_.ToolClass) })
    if ($rows.Count -eq 0) { return $Text }
    $toolClasses = @($rows.ToolClass | Select-Object -Unique)

    $helperTypes = @{}
    $memberTypes = @{}
    foreach ($node in $root.DescendantNodes()) {
        if ($node -is [Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax]) {
            $returns = Get-SimpleName ($node.ReturnType.ToString() -replace '^(Value)?Task<(.*)>\??$', '$2')
            if ($toolClasses -ccontains $returns) { $helperTypes[$node.Identifier.ValueText] = $returns }
            continue
        }
        $members = @()
        if ($node -is [Microsoft.CodeAnalysis.CSharp.Syntax.RecordDeclarationSyntax] -and $node.ParameterList) { $members = @($node.ParameterList.Parameters) }
        elseif ($node -is [Microsoft.CodeAnalysis.CSharp.Syntax.PropertyDeclarationSyntax]) { $members = @($node) }
        foreach ($member in $members) {
            $name = $member.Identifier.ValueText
            $memberTypes[$name] = @(@($memberTypes[$name]) + (Get-SimpleName $member.Type.ToString()) | Where-Object { $_ } | Select-Object -Unique)
        }
    }

    $edits = @()
    foreach ($node in $root.DescendantNodes()) {
        if ($node -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax]) { continue }
        if ($node.Expression -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax]) { continue }
        $method = $node.Expression.Name.Identifier.ValueText
        $candidates = @($rows | Where-Object { $_.ToolMethod -ceq $method })
        if (@($candidates | Where-Object { @(Get-RowInserts $_).Count -gt 0 }).Count -eq 0) { continue }

        $types = @(Get-ReceiverTypes $node $toolClasses $helperTypes $memberTypes)
        $reason = $null
        if (@($candidates.ToolClass | Select-Object -Unique).Count -gt 1) { $reason = 'two tool classes in the file have this method name' }
        elseif ($types.Count -ne 1 -or $types[0] -cne $candidates[0].ToolClass) {
            $shown = if ($types.Count) { $types -join ', ' } else { 'unknown' }
            $reason = "receiver is not typed as $($candidates[0].ToolClass) (type: $shown)"
        }
        elseif (@($candidates | ForEach-Object { (Get-RowInserts $_ | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join ';' } | Select-Object -Unique).Count -gt 1) {
            $reason = 'overloads need different arguments'
        }
        if ($reason) {
            if ($null -ne $Skipped) {
                $position = $node.Expression.Name.GetLocation().GetLineSpan().StartLinePosition
                $null = $Skipped.Add([pscustomobject]@{
                        Line = $position.Line + 1; Column = $position.Character + 1
                        Method = $method; Receiver = $node.Expression.Expression.ToString(); Reason = $reason
                    })
            }
            continue
        }

        $row = $candidates[0]
        $present = @(Get-NamedArgumentNames $node)
        $pairs = @()
        foreach ($insert in (Get-RowInserts $row)) {
            # The call may still use the tool's parameter name (CS1739 renames it after the build).
            $aliases = @($insert.Name) + @(Get-PairList $row.ParamMap '>' | Where-Object { $_.Value -ceq $insert.Name } | ForEach-Object Name)
            if (@($aliases | Where-Object { $present -ccontains $_ }).Count -eq 0) { $pairs += "$($insert.Name): $($insert.Value)" }
        }
        if ($pairs.Count) { $edits += New-AppendArgumentEdit $node $pairs }
    }
    if ($edits.Count -eq 0) { return $Text }
    return Invoke-TextEdits $Text $edits
}

# Swaps identifier tokens naming the tool class for the service (tier 2: the <ClassBase>ServiceSet record).
function Convert-ToolTokens {
    param(
        [Parameter(Mandatory)][AllowEmptyString()][string]$Text,
        [Parameter(Mandatory)][string]$ToolClass,
        [Parameter(Mandatory)][object[]]$Service,
        [Parameter(Mandatory)][int]$Tier
    )

    $types = @($Service | Where-Object { $_.ToolClass -ceq $ToolClass -and $_.ServiceType } | ForEach-Object ServiceType | Select-Object -Unique)
    if ($types.Count -eq 0) { throw "The map rows name no ServiceType for $ToolClass." }
    if ($Tier -eq 2) {
        $simple = "$(Get-ClassBase $ToolClass)ServiceSet"
        $full = "$($script:ServiceSetNamespace).$simple"
        $factory = "$full.Create"
    }
    else {
        if ($types.Count -gt 1) { throw "$ToolClass is tier $Tier but its rows name $($types.Count) service types: $($types -join ', ')." }
        $full = $types[0]
        $simple = Get-SimpleName $full
        $container = if ($Tier -eq 3) { 'RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced' } else { 'RoslynSentinel.Tests.Support.Basic.TestServices' }
        $factory = "$container.Create<$full>"
    }

    $root = Get-SyntaxRoot $Text
    $edits = @()
    foreach ($token in $root.DescendantTokens()) {
        if ($token.RawKind -ne $script:IdentifierTokenKind) { continue }
        $value = $token.ValueText
        if ($value -cne $ToolClass -and $value -cne "Create$ToolClass") { continue }
        $name = $token.Parent
        $access = $name.Parent
        $isMemberName = $access -is [Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax] -and $access.Name.Equals($name)

        # TestTools.XTools(m) / BatteryToolFactory.CreateXTools(m)
        if ($isMemberName) {
            $owner = Get-SimpleName $access.Expression.ToString()
            $isFactory = ($owner -ceq 'TestTools' -and $value -ceq $ToolClass) -or ($owner -ceq 'BatteryToolFactory' -and $value -ceq "Create$ToolClass")
            if ($isFactory) {
                $call = $access.Parent
                if ($call -is [Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax] -and $call.Expression.Equals($access) -and
                    $call.ArgumentList.Arguments.Count -eq 1 -and -not $call.ArgumentList.Arguments[0].NameColon) {
                    $edits += New-TextEdit $access.SpanStart $access.Span.Length $factory
                }
                continue   # any other factory form stays for the hand fixes
            }
        }
        if ($value -cne $ToolClass) { continue }

        # A namespace-qualified tool class is replaced as a whole, or the Tools namespace would stay.
        $qualified = if ($isMemberName) { $access }
        elseif ($access -is [Microsoft.CodeAnalysis.CSharp.Syntax.QualifiedNameSyntax] -and $access.Right.Equals($name)) { $access }
        else { $null }
        if ($qualified -and $qualified.ToString() -cmatch '^(global::)?(RoslynSentinel\.)?Tools\.') {
            $edits += New-TextEdit $qualified.SpanStart $qualified.Span.Length $full
            continue
        }
        $edits += New-TextEdit $token.SpanStart $token.Span.Length $simple
    }
    if ($edits.Count -eq 0) { return $Text }
    return Invoke-TextEdits $Text $edits
}

# Adds 'using <Namespace>;' after the last top-level using (or above the first declaration).
function Get-UsingEdit($Root, [string]$Source, [string]$Namespace) {
    $newLine = if ($Source.Contains("`r`n")) { "`r`n" } else { "`n" }
    $usings = @($Root.Usings)
    if ($usings.Count) { return New-TextEdit $usings[$usings.Count - 1].Span.End 0 "${newLine}using $Namespace;" }
    $at = if ($Root.Members.Count) { $Root.Members[0].SpanStart } else { $Source.Length }
    return New-TextEdit $at 0 "using $Namespace;$newLine$newLine"
}

# One repair round over one file's build errors. A diagnostic it cannot resolve from the map changes nothing and,
# with -Skipped (a List[object]), is added there with a Reason.
function Repair-FromDiagnostics {
    param(
        [Parameter(Mandatory)][AllowEmptyString()][string]$Text,
        [Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Diagnostics,
        [Parameter(Mandatory)][object[]]$MapRows,
        [Parameter(Mandatory)][int]$Tier,
        [System.Collections.IList]$Skipped
    )

    $root = Get-SyntaxRoot $Text
    $lineStarts = [System.Collections.Generic.List[int]]::new()
    $lineStarts.Add(0)
    for ($at = $Text.IndexOf("`n"); $at -ge 0; $at = $Text.IndexOf("`n", $at + 1)) { $lineStarts.Add($at + 1) }

    $rows = @($MapRows | Where-Object { $_.ServiceType -and $_.Shape -cne 'Block' })
    $setNames = @($MapRows.ToolClass | Select-Object -Unique | ForEach-Object { "$(Get-ClassBase $_)ServiceSet" })

    $edits = @()
    $appends = [ordered]@{}   # invocation start -> {Invocation, Pairs}
    $usings = [ordered]@{}    # namespace -> $true
    foreach ($diagnostic in $Diagnostics) {
        $reason = $null
        $token = $null
        $line = [int]$diagnostic.Line
        if ($line -ge 1 -and $line -le $lineStarts.Count) {
            $offset = $lineStarts[$line - 1] + [int]$diagnostic.Column - 1
            if ($offset -ge 0 -and $offset -lt $Text.Length) {
                $found = $root.FindToken($offset)
                if ($found.SpanStart -eq $offset -and $found.RawKind -eq $script:IdentifierTokenKind) { $token = $found }
            }
        }

        if ($null -eq $token) { $reason = 'no identifier at the reported position' }
        elseif ($diagnostic.Code -ceq 'CS1061') {
            $candidates = @($rows | Where-Object { $_.ToolMethod -ceq $token.ValueText })
            $replacements = @($candidates | ForEach-Object {
                    $typeName = if ($Tier -eq 2) { "$(Get-ClassBase $_.ToolClass)ServiceSet" } else { Get-SimpleName $_.ServiceType }
                    # The missing member must be reported on the swapped type, else this is some other error.
                    if ([string]$diagnostic.Message -cnotmatch "\b$typeName\b") { return }
                    if ($Tier -eq 2) { "$($_.ServiceProperty).$($_.ServiceMethod)" } else { $_.ServiceMethod }
                } | Select-Object -Unique)
            if ($replacements.Count -ne 1) { $reason = 'no single map row for this member on the swapped type' }
            elseif ($replacements[0] -ceq $token.ValueText) { $reason = 'the service method has the same name' }
            else { $edits += New-TextEdit $token.SpanStart $token.Span.Length $replacements[0] }
        }
        elseif ($diagnostic.Code -ceq 'CS7036') {
            $invocation = $token.Parent.AncestorsAndSelf() | Where-Object { $_ -is [Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax] } | Select-Object -First 1
            $nameNode = if ($invocation) { Get-InvokedNameNode $invocation }
            if (-not $nameNode -or -not $nameNode.Identifier.Equals($token) -or
                [string]$diagnostic.Message -cnotmatch "required parameter '(\w+)' of '(?:[\w]+\.)*(\w+)\.(\w+)(?:<[^>]*>)?\(") {
                $reason = 'not a missing argument of a method call'
            }
            else {
                $parameter, $typeName, $method = $Matches[1], $Matches[2], $Matches[3]
                $candidates = @($rows | Where-Object { $_.ServiceMethod -ceq $method -and (Get-SimpleName $_.ServiceType) -ceq $typeName })
                $values = @($candidates | ForEach-Object {
                        $insert = @(Get-RowInserts $_ | Where-Object { $_.Name -ceq $parameter })
                        if ($insert.Count) { $insert[0].Value }
                        elseif (@($_.UnboundServiceParams -split ';') -ccontains $parameter) { 'null' }
                    } | Select-Object -Unique)
                if ($values.Count -ne 1) { $reason = "the map gives no single value for parameter '$parameter' of $typeName.$method" }
                elseif (@(Get-NamedArgumentNames $invocation) -ccontains $parameter) { $reason = "the call already names '$parameter'" }
                else {
                    $key = [string]$invocation.SpanStart   # an int key would index the ordered dictionary
                    if (-not $appends.Contains($key)) { $appends[$key] = [pscustomobject]@{ Invocation = $invocation; Pairs = [ordered]@{} } }
                    $appends[$key].Pairs[$parameter] = "${parameter}: $($values[0])"
                }
            }
        }
        elseif ($diagnostic.Code -ceq 'CS1739') {
            $argument = $token.Parent.Parent.Parent   # IdentifierName -> NameColon -> Argument
            if ($argument -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.ArgumentSyntax] -or -not $argument.NameColon) { $reason = 'not a named argument' }
            else {
                $invocation = $argument.Parent.Parent
                $nameNode = if ($invocation -is [Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax]) { Get-InvokedNameNode $invocation }
                $method = if ($nameNode) { $nameNode.Identifier.ValueText }
                $renames = @($rows | Where-Object { $_.ServiceMethod -ceq $method -or $_.ToolMethod -ceq $method } | ForEach-Object {
                        Get-PairList $_.ParamMap '>' | Where-Object { $_.Name -ceq $token.ValueText } | ForEach-Object Value
                    } | Select-Object -Unique)
                if ($renames.Count -ne 1 -or $renames[0] -ceq $token.ValueText) { $reason = "ParamMap gives no single new name for '$($token.ValueText)'" }
                elseif (@(Get-NamedArgumentNames $invocation) -ccontains $renames[0]) { $reason = "the call already names '$($renames[0])'" }
                else { $edits += New-TextEdit $token.SpanStart $token.Span.Length $renames[0] }
            }
        }
        elseif ($diagnostic.Code -ceq 'CS0246') {
            $missing = $token.ValueText
            $namespaces = @(
                if ($Tier -eq 2 -and $setNames -ccontains $missing) { $script:ServiceSetNamespace }
                else {
                    $rows | Where-Object { (Get-SimpleName $_.ServiceType) -ceq $missing } |
                        ForEach-Object { $_.ServiceType.Substring(0, [Math]::Max(0, $_.ServiceType.LastIndexOf('.'))) }
                }
            ) | Where-Object { $_ } | Select-Object -Unique
            $namespaces = @($namespaces)
            if ($namespaces.Count -ne 1) { $reason = "'$missing' is not a swapped type" }
            elseif (@($root.Usings | Where-Object { -not $_.Alias -and $_.Name.ToString() -ceq $namespaces[0] }).Count) { $reason = "using $($namespaces[0]) is already there" }
            else { $usings[$namespaces[0]] = $true }
        }
        else { $reason = 'no repair for this code' }

        if ($reason -and $null -ne $Skipped) {
            $null = $Skipped.Add([pscustomobject]@{
                    Code = $diagnostic.Code; File = $diagnostic.File; Line = $diagnostic.Line
                    Column = $diagnostic.Column; Message = $diagnostic.Message; Reason = $reason
                })
        }
    }

    foreach ($append in $appends.Values) { $edits += New-AppendArgumentEdit $append.Invocation @($append.Pairs.Values) }
    if ($usings.Count) {
        # One edit for all namespaces: separate inserts at one position would have no defined order.
        $newLine = if ($Text.Contains("`r`n")) { "`r`n" } else { "`n" }
        $edits += Get-UsingEdit $root $Text (@($usings.Keys) -join ";${newLine}using ")
    }
    # The same site can be reported twice (one error per target framework or project that compiles the file).
    $edits = @($edits | Group-Object { "$($_.Start)|$($_.Length)|$($_.Text)" } | ForEach-Object { $_.Group[0] })
    if ($edits.Count -eq 0) { return $Text }
    return Invoke-TextEdits $Text $edits
}

# True when the file tests the tool surface by reflection, so it stays on the tool class.
function Test-ReflectionOnToolClass {
    param(
        [Parameter(Mandatory)][AllowEmptyString()][string]$Text,
        [Parameter(Mandatory)][string]$ToolClass
    )

    $root = Get-SyntaxRoot $Text
    $namesClass = { param($node) @($node.DescendantTokens() | Where-Object { $_.RawKind -eq $script:IdentifierTokenKind -and $_.ValueText -ceq $ToolClass }).Count -gt 0 }
    if (-not (& $namesClass $root)) { return $false }
    foreach ($node in $root.DescendantNodes()) {
        if ($node -is [Microsoft.CodeAnalysis.CSharp.Syntax.TypeOfExpressionSyntax]) {
            if ((Get-SimpleName $node.Type.ToString()) -ceq $ToolClass) { return $true }
        }
        elseif ($node -is [Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax]) {
            $nameNode = Get-InvokedNameNode $node
            if (-not $nameNode) { continue }
            $invoked = $nameNode.Identifier.ValueText
            if ($invoked -ceq 'GetMethod') { return $true }
            if ($invoked -ceq 'nameof' -and (& $namesClass $node.ArgumentList)) { return $true }
        }
    }
    return $false
}

# The <ClassBase>ServiceSet test-support record of the plan's Decision; $Services are full service type names.
function New-ServiceSetFile {
    param(
        [Parameter(Mandatory)][string]$ClassBase,
        [Parameter(Mandatory)][string[]]$Services
    )

    $record = "${ClassBase}ServiceSet"
    $parameters = @($Services | ForEach-Object { "$_ $((Get-SimpleName $_) -creplace 'Service$', '')" }) -join ', '
    $creations = @($Services | ForEach-Object { "        RoslynSentinel.Tests.Support.Basic.TestServices.Create<$_>(workspaceManager)" }) -join ",`r`n"
    $lines = @(
        '// Generated by scripts/Invoke-ToolTestRetarget.ps1: the services one tool class held, for its retargeted tests.'
        ''
        'using RoslynSentinel.Common.WorkspaceManagement;'
        ''
        "namespace $($script:ServiceSetNamespace);"
        ''
        "public sealed record $record($parameters)"
        '{'
        "    public static $record Create(IWorkspaceManager workspaceManager) => new("
        "$creations);"
        '}'
    )
    return ($lines -join "`r`n") + "`r`n"
}

# ---------------------------------------------------------------- driver (Step 3)

if ($MyInvocation.InvocationName -ne '.') {
    [Console]::Error.WriteLine('Invoke-ToolTestRetarget.ps1: the driver is not implemented yet (plan_tool_tests_codemod_retarget Step 3); dot-source this file to use its functions.')
    exit 1
}
