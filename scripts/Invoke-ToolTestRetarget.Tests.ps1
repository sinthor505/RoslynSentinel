# Plain assert tests for the text transforms of scripts/Invoke-ToolTestRetarget.ps1 (plan_tool_tests_codemod_retarget
# Step 2, cases T1 to T9).
#
# Run:  pwsh -NoProfile -File scripts\Invoke-ToolTestRetarget.Tests.ps1
#       (exit code 0 = all passed, 1 = at least one failure)
#
# Plain assert script, same style as roslynsentinel-playbook.Tests.ps1. Every expected text is written out from the
# plan (Decision, Step 2), not copied from what the functions return.

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Invoke-ToolTestRetarget.ps1')

$script:failures = 0
function Assert-That([bool]$Condition, [string]$Name) {
    if ($Condition) { Write-Host "PASS  $Name" }
    else { Write-Host "FAIL  $Name"; $script:failures++ }
}

# Exact string comparison; on a mismatch both texts are printed.
function Assert-Text([string]$Actual, [string]$Expected, [string]$Name) {
    if ($Actual -ceq $Expected) { Write-Host "PASS  $Name" }
    else {
        Write-Host "FAIL  $Name"
        Write-Host "----- expected -----"
        Write-Host $Expected
        Write-Host "----- actual -----"
        Write-Host $Actual
        Write-Host "--------------------"
        $script:failures++
    }
}

# Lines joined with CRLF and a final CRLF, the line ending of the in-scope files.
function Join-Lines([string[]]$Lines) { return (($Lines -join "`r`n") + "`r`n") }

# Every column of tool-service-map.csv; a row built by New-MapRow leaves the columns it does not name empty.
$script:MapColumns = @('ToolClass', 'ToolMethod', 'WireName', 'ToolFile', 'ServiceType', 'ServiceMethod', 'ServiceProperty',
    'Shape', 'ParamMap', 'InsertDefaults', 'InsertConstants', 'DroppedToolParams', 'UnboundServiceParams', 'Notes')

function New-MapRow([hashtable]$Values) {
    $row = [ordered]@{}
    foreach ($column in $script:MapColumns) { $row[$column] = '' }
    foreach ($key in $Values.Keys) { $row[$key] = $Values[$key] }
    return [pscustomobject]$row
}

$script:FooService = 'RoslynSentinel.Services.Foo.FooService'
$script:BarService = 'RoslynSentinel.Services.Bar.BarService'

# Map rows of the fixture tool class FooTools:
#   Search   -> FooService.Find, tool parameter query is text, tool default includeTests=false (service default true)
#   Stage    -> FooService.Stage, pinned constant autoStage=true that the tool does not have
#   Describe -> FooService.Describe, service parameter sessionId that the tool does not have and that takes null
# -TwoServices adds Lookup -> BarService.Lookup (a tier 2 class).
function New-FooRows([switch]$TwoServices) {
    $rows = @(
        New-MapRow @{ ToolClass = 'FooTools'; ToolMethod = 'Search'; WireName = 'search'; ServiceType = $script:FooService; ServiceMethod = 'Find'; ServiceProperty = 'Foo'; Shape = 'A'; ParamMap = 'query>text'; InsertDefaults = 'includeTests=false' }
        New-MapRow @{ ToolClass = 'FooTools'; ToolMethod = 'Stage'; WireName = 'stage'; ServiceType = $script:FooService; ServiceMethod = 'Stage'; ServiceProperty = 'Foo'; Shape = 'A'; ParamMap = 'path>filePath'; InsertConstants = 'autoStage=true' }
        New-MapRow @{ ToolClass = 'FooTools'; ToolMethod = 'Describe'; WireName = 'describe'; ServiceType = $script:FooService; ServiceMethod = 'Describe'; ServiceProperty = 'Foo'; Shape = 'A'; UnboundServiceParams = 'sessionId' }
    )
    if ($TwoServices) {
        $rows += New-MapRow @{ ToolClass = 'FooTools'; ToolMethod = 'Lookup'; WireName = 'lookup'; ServiceType = $script:BarService; ServiceMethod = 'Lookup'; ServiceProperty = 'Bar'; Shape = 'A' }
    }
    return $rows
}

