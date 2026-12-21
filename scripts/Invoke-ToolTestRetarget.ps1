# Retargets tool-class tests onto services (plan_tool_tests_codemod_retarget): text transforms and driver.
#
# Run:      pwsh -File scripts\Invoke-ToolTestRetarget.ps1 -Class <ToolClass> [-SolutionPath <slnx>] [-ReportDir <dir>]
#           exit 0 Build clean, 2 errors left for hand fixes, 3 iteration cap reached, 1 script or server failure.
# Restore:  pwsh -File scripts\Invoke-ToolTestRetarget.ps1 -Restore <reportDir> [-Force]   (only before the commit)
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

# Test tool factories with more than the workspace manager that map faithfully to the service, keyed
# '<ToolClass>|<argument count>'; the first argument is the manager. The value lists the argument positions the service
# constructor also takes; the other arguments are only held by the tool class, so they are dropped. A form not listed
# stays for the hand fixes.
# TestTools.WholeFileWriteTools(m, workspaceTools[, validationEngine, diffEngine, logger, symbolNavigationEngine]):
# the tool passes everything but workspaceTools on to WholeFileWriteService.
# TODO: not mapped (hand fix): the 11-argument WorkspaceTools and GenerationTools(m, logger) factories; GetService<XTools>() is
# only type-swapped, so it returns null for an unregistered service.
$script:MultiArgumentFactories = @{
    'WholeFileWriteTools|2' = @()
    'WholeFileWriteTools|6' = @(2, 3, 4, 5)
}

# True for a name or dotted name (workspaceManager, workspace.Manager), which can be written twice.
function Test-RepeatableExpression($Node) {
    while ($Node -is [Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax]) { $Node = $Node.Expression }
    return $Node -is [Microsoft.CodeAnalysis.CSharp.Syntax.IdentifierNameSyntax] -or $Node -is [Microsoft.CodeAnalysis.CSharp.Syntax.ThisExpressionSyntax]
}

# True when the file shows that the expression already is the service (so a tool wrapped around it can be unwrapped).
function Test-ServiceExpression($Expression, [string]$Service) {
    if ($Expression -is [Microsoft.CodeAnalysis.CSharp.Syntax.IdentifierNameSyntax]) {
        $types = @(Get-NameTypes $Expression $Expression.Identifier.ValueText @($Service) @{})
        return $types.Count -eq 1 -and $types[0] -ceq $Service
    }
    return (Get-ExpressionTypeName $Expression @($Service) @{}) -ceq $Service
}

# Edits that leave only $Inner of $Outer.
function Get-UnwrapEdits($Outer, $Inner) {
    New-TextEdit $Outer.SpanStart ($Inner.SpanStart - $Outer.SpanStart) ''
    New-TextEdit $Inner.Span.End ($Outer.Span.End - $Inner.Span.End) ''
}

