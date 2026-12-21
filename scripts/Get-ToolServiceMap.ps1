<#
.SYNOPSIS
    Maps every public method of each MCP tool class to the service method it calls, and tiers the tool classes by
    how hard their tests are to retarget (plan_tool_tests_codemod_retarget, Step 1).

.DESCRIPTION
    Syntax-only: parses the sources with the Roslyn assemblies shipped with pwsh (no build, no semantic model) and
    matches names by simple name. A method that cannot be bound gets an 'Unresolved' note; nothing is guessed.

    Writes <OutDir>\tool-service-map.csv and <OutDir>\class-tiers.csv. Path cells are relative to -SourceRoot with
    forward slashes; list cells are ';'-separated. A ';' inside a C# string literal of an inserted expression is
    written as \u003B, so splitting a cell on ';' stays safe.

    InScopeFiles of a class: test files of the in-scope projects that name the class in code, or call one of its
    methods on a receiver typed as that class. Left out: files that test the tool surface by reflection
    (ReflectionExcludedFiles) and the tool factory files (BatteryToolFactory*.cs, TestTools*.cs; named in Notes).

.PARAMETER SourceRoot
    Repo root to read (default: the repo this script lives in).

.PARAMETER OutDir
    Output folder (default: <scratch root>\tool-service-map).
