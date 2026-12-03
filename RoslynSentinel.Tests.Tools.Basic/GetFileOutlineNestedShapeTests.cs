// Coverage for the nested GetFileOutline shape (paging hints per type with members, filter zero-match lists)
// and for the overload Signature/ContextSnippet fields on declaration rows from ListAll and SearchSolution.

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Battery.Basic;

[TestFixture]
[Category("WorkspaceTools")]
public class GetFileOutlineNestedShapeTests
{
    private const string ProjectCsproj = "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFramework>net8.0</TargetFramework>\n  </PropertyGroup>\n</Project>\n";
    private const string DemoSource = "namespace Demo;\n\npublic class Calc\n{\n    public int Counter;\n    public int Add(int a, int b) { return a + b; }\n    public string Add(string a, string b) { return a + b; }\n    public void Reset() { }\n}\n\npublic class Other\n{\n    public void Run() { }\n}\n";

    private string _dir = string.Empty;
    private string _filePath = string.Empty;
    private IWorkspaceManager _workspaceManager = null!;
    private WorkspaceReadNavigationService _impl = null!;
    private WorkspaceTools _workspaceTools = null!;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "GetFileOutlineNestedShapeTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_dir, "ShipProj"));
        File.WriteAllText(Path.Combine(_dir, "ShipProj", "ShipProj.csproj"), ProjectCsproj);
        _filePath = Path.Combine(_dir, "ShipProj", "Calc.cs");

        _workspaceManager = TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        _impl = TestTools.WorkspaceReadNavigationService(_workspaceManager, NullLogger<WorkspaceReadNavigationService>.Instance);
        var config = TestEngines.SentinelConfiguration();
        var diffEngine = TestEngines.DiffEngine();
        var validationEngine = TestEngines.ValidationEngine(_workspaceManager, diffEngine, NullLogger<ValidationEngine>.Instance);
        var diagnosticEngine = TestEngines.DiagnosticEngine(_workspaceManager);
        var structuralRefinementEngine = TestEngines.StructuralRefinementEngine(_workspaceManager, config);
        _workspaceTools = TestTools.WorkspaceTools(
            _workspaceManager, validationEngine, diffEngine, diagnosticEngine, structuralRefinementEngine, config, NullLogger<WorkspaceTools>.Instance, TestEngines.BuildEngine(_workspaceManager, diagnosticEngine), TestEngines.SymbolNavigationEngine(_workspaceManager, NullLogger<SymbolNavigationEngine>.Instance), TestEngines.TestRunEngine(_workspaceManager), _impl, WriteToolAdviceHelper.WithAllToolsExposed());

        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "ShipProj",
            Path.Combine(_dir, "ShipProj", "ShipProj.csproj"),
            [("Calc.cs", DemoSource, _filePath)]);

        _workspaceManager.SetTestSolution(solution);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private static void AssertDeclarationRows(List<SolutionSymbolEntry> rows)
    {
        var adds = rows.Where(r => r.Name == "Add").ToList();
        Assert.That(adds, Has.Count.EqualTo(2));
        Assert.That(adds.Select(a => a.Container), Is.All.EqualTo("Calc"));
        Assert.That(adds.Select(a => a.Signature), Is.All.Not.Null);
        Assert.That(adds.Select(a => a.ContextSnippet), Is.All.Not.Null);
        Assert.That(adds.Select(a => a.Signature).Distinct().Count(), Is.EqualTo(2));

        var reset = rows.Single(r => r.Name == "Reset");
        Assert.That(reset.Container, Is.EqualTo("Calc"));
        Assert.That(reset.Signature, Is.Null);
        Assert.That(reset.ContextSnippet, Is.Null);

        var run = rows.Single(r => r.Name == "Run");
        Assert.That(run.Container, Is.EqualTo("Other"));
        Assert.That(run.Signature, Is.Null);
        Assert.That(run.ContextSnippet, Is.Null);
    }

    [Test]
    public async Task Outline_IsNested_WithPagingHintsPerTypeWithMembersAsync()
    {
        var result = await _impl.GetFileOutline(reason: "test message", filePath: _filePath, containingType: null, kind: ListAllKind.all);

        Assert.That(result.IsError, Is.False);
        var types = result.SuccessData!.Types!;
        Assert.That(types, Is.Not.Empty);
        Assert.That(result.Paging, Is.Not.Null);
        var expected = Enumerable.Range(0, types.Count)
            .Where(i => types[i].Members.Count > 0)
            .Select(i => string.Format(OutlineGrouper.TypesMembersPathTemplate, i))
            .ToList();
        Assert.That(result.Paging!.RecordsPaths, Is.EqualTo(expected));
        Assert.That(result.Paging.Order, Is.EqualTo(PagingOrder.Linear));
    }

    [Test]
    public async Task Filters_ZeroMatch_ReturnsAvailableListsAndFindingAsync()
    {
        var result = await _impl.GetFileOutline(reason: "test message", filePath: _filePath, containingType: "NoSuchType", kind: ListAllKind.all);

        Assert.That(result.IsError, Is.False);
        var data = result.SuccessData!;
        Assert.That(data.AvailableKinds, Is.Not.Null.And.Not.Empty);
        Assert.That(data.AvailableContainingTypes, Is.Not.Null.And.Not.Empty);
        Assert.That(data.Types ?? [], Is.Empty);
        Assert.That(result.Findings!.Select(f => f.Source), Does.Contain(OutlineGrouper.FilterNoMatchCode));
    }

    [Test]
    public async Task ListAllAndSearchDeclarationRows_CarryOverloadFieldsOnlyAsync()
    {
        var listAll = await _impl.ListAll(reason: "test message", kind: ListAllKind.method);

        Assert.That(listAll.IsError, Is.False);
        AssertDeclarationRows((List<SolutionSymbolEntry>)listAll.SuccessData!);

        var search = await _workspaceTools.SearchSolutionTool(reason: "test message", mode: SearchMode.method);

        Assert.That(search.IsError, Is.False);
        AssertDeclarationRows((List<SolutionSymbolEntry>)search.SuccessData!);
    }
}