# Swaps identifier tokens naming the tool class for the service (tier 2: the <ClassBase>ServiceSet record), and rewrites
# the factory and resolution forms that need more than a type swap. A form it cannot map faithfully is left on the tool.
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
    $untouched = @()   # spans of the forms left on the tool, and of dropped arguments
    foreach ($token in $root.DescendantTokens()) {
        if ($token.RawKind -ne $script:IdentifierTokenKind) { continue }
        $value = $token.ValueText
        if ($value -cne $ToolClass -and $value -cne "Create$ToolClass") { continue }
        if (@($untouched | Where-Object { $_.Contains($token.Span) }).Count) { continue }
        $name = $token.Parent
        $access = $name.Parent
        $isMemberName = $access -is [Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax] -and $access.Name.Equals($name)

        # TestTools.XTools(m, ...) / TestToolsAdvanced.XTools(m, ...) / BatteryToolFactory.CreateXTools(m)
        if ($isMemberName) {
            $owner = Get-SimpleName $access.Expression.ToString()
            $isFactory = ($owner -cin @('TestTools', 'TestToolsAdvanced') -and $value -ceq $ToolClass) -or ($owner -ceq 'BatteryToolFactory' -and $value -ceq "Create$ToolClass")
            if ($isFactory) {
                $call = $access.Parent
                if ($call -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax] -or -not $call.Expression.Equals($access)) { continue }
                $arguments = $call.ArgumentList.Arguments
                if (@($arguments | Where-Object { $_.NameColon }).Count -eq 0) {
                    if ($arguments.Count -eq 1) {
                        # A tool built over an already-built service (TestTools.RefactoringStructuralTools(impl)).
                        if ($Tier -ne 2 -and (Test-ServiceExpression $arguments[0].Expression $simple)) {
                            $edits += Get-UnwrapEdits $call $arguments[0].Expression
                        }
                        else { $edits += New-TextEdit $access.SpanStart $access.Span.Length $factory }
                        continue
                    }
                    $key = "$ToolClass|$($arguments.Count)"
                    if ($owner -ceq 'TestTools' -and $Tier -ne 2 -and $script:MultiArgumentFactories.ContainsKey($key) -and
                        (Test-RepeatableExpression $arguments[0].Expression)) {
                        $keep = @($script:MultiArgumentFactories[$key])
                        if ($keep.Count) {
                            $provider = "RoslynSentinel.Tests.Support.Basic.TestTools.ToolContainer($($arguments[0].Expression))"
                            $callee = "Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance<$full>($provider, "
                            $edits += New-TextEdit $call.SpanStart ($arguments[0].SpanStart - $call.SpanStart) $callee
                        }
                        else { $edits += New-TextEdit $access.SpanStart $access.Span.Length $factory }
                        for ($i = 1; $i -lt $arguments.Count; $i++) {
                            if ($keep -contains $i) { continue }
                            $from = $arguments[$i - 1].Span.End
                            $edits += New-TextEdit $from ($arguments[$i].Span.End - $from) ''
                            $untouched += $arguments[$i].Span
                        }
                        continue
                    }
                }
                $untouched += $call.Span   # any other factory form stays for the hand fixes
                continue
            }
        }
        if ($value -cne $ToolClass) { continue }

        $typeNode = $name
        while ($typeNode.Parent -is [Microsoft.CodeAnalysis.CSharp.Syntax.QualifiedNameSyntax]) { $typeNode = $typeNode.Parent }

        # provider.GetRequiredService<XTools>() / TestTools.Create<XTools>(m)
        if ($typeNode.Parent -is [Microsoft.CodeAnalysis.CSharp.Syntax.TypeArgumentListSyntax]) {
            $generic = $typeNode.Parent.Parent
            $member = $generic.Parent
            $call = if ($member -is [Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax] -and $member.Name.Equals($generic)) { $member.Parent }
            $invoked = $generic.Identifier.ValueText
            if ($invoked -ceq 'GetRequiredService') {
                # The service may not be registered, so it is taken from the same provider or built from it.
                $resolve = 'Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance'
                $isCall = $call -is [Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax] -and $call.ArgumentList.Arguments.Count -eq 0
                if ($isCall -and $Tier -ne 2) {
                    $receiver = $member.Expression
                    $edits += New-TextEdit $call.SpanStart ($receiver.SpanStart - $call.SpanStart) "$resolve<$full>("
                    $edits += New-TextEdit $receiver.Span.End ($call.Span.End - $receiver.Span.End) ')'
                }
                elseif ($isCall -and (Test-RepeatableExpression $member.Expression)) {
                    $provider = $member.Expression.ToString()
                    $parts = @($types | ForEach-Object { "$((Get-SimpleName $_) -creplace 'Service$', ''): $resolve<$_>($provider)" })
                    $edits += New-TextEdit $call.SpanStart $call.Span.Length "new $full($($parts -join ', '))"
                }
                else { $untouched += $generic.Span }
                continue
            }
            if ($invoked -ceq 'Create' -and $call -is [Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax] -and
                (Get-SimpleName $member.Expression.ToString()) -cin @('TestTools', 'TestToolsAdvanced')) {
                if ($Tier -ne 2 -or $call.ArgumentList.Arguments.Count -eq 1) { $edits += New-TextEdit $member.SpanStart $member.Span.Length $factory }
                else { $untouched += $call.Span }
                continue
            }
        }

        # new XTools(service): the tool only forwards to it.
        $creation = $typeNode.Parent
        if ($Tier -ne 2 -and $creation -is [Microsoft.CodeAnalysis.CSharp.Syntax.ObjectCreationExpressionSyntax] -and $creation.Type.Equals($typeNode) -and
            $creation.ArgumentList -and $creation.ArgumentList.Arguments.Count -eq 1 -and -not $creation.Initializer -and
            (Test-ServiceExpression $creation.ArgumentList.Arguments[0].Expression $simple)) {
            $edits += Get-UnwrapEdits $creation $creation.ArgumentList.Arguments[0].Expression
            continue
        }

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