# A small C# file: a class with a holder field (HolderType) and a Helper field, and Body inside Run().
function New-Sample {
    param(
        [string[]]$Body,
        [string]$HolderType = 'FooTools'
    )
    return Join-Lines (@(
            'namespace Tests;',
            'public class Sample',
            '{',
            "    private readonly $HolderType _tools = null!;",
            '    private readonly Helper _helper = null!;',
            '    public void Run()',
            '    {'
        ) + $Body + @(
            '    }',
            '}'
        ))
}

# A diagnostic on the first line that contains $Anchor, at the column where $Token starts (inside the anchor).
function New-Diagnostic([string]$Text, [string]$Anchor, [string]$Token, [string]$Code, [string]$Message) {
    $lines = $Text -split "`n"
    for ($index = 0; $index -lt $lines.Count; $index++) {
        $start = $lines[$index].IndexOf($Anchor, [StringComparison]::Ordinal)
        if ($start -ge 0) {
            $at = $lines[$index].IndexOf($Token, $start, [StringComparison]::Ordinal)
            return [pscustomobject]@{ Code = $Code; File = 'Sample.cs'; Line = $index + 1; Column = $at + 1; Message = $Message }
        }
    }
    throw "No line contains '$Anchor'."
}

# ---------------------------------------------------------------- T1
# Strings and comments stay; BOM and CRLF survive Read-SourceText, Convert-ToolTokens and Write-SourceText.
$t1Source = Join-Lines @(
    'using System;',
    'namespace Tests;',
    'public class Sample',
    '{',
    '    // FooTools is named only in this comment',
    '    private readonly FooTools _tools = null!;',
    '    public string Label() => "FooTools";',
    '}'
)
$t1Expected = Join-Lines @(
    'using System;',
    'namespace Tests;',
    'public class Sample',
    '{',
    '    // FooTools is named only in this comment',
    '    private readonly FooService _tools = null!;',
    '    public string Label() => "FooTools";',
    '}'
)
Assert-Text (Convert-ToolTokens -Text $t1Source -ToolClass 'FooTools' -Service (New-FooRows) -Tier 1) $t1Expected `
    'T1: identifier token swapped, string and comment kept'

$t1Dir = Join-Path ([IO.Path]::GetTempPath()) ('toolretarget-t1-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $t1Dir | Out-Null
try {
    $inPath = Join-Path $t1Dir 'in.cs'
    $outPath = Join-Path $t1Dir 'out.cs'
    $expectedPath = Join-Path $t1Dir 'expected.cs'
    [System.IO.File]::WriteAllText($inPath, $t1Source, [System.Text.UTF8Encoding]::new($true))
    [System.IO.File]::WriteAllText($expectedPath, $t1Expected, [System.Text.UTF8Encoding]::new($true))

    $read = Read-SourceText -Path $inPath
    Assert-That ($read.HasBom -eq $true -and $read.Text -ceq $t1Source) 'T1: Read-SourceText strips the BOM and reports it'
    $converted = Convert-ToolTokens -Text $read.Text -ToolClass 'FooTools' -Service (New-FooRows) -Tier 1
    Write-SourceText -Path $outPath -Text $converted -HasBom $read.HasBom

    $actualBase64 = [Convert]::ToBase64String([System.IO.File]::ReadAllBytes($outPath))
    $expectedBase64 = [Convert]::ToBase64String([System.IO.File]::ReadAllBytes($expectedPath))
    Assert-That ($actualBase64 -ceq $expectedBase64) 'T1: file bytes equal (BOM and CRLF preserved)'
}
finally {
    Remove-Item -LiteralPath $t1Dir -Recurse -Force -ErrorAction SilentlyContinue
}

# ---------------------------------------------------------------- T2
# TestTools.FooTools(m) becomes the fully qualified factory; a factory call with another argument list stays as it is.
$t2Source = New-Sample -Body @(
    '        var tools = TestTools.FooTools(m);',
    '        var other = TestTools.FooTools(m, extra);'
)
$t2Expected = New-Sample -HolderType 'FooService' -Body @(
    '        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Foo.FooService>(m);',
    '        var other = TestTools.FooTools(m, extra);'
)
Assert-Text (Convert-ToolTokens -Text $t2Source -ToolClass 'FooTools' -Service (New-FooRows) -Tier 1) $t2Expected `
    'T2: TestTools.FooTools(m) becomes Create<S>(m); other factory form untouched'