#>
param(
    [string]$SourceRoot,
    [string]$OutDir
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Off
Add-Type -Path (Join-Path $PSHOME 'Microsoft.CodeAnalysis.dll')
Add-Type -Path (Join-Path $PSHOME 'Microsoft.CodeAnalysis.CSharp.dll')
. (Join-Path $PSScriptRoot 'roslynsentinel-scratch.ps1')

if (-not $SourceRoot) { $SourceRoot = Split-Path -Parent $PSScriptRoot }
$SourceRoot = [IO.Path]::GetFullPath($SourceRoot).TrimEnd('\')
if (-not $OutDir) { $OutDir = Join-Path (Get-RoslynSentinelScratchRoot -RepoRoot (Split-Path -Parent $PSScriptRoot)) 'tool-service-map' }

$IdentifierKind = 8508
$InScopeProjects = @('Tests.Tools.Basic', 'Tests.Tools.Advanced', 'Tests.Asyncify', 'Tests.Git', 'Tests.Git.ProcessState',
    'Tests.Tools.Basic.BuildRunTest', 'Tests') | ForEach-Object { "RoslynSentinel.$_" }
# Read for base fixtures, holder records and helper return types only; never edited.
$SupportProjects = @('Tests.Support.Basic', 'Tests.Support.Advanced', 'Tests.Battery.Basic', 'Tests.Battery.Advanced',
    'Tests.Common', 'Tests.Harness') | ForEach-Object { "RoslynSentinel.$_" }
$TierThreeProjects = @('RoslynSentinel.Tools.Advanced', 'RoslynSentinel.Tools.Experimental', 'RoslynSentinel.Server.Advanced')

# ---------------------------------------------------------------- parsing helpers

function Get-SourceFiles([string]$project) {
    $dir = Join-Path $SourceRoot $project
    if (-not (Test-Path -LiteralPath $dir)) { return }
    foreach ($f in (Get-ChildItem -LiteralPath $dir -Recurse -File -Filter '*.cs' | Sort-Object FullName)) {
        if ($f.FullName.Substring($SourceRoot.Length) -notmatch '\\(obj|bin|Worktree)\\') {
            $f
        }
    }
}

function Read-Tree([IO.FileInfo]$file) {
    [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($file.FullName)).GetRoot()
}

function Get-RelativePath([IO.FileInfo]$file) {
    $file.FullName.Substring($SourceRoot.Length + 1).Replace('\', '/')
}

function Get-SimpleName([string]$typeText) {
    if (-not $typeText) { return '' }
    $t = $typeText.Trim().TrimEnd('?', '!')
    $i = $t.IndexOf('<'); if ($i -ge 0) { $t = $t.Substring(0, $i) }
    $j = $t.LastIndexOf('.'); if ($j -ge 0) { $t = $t.Substring($j + 1) }
    $j = $t.LastIndexOf(':'); if ($j -ge 0) { $t = $t.Substring($j + 1) }
    $t
}

function Get-FullTypeName($decl) {
    $parts = @($decl.Identifier.ValueText)
    $p = $decl.Parent
    while ($p) {
        if ($p -is [Microsoft.CodeAnalysis.CSharp.Syntax.BaseNamespaceDeclarationSyntax]) { $parts = @($p.Name.ToString()) + $parts }
        elseif ($p -is [Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax]) { $parts = @($p.Identifier.ValueText) + $parts }
        $p = $p.Parent
    }
    $parts -join '.'
}

function Add-ToList([hashtable]$map, [string]$key, $value) {
    if (-not $map.ContainsKey($key)) { $map[$key] = [System.Collections.Generic.List[object]]::new() }
    $map[$key].Add($value)
}

function Get-AttributeNames($member) {
    foreach ($al in $member.AttributeLists) {
        foreach ($a in $al.Attributes) { (Get-SimpleName $a.Name.ToString()) -replace 'Attribute$', '' }
    }
}

# ---------------------------------------------------------------- production index

$productionProjects = @(Get-ChildItem -LiteralPath $SourceRoot -Directory -Filter 'RoslynSentinel.*' |
    Where-Object { $_.Name -notmatch '^RoslynSentinel\.(Tests|Utilities)' } | ForEach-Object Name | Sort-Object)

$typeIndex = @{}        # simple name -> decl entries (class/record/struct/interface)
$enumIndex = @{}        # simple name -> full names
$toolParts = @{}        # tool class candidate name -> decl entries
foreach ($project in $productionProjects) {
    $isToolProject = $project -match '^RoslynSentinel\.(Tools\.|Server\.)'
    foreach ($file in (Get-SourceFiles $project)) {
        $root = Read-Tree $file
        $rel = Get-RelativePath $file
        foreach ($node in $root.DescendantNodes()) {
            if ($node -is [Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax]) {
                $entry = [pscustomobject]@{ Project = $project; File = $rel; Node = $node; Full = (Get-FullTypeName $node) }
                Add-ToList $typeIndex $node.Identifier.ValueText $entry
                if ($isToolProject -and $node -is [Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax]) {
                    Add-ToList $toolParts $node.Identifier.ValueText $entry
                }
            }
            elseif ($node -is [Microsoft.CodeAnalysis.CSharp.Syntax.EnumDeclarationSyntax]) {
                Add-ToList $enumIndex $node.Identifier.ValueText (Get-FullTypeName $node)
            }
        }
    }
}

$toolClasses = @{}      # class name -> @{ Parts; Project; Methods (name -> list of method entries) }
foreach ($name in @($toolParts.Keys)) {
    $parts = $toolParts[$name]
    $isTool = $false
    foreach ($part in $parts) {
        if (@(Get-AttributeNames $part.Node) -contains 'McpServerToolType') { $isTool = $true }
        foreach ($m in $part.Node.Members) {
            if ($m -is [Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax] -and @(Get-AttributeNames $m) -contains 'McpServerTool') { $isTool = $true }
        }
    }
    if (-not $isTool) { continue }
    $methods = @{}
    foreach ($part in $parts) {
        foreach ($m in $part.Node.Members) {
            if ($m -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax]) { continue }
            if ($m.Modifiers.ToString() -notmatch '\bpublic\b') { continue }
            Add-ToList $methods $m.Identifier.ValueText ([pscustomobject]@{ Node = $m; File = $part.File; Class = $name })
        }
    }
    $toolClasses[$name] = @{ Parts = $parts; Project = $parts[0].Project; Methods = $methods }
}

# ---------------------------------------------------------------- tool-to-service binding

function Get-ParameterInfo($paramList) {
    foreach ($p in $paramList.Parameters) {
        [pscustomobject]@{
            Name     = $p.Identifier.ValueText
            Default  = $(if ($p.Default) { $p.Default.Value.ToString() } else { $null })
            IsParams = [bool]($p.Modifiers.ToString() -match '\bparams\b')
        }
    }
}

function Get-ConstantMap([string]$typeName) {
    $h = @{}
    foreach ($e in @($typeIndex[$typeName])) {
        if (-not $e) { continue }
        foreach ($m in $e.Node.Members) {
            if ($m -is [Microsoft.CodeAnalysis.CSharp.Syntax.FieldDeclarationSyntax] -and $m.Modifiers.ToString() -match '\bconst\b') {
                foreach ($v in $m.Declaration.Variables) {
                    if ($v.Initializer) { $h[$v.Identifier.ValueText] = $v.Initializer.Value.ToString() }
                }
            }
        }
    }
    $h
}

# The expression text a test file can compile on its own: class constants become their value, enum types are
# namespace-qualified, and a ';' inside a string literal is escaped.
function ConvertTo-InsertText([string]$text, [hashtable]$constants) {
    $t = $text
    if ($constants.ContainsKey($t)) { $t = $constants[$t] }
    elseif ($t -match '^(\w+)\.(\w+)$') {
        $owner = $Matches[1]; $member = $Matches[2]
        if ($enumIndex.ContainsKey($owner)) {
            $full = @($enumIndex[$owner] | Sort-Object -Unique)
            if ($full.Count -eq 1) { $t = "$($full[0]).$member" }
        }
        elseif ($typeIndex.ContainsKey($owner)) {
            $c = Get-ConstantMap $owner
            if ($c.ContainsKey($member)) { $t = $c[$member] }
        }
    }
    if ($t.Contains(';') -and $t -match '^"') { $t = $t.Replace(';', '\u003B') }
    $t
}

function Get-ComparableDefault([string]$text, [hashtable]$constants) {
    if ($null -eq $text) { return $null }
    $t = ((ConvertTo-InsertText $text $constants) -replace '\s+', '')
    if ($t -match '^(null!?|default!?|default\(.*\))$') { return 'default' }
    $t
}

# Methods named $name on a type and its base classes.
function Get-TypeMethods([string]$typeName, [string]$name, [int]$depth) {
    foreach ($e in @($typeIndex[$typeName])) {
        if (-not $e) { continue }
        foreach ($m in $e.Node.Members) {
            if ($m -is [Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax] -and $m.Identifier.ValueText -eq $name) {
                [pscustomobject]@{ Node = $m; Owner = $e }
            }
        }
        if ($depth -lt 4 -and $e.Node.BaseList) {
            foreach ($b in $e.Node.BaseList.Types) {
                $bn = Get-SimpleName $b.Type.ToString()
                if ($bn -ne $typeName) { Get-TypeMethods $bn $name ($depth + 1) }
            }
        }
    }
}

# Declared type of a field, property or primary-constructor parameter of a tool class.
function Get-ReceiverType($toolClass, [string]$receiver) {
    foreach ($part in $toolClass.Parts) {
        foreach ($m in $part.Node.Members) {
            if ($m -is [Microsoft.CodeAnalysis.CSharp.Syntax.FieldDeclarationSyntax]) {
                foreach ($v in $m.Declaration.Variables) {
                    if ($v.Identifier.ValueText -eq $receiver) { return (Get-SimpleName $m.Declaration.Type.ToString()) }
                }
            }
            elseif ($m -is [Microsoft.CodeAnalysis.CSharp.Syntax.PropertyDeclarationSyntax] -and $m.Identifier.ValueText -eq $receiver) {
                return (Get-SimpleName $m.Type.ToString())
            }
        }
        if ($part.Node.ParameterList) {
            foreach ($p in $part.Node.ParameterList.Parameters) {
                if ($p.Identifier.ValueText -eq $receiver) { return (Get-SimpleName $p.Type.ToString()) }
            }
        }
    }
    # A static call (no field, property or constructor parameter) is not a forward to a service.
    ''
}

function New-Binding([string]$shape, [string]$note) {
    [pscustomobject]@{
        Shape = $shape; ServiceType = ''; ServiceMethod = ''; Notes = @($(if ($note) { $note }))
        ParamMap = [ordered]@{}; InsertDefaults = [ordered]@{}; InsertConstants = [ordered]@{}
        Dropped = @(); Unbound = @()
    }
}

# Binds one tool-class method to the service method it forwards to.
function Get-Binding($entry, [int]$depth) {
    $m = $entry.Node
    $toolClass = $toolClasses[$entry.Class]
    $toolConstants = Get-ConstantMap $entry.Class
    $params = @(Get-ParameterInfo $m.ParameterList)

    $expr = $null
    if ($m.ExpressionBody) { $expr = $m.ExpressionBody.Expression }
    elseif ($m.Body -and $m.Body.Statements.Count -eq 1) {
        $s = $m.Body.Statements[0]
        if ($s -is [Microsoft.CodeAnalysis.CSharp.Syntax.ReturnStatementSyntax] -or $s -is [Microsoft.CodeAnalysis.CSharp.Syntax.ExpressionStatementSyntax]) { $expr = $s.Expression }
    }
    if ($expr -is [Microsoft.CodeAnalysis.CSharp.Syntax.AwaitExpressionSyntax]) { $expr = $expr.Expression }
    if ($expr -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax] -or
        $expr.Expression -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax]) {
        return (New-Binding 'Block' 'body is not a single call')
    }

    $called = $expr.Expression.Name.Identifier.ValueText
    $receiver = $expr.Expression.Expression.ToString() -replace '^this\.', ''
    $receiverType = $(if ($receiver -match '^\w+$') { Get-ReceiverType $toolClass $receiver } else { '' })
    if (-not $receiverType) { return (New-Binding 'Block' "Unresolved: receiver '$receiver'") }
    $arguments = @($expr.ArgumentList.Arguments)

    $isDelegator = $toolClasses.ContainsKey($receiverType) -and $receiverType -ne $entry.Class
    if ($isDelegator) {
        $candidates = @(foreach ($c in @($toolClasses[$receiverType].Methods[$called])) { if ($c) { [pscustomobject]@{ Node = $c.Node; Owner = $null; Entry = $c } } })
    }
    else {
        $declarations = @($typeIndex[$receiverType] | Where-Object { $_ })
        $inServices = @($declarations | Where-Object Project -like 'RoslynSentinel.Services.*')
        if ($inServices.Count) { $declarations = $inServices }
        if (-not $declarations.Count) { return (New-Binding 'Block' "Unresolved: type '$receiverType' of '$receiver' not found") }
        if (@($declarations.Full | Sort-Object -Unique).Count -gt 1) { return (New-Binding 'Block' "Unresolved: type name '$receiverType' is ambiguous") }
        $candidates = @(Get-TypeMethods $receiverType $called 0)
    }

    $fits = @(foreach ($c in $candidates) {
            $sp = @(Get-ParameterInfo $c.Node.ParameterList)
            $bound = [ordered]@{}
            $ok = $true
            for ($i = 0; $i -lt $arguments.Count; $i++) {
                $a = $arguments[$i]
                if ($a.NameColon) {
                    $n = $a.NameColon.Name.Identifier.ValueText
                    if ($sp.Name -notcontains $n) { $ok = $false; break }
                }
                else {
                    if ($i -ge $sp.Count) { $ok = $false; break }
                    $n = $sp[$i].Name
                }
                $bound[$n] = $a.Expression
            }
            if ($ok) {
                foreach ($p in $sp) {
                    if (-not $bound.Contains($p.Name) -and $null -eq $p.Default -and -not $p.IsParams) { $ok = $false }
                }
            }
            if ($ok) { [pscustomobject]@{ Candidate = $c; Parameters = $sp; Bound = $bound } }
        })
    if ($fits.Count -gt 1) {
        $exact = @($fits | Where-Object { $_.Parameters.Count -eq $arguments.Count })
        if ($exact.Count) { $fits = $exact }
    }
    if ($fits.Count -ne 1) { return (New-Binding 'Block' "Unresolved: $($fits.Count) overloads of $receiverType.$called fit the call") }
    $fit = $fits[0]

    $result = New-Binding '' $null
    $toolNames = @($params.Name)
    $used = @{}
    $allParameters = $true
    $positionalOwn = $arguments.Count -eq $params.Count
    $index = 0
    $serviceConstants = $(if ($isDelegator) { Get-ConstantMap $receiverType } else { Get-ConstantMap $fit.Candidate.Owner.Node.Identifier.ValueText })
    foreach ($serviceParam in @($fit.Bound.Keys)) {
        $argumentExpression = $fit.Bound[$serviceParam]
        $text = $argumentExpression.ToString()
        $plain = $text.TrimEnd('!').TrimStart('@')
        if ($toolNames -ccontains $plain) {
            $used[$plain] = $true
            $result.ParamMap[$plain] = $serviceParam
            if ($index -ge $params.Count -or $params[$index].Name -cne $plain -or $arguments[$index].NameColon) { $positionalOwn = $false }
            $toolDefault = ($params | Where-Object Name -ceq $plain).Default
            $serviceDefault = ($fit.Parameters | Where-Object Name -ceq $serviceParam).Default
            if ($null -ne $toolDefault -and
                (Get-ComparableDefault $toolDefault $toolConstants) -cne (Get-ComparableDefault $serviceDefault $serviceConstants)) {
                $result.InsertDefaults[$serviceParam] = ConvertTo-InsertText $toolDefault $toolConstants
            }
        }
        else {
            $allParameters = $false
            $positionalOwn = $false
            $insert = ConvertTo-InsertText $text $toolConstants
            # An unqualified helper call of the tool class is not in scope in a test file.
            if ($insert -match '^(\w+)\(' -and $toolClass.Methods.Count -and $Matches[1] -cne 'nameof') {
                $insert = "$($toolClass.Parts[0].Full).$insert"
                $result.Notes += "constant $serviceParam calls a member of the tool class; check it is visible to tests"
            }
            foreach ($token in $argumentExpression.DescendantTokens()) {
                if ($token.RawKind -eq $IdentifierKind -and $toolNames -ccontains $token.ValueText) {
                    $result.Notes += "Unresolved: argument for $serviceParam is an expression over tool parameter $($token.ValueText)"
                    break
                }
            }
            if ($insert.Contains(';')) { $result.Notes += "Unresolved: the expression for $serviceParam contains ';' and cannot be a list item" }
            else { $result.InsertConstants[$serviceParam] = $insert }
        }
        $index++
    }
    $result.Dropped = @($toolNames | Where-Object { -not $used.ContainsKey($_) })
    $result.Unbound = @($fit.Parameters.Name | Where-Object { -not $fit.Bound.Contains($_) })

    if ($isDelegator) {
        if ($depth -ge 3) { return (New-Binding 'Block' 'Unresolved: delegator chain too deep') }
        $next = Get-Binding $fit.Candidate.Entry ($depth + 1)
        if (-not $next.ServiceMethod) { return (New-Binding 'Block' "delegates to $receiverType.$called, which has no service method") }
        # Compose: outer tool param -> inner tool param -> service param.
        $composed = New-Binding 'Delegator' "delegates to $receiverType.$called"
        $composed.ServiceType = $next.ServiceType
        $composed.ServiceMethod = $next.ServiceMethod
        $composed.Notes += $next.Notes
        foreach ($k in @($result.ParamMap.Keys)) {
            $inner = $result.ParamMap[$k]
            if ($next.ParamMap.Contains($inner)) { $composed.ParamMap[$k] = $next.ParamMap[$inner] }
            else { $composed.Dropped += $k }
        }
        $composed.Dropped += $result.Dropped
        foreach ($k in @($next.InsertConstants.Keys)) { $composed.InsertConstants[$k] = $next.InsertConstants[$k] }
        foreach ($k in @($result.InsertConstants.Keys)) {
            if ($next.ParamMap.Contains($k)) { $composed.InsertConstants[$next.ParamMap[$k]] = $result.InsertConstants[$k] }
        }
        # The outer tool default wins; an inner default applies only to params the outer method never passes.
        foreach ($k in @($next.InsertDefaults.Keys)) { $composed.InsertDefaults[$k] = $next.InsertDefaults[$k] }
        foreach ($k in @($result.InsertDefaults.Keys)) {
            if ($next.ParamMap.Contains($k)) { $composed.InsertDefaults[$next.ParamMap[$k]] = $result.InsertDefaults[$k] }
        }
        $composed.Unbound = $next.Unbound
        return $composed
    }

    $result.ServiceType = @($typeIndex[$receiverType] | Where-Object { $_.Full -and ($_.Project -like 'RoslynSentinel.Services.*') })[0].Full
    if (-not $result.ServiceType) {
        $result.ServiceType = $typeIndex[$receiverType][0].Full
        $result.Notes += 'service type is outside Services.*'
    }
    $result.ServiceMethod = $called
    if ($positionalOwn -and $called -ceq $m.Identifier.ValueText) { $result.Shape = 'A' }
    elseif ($allParameters) { $result.Shape = 'B' }
    else { $result.Shape = 'C' }
    $result
}