# Every line that still names the tool class (or its factory) in code: {Line, Text}. Comments and strings do not count.
function Get-ToolLeftovers {
    param(
        [Parameter(Mandatory)][AllowEmptyString()][string]$Text,
        [Parameter(Mandatory)][string]$ToolClass
    )

    $lines = $Text -split "`n"
    $found = [ordered]@{}
    foreach ($token in (Get-SyntaxRoot $Text).DescendantTokens()) {
        if ($token.RawKind -ne $script:IdentifierTokenKind) { continue }
        if ($token.ValueText -cne $ToolClass -and $token.ValueText -cne "Create$ToolClass") { continue }
        $line = $token.GetLocation().GetLineSpan().StartLinePosition.Line
        $found[[string]$line] = [pscustomobject]@{ Line = $line + 1; Text = $lines[$line].Trim() }
    }
    return @($found.Values)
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
                $called = @($rows | Where-Object { $_.ServiceMethod -ceq $method -or $_.ToolMethod -ceq $method })
                $dropped = $renames.Count -eq 0 -and $called.Count -gt 0 -and
                    @($called | Where-Object { @($_.DroppedToolParams -split ';') -cnotcontains $token.ValueText }).Count -eq 0
                if ($dropped) {
                    # A tool-only parameter (reason): the argument goes. A value that may have an effect stays.
                    $expression = $argument.Expression
                    if ($expression -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.LiteralExpressionSyntax] -and -not (Test-RepeatableExpression $expression)) {
                        $reason = "'$($token.ValueText)' has no service parameter and its value may have an effect"
                    }
                    else {
                        $all = $invocation.ArgumentList.Arguments
                        $at = $all.IndexOf($argument)
                        $from = if ($at -gt 0) { $all[$at - 1].Span.End } else { $argument.SpanStart }
                        $to = if ($at -eq 0 -and $all.Count -gt 1) { $all[1].SpanStart } else { $argument.Span.End }
                        $edits += New-TextEdit $from ($to - $from) ''
                    }
                }
                elseif ($renames.Count -ne 1 -or $renames[0] -ceq $token.ValueText) { $reason = "ParamMap gives no single new name for '$($token.ValueText)'" }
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
            if ($invoked -cin @('GetMethod', 'GetFields')) { return $true }
            # Is.TypeOf<XTools>() tests the instance itself, so it has to stay one.
            if ($invoked -cin @('TypeOf', 'InstanceOf') -and $nameNode -is [Microsoft.CodeAnalysis.CSharp.Syntax.GenericNameSyntax] -and
                (& $namesClass $nameNode.TypeArgumentList)) { return $true }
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

# ---------------------------------------------------------------- backup and restore
#
# A run keeps <ReportDir>\backup\ (copies with the paths relative to the solution folder), backup.json (what was
# backed up and what the run creates) and report.json (the SHA-256 of every touched file after the run).

