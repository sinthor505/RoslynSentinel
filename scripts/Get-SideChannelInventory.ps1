#Requires -Version 7
<#
.SYNOPSIS
    Inventory of otherData sources and payload side-channel members (plan_otherdata_payload_pruning, Step 1).

.DESCRIPTION
    Parses every .cs file of every project whose name has no ".Tests" (bin/obj excluded) with the Roslyn
    parser that ships with PowerShell, and writes side-channel-inventory.csv under the scratch root
    (scripts/roslynsentinel-scratch.ps1) with columns Kind, File, Line, Name:
      OtherDataNew      'new OtherDataItem(' or a target-typed 'new(' declared as OtherDataItem; Name = enclosing method
      OtherDataFactory  'OtherDataItem.X(...)' call; Name = enclosing method
      OtherDataHelper   call of a method, declared in the same file, that returns OtherDataItem(s); Name = enclosing method
      Property, Field, RecordParameter, Method
                        string or string-collection member (or method result) with a side-channel name; Name = Type.Member
      AnonymousProperty anonymous-object property with a side-channel name; Name = enclosing method:property
    It over-reports and judges nothing; the verdicts live in the plan. Syntax only: an OtherDataItem built
    by a target-typed 'new(' whose type is only known from the called signature is not listed.

.PARAMETER ScratchRoot
    Scratch root to write under; default is the usual scratch-root lookup.

.EXAMPLE
    pwsh scripts/Get-SideChannelInventory.ps1
#>
[CmdletBinding()]
param([string]$ScratchRoot)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'roslynsentinel-scratch.ps1')
Add-Type -Path (Join-Path $PSHOME 'Microsoft.CodeAnalysis.dll'), (Join-Path $PSHOME 'Microsoft.CodeAnalysis.CSharp.dll')

$repoRoot = Get-RoslynSentinelRepoRootOrDefault
$namePattern = '(Note|Notes|Warning|Warnings|Message|Detail|Hint|Summary|Directive|Caveat|Reason|Advice|Guidance|NextStep|Recommendation|Rationale)$|^(next|message)$'
$stringType = '\b[Ss]tring\b'

function Get-EnclosingName {
    param($Node)

    $parts = [System.Collections.Generic.List[string]]::new()
    for ($n = $Node.Parent; $null -ne $n; $n = $n.Parent) {
        switch -Regex ($n.GetType().Name) {
            '^(Method|LocalFunctionStatement|Property)(Declaration)?Syntax$|^LocalFunctionStatementSyntax$' { $parts.Insert(0, $n.Identifier.Text) }
            '^ConstructorDeclarationSyntax$' { $parts.Insert(0, '.ctor') }
            '^(Class|Struct|Record|Interface)DeclarationSyntax$' { $parts.Insert(0, $n.Identifier.Text) }
            '^VariableDeclaratorSyntax$' { if ($n.Parent.Parent.GetType().Name -eq 'FieldDeclarationSyntax') { $parts.Insert(0, $n.Identifier.Text) } }
        }
    }
    return $parts -join '.'
}

function New-Row {
    param([string]$Kind, [string]$File, $Node, [string]$Name)

    [pscustomobject]@{
        Kind = $Kind
        File = $File
        Line = $Node.GetLocation().GetLineSpan().StartLinePosition.Line + 1
        Name = $Name
    }
}

$projects = Get-ChildItem -LiteralPath $repoRoot -Directory |
    Where-Object { $_.Name -notmatch '^(Worktree|bin|obj)$|^[._]' } |
    ForEach-Object { Get-ChildItem -LiteralPath $_.FullName -Filter *.csproj -File -Recurse -Depth 1 } |
    Where-Object { $_.BaseName -notmatch '\.Tests' }

$files = $projects |
    ForEach-Object { Get-ChildItem -LiteralPath $_.DirectoryName -Filter *.cs -File -Recurse } |
    Where-Object { $_.FullName.Substring($repoRoot.Length) -notmatch '[\\/](bin|obj|Worktree)[\\/]|\.Tests[\\./]' } |
    Sort-Object FullName -Unique

$options = [Microsoft.CodeAnalysis.CSharp.CSharpParseOptions]::Default.WithLanguageVersion(
    [Microsoft.CodeAnalysis.CSharp.LanguageVersion]::Preview)