function Join-Pairs($map, [string]$separator) {
    (@(foreach ($k in $map.Keys) { "$k$separator$($map[$k])" })) -join ';'
}

$mapRows = [System.Collections.Generic.List[object]]::new()
foreach ($className in ($toolClasses.Keys | Sort-Object)) {
    $class = $toolClasses[$className]
    foreach ($methodName in ($class.Methods.Keys | Sort-Object)) {
        foreach ($entry in $class.Methods[$methodName]) {
            $wire = ''
            foreach ($al in $entry.Node.AttributeLists) {
                foreach ($a in $al.Attributes) {
                    if (((Get-SimpleName $a.Name.ToString()) -replace 'Attribute$', '') -ne 'McpServerTool') { continue }
                    $wire = $methodName
                    if ($a.ArgumentList) {
                        foreach ($x in $a.ArgumentList.Arguments) {
                            if ($x.NameEquals -and $x.NameEquals.Name.ToString() -eq 'Name') {
                                $v = $x.Expression.ToString()
                                if ($v -match '^"(.*)"$') { $wire = $Matches[1] }
                                else {
                                    $constants = Get-ConstantMap $className
                                    if ($v -match '^(\w+)\.(\w+)$') { $constants = Get-ConstantMap $Matches[1]; $v = $Matches[2] }
                                    $wire = $(if ($constants.ContainsKey($v)) { $constants[$v].Trim('"') } else { $x.Expression.ToString() })
                                }
                            }
                        }
                    }
                }
            }
            $b = Get-Binding $entry 0
            $mapRows.Add([pscustomobject][ordered]@{
                    ToolClass            = $className
                    ToolMethod           = $methodName
                    WireName             = $wire
                    ToolFile             = $entry.File
                    ServiceType          = $b.ServiceType
                    ServiceMethod        = $b.ServiceMethod
                    ServiceProperty      = ((Get-SimpleName $b.ServiceType) -replace 'Service$', '')
                    Shape                = $b.Shape
                    ParamMap             = Join-Pairs $b.ParamMap '>'
                    InsertDefaults       = Join-Pairs $b.InsertDefaults '='
                    InsertConstants      = Join-Pairs $b.InsertConstants '='
                    DroppedToolParams    = @($b.Dropped) -join ';'
                    UnboundServiceParams = @($b.Unbound) -join ';'
                    Notes                = (@($b.Notes | Where-Object { $_ }) -join ' | ').Replace(';', ',')
                })
        }
    }
}