# Full path of a solution-relative path; refuses anything that leaves the solution folder.
function Resolve-RetargetPath {
    param([Parameter(Mandatory)][string]$SolutionDir, [Parameter(Mandatory)][string]$RelativePath)

    $root = [System.IO.Path]::GetFullPath($SolutionDir).TrimEnd('\')
    $full = [System.IO.Path]::GetFullPath([System.IO.Path]::Combine($root, $RelativePath))
    if (-not $full.StartsWith("$root\", [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "'$RelativePath' is outside the solution folder $root."
    }
    return $full
}

function Get-RetargetFileHash([Parameter(Mandatory)][string]$Path) {
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
}

function Save-RetargetBackupManifest($Backup) {
    $manifest = [ordered]@{ solutionDir = $Backup.SolutionDir; files = @($Backup.Files.Keys); created = @($Backup.Created.Keys) }
    $manifest | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $Backup.ReportDir 'backup.json') -Encoding utf8
}

# Starts the backup of one run. Returns {SolutionDir, ReportDir, BackupDir, Files, Created}.
function New-RetargetBackup {
    param([Parameter(Mandatory)][string]$SolutionDir, [Parameter(Mandatory)][string]$ReportDir)

    $solution = [System.IO.Path]::GetFullPath($SolutionDir).TrimEnd('\')
    $report = [System.IO.Path]::GetFullPath($ReportDir).TrimEnd('\')
    if (Test-Path -LiteralPath (Join-Path $report 'backup.json')) { throw "$report already holds a backup; pass another -ReportDir." }
    $backupDir = Join-Path $report 'backup'
    $null = New-Item -ItemType Directory -Force -Path $backupDir
    $backup = [pscustomobject]@{
        SolutionDir = $solution; ReportDir = $report; BackupDir = $backupDir
        Files = [ordered]@{}; Created = [ordered]@{}
    }
    Save-RetargetBackupManifest $backup
    return $backup
}

# Call before the first write to a file. An existing file is copied once; a missing one is noted as created by the run.
function Backup-RetargetFile {
    param([Parameter(Mandatory)]$Backup, [Parameter(Mandatory)][string]$RelativePath)

    $relative = $RelativePath.Replace('\', '/')
    if ($Backup.Files.Contains($relative) -or $Backup.Created.Contains($relative)) { return }
    $source = Resolve-RetargetPath $Backup.SolutionDir $relative
    if (Test-Path -LiteralPath $source -PathType Leaf) {
        $target = Join-Path $Backup.BackupDir $relative
        $null = New-Item -ItemType Directory -Force -Path (Split-Path $target -Parent)
        Copy-Item -LiteralPath $source -Destination $target -Force
        $Backup.Files[$relative] = $true
    }
    else { $Backup.Created[$relative] = $true }
    Save-RetargetBackupManifest $Backup
}

# Copies the backup of each listed file back; a path the run did not back up is left alone.
function Restore-RetargetFiles {
    param([Parameter(Mandatory)]$Backup, [string[]]$RelativePath)

    foreach ($path in $RelativePath) {
        $relative = $path.Replace('\', '/')
        if (-not $Backup.Files.Contains($relative)) { continue }
        Copy-Item -LiteralPath (Join-Path $Backup.BackupDir $relative) -Destination (Resolve-RetargetPath $Backup.SolutionDir $relative) -Force
    }
}

# {filesChanged, filesCreated, afterHashes} of the files as they are now. A backed-up file that equals its backup
# is not listed.
function Get-RetargetChanges {
    param([Parameter(Mandatory)]$Backup)

    $changed = @()
    $created = @()
    $hashes = [ordered]@{}
    foreach ($relative in $Backup.Files.Keys) {
        $path = Resolve-RetargetPath $Backup.SolutionDir $relative
        $hash = if (Test-Path -LiteralPath $path -PathType Leaf) { Get-RetargetFileHash $path } else { '' }
        if ($hash -cne (Get-RetargetFileHash (Join-Path $Backup.BackupDir $relative))) {
            $changed += $relative
            $hashes[$relative] = $hash
        }
    }
    foreach ($relative in $Backup.Created.Keys) {
        $path = Resolve-RetargetPath $Backup.SolutionDir $relative
        if (Test-Path -LiteralPath $path -PathType Leaf) {
            $created += $relative
            $hashes[$relative] = Get-RetargetFileHash $path
        }
    }
    return [pscustomobject]@{ filesChanged = $changed; filesCreated = $created; afterHashes = $hashes }
}

# Copies the backups back and deletes the files the run created. Without -Force nothing is written unless every
# touched file still has the hash report.json recorded (a file the run did not change must equal its backup).
# Returns {Outcome = 'Restored' | 'Refused'; Restored; Deleted; Mismatched}. Valid only before the class commit.
function Restore-RetargetRun {
    param([Parameter(Mandatory)][string]$ReportDir, [switch]$Force, [string]$SolutionDir)

    $report = [System.IO.Path]::GetFullPath($ReportDir).TrimEnd('\')
    $manifestPath = Join-Path $report 'backup.json'
    if (-not (Test-Path -LiteralPath $manifestPath)) { throw "No backup.json in $report; it is not a run's report folder." }
    $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    $root = [System.IO.Path]::GetFullPath($manifest.solutionDir).TrimEnd('\')
    if ($SolutionDir -and [System.IO.Path]::GetFullPath($SolutionDir).TrimEnd('\') -ne $root) {
        throw "The run in $report changed $root, not $SolutionDir."
    }
    $backupDir = Join-Path $report 'backup'

    $after = @{}
    $reportPath = Join-Path $report 'report.json'
    if (Test-Path -LiteralPath $reportPath) {
        $data = Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json
        foreach ($property in @($data.afterHashes.PSObject.Properties)) { $after[$property.Name] = [string]$property.Value }
    }
    elseif (-not $Force) { throw "No report.json in $report (the run did not finish), so the files cannot be checked; -Force restores anyway." }

    $mismatched = @()
    if (-not $Force) {
        foreach ($relative in @($manifest.files)) {
            $path = Resolve-RetargetPath $root $relative
            $expected = if ($after.ContainsKey($relative)) { $after[$relative] } else { Get-RetargetFileHash (Join-Path $backupDir $relative) }
            $actual = if (Test-Path -LiteralPath $path -PathType Leaf) { Get-RetargetFileHash $path } else { '' }
            if ($actual -cne $expected) { $mismatched += $relative }
        }
        foreach ($relative in @($manifest.created)) {
            $path = Resolve-RetargetPath $root $relative
            if ((Test-Path -LiteralPath $path -PathType Leaf) -and (Get-RetargetFileHash $path) -cne [string]$after[$relative]) { $mismatched += $relative }
        }
    }
    if ($mismatched.Count) { return [pscustomobject]@{ Outcome = 'Refused'; Restored = @(); Deleted = @(); Mismatched = $mismatched } }

    $restored = @()
    $deleted = @()
    foreach ($relative in @($manifest.files)) {
        $path = Resolve-RetargetPath $root $relative
        $source = Join-Path $backupDir $relative
        if ((Test-Path -LiteralPath $path -PathType Leaf) -and (Get-RetargetFileHash $path) -ceq (Get-RetargetFileHash $source)) { continue }
        $null = New-Item -ItemType Directory -Force -Path (Split-Path $path -Parent)
        Copy-Item -LiteralPath $source -Destination $path -Force
        $restored += $relative
    }
    foreach ($relative in @($manifest.created)) {
        $path = Resolve-RetargetPath $root $relative
        if (Test-Path -LiteralPath $path -PathType Leaf) {
            Remove-Item -LiteralPath $path -Force -Confirm:$false
            $deleted += $relative
        }
    }
    return [pscustomobject]@{ Outcome = 'Restored'; Restored = $restored; Deleted = $deleted; Mismatched = @() }
}

# ---------------------------------------------------------------- class outcome

# The outcome class of one class run (plan, Execution rules). -Before and -After are the RunTest counts, one
# {Project, Total, Passed, Failed} per test project; they are not needed for the excluded and over-cap outcomes.
# Returns 'SKIPPED-EXCLUDED', 'SKIPPED-OVER-CAP', 'FAILED-TESTS', 'DONE-WITH-STAY' or 'DONE'; exit code 1
# (script or server failure) has no outcome class and throws.
function Get-ClassOutcome {
    param(
        [int]$ExitCode,
        [int]$HandFixedFiles,
        [object[]]$Before,
        [object[]]$After,
        [int]$StayFiles,
        [switch]$Excluded
    )

    if ($Excluded) { return 'SKIPPED-EXCLUDED' }
    if ($ExitCode -notin 0, 2, 3) { throw "Driver exit code $ExitCode has no outcome class (script or server failure): restore and investigate." }
    if ($ExitCode -eq 3 -or $HandFixedFiles -gt 25) { return 'SKIPPED-OVER-CAP' }
    if (-not $Before -or -not $After) { throw 'Test counts before and after are required for a class that is within the caps.' }
    if ($Before.Count -ne $After.Count) { return 'FAILED-TESTS' }
    foreach ($earlier in $Before) {
        $later = @($After | Where-Object { [string]$_.Project -ceq [string]$earlier.Project })
        if ($later.Count -ne 1 -or $later[0].Total -ne $earlier.Total -or $later[0].Passed -ne $earlier.Passed -or $later[0].Failed -ne 0) {
            return 'FAILED-TESTS'
        }
    }
    if ($StayFiles -gt 0) { return 'DONE-WITH-STAY' }
    return 'DONE'
}

# ---------------------------------------------------------------- driver

# The successData of a tool call, read from the stored large result when the response holds only part of it.
function Get-RetargetToolData($Result, [string]$SolutionDir, [string]$Tool) {
    $data = $null
    try { $data = ConvertFrom-WireShape ($Result.Raw | ConvertFrom-Json) } catch { }
    if (-not $data.largeResult.resultId) {
        if ($null -eq $data.successData) { throw "$Tool failed: $($Result.Code) $($Result.Message)" }
        return $data.successData
    }
    $id = $data.largeResult.resultId
    $stored = @(Get-ChildItem -Path (Join-Path $SolutionDir ".roslynsentinel\largeresults\*$id*") -File -ErrorAction SilentlyContinue)
    if ($stored.Count -ne 1) { throw "$Tool stored its result as $id, but $($stored.Count) files under $SolutionDir\.roslynsentinel\largeresults match." }
    $full = @(Get-Content -LiteralPath $stored[0].FullName -Raw | ConvertFrom-Json)[0].Data
    $full = ConvertFrom-WireShape $full
    if ($null -eq $full.successData) { throw "The stored result of $Tool ($($stored[0].FullName)) has no successData." }
    return $full.successData
}

# One build of the given test projects; returns the errors as {Code, File, Line, Column, Message}.
function Get-RetargetBuildErrors($Server, [string]$SolutionDir, [string[]]$Projects) {
    $seen = [ordered]@{}
    foreach ($project in $Projects) {
        $result = Invoke-McpTool $Server 'Build' @{
            reason = 'retarget codemod compile check'; level = 'fullBuildThrowaway'; scope = 'project'; scopeName = $project; maxDetails = 5000
        }
        $data = Get-RetargetToolData $result $SolutionDir 'Build'
        $errors = @($data.errors | Where-Object { $_ })
        if ($data.outcome -cne 'Succeeded' -and $errors.Count -eq 0) { throw "Build of $project reported '$($data.outcome)' without errors: $($result.Message)" }
        if ([int]$data.errorCount -gt 0 -and $errors.Count -eq 0) { throw "Build of $project counts $($data.errorCount) errors but lists none." }
        foreach ($item in $errors) {
            $file = [string]$item.filePath
            if ($file -and [System.IO.Path]::IsPathRooted($file)) { $file = [System.IO.Path]::GetRelativePath($SolutionDir, $file) }
            $file = $file.Replace('\', '/')
            $seen["$($item.id)|$file|$($item.startLine)|$($item.startColumn)|$($item.message)"] = [pscustomobject]@{
                Code = [string]$item.id; File = $file; Line = [int]$item.startLine; Column = [int]$item.startColumn; Message = [string]$item.message
            }
        }
    }
    return @($seen.Values)
}

# Names every argument of the calls to the class's methods, one preview and apply per method and test project.
function Invoke-RetargetPrePass($Server, $Backup, [string]$ToolClass, [string]$ToolProject, [string[]]$Methods, [string[]]$Projects) {
    foreach ($method in $Methods) {
        $found = Invoke-McpTool $Server 'Search' @{
            reason = 'retarget codemod finds the tool method'; mode = 'symbol'; symbolKind = 'method'; exactMatch = $true; query = $method; containerName = $ToolClass
        }
        $matched = @((Get-RetargetToolData $found $Backup.SolutionDir 'Search').matches |
                Where-Object { $_.containingType -ceq $ToolClass -and $_.projectName -ceq $ToolProject -and $_.docCommentId })
        if ($matched.Count -eq 0) { throw "Search found no method $ToolClass.$method in $ToolProject." }
        foreach ($id in @($matched.docCommentId | Select-Object -Unique)) {
            foreach ($project in $Projects) {
                $arguments = @{
                    reason = 'retarget codemod names arguments'; scope = 'project'; scopeName = $project; targetSymbol = $id
                    minParameters = 1; literalArgumentsOnly = $false; mode = 'preview'
                }
                $preview = Get-RetargetToolData (Invoke-McpTool $Server 'NamedArguments' $arguments) $Backup.SolutionDir 'NamedArguments'
                $files = @($preview.files | Where-Object { $_ })
                if ($files.Count -ne [int]$preview.filesAffected) { throw "NamedArguments preview for $method lists $($files.Count) of $($preview.filesAffected) files." }
                if ($files.Count -eq 0) { continue }
                foreach ($file in $files) {
                    $path = [string]$file.file
                    if ([System.IO.Path]::IsPathRooted($path)) { $path = [System.IO.Path]::GetRelativePath($Backup.SolutionDir, $path) }
                    Backup-RetargetFile $Backup $path
                }
                $arguments.mode = 'apply'
                $applied = Invoke-McpTool $Server 'NamedArguments' $arguments
                if (-not $applied.Ok) { throw "NamedArguments apply for $method in $project failed: $($applied.Code) $($applied.Message)" }
                Write-Host "  named arguments: $method in $project, $($preview.totalCallSites) call sites in $($files.Count) files"
            }
        }
    }
}

function Invoke-RetargetDriver {
    [CmdletBinding()]
    param(
        [string]$Class,
        [string]$SolutionPath,
        [string]$ReportDir,
        [string]$Restore,
        [switch]$Force,
        [string]$ServerDir
    )

    $ErrorActionPreference = 'Stop'
    . (Join-Path $PSScriptRoot 'roslynsentinel-playbook.ps1')   # also loads the scratch-root and wire-shape helpers
    Add-Type -AssemblyName System.Net.Http

    if ($Restore) {
        $solutionDir = if ($SolutionPath) { Split-Path ((Resolve-Path -LiteralPath $SolutionPath).Path) -Parent }
        $result = Restore-RetargetRun -ReportDir $Restore -Force:$Force -SolutionDir $solutionDir
        if ($result.Outcome -eq 'Refused') {
            Write-Host "Refused: these files changed after the run (-Force overwrites them): $($result.Mismatched -join ', ')"
            return 1
        }
        Write-Host "Restored $($result.Restored.Count) files, deleted $($result.Deleted.Count) created files."
        return 0
    }

    if (-not $Class) { Write-Host 'Pass -Class <ToolClass> or -Restore <reportDir>.'; return 1 }
    $repoRoot = Split-Path $PSScriptRoot -Parent
    if (-not $SolutionPath) { $SolutionPath = Join-Path $repoRoot 'RoslynSentinel.slnx' }
    $SolutionPath = (Resolve-Path -LiteralPath $SolutionPath).Path
    $solutionDir = Split-Path $SolutionPath -Parent
    if (-not $ReportDir) {
        $ReportDir = Join-Path (Get-RoslynSentinelScratchRoot -RepoRoot $repoRoot) ('tool-test-retarget\{0}-{1}' -f $Class, (Get-Date -Format 'yyyyMMdd-HHmmss'))
    }
    $ReportDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ReportDir)
    $null = New-Item -ItemType Directory -Force -Path $ReportDir
    Write-Host "Solution : $SolutionPath"
    Write-Host "Report   : $ReportDir"

    $report = [ordered]@{
        class = $Class; startedAt = (Get-Date).ToString('o'); iterations = @(); filesChanged = @(); filesCreated = @(); afterHashes = [ordered]@{}
        remainingErrors = @(); factoryForms = @(); reflectionExcluded = @(); leftOnTool = @(); exitCode = 1; backupDir = ''; skippedCalls = @(); error = ''; finishedAt = ''
    }
    $backup = $null
    $server = $null
    $inScope = @()
    try {
        $backup = New-RetargetBackup -SolutionDir $solutionDir -ReportDir $ReportDir
        $report.backupDir = $backup.BackupDir

        # Mapped from the sources being edited, so a worktree or a moved HEAD never meets a stale map.
        $mapDir = Join-Path $ReportDir 'map'
        & (Join-Path $PSScriptRoot 'Get-ToolServiceMap.ps1') -SourceRoot $solutionDir -OutDir $mapDir | Out-Null
        $tiersCsv = Join-Path $mapDir 'class-tiers.csv'
        $files = @(Get-InScopeFiles -ToolClass $Class -TiersCsv $tiersCsv)
        if ($files.Count -eq 0) { throw "$Class has no in-scope test files." }
        $classRow = Import-Csv -LiteralPath $tiersCsv | Where-Object { $_.ToolClass -ceq $Class }
        $mapRows = @(Import-Csv -LiteralPath (Join-Path $mapDir 'tool-service-map.csv') | Where-Object { $_.ToolClass -ceq $Class })
        $tier = [int]$classRow.Tier
        $report.factoryForms = @($classRow.FactoryForms -split ';' | Where-Object { $_ })
        $excluded = @($classRow.ReflectionExcludedFiles -split ';' | Where-Object { $_ })
        $inScope = @(@($files) + $excluded | Select-Object -Unique)
        $files = @($files | Where-Object {
                if (Test-ReflectionOnToolClass -Text (Read-SourceText (Resolve-RetargetPath $solutionDir $_)).Text -ToolClass $Class) {
                    $excluded += $_
                    return $false
                }
                return $true
            })
        $report.reflectionExcluded = @($excluded | Select-Object -Unique)
        foreach ($file in $files) { Backup-RetargetFile $backup $file }
        $projects = @($files | ForEach-Object { $_.Split('/')[0] } | Sort-Object -Unique)
        Write-Host "Class    : $Class (tier $tier), $($files.Count) files in $($projects -join ', ')"

        $serverRunDir = Join-Path $ReportDir 'server'
        $null = New-Item -ItemType Directory -Force -Path $serverRunDir
        $server = Start-PlaybookServer $ServerDir $SolutionPath $serverRunDir
        $null = Invoke-PlaybookTool $server 'load' 'LoadSolution' @{ reason = 'retarget codemod loads the solution'; solutionPath = $SolutionPath; timeoutSeconds = 600 }

        # Only methods some in-scope file invokes by name; the others have no call to name arguments in.
        $invoked = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
        foreach ($file in $files) {
            foreach ($node in (Get-SyntaxRoot (Read-SourceText (Resolve-RetargetPath $solutionDir $file)).Text).DescendantNodes()) {
                if ($node -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax]) { continue }
                $name = Get-InvokedNameNode $node
                if ($name) { $null = $invoked.Add($name.Identifier.ValueText) }
            }
        }
        $methods = @($mapRows.ToolMethod | Select-Object -Unique | Where-Object { $invoked.Contains($_) })
        Invoke-RetargetPrePass $server $backup $Class $classRow.ToolProject $methods $projects
        # The pre-pass is project-wide; a file that stays on the tool goes back to its original text.
        $previewOnly = @($backup.Files.Keys | Where-Object { $files -cnotcontains $_ })
        $stay = @($excluded) + @($previewOnly | Where-Object {
                Test-ReflectionOnToolClass -Text (Read-SourceText (Resolve-RetargetPath $solutionDir $_)).Text -ToolClass $Class
            })
        Restore-RetargetFiles $backup $stay

        $skipped = [System.Collections.Generic.List[object]]::new()
        foreach ($file in $files) {
            $path = Resolve-RetargetPath $solutionDir $file
            $source = Read-SourceText $path
            $inFile = [System.Collections.Generic.List[object]]::new()
            $text = Complete-CallArguments -Text $source.Text -MapRows $mapRows -Skipped $inFile
            foreach ($item in $inFile) { $item | Add-Member -NotePropertyName File -NotePropertyValue $file; $skipped.Add($item) }
            $text = Convert-ToolTokens -Text $text -ToolClass $Class -Service $mapRows -Tier $tier
            if ($text -cne $source.Text) { Write-SourceText -Path $path -Text $text -HasBom $source.HasBom }
        }
        $report.skippedCalls = @($skipped)
        if ($tier -eq 2) {
            $classBase = Get-ClassBase $Class
            $setFile = "RoslynSentinel.Tests.Support.Basic/ToolServiceSets/${classBase}ServiceSet.cs"
            Backup-RetargetFile $backup $setFile
            $setPath = Resolve-RetargetPath $solutionDir $setFile
            $null = New-Item -ItemType Directory -Force -Path (Split-Path $setPath -Parent)
            Write-SourceText -Path $setPath -Text (New-ServiceSetFile -ClassBase $classBase -Services @($classRow.ServiceTypes -split ';')) -HasBom $false
        }

        $maxIterations = 8
        for ($n = 1; $n -le $maxIterations; $n++) {
            $errors = @(Get-RetargetBuildErrors $server $solutionDir $projects)
            $byCode = [ordered]@{}
            foreach ($group in ($errors | Group-Object Code | Sort-Object Name)) { $byCode[$group.Name] = $group.Count }
            $report.iterations += [ordered]@{ n = $n; errorCount = $errors.Count; byCode = $byCode }
            $report.remainingErrors = @($errors | ForEach-Object { [ordered]@{ code = $_.Code; file = $_.File; line = $_.Line; column = $_.Column; message = $_.Message } })
            Write-Host "Build $n  : $($errors.Count) errors $(($byCode.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ' ')"
            if ($errors.Count -eq 0) { $report.exitCode = 0; break }

            $writes = @()
            foreach ($group in ($errors | Group-Object File)) {
                $file = $group.Name
                # Repairs touch test code only, and never a file that stays on the tool.
                if (-not $file.StartsWith('RoslynSentinel.Tests') -or $excluded -ccontains $file) { continue }
                $path = Resolve-RetargetPath $solutionDir $file
                if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { continue }
                $source = Read-SourceText $path
                $text = Repair-FromDiagnostics -Text $source.Text -Diagnostics @($group.Group) -MapRows $mapRows -Tier $tier
                if ($text -cne $source.Text) { $writes += [pscustomobject]@{ File = $file; Path = $path; Text = $text; HasBom = $source.HasBom } }
            }
            if ($writes.Count -eq 0) { $report.exitCode = 2; break }
            # At the cap the last repairs are not written, so the files match the reported errors.
            if ($n -eq $maxIterations) { $report.exitCode = 3; break }
            foreach ($write in $writes) {
                Backup-RetargetFile $backup $write.File
                Write-SourceText -Path $write.Path -Text $write.Text -HasBom $write.HasBom
            }
        }
    }
    catch {
        $report.exitCode = 1
        $report.error = "$($_.Exception.Message) ($($_.InvocationInfo.PositionMessage))"
        Write-Host "FAILED   : $($report.error)"
    }
    finally {
        Stop-PlaybookServer $server
        $report.leftOnTool = @(foreach ($file in $inScope) {
                $path = Join-Path $solutionDir $file
                if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { continue }
                foreach ($left in (Get-ToolLeftovers -Text (Read-SourceText $path).Text -ToolClass $Class)) {
                    [ordered]@{ file = $file; line = $left.Line; text = $left.Text; reflectionExcluded = $report.reflectionExcluded -ccontains $file }
                }
            })
        $unnoticed = @($report.leftOnTool | Where-Object { -not $_.reflectionExcluded })
        if ($unnoticed.Count) { Write-Host "On tool  : $($unnoticed.Count) lines in retargeted files still name $Class (report.json leftOnTool)" }
        if ($backup) {
            $changes = Get-RetargetChanges $backup
            $report.filesChanged = $changes.filesChanged
            $report.filesCreated = $changes.filesCreated
            $report.afterHashes = $changes.afterHashes
        }
        $report.finishedAt = (Get-Date).ToString('o')
        $report | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $ReportDir 'report.json') -Encoding utf8
    }
    Write-Host "Exit     : $($report.exitCode); $($report.filesChanged.Count) files changed, $($report.filesCreated.Count) created"
    return $report.exitCode
}

# No script-level param block: it would overwrite the caller's variables on dot-source.
if ($MyInvocation.InvocationName -ne '.') {
    exit @(Invoke-RetargetDriver @args)[-1]
}