$rows = foreach ($file in $files) {
    $text = [System.IO.File]::ReadAllText($file.FullName)
    $relative = [System.IO.Path]::GetRelativePath($repoRoot, $file.FullName).Replace('\', '/')
    $tree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($text, $options)

    $nodes = @($tree.GetRoot().DescendantNodes())
    # Methods of this file that hand back OtherDataItem(s): their call sites are otherData sources too.
    $helpers = @($nodes.Where({
        $_.GetType().Name -in 'MethodDeclarationSyntax', 'LocalFunctionStatementSyntax' -and "$($_.ReturnType)" -match '\bOtherDataItem\b'
    }).ForEach({ $_.Identifier.Text }))

    foreach ($node in $nodes) {
        switch ($node.GetType().Name) {
            'ObjectCreationExpressionSyntax' {
                if ($node.Type.ToString() -match '(^|\.)OtherDataItem$') {
                    New-Row 'OtherDataNew' $relative $node (Get-EnclosingName $node)
                }
            }
            'ImplicitObjectCreationExpressionSyntax' {
                # Target-typed new: the nearest declared type on the way up says whether it builds an OtherDataItem.
                for ($n = $node.Parent; $null -ne $n; $n = $n.Parent) {
                    $declared = switch -Regex ($n.GetType().Name) {
                        '^VariableDeclarationSyntax$' { $n.Type }
                        '^(MethodDeclaration|LocalFunctionStatement)Syntax$' { $n.ReturnType }
                        '^PropertyDeclarationSyntax$' { $n.Type }
                        '^(ObjectCreationExpression|ArgumentList|Argument)Syntax$' { 'stop' }
                    }
                    if ($declared) {
                        if ("$declared" -match '\bOtherDataItem\b') {
                            New-Row 'OtherDataNew' $relative $node (Get-EnclosingName $node)
                        }
                        break
                    }
                }
            }
            'InvocationExpressionSyntax' {
                if ($node.Expression.ToString() -match '(^|\.)OtherDataItem\s*\.\s*\w+$') {
                    New-Row 'OtherDataFactory' $relative $node (Get-EnclosingName $node)
                }
                elseif ($helpers -ccontains $node.Expression.ToString()) {
                    New-Row 'OtherDataHelper' $relative $node (Get-EnclosingName $node)
                }
            }
            'PropertyDeclarationSyntax' {
                $name = $node.Identifier.Text
                if ($name -match $namePattern -and "$($node.Type)" -match $stringType) {
                    New-Row 'Property' $relative $node "$(Get-EnclosingName $node).$name"
                }
            }
            { $_ -in 'MethodDeclarationSyntax', 'LocalFunctionStatementSyntax' } {
                $name = $node.Identifier.Text
                if ($name -match $namePattern -and "$($node.ReturnType)" -match $stringType) {
                    New-Row 'Method' $relative $node (@((Get-EnclosingName $node), $name).Where({ $_ }) -join '.')
                }
            }
            'FieldDeclarationSyntax' {
                if ("$($node.Declaration.Type)" -match $stringType) {
                    foreach ($variable in $node.Declaration.Variables) {
                        $name = $variable.Identifier.Text
                        if ($name.TrimStart('_') -match $namePattern) {
                            New-Row 'Field' $relative $variable "$(Get-EnclosingName $node).$name"
                        }
                    }
                }
            }
            'RecordDeclarationSyntax' {
                if ($node.ParameterList) {
                    foreach ($parameter in $node.ParameterList.Parameters) {
                        $name = $parameter.Identifier.Text
                        if ($name -match $namePattern -and "$($parameter.Type)" -match $stringType) {
                            $owner = @((Get-EnclosingName $node), $node.Identifier.Text).Where({ $_ }) -join '.'
                            New-Row 'RecordParameter' $relative $parameter "$owner.$name"
                        }
                    }
                }
            }
            'AnonymousObjectMemberDeclaratorSyntax' {
                $name = if ($node.NameEquals) { $node.NameEquals.Name.Identifier.Text }
                        else { ($node.Expression.ToString() -split '[.?!]')[-1] }
                if ($name -match $namePattern) {
                    New-Row 'AnonymousProperty' $relative $node "$(Get-EnclosingName $node):$name"
                }
            }
        }
    }
}

$outRoot = Get-RoslynSentinelScratchBase -RepoRoot $repoRoot -ScratchRoot $ScratchRoot
$null = New-Item -ItemType Directory -Force -Path $outRoot
$outPath = Join-Path $outRoot 'side-channel-inventory.csv'
$rows | Export-Csv -LiteralPath $outPath -NoTypeInformation -Encoding utf8NoBOM

Write-Host "Wrote $(@($rows).Count) rows from $(@($files).Count) files to $outPath"
$rows | Group-Object Kind | Sort-Object Name | ForEach-Object { Write-Host ('  {0,-18} {1}' -f $_.Name, $_.Count) }