# ---------------------------------------------------------------- T3
# A differing tool default (includeTests false, the service has true) is written where the call omits it.
$t3Source = New-Sample -Body @(
    '        var found = _tools.Search(query: "x");',
    '        var bare = _tools.Search("y");'
)
$t3Expected = New-Sample -Body @(
    '        var found = _tools.Search(query: "x", includeTests: false);',
    '        var bare = _tools.Search("y", includeTests: false);'
)
Assert-Text (Complete-CallArguments -Text $t3Source -MapRows (New-FooRows)) $t3Expected `
    'T3: includeTests: false written into named and positional calls'

# ---------------------------------------------------------------- T4
# A pinned constant the service has and the tool does not (autoStage true) is written where the call omits it.
$t4Source = New-Sample -Body @('        var staged = _tools.Stage(path: "p");')
$t4Expected = New-Sample -Body @('        var staged = _tools.Stage(path: "p", autoStage: true);')
Assert-Text (Complete-CallArguments -Text $t4Source -MapRows (New-FooRows)) $t4Expected `
    'T4: autoStage: true written into the call'

# ---------------------------------------------------------------- T5
# A call that already names the argument, and a same-named call on a receiver the file types as another class, stay
# equal to the input. The second is listed for the hand fixes.
$t5Source = New-Sample -Body @(
    '        var a = _tools.Search(query: "x", includeTests: true);',
    '        var b = _helper.Search(query: "x");'
)
$t5Skipped = [System.Collections.Generic.List[object]]::new()
$t5Result = Complete-CallArguments -Text $t5Source -MapRows (New-FooRows) -Skipped $t5Skipped
Assert-Text $t5Result $t5Source 'T5: named argument and other-receiver call leave the text unchanged'
Assert-That ($t5Skipped.Count -eq 1 -and $t5Skipped[0].Method -ceq 'Search' -and $t5Skipped[0].Receiver -ceq '_helper') `
    'T5: the other-receiver call is listed as skipped'

# ---------------------------------------------------------------- T6
# CS1061 renames the member: tier 1 to the service method, tier 2 to the property hop (holder.Property.Method).
$t6aSource = New-Sample -HolderType 'FooService' -Body @('        var found = _tools.Search(query: "x");')
$t6aExpected = New-Sample -HolderType 'FooService' -Body @('        var found = _tools.Find(query: "x");')
$t6aDiagnostic = New-Diagnostic -Text $t6aSource -Anchor '_tools.Search' -Token 'Search' -Code 'CS1061' `
    -Message "'FooService' does not contain a definition for 'Search' and no accessible extension method 'Search' accepting a first argument of type 'FooService' could be found (are you missing a using directive or an assembly reference?)"
Assert-Text (Repair-FromDiagnostics -Text $t6aSource -Diagnostics @($t6aDiagnostic) -MapRows (New-FooRows) -Tier 1) $t6aExpected `
    'T6: CS1061 renames Search to Find on the service (tier 1)'

$t6bSource = New-Sample -HolderType 'FooServiceSet' -Body @(
    '        var found = _tools.Search(query: "x");',
    '        var key = _tools.Lookup(key: "k");'
)
$t6bExpected = New-Sample -HolderType 'FooServiceSet' -Body @(
    '        var found = _tools.Foo.Find(query: "x");',
    '        var key = _tools.Bar.Lookup(key: "k");'
)
$t6bDiagnostics = @(
    New-Diagnostic -Text $t6bSource -Anchor '_tools.Search' -Token 'Search' -Code 'CS1061' `
        -Message "'FooServiceSet' does not contain a definition for 'Search' and no accessible extension method 'Search' accepting a first argument of type 'FooServiceSet' could be found (are you missing a using directive or an assembly reference?)"
    New-Diagnostic -Text $t6bSource -Anchor '_tools.Lookup' -Token 'Lookup' -Code 'CS1061' `
        -Message "'FooServiceSet' does not contain a definition for 'Lookup' and no accessible extension method 'Lookup' accepting a first argument of type 'FooServiceSet' could be found (are you missing a using directive or an assembly reference?)"
)
Assert-Text (Repair-FromDiagnostics -Text $t6bSource -Diagnostics $t6bDiagnostics -MapRows (New-FooRows -TwoServices) -Tier 2) $t6bExpected `
    'T6: CS1061 on the set rewrites to holder.Property.Method (tier 2, both properties)'

