<#
.SYNOPSIS
  Inventory for plan_tool_tests_to_services Step 1: the tool classes, what each test file names, the service types
  tool classes hold with their test factory calls, and the list of tool-free test files to move into
  RoslynSentinel.Tests.Services.*. Writes CSVs under <scratch>\tool-test-inventory and nothing in the repo.

.DESCRIPTION
  Sources are parsed with the Roslyn syntax trees shipped with pwsh (no build, no semantic model). Names are matched
  on identifier tokens, so comment (including XML doc cref) and string text is ignored.

  Tool class    = a class with [McpServerToolType] in a RoslynSentinel.Tools.* or RoslynSentinel.Server.Advanced
                  project. The script fails when a class declares [McpServerTool] without it.
  Service type  = a class named *Service declared in a RoslynSentinel.Services.* project. Matched by simple name.
  Held          = the type appears in a field or primary-constructor parameter of a tool class.
  Set type      = a type declared under RoslynSentinel.Tests.Support.Basic/ToolServiceSets/, or in the hand-written
                  RoslynSentinel.Tests.Support.Basic/WorkspaceServiceSetFactory.cs. Matched by simple name.

  Files:
    tool-classes.csv       one row per tool class.
    test-files.csv         one row per *.cs file of every RoslynSentinel.Tests* directory. HarnessNamed holds
                           BatteryToolFactory / TestToolsAdvanced, kept apart from ToolClasses.
    service-factories.csv  one row per service type held by a tool class, with the factory call to use.
    move-list.csv          (-Mode MoveList only) one row per *.cs file of Tests.Tools.Basic, Tests.Tools.Advanced and
                           Tests.Asyncify. MOVED rows have an empty FailedClause and a filled Destination and
                           DestinationProject; EXCLUDED rows have a FailedClause and an empty Destination. To get the
                           moves: Import-Csv move-list.csv | Where-Object { -not $_.FailedClause }.
                           Collision = True means the destination file, or a top-level type name of the source file,
                           already exists in the destination project.

  Move rule: (b) at least one test attribute; (c) names no tool class, BatteryToolFactory or TestToolsAdvanced;
  (d) names at least one service type or set type. Destination is Tests.Services.Advanced when any named service is
  declared in Services.Advanced, else Tests.Services.Basic (also for a file that names only set types: sets hold Basic
  services), at the same relative path.

.PARAMETER Mode
  Inventory (default) writes all files except move-list.csv. MoveList writes all of them.

.EXAMPLE
  pwsh -NoProfile -File scripts/Get-ToolTestInventory.ps1 -Mode MoveList
#>
[CmdletBinding()]
param(
    [ValidateSet('Inventory', 'MoveList')]
    [string]$Mode = 'Inventory'
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'roslynsentinel-scratch.ps1')
$repoRoot = Get-RoslynSentinelRepoRootOrDefault
$outDir = Join-Path (Get-RoslynSentinelScratchRoot -RepoRoot $repoRoot) 'tool-test-inventory'
if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Force -Path $outDir | Out-Null }

Add-Type -Path (Join-Path $PSHOME 'Microsoft.CodeAnalysis.dll')
Add-Type -Path (Join-Path $PSHOME 'Microsoft.CodeAnalysis.CSharp.dll')

$identifierToken = 8508   # SyntaxKind.IdentifierToken
$harnessNames = @('BatteryToolFactory', 'TestToolsAdvanced')
$testAttributeNames = @('Test', 'TestCase', 'TestCaseSource', 'Theory')
$moveSources = @('RoslynSentinel.Tests.Tools.Basic', 'RoslynSentinel.Tests.Tools.Advanced', 'RoslynSentinel.Tests.Asyncify')
$destinationBasic = 'RoslynSentinel.Tests.Services.Basic'
$destinationAdvanced = 'RoslynSentinel.Tests.Services.Advanced'
# Service projects whose tests live in Tests.Services.Advanced and are built by TestServicesAdvanced.
$advancedServiceProjects = @('RoslynSentinel.Services.Advanced', 'RoslynSentinel.Services.SubAgent')