# ---------------------------------------------------------------- test index

$publicMethodOwners = @{}   # method name -> tool classes
foreach ($c in $toolClasses.Keys) {
    foreach ($n in $toolClasses[$c].Methods.Keys) { Add-ToList $publicMethodOwners $n $c }
}

$testFiles = [System.Collections.Generic.List[object]]::new()
$testClasses = @{}      # simple name -> @{ Project; File; Node }
$testMethods = @{}      # method name -> @{ File; ReturnType node }
$holderMembers = @{}    # member name -> tool classes it is typed as
foreach ($project in ($InScopeProjects + $SupportProjects)) {
    foreach ($file in (Get-SourceFiles $project)) {
        $root = Read-Tree $file
        $info = [pscustomobject]@{ Project = $project; Rel = (Get-RelativePath $file); Name = $file.Name; Root = $root; InScope = $InScopeProjects -contains $project }
        $testFiles.Add($info)
        foreach ($node in $root.DescendantNodes()) {
            if ($node -is [Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax]) {
                Add-ToList $testClasses $node.Identifier.ValueText ([pscustomobject]@{ Project = $project; File = $info.Rel; Node = $node })
                if ($node.ParameterList) {
                    foreach ($p in $node.ParameterList.Parameters) {
                        $t = Get-SimpleName "$($p.Type)"
                        if ($toolClasses.ContainsKey($t)) { Add-ToList $holderMembers $p.Identifier.ValueText $t }
                    }
                }
            }
            elseif ($node -is [Microsoft.CodeAnalysis.CSharp.Syntax.PropertyDeclarationSyntax]) {
                $t = Get-SimpleName $node.Type.ToString()
                if ($toolClasses.ContainsKey($t)) { Add-ToList $holderMembers $node.Identifier.ValueText $t }
            }
            elseif ($node -is [Microsoft.CodeAnalysis.CSharp.Syntax.FieldDeclarationSyntax]) {
                $t = Get-SimpleName $node.Declaration.Type.ToString()
                if ($toolClasses.ContainsKey($t)) {
                    foreach ($v in $node.Declaration.Variables) { Add-ToList $holderMembers $v.Identifier.ValueText $t }
                }
            }
            elseif ($node -is [Microsoft.CodeAnalysis.CSharp.Syntax.TupleElementSyntax]) {
                $t = Get-SimpleName $node.Type.ToString()
                if ($toolClasses.ContainsKey($t) -and $node.Identifier.ValueText) { Add-ToList $holderMembers $node.Identifier.ValueText $t }
            }
            elseif ($node -is [Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax]) {
                Add-ToList $testMethods $node.Identifier.ValueText ([pscustomobject]@{ File = $info.Rel; ReturnType = $node.ReturnType })
            }
            elseif ($node -is [Microsoft.CodeAnalysis.CSharp.Syntax.LocalFunctionStatementSyntax]) {
                Add-ToList $testMethods $node.Identifier.ValueText ([pscustomobject]@{ File = $info.Rel; ReturnType = $node.ReturnType })
            }
        }
    }
}