# A message that names the tier 1 type under a tier 2 repair is not the swapped type: left alone and listed.
$t6cDiagnostic = New-Diagnostic -Text $t6bSource -Anchor '_tools.Search' -Token 'Search' -Code 'CS1061' `
    -Message "'FooService' does not contain a definition for 'Search' and no accessible extension method 'Search' accepting a first argument of type 'FooService' could be found (are you missing a using directive or an assembly reference?)"
$t6cSkipped = [System.Collections.Generic.List[object]]::new()
Assert-Text (Repair-FromDiagnostics -Text $t6bSource -Diagnostics @($t6cDiagnostic) -MapRows (New-FooRows -TwoServices) -Tier 2 -Skipped $t6cSkipped) $t6bSource `
    'T6: tier 2 CS1061 whose message names the service, not the set, is left unchanged'
Assert-That ($t6cSkipped.Count -eq 1) 'T6: that diagnostic is listed as skipped'

# ---------------------------------------------------------------- T7
# CS7036 inserts the map's default (or null for an unbound parameter); CS1739 renames a named argument from ParamMap;
# CS0246 adds the using of the swapped type.
$t7aSource = New-Sample -Body @('        var found = _tools.Find(text: "x");')
$t7aExpected = New-Sample -Body @('        var found = _tools.Find(text: "x", includeTests: false);')
$t7aDiagnostic = New-Diagnostic -Text $t7aSource -Anchor '_tools.Find' -Token 'Find' -Code 'CS7036' `
    -Message "No argument given that corresponds to the required parameter 'includeTests' of 'FooService.Find(string, bool)'"
Assert-Text (Repair-FromDiagnostics -Text $t7aSource -Diagnostics @($t7aDiagnostic) -MapRows (New-FooRows) -Tier 1) $t7aExpected `
    'T7: CS7036 inserts the map default includeTests: false'

$t7bSource = New-Sample -Body @('        _tools.Describe(name: "x");')
$t7bExpected = New-Sample -Body @('        _tools.Describe(name: "x", sessionId: null);')
$t7bDiagnostic = New-Diagnostic -Text $t7bSource -Anchor '_tools.Describe' -Token 'Describe' -Code 'CS7036' `
    -Message "No argument given that corresponds to the required parameter 'sessionId' of 'FooService.Describe(string, string)'"
Assert-Text (Repair-FromDiagnostics -Text $t7bSource -Diagnostics @($t7bDiagnostic) -MapRows (New-FooRows) -Tier 1) $t7bExpected `
    'T7: CS7036 on an unbound service parameter inserts null'

$t7cSource = New-Sample -Body @('        _tools.Describe(name: "x");')
$t7cDiagnostic = New-Diagnostic -Text $t7cSource -Anchor '_tools.Describe' -Token 'Describe' -Code 'CS7036' `
    -Message "No argument given that corresponds to the required parameter 'mystery' of 'FooService.Describe(string, string)'"
$t7cSkipped = [System.Collections.Generic.List[object]]::new()
Assert-Text (Repair-FromDiagnostics -Text $t7cSource -Diagnostics @($t7cDiagnostic) -MapRows (New-FooRows) -Tier 1 -Skipped $t7cSkipped) $t7cSource `
    'T7: CS7036 for a parameter the map does not know is left unchanged'
Assert-That ($t7cSkipped.Count -eq 1) 'T7: that diagnostic is listed as skipped'