function Get-CsFiles([string]$projectName) {
    $dir = Join-Path $repoRoot $projectName
    if (-not (Test-Path $dir)) { return }
    Get-ChildItem $dir -Recurse -Filter *.cs -File |
        Where-Object { $_.FullName.Substring($dir.Length) -notmatch '[\\/](bin|obj)[\\/]' } |
        Sort-Object FullName
}

function Get-SyntaxRoot([string]$path) {
    [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([System.IO.File]::ReadAllText($path)).GetRoot()
}

function Get-RelativePath([string]$path) { $path.Substring($repoRoot.Length + 1).Replace('\', '/') }

# Simple names of the node's attributes, without qualification or the Attribute suffix.
function Get-AttributeNames($node) {
    foreach ($list in $node.AttributeLists) {
        foreach ($a in $list.Attributes) { (($a.Name.ToString() -split '\.|::')[-1]) -replace 'Attribute$', '' }
    }
}

function Get-FullTypeName($type) {
    $parts = @($type.Identifier.ValueText)
    for ($p = $type.Parent; $p; $p = $p.Parent) {
        if ($p -is [Microsoft.CodeAnalysis.CSharp.Syntax.BaseNamespaceDeclarationSyntax]) { $parts = @($p.Name.ToString()) + $parts }
        elseif ($p -is [Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax]) { $parts = @($p.Identifier.ValueText) + $parts }
    }
    $parts -join '.'
}

function Get-TypeDeclarations($root) {
    foreach ($n in $root.DescendantNodes()) {
        if ($n -is [Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax]) { $n }
    }
}

function Get-IdentifierNames($node) {
    $names = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    foreach ($tok in $node.DescendantTokens()) {
        if ($tok.RawKind -eq $identifierToken) { [void]$names.Add($tok.ValueText) }
    }
    , $names
}

function Join-Names($names) { (@($names) | Sort-Object -Unique) -join ';' }

$productionDirs = @(Get-ChildItem $repoRoot -Directory -Filter 'RoslynSentinel.*' | Where-Object { $_.Name -notmatch '^RoslynSentinel\.Tests' })

# ---- service types ------------------------------------------------------------------------------------------
$services = @{}   # simple name -> @{ FullName; Project }
foreach ($pd in ($productionDirs | Where-Object { $_.Name -like 'RoslynSentinel.Services.*' })) {
    foreach ($f in Get-CsFiles $pd.Name) {
        foreach ($t in Get-TypeDeclarations (Get-SyntaxRoot $f.FullName)) {
            $name = $t.Identifier.ValueText
            $isClass = $t -is [Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax]
            if (-not $isClass -or -not $name.EndsWith('Service', [System.StringComparison]::Ordinal)) { continue }
            $full = Get-FullTypeName $t
            if ($services.ContainsKey($name) -and ($services[$name].FullName -ne $full -or $services[$name].Project -ne $pd.Name)) {
                throw "Two service types are named '$name': $($services[$name].FullName) ($($services[$name].Project)) and $full ($($pd.Name)). The script matches by simple name."
            }
            $services[$name] = @{ FullName = $full; Project = $pd.Name }
        }
    }
}

# ---- set types ----------------------------------------------------------------------------------------------
$setNames = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
$setFiles = @(Get-CsFiles 'RoslynSentinel.Tests.Support.Basic/ToolServiceSets' | ForEach-Object { $_.FullName })
$setFiles += Join-Path $repoRoot 'RoslynSentinel.Tests.Support.Basic/WorkspaceServiceSetFactory.cs'
foreach ($path in $setFiles) {
    foreach ($t in Get-TypeDeclarations (Get-SyntaxRoot $path)) { [void]$setNames.Add($t.Identifier.ValueText) }
}

# ---- tool classes -------------------------------------------------------------------------------------------
$candidates = @{}   # full name -> aggregate over partial declarations
$toolDirs = $productionDirs | Where-Object { $_.Name -like 'RoslynSentinel.Tools.*' -or $_.Name -eq 'RoslynSentinel.Server.Advanced' }
foreach ($pd in $toolDirs) {
    foreach ($f in Get-CsFiles $pd.Name) {
        foreach ($t in Get-TypeDeclarations (Get-SyntaxRoot $f.FullName)) {
            $full = Get-FullTypeName $t
            if (-not $candidates.ContainsKey($full)) {
                $candidates[$full] = @{
                    Name = $t.Identifier.ValueText; Project = $pd.Name; Files = @(); IsToolType = $false; HasTool = $false
                    Services = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
                }
            }
            $c = $candidates[$full]
            $c.Files += Get-RelativePath $f.FullName
            if (@(Get-AttributeNames $t) -ccontains 'McpServerToolType') { $c.IsToolType = $true }

            $heldTypes = @()
            foreach ($member in $t.Members) {
                if ($member -is [Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax]) {
                    if (@(Get-AttributeNames $member) -ccontains 'McpServerTool') { $c.HasTool = $true }
                }
                elseif ($member -is [Microsoft.CodeAnalysis.CSharp.Syntax.FieldDeclarationSyntax]) {
                    $heldTypes += $member.Declaration.Type
                }
            }
            if ($t.ParameterList) { foreach ($p in $t.ParameterList.Parameters) { if ($p.Type) { $heldTypes += $p.Type } } }
            foreach ($type in $heldTypes) {
                # DescendantTokens covers qualified, nullable and generic type syntax.
                foreach ($n in (Get-IdentifierNames $type)) { if ($services.ContainsKey($n)) { [void]$c.Services.Add($n) } }
            }
        }
    }
}

$unmarked = @($candidates.Values | Where-Object { $_.HasTool -and -not $_.IsToolType })
if ($unmarked.Count -gt 0) {
    throw "Classes declare [McpServerTool] without [McpServerToolType]: $(($unmarked | ForEach-Object { "$($_.Name) ($($_.Files -join ', '))" }) -join '; ')"
}
$tools = @($candidates.Values | Where-Object { $_.IsToolType } | Sort-Object { $_.Project }, { $_.Name })
$toolNames = [System.Collections.Generic.HashSet[string]]::new([string[]]@($tools | ForEach-Object { $_.Name }), [System.StringComparer]::Ordinal)

$toolRows = foreach ($c in $tools) {
    [pscustomobject]@{ Class = $c.Name; Project = $c.Project; File = (Join-Names $c.Files); ServiceTypes = (Join-Names $c.Services) }
}

# ---- service factories --------------------------------------------------------------------------------------
$held = @($tools | ForEach-Object { $_.Services } | Sort-Object -Unique)
$factoryRows = foreach ($name in $held) {
    $s = $services[$name]
    $factory = if ($advancedServiceProjects -contains $s.Project) {
        'RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create'
    } else {
        'RoslynSentinel.Tests.Support.Basic.TestServices.Create'
    }
    [pscustomobject]@{
        Service = $name; FullName = $s.FullName; DeclaringProject = $s.Project; FactoryCall = "$factory<$($s.FullName)>"
        HeldBy = (Join-Names ($tools | Where-Object { $_.Services.Contains($name) } | ForEach-Object { $_.Name }))
    }
}

# ---- test files ---------------------------------------------------------------------------------------------
$testFiles = New-Object System.Collections.Generic.List[object]
foreach ($td in (Get-ChildItem $repoRoot -Directory -Filter 'RoslynSentinel.Tests*' | Sort-Object Name)) {
    foreach ($f in Get-CsFiles $td.Name) {
        $root = Get-SyntaxRoot $f.FullName
        $names = Get-IdentifierNames $root
        $testCount = 0
        $topLevelTypes = @()
        foreach ($n in $root.DescendantNodes()) {
            if ($n -is [Microsoft.CodeAnalysis.CSharp.Syntax.AttributeSyntax]) {
                if ($testAttributeNames -ccontains ((($n.Name.ToString() -split '\.|::')[-1]) -replace 'Attribute$', '')) { $testCount++ }
            }
            elseif ($n -is [Microsoft.CodeAnalysis.CSharp.Syntax.BaseTypeDeclarationSyntax] -and $n.Parent -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax]) {
                $topLevelTypes += $n.Identifier.ValueText
            }
        }
        $testFiles.Add([pscustomobject]@{
            Project = $td.Name; FullPath = $f.FullName; TopLevelTypes = $topLevelTypes; TestAttributes = $testCount
            ToolClasses = @($names | Where-Object { $toolNames.Contains($_) })
            HarnessNamed = @($names | Where-Object { $harnessNames -ccontains $_ })
            Services = @($names | Where-Object { $services.ContainsKey($_) })
            SetTypes = @($names | Where-Object { $setNames.Contains($_) })
        })
    }
}

$testRows = foreach ($t in $testFiles) {
    [pscustomobject]@{
        Project = $t.Project; File = (Get-RelativePath $t.FullPath); TestAttributes = $t.TestAttributes
        ToolClasses = (Join-Names $t.ToolClasses); HarnessNamed = (Join-Names $t.HarnessNamed)
        Services = (Join-Names ($t.Services | ForEach-Object { "$_ ($($services[$_].Project))" }))
    }
}

# ---- move list ----------------------------------------------------------------------------------------------
$moveRows = @()
if ($Mode -eq 'MoveList') {
    $claimedPaths = @{}
    $claimedTypes = @{}
    foreach ($t in $testFiles) {
        if ($t.Project -ne $destinationBasic -and $t.Project -ne $destinationAdvanced) { continue }
        foreach ($n in $t.TopLevelTypes) { $claimedTypes["$($t.Project)|$n"] = $true }
    }

    $moveRows = foreach ($t in ($testFiles | Where-Object { $moveSources -contains $_.Project })) {
        $failed = @()
        if ($t.TestAttributes -eq 0) { $failed += 'b: no test attribute' }
        if ($t.ToolClasses.Count -gt 0 -or $t.HarnessNamed.Count -gt 0) {
            $failed += "c: names $(Join-Names (@($t.ToolClasses) + @($t.HarnessNamed)))"
        }
        if ($t.Services.Count -eq 0 -and $t.SetTypes.Count -eq 0) { $failed += 'd: names no service type or set type' }

        $destination = ''; $destinationProject = ''; $collision = ''
        if ($failed.Count -eq 0) {
            $advanced = @($t.Services | Where-Object { $advancedServiceProjects -contains $services[$_].Project })
            $destinationProject = if ($advanced.Count -gt 0) { $destinationAdvanced } else { $destinationBasic }
            $inProject = $t.FullPath.Substring((Join-Path $repoRoot $t.Project).Length + 1).Replace('\', '/')
            $destination = "$destinationProject/$inProject"
            $collision = (Test-Path -LiteralPath (Join-Path $repoRoot $destination)) -or $claimedPaths.ContainsKey($destination)
            foreach ($n in $t.TopLevelTypes) {
                if ($claimedTypes.ContainsKey("$destinationProject|$n")) { $collision = $true }
            }
            $claimedPaths[$destination] = $true
            foreach ($n in $t.TopLevelTypes) { $claimedTypes["$destinationProject|$n"] = $true }
        }
        [pscustomobject]@{
            Source = (Get-RelativePath $t.FullPath); Destination = $destination; DestinationProject = $destinationProject
            Collision = $collision; TestAttributes = $t.TestAttributes; FailedClause = ($failed -join ' | ')
        }
    }
}

# ---- write --------------------------------------------------------------------------------------------------
$toolRows | Export-Csv (Join-Path $outDir 'tool-classes.csv') -NoTypeInformation -Encoding utf8
$testRows | Export-Csv (Join-Path $outDir 'test-files.csv') -NoTypeInformation -Encoding utf8
$factoryRows | Export-Csv (Join-Path $outDir 'service-factories.csv') -NoTypeInformation -Encoding utf8
if ($Mode -eq 'MoveList') { $moveRows | Export-Csv (Join-Path $outDir 'move-list.csv') -NoTypeInformation -Encoding utf8 }

"Tool classes: $(@($toolRows).Count)"
"Test files: $(@($testRows).Count)"
"Service types held by tool classes: $(@($factoryRows).Count)"
if ($Mode -eq 'MoveList') {
    $moves = @($moveRows | Where-Object { -not $_.FailedClause })
    "Move list: $($moves.Count) to move, $(@($moveRows).Count - $moves.Count) excluded"
    $moves | ForEach-Object { "  $($_.Source) -> $($_.Destination) (collision: $($_.Collision))" }
}
"CSVs in $outDir"