# ---------------------------------------------------------------- holder typing

# Return type node of a test helper: same-file declarations win; $null when the candidates disagree.
function Get-HelperReturnType([string]$name, [string]$file) {
    $c = @($testMethods[$name] | Where-Object { $_ })
    $same = @($c | Where-Object File -eq $file)
    if ($same.Count) { $c = $same }
    if (-not $c.Count) { return $null }
    if (@($c | ForEach-Object { $_.ReturnType.ToString() } | Sort-Object -Unique).Count -gt 1) { return $null }
    $c[0].ReturnType
}

function Get-TaskResultType($type) {
    if ($type -is [Microsoft.CodeAnalysis.CSharp.Syntax.GenericNameSyntax] -and $type.Identifier.ValueText -in 'Task', 'ValueTask') {
        return $type.TypeArgumentList.Arguments[0]
    }
    $type
}

# Fields and properties of a test class and its base classes.
function Find-Member($typeDecl, [string]$name, [int]$depth) {
    $inits = @(); $type = $null
    foreach ($m in $typeDecl.Members) {
        if ($m -is [Microsoft.CodeAnalysis.CSharp.Syntax.FieldDeclarationSyntax]) {
            foreach ($v in $m.Declaration.Variables) {
                if ($v.Identifier.ValueText -ceq $name) { $type = $m.Declaration.Type; if ($v.Initializer) { $inits += $v.Initializer.Value } }
            }
        }
        elseif ($m -is [Microsoft.CodeAnalysis.CSharp.Syntax.PropertyDeclarationSyntax] -and $m.Identifier.ValueText -ceq $name) {
            $type = $m.Type
            if ($m.Initializer) { $inits += $m.Initializer.Value }
            if ($m.ExpressionBody) { $inits += $m.ExpressionBody.Expression }
        }
    }
    if ($typeDecl.ParameterList) {
        foreach ($p in $typeDecl.ParameterList.Parameters) { if ($p.Identifier.ValueText -ceq $name) { $type = $p.Type } }
    }
    if ($type) { return @{ Type = $type; Inits = $inits; Position = -1 } }
    if ($depth -lt 4 -and $typeDecl.BaseList) {
        foreach ($b in $typeDecl.BaseList.Types) {
            foreach ($c in @($testClasses[(Get-SimpleName $b.Type.ToString())])) {
                if (-not $c) { continue }
                $r = Find-Member $c.Node $name ($depth + 1)
                if ($r) { return $r }
            }
        }
    }
    $null
}

function Find-Declaration($use, [string]$name) {
    $n = $use.Parent
    while ($n) {
        if ($n -is [Microsoft.CodeAnalysis.CSharp.Syntax.BaseMethodDeclarationSyntax] -or $n -is [Microsoft.CodeAnalysis.CSharp.Syntax.LocalFunctionStatementSyntax] -or
            $n -is [Microsoft.CodeAnalysis.CSharp.Syntax.ParenthesizedLambdaExpressionSyntax]) {
            foreach ($p in $n.ParameterList.Parameters) {
                if ($p.Identifier.ValueText -ceq $name) { return @{ Type = $p.Type; Inits = @(); Position = -1; Lambda = -not $p.Type } }
            }
        }
        elseif ($n -is [Microsoft.CodeAnalysis.CSharp.Syntax.SimpleLambdaExpressionSyntax]) {
            if ($n.Parameter.Identifier.ValueText -ceq $name) { return @{ Type = $null; Inits = @(); Position = -1; Lambda = $true } }
        }
        elseif ($n -is [Microsoft.CodeAnalysis.CSharp.Syntax.ForEachStatementSyntax]) {
            if ($n.Identifier.ValueText -ceq $name) { return @{ Type = $n.Type; Inits = @(); Position = -1 } }
        }
        elseif ($n -is [Microsoft.CodeAnalysis.CSharp.Syntax.UsingStatementSyntax] -and $n.Declaration) {
            foreach ($v in $n.Declaration.Variables) {
                if ($v.Identifier.ValueText -ceq $name) {
                    return @{ Type = $n.Declaration.Type; Inits = @(if ($v.Initializer) { $v.Initializer.Value }); Position = -1 }
                }
            }
        }
        elseif ($n -is [Microsoft.CodeAnalysis.CSharp.Syntax.BlockSyntax] -or $n -is [Microsoft.CodeAnalysis.CSharp.Syntax.SwitchSectionSyntax]) {
            foreach ($s in $n.Statements) {
                if ($s.SpanStart -gt $use.SpanStart) { break }
                if ($s -is [Microsoft.CodeAnalysis.CSharp.Syntax.LocalDeclarationStatementSyntax]) {
                    foreach ($v in $s.Declaration.Variables) {
                        if ($v.Identifier.ValueText -cne $name) { continue }
                        $inits = @(if ($v.Initializer) { $v.Initializer.Value })
                        foreach ($a in $n.DescendantNodes()) {
                            if ($a -is [Microsoft.CodeAnalysis.CSharp.Syntax.AssignmentExpressionSyntax] -and $a.Left.ToString() -ceq $name) { $inits += $a.Right }
                        }
                        return @{ Type = $s.Declaration.Type; Inits = $inits; Position = -1 }
                    }
                }
                elseif ($s -is [Microsoft.CodeAnalysis.CSharp.Syntax.ExpressionStatementSyntax] -and
                    $s.Expression -is [Microsoft.CodeAnalysis.CSharp.Syntax.AssignmentExpressionSyntax] -and
                    $s.Expression.Left -is [Microsoft.CodeAnalysis.CSharp.Syntax.DeclarationExpressionSyntax] -and
                    $s.Expression.Left.Designation -is [Microsoft.CodeAnalysis.CSharp.Syntax.ParenthesizedVariableDesignationSyntax]) {
                    # var (a, b) = Helper();
                    $i = 0
                    foreach ($d in $s.Expression.Left.Designation.Variables) {
                        if ($d.ToString() -ceq $name) { return @{ Type = $null; Inits = @($s.Expression.Right); Position = $i } }
                        $i++
                    }
                }
            }
        }
        elseif ($n -is [Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax]) {
            $r = Find-Member $n $name 0
            if ($r) {
                foreach ($a in $n.DescendantNodes()) {
                    if ($a -is [Microsoft.CodeAnalysis.CSharp.Syntax.AssignmentExpressionSyntax] -and
                        ($a.Left.ToString() -ceq $name -or $a.Left.ToString() -ceq "this.$name")) { $r.Inits += $a.Right }
                }
                return $r
            }
        }
        $n = $n.Parent
    }
    $null
}