$t7dSource = New-Sample -Body @('        var found = _tools.Find(query: "x");')
$t7dExpected = New-Sample -Body @('        var found = _tools.Find(text: "x");')
$t7dDiagnostic = New-Diagnostic -Text $t7dSource -Anchor 'Find(query' -Token 'query' -Code 'CS1739' `
    -Message "The best overload for 'Find' does not have a parameter named 'query'"
Assert-Text (Repair-FromDiagnostics -Text $t7dSource -Diagnostics @($t7dDiagnostic) -MapRows (New-FooRows) -Tier 1) $t7dExpected `
    'T7: CS1739 renames query to text from ParamMap'

$t7eSource = Join-Lines @(
    'using System;',
    'namespace Tests;',
    'public class Sample',
    '{',
    '    private readonly FooService _service = null!;',
    '}'
)
$t7eExpected = Join-Lines @(
    'using System;',
    'using RoslynSentinel.Services.Foo;',
    'namespace Tests;',
    'public class Sample',
    '{',
    '    private readonly FooService _service = null!;',
    '}'
)
$t7eDiagnostic = New-Diagnostic -Text $t7eSource -Anchor 'FooService _service' -Token 'FooService' -Code 'CS0246' `
    -Message "The type or namespace name 'FooService' could not be found (are you missing a using directive or an assembly reference?)"
Assert-Text (Repair-FromDiagnostics -Text $t7eSource -Diagnostics @($t7eDiagnostic) -MapRows (New-FooRows) -Tier 1) $t7eExpected `
    'T7: CS0246 adds using RoslynSentinel.Services.Foo after the last using'

# ---------------------------------------------------------------- T8
# Reflection on the tool class (typeof, nameof, GetMethod) is flagged; a mention only in a comment or a string is not.
$t8Cases = @(
    @{ Name = 'typeof(FooTools)'; Expected = $true; Text = New-Sample -Body @('        var type = typeof(FooTools);') },
    @{ Name = 'nameof(FooTools.Search)'; Expected = $true; Text = New-Sample -Body @('        var name = nameof(FooTools.Search);') },
    @{ Name = 'GetMethod on the tool type'; Expected = $true; Text = New-Sample -Body @('        var m = _tools.GetType().GetMethod("Search");') },
    @{ Name = 'nameof of another class'; Expected = $false; Text = New-Sample -Body @('        var n = nameof(Other.Thing);') },
    @{ Name = 'a mention only in a comment and a string'; Expected = $false; Text = Join-Lines @(
            'namespace Tests;',
            'public class Sample',
            '{',
            '    // FooTools.Search is the tool',
            '    private readonly FooService _service = null!;',
            '    public string Label() => "typeof(FooTools)";',
            '}'
        ) }
)
foreach ($case in $t8Cases) {
    $flagged = Test-ReflectionOnToolClass -Text $case.Text -ToolClass 'FooTools'
    Assert-That ($flagged -eq $case.Expected) "T8: reflection check, $($case.Name) flagged = $($case.Expected)"
}

# ---------------------------------------------------------------- T9
# The set record of the plan's Decision: name <ClassBase>ServiceSet, one property per service without the Service
# suffix, Create(IWorkspaceManager) building each with TestServices.Create<S>(workspaceManager).
$t9Text = New-ServiceSetFile -ClassBase 'Foo' -Services @($script:FooService, $script:BarService)
$t9Lines = @($t9Text -split "`r`n" | Where-Object { $_ -ne '' -and $_ -notmatch '^(//|using )' })
$t9Expected = @(
    'namespace RoslynSentinel.Tests.Support.Basic.ToolServiceSets;',
    'public sealed record FooServiceSet(RoslynSentinel.Services.Foo.FooService Foo, RoslynSentinel.Services.Bar.BarService Bar)',
    '{',
    '    public static FooServiceSet Create(IWorkspaceManager workspaceManager) => new(',
    '        RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Foo.FooService>(workspaceManager),',
    '        RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Bar.BarService>(workspaceManager));',
    '}'
)
Assert-Text ($t9Lines -join "`r`n") ($t9Expected -join "`r`n") 'T9: record, namespace and Create text of the Decision'
Assert-That ($t9Text -cmatch 'using RoslynSentinel\.Common\.WorkspaceManagement;') 'T9: IWorkspaceManager is imported'

if ($script:failures -gt 0) {
    Write-Host "$($script:failures) assertion(s) failed."
    exit 1
}
Write-Host 'All retarget transform assertions passed.'
exit 0
