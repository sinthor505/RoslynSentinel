# Plain assert tests for Get-ToolServiceMap.ps1 (no Pester): T10 of plan_tool_tests_codemod_retarget.
# Runs the generator on a tiny temp source tree. Run: pwsh -NoProfile -File scripts\Get-ToolServiceMap.Tests.ps1
$ErrorActionPreference = 'Stop'
$script:failures = 0

function Assert-That {
    param([bool]$Condition, [string]$Message)
    if ($Condition) { Write-Host "  ok   $Message" }
    else {
        $script:failures++
        Write-Host "  FAIL $Message" -ForegroundColor Red
    }
}

function Assert-Equal {
    param($Actual, $Expected, [string]$Message)
    Assert-That ("$Actual" -ceq "$Expected") "$Message (expected '$Expected', got '$Actual')"
}

$root = Join-Path ([IO.Path]::GetTempPath()) "toolservicemap-$PID-$([Guid]::NewGuid().ToString('N'))"

function Add-Source {
    param([string]$Path, [string]$Text)
    $full = Join-Path $root $Path
    New-Item -ItemType Directory -Force (Split-Path $full) | Out-Null
    [IO.File]::WriteAllText($full, $Text)
}

try {
    Add-Source 'RoslynSentinel.Common\SampleKind.cs' @'
namespace RoslynSentinel.Common;
public enum SampleKind { All, One }
'@
    Add-Source 'RoslynSentinel.Services.Basic\Services.cs' @'
namespace RoslynSentinel.Services.Basic;
public class FooService
{
    public string Same(string path) => path;
    public string Renamed(string path, string name) => path;
    public string Find(string name, bool includeTests = true, SampleKind kind = SampleKind.All, string note = "a") => name;
    public string Write(string path, bool autoStage = true) => path;
}
public class BarService
{
    public string Other(string path) => path;
}
'@
    Add-Source 'RoslynSentinel.Tools.Basic\Tools.cs' @'
namespace RoslynSentinel.Tools.Basic;
[McpServerToolType]
public class PlainTools
{
    private readonly FooService _foo;
    [McpServerTool(Name = "Same")]
    public string Same(string path) => _foo.Same(path);
}
[McpServerToolType]
public class FooTools
{
    private readonly FooService _foo;
    [McpServerTool(Name = "Rename")]
    public string RenameTool(string name, string path) => _foo.Renamed(path, name);
    [McpServerTool(Name = "Find")]
    public string FindTool(string name, bool includeTests = false, SampleKind kind = SampleKind.All, string note = "x;y") => _foo.Find(name, includeTests, kind, note);
    [McpServerTool(Name = "Write")]
    public string WriteTool(string path) => _foo.Write(path, autoStage: true);
    [McpServerTool(Name = "Guarded")]
    public string GuardedTool(string path)
    {
        Check();
        return _foo.Same(path);
    }
    public string Helper() { var a = 1; return a.ToString(); }
}
[McpServerToolType]
public class HopTools
{
    private readonly FooTools _inner;
    public string WriteTool(string path) => _inner.WriteTool(path);
}
[McpServerToolType]
public class MultiTools
{
    private readonly FooService _foo;
    private readonly BarService _bar;
    [McpServerTool]
    public string Same(string path) => _foo.Same(path);
    [McpServerTool]
    public string Other(string path) => _bar.Other(path);
}
'@
    Add-Source 'RoslynSentinel.Tools.Advanced\AdvTools.cs' @'
namespace RoslynSentinel.Tools.Advanced;
[McpServerToolType]
public class AdvTools
{
    private readonly FooService _foo;
    private readonly BarService _bar;
    [McpServerTool]
    public string Same(string path) => _foo.Same(path);
    [McpServerTool]
    public string Other(string path) => _bar.Other(path);
}
'@
    Add-Source 'RoslynSentinel.Tests.Tools.Basic\CallTests.cs' @'
namespace Sample.Tests;
[TestFixture]
public class CallTests
{
    private PlainTools _plain = null!;

    [Test]
    public void One()
    {
        _plain = TestTools.PlainTools(m);
        _plain.Same("a");
        var foo = new FooTools(m);
        foo.RenameTool("n", "p");
        Run(t => t.GuardedTool("p"));
        MultiTools multi = Build();
        multi.Other("p");
        AdvTools adv = null!;
        adv.Same("p");
        HopTools hop = null!;
        hop.WriteTool("p");
    }

    [TestCase(1)]
    [TestCase(2)]
    public void Two(int n) { }
}
'@
    Add-Source 'RoslynSentinel.Tests.Tools.Basic\SurfaceTests.cs' @'
namespace Sample.Tests;
[TestFixture]
public class SurfaceTests
{
    // typeof(FooTools) in a comment and "typeof(FooTools)" in a string do not exclude a file.
    [Test]
    public void Surface() { var m = typeof(PlainTools).GetMethod("Same"); var n = nameof(MultiTools.Same); }
}
'@
    Add-Source 'RoslynSentinel.Tests.Tools.Basic\BatteryToolFactory.cs' @'
namespace Sample.Tests;
public static class BatteryToolFactory { public static FooTools CreateFooTools(object m) => new FooTools(m); }
'@

    $out = Join-Path $root 'out'
    & (Join-Path $PSScriptRoot 'Get-ToolServiceMap.ps1') -SourceRoot $root -OutDir $out

    $mapPath = Join-Path $out 'tool-service-map.csv'
    $tierPath = Join-Path $out 'class-tiers.csv'
    Assert-Equal (Get-Content $mapPath -TotalCount 1) ('"ToolClass","ToolMethod","WireName","ToolFile","ServiceType","ServiceMethod",' +
        '"ServiceProperty","Shape","ParamMap","InsertDefaults","InsertConstants","DroppedToolParams","UnboundServiceParams","Notes"') 'map column order'
    Assert-Equal (Get-Content $tierPath -TotalCount 1) ('"ToolClass","ToolProject","ServiceTypes","Tier","InScopeFiles","InScopeLines",' +
        '"Fixtures","TestsPerProject","ReflectionExcludedFiles","FactoryForms","Notes"') 'tier column order'

    $map = @{}
    foreach ($r in (Import-Csv $mapPath)) { $map["$($r.ToolClass).$($r.ToolMethod)"] = $r }
    $tiers = @{}
    foreach ($r in (Import-Csv $tierPath)) { $tiers[$r.ToolClass] = $r }

    $a = $map['PlainTools.Same']
    Assert-Equal $a.Shape 'A' 'same name and arguments is A'
    Assert-Equal $a.ServiceType 'RoslynSentinel.Services.Basic.FooService' 'service full name'
    Assert-Equal $a.ServiceProperty 'Foo' 'service property'
    Assert-Equal $a.ParamMap 'path>path' 'param map'
    Assert-Equal $a.ToolFile 'RoslynSentinel.Tools.Basic/Tools.cs' 'relative path with forward slashes'

    $b = $map['FooTools.RenameTool']
    Assert-Equal $b.Shape 'B' 'renamed and reordered is B'
    Assert-Equal $b.WireName 'Rename' 'wire name'
    Assert-Equal $b.ServiceMethod 'Renamed' 'service method'
    Assert-Equal $b.ParamMap 'path>path;name>name' 'param map in service order'

    Assert-Equal $map['FooTools.FindTool'].InsertDefaults 'includeTests=false;note="x\u003By"' 'differing defaults only, semicolon escaped'

    $c = $map['FooTools.WriteTool']
    Assert-Equal $c.Shape 'C' 'constant argument is C'
    Assert-Equal $c.InsertConstants 'autoStage=true' 'pinned constant'

    Assert-Equal $map['FooTools.GuardedTool'].Shape 'Block' 'multi-statement tool method is Block'
    Assert-Equal $map['FooTools.GuardedTool'].ServiceMethod '' 'Block has no service method'
    Assert-Equal $map['FooTools.Helper'].Shape 'Block' 'non-tool Block'
    Assert-Equal $map['FooTools.Helper'].WireName '' 'non-tool method has no wire name'

    $d = $map['HopTools.WriteTool']
    Assert-Equal $d.Shape 'Delegator' 'call to another tool class'
    Assert-Equal $d.WireName '' 'non-tool delegator'
    Assert-Equal $d.ServiceType 'RoslynSentinel.Services.Basic.FooService' 'delegator final service'
    Assert-Equal $d.ServiceMethod 'Write' 'delegator final method'
    Assert-Equal $d.ParamMap 'path>path' 'delegator composed param map'
    Assert-Equal $d.InsertConstants 'autoStage=true' 'delegator keeps the inner constant'

    Assert-Equal $tiers['PlainTools'].Tier 0 'tier 0'
    Assert-Equal $tiers['FooTools'].Tier 1 'tier 1: renames, defaults, constants'
    Assert-Equal $tiers['MultiTools'].Tier 2 'tier 2: two services'
    Assert-Equal $tiers['AdvTools'].Tier 3 'tier 3 wins over two services'
    Assert-That ($tiers['AdvTools'].Notes.StartsWith('SKIPPED-EXCLUDED:')) 'tier 3 with two services is excluded'

    $calls = 'RoslynSentinel.Tests.Tools.Basic/CallTests.cs'
    $surface = 'RoslynSentinel.Tests.Tools.Basic/SurfaceTests.cs'
    Assert-Equal $tiers['PlainTools'].InScopeFiles $calls 'reflection file is not in scope'
    Assert-Equal $tiers['PlainTools'].ReflectionExcludedFiles $surface 'typeof and GetMethod exclude'
    Assert-Equal $tiers['MultiTools'].ReflectionExcludedFiles $surface 'nameof excludes'
    Assert-Equal $tiers['FooTools'].ReflectionExcludedFiles '' 'comments and strings do not exclude'
    Assert-Equal $tiers['FooTools'].InScopeFiles $calls 'factory file is left out'
    Assert-That ($tiers['FooTools'].Notes -match 'BatteryToolFactory\.cs') 'factory file is named in Notes'
    Assert-Equal $tiers['PlainTools'].InScopeLines 1 'lines of this class only'
    Assert-Equal $tiers['FooTools'].InScopeLines 2 'lambda parameter call is counted'
    Assert-Equal $tiers['PlainTools'].Fixtures 'RoslynSentinel.Tests.Tools.Basic=CallTests' 'fixtures'
    Assert-Equal $tiers['PlainTools'].TestsPerProject 'RoslynSentinel.Tests.Tools.Basic=3' 'syntax test count'
    Assert-Equal $tiers['PlainTools'].FactoryForms 'TestTools.X(m)' 'factory form'
    Assert-Equal $tiers['FooTools'].FactoryForms 'new' 'new form'
    Assert-Equal $tiers['MultiTools'].FactoryForms '' 'no construction found'
}
finally {
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
}

if ($script:failures) {
    Write-Host "$($script:failures) failure(s)"
    exit 1
}
Write-Host 'all passed'
exit 0