function Remove-Wrapping($expression) {
    while ($expression) {
        if ($expression -is [Microsoft.CodeAnalysis.CSharp.Syntax.ParenthesizedExpressionSyntax]) { $expression = $expression.Expression }
        elseif ($expression -is [Microsoft.CodeAnalysis.CSharp.Syntax.PostfixUnaryExpressionSyntax]) { $expression = $expression.Operand }
        elseif ($expression -is [Microsoft.CodeAnalysis.CSharp.Syntax.CastExpressionSyntax]) { $expression = $expression.Expression }
        elseif ($expression -is [Microsoft.CodeAnalysis.CSharp.Syntax.AwaitExpressionSyntax]) { $expression = $expression.Expression }
        else { break }
    }
    $expression
}

# The tool class an expression that builds a holder evaluates to, with the initializer form; $null when it is none.
function Get-Construction($expression, [string]$file) {
    if ($expression -is [Microsoft.CodeAnalysis.CSharp.Syntax.ObjectCreationExpressionSyntax]) {
        $t = Get-SimpleName $expression.Type.ToString()
        if ($toolClasses.ContainsKey($t)) { return @{ Class = $t; Form = 'new' } }
        return $null
    }
    if ($expression -is [Microsoft.CodeAnalysis.CSharp.Syntax.ImplicitObjectCreationExpressionSyntax]) {
        $p = $expression.Parent
        while ($p -and $p -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.VariableDeclarationSyntax] -and $p -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax]) { $p = $p.Parent }
        if ($p) {
            $t = Get-SimpleName "$(if ($p -is [Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax]) { $p.ReturnType } else { $p.Type })"
            if ($toolClasses.ContainsKey($t)) { return @{ Class = $t; Form = 'new' } }
        }
        return $null
    }
    if ($expression -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax]) { return $null }
    $callee = $expression.Expression
    $name = $(if ($callee -is [Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax]) { $callee.Name } else { $callee })
    $single = $expression.ArgumentList.Arguments.Count -eq 1
    if ($name -is [Microsoft.CodeAnalysis.CSharp.Syntax.GenericNameSyntax]) {
        $t = Get-SimpleName $name.TypeArgumentList.Arguments[0].ToString()
        if ($toolClasses.ContainsKey($t)) {
            return @{ Class = $t; Form = $(if ($name.Identifier.ValueText -eq 'GetRequiredService') { 'GetRequiredService' } else { 'other' }) }
        }
    }
    $member = "$($name.Identifier.ValueText)"
    if ($callee.ToString() -match '(^|\.)TestTools(Advanced)?\.\w+$') {
        if ($toolClasses.ContainsKey($member)) { return @{ Class = $member; Form = $(if ($single) { 'TestTools.X(m)' } else { 'other' }) } }
        if ($toolClasses.ContainsKey(($member -replace '^Create', ''))) { return @{ Class = $member -replace '^Create', ''; Form = 'other' } }
    }
    if ($callee.ToString() -match '(^|\.)BatteryToolFactory\.Create\w+$') {
        $t = $member -replace '^Create', ''
        if ($toolClasses.ContainsKey($t)) { return @{ Class = $t; Form = $(if ($single) { 'BatteryToolFactory.CreateX(m)' } else { 'other' }) } }
    }
    $returnType = Get-HelperReturnType $member $file
    if ($returnType) {
        $t = Get-SimpleName (Get-TaskResultType $returnType).ToString()
        if ($toolClasses.ContainsKey($t)) { return @{ Class = $t; Form = 'helper' } }
    }
    $null
}

function Get-ExpressionClass($expression, [string]$file, [string]$method, [int]$depth) {
    if ($depth -gt 5) { return $null }
    $e = Remove-Wrapping $expression
    if (-not $e) { return $null }
    if ($e -is [Microsoft.CodeAnalysis.CSharp.Syntax.ConditionalAccessExpressionSyntax]) { return $null }
    $built = Get-Construction $e $file
    if ($built) { return $built.Class }
    $name = $null
    if ($e -is [Microsoft.CodeAnalysis.CSharp.Syntax.IdentifierNameSyntax]) { $name = $e.Identifier.ValueText }
    elseif ($e -is [Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax] -and $e.Expression -is [Microsoft.CodeAnalysis.CSharp.Syntax.ThisExpressionSyntax]) { $name = $e.Name.Identifier.ValueText }
    if ($name) {
        $d = Find-Declaration $e $name
        if (-not $d) { return $null }
        if ($d.Lambda -and $method) {
            # An untyped lambda parameter (a Func<XTools, ...> delegate): the one tool class the file names with this method.
            $owners = @($publicMethodOwners[$method] | Sort-Object -Unique | Where-Object { $fileNamed.ContainsKey($_) })
            if ($owners.Count -eq 1) { return $owners[0] }
            return $null
        }
        $declared = Get-SimpleName "$($d.Type)"
        if ($toolClasses.ContainsKey($declared)) { return $declared }
        if ($declared -and $declared -ne 'var') { return $null }
        foreach ($init in $d.Inits) {
            if ($d.Position -ge 0) {
                $call = Remove-Wrapping $init
                if ($call -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax]) { continue }
                $called = $(if ($call.Expression -is [Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax]) { $call.Expression.Name } else { $call.Expression })
                $rt = Get-TaskResultType (Get-HelperReturnType "$($called.Identifier.ValueText)" $file)
                if ($rt -is [Microsoft.CodeAnalysis.CSharp.Syntax.TupleTypeSyntax] -and $rt.Elements.Count -gt $d.Position) {
                    $t = Get-SimpleName $rt.Elements[$d.Position].Type.ToString()
                    if ($toolClasses.ContainsKey($t)) { return $t }
                }
                continue
            }
            $c = Get-ExpressionClass $init $file $method ($depth + 1)
            if ($c) { return $c }
        }
        return $null
    }
    if ($e -is [Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax]) {
        # A member of a holder record, fixture or tuple (h.Tools): only when the name leads to one class.
        $member = $e.Name.Identifier.ValueText
        $classes = @($holderMembers[$member] | Sort-Object -Unique | Where-Object { $_ -and (-not $method -or $toolClasses[$_].Methods.ContainsKey($method)) })
        if ($classes.Count -eq 1) { return $classes[0] }
    }
    $null
}

# ---------------------------------------------------------------- test scan

$callLines = @{}        # class -> rel -> set of lines
$naming = @{}           # class -> rel -> $true
$reflection = @{}       # class -> rel -> trigger text
$forms = @{}            # class -> set of forms
$factoryFiles = @{}     # class -> set of rel
$inScopeInfo = @{}      # rel -> file info
foreach ($info in $testFiles) {
    if (-not $info.InScope) { continue }
    $inScopeInfo[$info.Rel] = $info
    $named = @{}
    foreach ($token in $info.Root.DescendantTokens()) {
        if ($token.RawKind -eq $IdentifierKind -and $toolClasses.ContainsKey($token.ValueText)) { $named[$token.ValueText] = $true }
    }
    $triggers = @{}     # class -> set of trigger names
    $hasGetMethod = $false
    $built = @{}
    $invocations = [System.Collections.Generic.List[object]]::new()
    foreach ($node in $info.Root.DescendantNodes()) {
        if ($node -is [Microsoft.CodeAnalysis.CSharp.Syntax.TypeOfExpressionSyntax]) {
            $t = Get-SimpleName $node.Type.ToString()
            if ($toolClasses.ContainsKey($t)) { Add-ToList $triggers $t 'typeof' }
            continue
        }
        if ($node -is [Microsoft.CodeAnalysis.CSharp.Syntax.ImplicitObjectCreationExpressionSyntax] -or
            $node -is [Microsoft.CodeAnalysis.CSharp.Syntax.ObjectCreationExpressionSyntax]) {
            $c = Get-Construction $node $info.Rel
            if ($c) { Add-ToList $built $c.Class $c.Form }
            continue
        }
        if ($node -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax]) { continue }
        $callee = $node.Expression
        if ($callee -is [Microsoft.CodeAnalysis.CSharp.Syntax.IdentifierNameSyntax] -and $callee.Identifier.ValueText -eq 'nameof') {
            foreach ($token in $node.ArgumentList.DescendantTokens()) {
                if ($token.RawKind -eq $IdentifierKind -and $toolClasses.ContainsKey($token.ValueText)) { Add-ToList $triggers $token.ValueText 'nameof' }
            }
            continue
        }
        $c = Get-Construction $node $info.Rel
        if ($c) { Add-ToList $built $c.Class $c.Form }
        $calledName = $null
        if ($callee -is [Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax]) { $calledName = $callee.Name.Identifier.ValueText }
        elseif ($callee -is [Microsoft.CodeAnalysis.CSharp.Syntax.MemberBindingExpressionSyntax]) { $calledName = $callee.Name.Identifier.ValueText }
        elseif ($callee -is [Microsoft.CodeAnalysis.CSharp.Syntax.SimpleNameSyntax]) { $calledName = $callee.Identifier.ValueText }
        if ($calledName -eq 'GetMethod') { $hasGetMethod = $true }
        if ($callee -is [Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax] -and $publicMethodOwners.ContainsKey($calledName)) {
            $invocations.Add($callee)
        }
    }

    $fileNamed = $named
    $fileCalls = @{}
    foreach ($access in $invocations) {
        $method = $access.Name.Identifier.ValueText
        $class = Get-ExpressionClass $access.Expression $info.Rel $method 0
        if (-not $class -or -not $toolClasses[$class].Methods.ContainsKey($method)) { continue }
        if (-not $fileCalls.ContainsKey($class)) { $fileCalls[$class] = [System.Collections.Generic.HashSet[int]]::new() }
        [void]$fileCalls[$class].Add($access.Name.GetLocation().GetLineSpan().StartLinePosition.Line + 1)
    }

    $isFactory = $info.Name -match '^(BatteryToolFactory|TestTools)\w*\.cs$'
    foreach ($class in (@($named.Keys) + @($fileCalls.Keys) | Sort-Object -Unique)) {
        if (-not $naming.ContainsKey($class)) { $naming[$class] = @{}; $callLines[$class] = @{}; $reflection[$class] = @{}; $forms[$class] = @{}; $factoryFiles[$class] = @{} }
        if ($isFactory) { $factoryFiles[$class][$info.Rel] = $true; continue }
        $found = @($triggers[$class] | Where-Object { $_ } | Sort-Object -Unique)
        if ($hasGetMethod) { $found += 'GetMethod' }
        if ($named.ContainsKey($class) -and $found.Count) {
            $reflection[$class][$info.Rel] = $found -join '+'
        }
        else {
            $naming[$class][$info.Rel] = $true
            foreach ($form in @($built[$class])) { if ($form) { $forms[$class][$form] = $true } }
        }
        if ($fileCalls.ContainsKey($class)) { $callLines[$class][$info.Rel] = $fileCalls[$class] }
    }
}

# ---------------------------------------------------------------- fixtures

$testAttributes = 'Test', 'TestCase', 'TestCaseSource', 'Theory'

function Get-TestCount([string]$className, [string]$project, [hashtable]$seen) {
    if ($seen.ContainsKey($className)) { return 0 }
    $seen[$className] = $true
    $count = 0
    foreach ($part in @($testClasses[$className] | Where-Object { $_ -and $_.Project -eq $project })) {
        foreach ($m in $part.Node.Members) {
            if ($m -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax]) { continue }
            $names = @(Get-AttributeNames $m)
            $cases = @($names | Where-Object { $_ -eq 'TestCase' }).Count
            if ($cases) { $count += $cases }
            elseif (@($names | Where-Object { $_ -in $testAttributes }).Count) { $count++ }
        }
        if ($part.Node.BaseList) {
            foreach ($b in $part.Node.BaseList.Types) { $count += Get-TestCount (Get-SimpleName $b.Type.ToString()) $project $seen }
        }
    }
    $count
}

function Test-IsAbstract([string]$className, [string]$project) {
    [bool]@($testClasses[$className] | Where-Object { $_.Project -eq $project -and $_.Node.Modifiers.ToString() -match '\b(abstract|static)\b' }).Count
}

$derived = @{}          # "project|base" -> derived class names
foreach ($name in $testClasses.Keys) {
    foreach ($part in $testClasses[$name]) {
        if (-not $part.Node.BaseList) { continue }
        foreach ($b in $part.Node.BaseList.Types) { Add-ToList $derived "$($part.Project)|$(Get-SimpleName $b.Type.ToString())" $name }
    }
}

function Get-FileFixtures($info) {
    $queue = [System.Collections.Generic.Queue[string]]::new()
    foreach ($node in $info.Root.DescendantNodes()) {
        if ($node -is [Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax]) { $queue.Enqueue($node.Identifier.ValueText) }
    }
    $done = @{}
    while ($queue.Count) {
        $name = $queue.Dequeue()
        if ($done.ContainsKey($name)) { continue }
        $done[$name] = $true
        if (Test-IsAbstract $name $info.Project) {
            foreach ($d in @($derived["$($info.Project)|$name"])) { if ($d) { $queue.Enqueue($d) } }
            continue
        }
        $count = Get-TestCount $name $info.Project @{}
        if ($count) { [pscustomobject]@{ Project = $info.Project; Name = $name; Tests = $count } }
    }
}

$fixtureCache = @{}

# ---------------------------------------------------------------- class tiers

$tierRows = [System.Collections.Generic.List[object]]::new()
foreach ($class in ($naming.Keys | Sort-Object)) {
    $rows = @($mapRows | Where-Object ToolClass -ceq $class)
    $services = @($rows.ServiceType | Where-Object { $_ } | Sort-Object -Unique)
    $project = $toolClasses[$class].Project
    $changed = @($rows | Where-Object { $_.ServiceMethod -and ($_.ServiceMethod -cne $_.ToolMethod -or $_.InsertDefaults -or $_.InsertConstants) }).Count
    $tier = if ($TierThreeProjects -contains $project) { 3 } elseif ($services.Count -gt 1) { 2 } elseif ($changed) { 1 } else { 0 }

    $files = @($naming[$class].Keys | Sort-Object)
    $lines = 0
    foreach ($f in $files) { if ($callLines[$class].ContainsKey($f)) { $lines += $callLines[$class][$f].Count } }

    $fixtures = @{}
    foreach ($f in $files) {
        if (-not $fixtureCache.ContainsKey($f)) { $fixtureCache[$f] = @(Get-FileFixtures $inScopeInfo[$f]) }
        foreach ($x in $fixtureCache[$f]) { $fixtures["$($x.Project)=$($x.Name)"] = $x }
    }
    $perProject = @($fixtures.Values | Group-Object Project | Sort-Object Name | ForEach-Object { "$($_.Name)=$(($_.Group | Measure-Object Tests -Sum).Sum)" })

    $notes = @()
    if ($class -eq 'AsyncifyTools') { $notes += 'SKIPPED-EXCLUDED: custom construction, and a direct service call skips the tool guard' }
    elseif ($tier -eq 3 -and $services.Count -gt 1) { $notes += 'SKIPPED-EXCLUDED: tier 3 class with more than one service type' }
    elseif (-not $services.Count) { $notes += 'SKIPPED-EXCLUDED: no method binds to a service' }
    # TODO: a class whose only test file is reflection-excluded (WorkspaceReadNavigationTools) gets an empty InScopeFiles; plan Step 7 names it as the tier 2 pilot.
    if (-not $lines) { $notes += 'no call sites in InScopeFiles' }
    $factories = @($factoryFiles[$class].Keys | Sort-Object)
    if ($factories.Count) { $notes += "factory files left on the tool: $($factories -join ', ')" }
    $excluded = @($reflection[$class].Keys | Sort-Object)
    if ($excluded.Count) {
        $notes += "reflection: $((@($excluded | ForEach-Object { "$_ ($($reflection[$class][$_]))" })) -join ', ')"
    }

    $tierRows.Add([pscustomobject][ordered]@{
            ToolClass               = $class
            ToolProject             = $project
            ServiceTypes            = $services -join ';'
            Tier                    = $tier
            InScopeFiles            = $files -join ';'
            InScopeLines            = $lines
            Fixtures                = @($fixtures.Keys | Sort-Object) -join ';'
            TestsPerProject         = $perProject -join ';'
            ReflectionExcludedFiles = $excluded -join ';'
            FactoryForms            = @($forms[$class].Keys | Sort-Object) -join ';'
            Notes                   = $notes -join ' | '
        })
}

New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
$mapRows | Export-Csv -LiteralPath (Join-Path $OutDir 'tool-service-map.csv') -NoTypeInformation -Encoding utf8
$tierRows | Export-Csv -LiteralPath (Join-Path $OutDir 'class-tiers.csv') -NoTypeInformation -Encoding utf8

$wired = @($mapRows | Where-Object WireName)
Write-Host ("tool-service-map.csv: {0} rows, {1} tool methods ({2})" -f $mapRows.Count, $wired.Count,
    ((@($wired | Group-Object Shape | Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Count)" })) -join ' '))
Write-Host ("class-tiers.csv: {0} classes" -f $tierRows.Count)
Write-Host "written to $OutDir"
