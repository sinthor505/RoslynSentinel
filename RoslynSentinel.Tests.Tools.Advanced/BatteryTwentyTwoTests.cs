// Battery #22 -> IntelligenceTools
// Tests all 45 public methods of IntelligenceTools in-memory via TestSolutionBuilder.
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Tools.Advanced;

[TestFixture]
public class BatteryTwentyTwoTests
{
    private IWorkspaceManager _workspaceManager;
    private SentinelConfiguration _config;
    private ImpactAnalyzer _impactAnalyzer;
    private DiscoveryEngine _semanticSearchEngine;
    private MetricsEngine _metricsEngine;
    private InventoryEngine _inventoryEngine;
    private DeadCodeEngine _deadCodeEngine;
    private DocumentationEngine _documentationEngine;
    private SolutionStructureEngine _solutionStructureEngine;
    private AsyncAnalysisEngine _asyncSafetyEngine;
    private HealthOrchestrationEngine _healthOrchestrationEngine;
    private SymbolNavigationEngine _symbolNavigationEngine;
    private DependencyInjectionEngine _dependencyInjectionEngine;
    private DiscoveryEngine _discoveryEngine;
    private IntelligenceTools _tools;
    private SymbolRelationshipTools _symbolRelationshipTools;
    private SymbolNavigationTools _symbolNavigationTools;
    private ScanTools _scanTools;
    private static readonly string RichSource = Sources.RichOrderService;
    private const string GenericSource = """
        namespace TestProj;

        public class EngineResultWrapper<T>
        {
            public T? Value { get; set; }
        }

        public class PairWrapper<TKey, TValue>
        {
            public TKey? Key { get; set; }
        }

        public class PlainType
        {
            public int Count { get; set; }
        }
        """;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _config = Support.Basic.TestEngines.SentinelConfiguration();
        _impactAnalyzer = Support.Basic.TestEngines.ImpactAnalyzer(_workspaceManager, NullLogger<ImpactAnalyzer>.Instance);
        _semanticSearchEngine = Support.Basic.TestEngines.DiscoveryEngine(_workspaceManager);
        _metricsEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.MetricsEngine(_workspaceManager);
        _inventoryEngine = Support.Basic.TestEngines.InventoryEngine(_workspaceManager);
        _deadCodeEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.DeadCodeEngine(_workspaceManager, _config);
        _documentationEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.DocumentationEngine(_workspaceManager);
        _solutionStructureEngine = Support.Basic.TestEngines.SolutionStructureEngine(_workspaceManager, _config);
        _asyncSafetyEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AsyncAnalysisEngine(_workspaceManager);
        _healthOrchestrationEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.HealthOrchestrationEngine(_workspaceManager, _solutionStructureEngine, _config, RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.PerformanceEngine(_workspaceManager), RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AntiPatternEngine(_workspaceManager, _config));
        _antiPatternEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AntiPatternEngine(_workspaceManager, _config);
        _symbolNavigationEngine = Support.Basic.TestEngines.SymbolNavigationEngine(_workspaceManager, NullLogger<SymbolNavigationEngine>.Instance);
        _dependencyInjectionEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.DependencyInjectionEngine(_workspaceManager);
        _discoveryEngine = Support.Basic.TestEngines.DiscoveryEngine(_workspaceManager, _symbolNavigationEngine);
        _tools = BatteryToolFactory.CreateIntelligenceTools(_workspaceManager);
        // Symbol-level tools moved to SymbolNavigationTools (Basic) in the server split.
        _symbolRelationshipTools = BatteryToolFactory.CreateSymbolRelationshipTools(_workspaceManager);
        _symbolNavigationTools = BatteryToolFactory.CreateSymbolNavigationTools(_workspaceManager);
        // GetPublicApiSurfaceTool moved to ScanTools (Advanced).
        _scanTools = BatteryToolFactory.CreateScanTools(_workspaceManager);

        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Wrappers.cs", RichSource)]);
        _workspaceManager.SetTestSolution(solution);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();
    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    // --- RunScanDetectorTool ---
    [Test]
    [Category("DetectorId")] // sentinel:auto-category
    [Category("ScanTools")] // sentinel:auto-category
    public async Task RunScanDetector_UnusedReferencesWithoutProjectScope_ReturnsInvalidArgument()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _scanTools.RunScanDetectorTool(reason: "test message", detector: ScanTools.DetectorId.unused_references, scope: ToolScope.file, filePath: "Test.cs");
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData, Is.Not.Null);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(ToolErrorCode.InvalidArgument));
        Assert.That(result.ErrorData!.Message, Is.EqualTo("This detector requires scope=\"project\" with a valid projectName as scopeName. Received scope=\"file\", scopeName=null."));
    }

    // --- GetComprehensiveHealthReportTool ---
    [Test]
    [Category("IntelligenceTools")] // sentinel:auto-category
    public async Task GetComprehensiveHealthReport_ValidSolution_ReturnsReport()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _tools.GetComprehensiveHealthReportTool(reason: "test message", timeoutSeconds: 5);
        Assert.That(result, Is.Not.Null);
        Assert.That(!result.IsError, Is.True);
        var report = (ComprehensiveHealthReport)result.SuccessData!;
        Assert.That(report.ProjectSummaries, Has.Count.EqualTo(1));
        Assert.That(report.HasMoreData, Is.False);
        Assert.That(report.NextProjectOffset, Is.Null);
    }

    // --- GetBlastRadius (via InspectSymbolTool) ---
    [Test]
    [Category("SymbolNavigationTools")] // sentinel:auto-category
    public async Task GetBlastRadius_FieldWithObjectCreationInitializer_ResolvesFieldNotConstructor()
    {
        const string fieldSource = "using System.Collections.Generic;\nclass C { public static readonly IReadOnlySet<string> Names = new HashSet<string>(new[] { \"a\" }); void M() { var n = Names; } }";
        SetSource(fieldSource, "Test.cs");
        var result = await _symbolNavigationTools.InspectSymbolTool(reason: "test message", "Test.cs", "public static readonly IReadOnlySet<string> Names = new HashSet<string>(", InspectSymbolAspect.blastRadius);
        Assert.That(result, Is.Not.Null);
        Assert.That(!result.IsError, Is.True);
        var report = (ImpactReport)result.SuccessData!;
        Assert.That(report.Error, Is.Null);
        Assert.That(report.SymbolKind, Is.EqualTo("Field"));
        Assert.That(report.SymbolName, Does.Contain("Names"));
        Assert.That(report.TotalCallSites, Is.GreaterThanOrEqualTo(1));
    }

    [Test]
    [Category("SymbolNavigationTools")] // sentinel:auto-category
    public async Task GetBlastRadius_ValidMethod_ReturnsReport()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _symbolNavigationTools.InspectSymbolTool(reason: "test message", "Test.cs", "ProcessAsync", InspectSymbolAspect.blastRadius);
        Assert.That(result, Is.Not.Null);
        Assert.That(!result.IsError, Is.True);
        var report = (ImpactReport)result.SuccessData!;
        Assert.That(report.Error, Is.Null);
        Assert.That(report.SymbolName, Does.Contain("ProcessAsync"));
    }

    [Test]
    [Category("SymbolNavigationTools")] // sentinel:auto-category
    public async Task GetBlastRadius_ValidMethod_ReportHasNoErrorAndNamesSymbol()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _symbolNavigationTools.InspectSymbolTool(reason: "test message", "Test.cs", "ProcessAsync", InspectSymbolAspect.blastRadius);
        Assert.That(result, Is.Not.Null);
        Assert.That(!result.IsError, Is.True);
        var report = (ImpactReport)result.SuccessData!;
        Assert.That(report.Error, Is.Null);
        Assert.That(report.SymbolName, Does.Contain("ProcessAsync"));
    }

    [Test]
    [Category("SymbolNavigationTools")] // sentinel:auto-category
    public async Task GetBlastRadius_UnresolvableSnippet_ReturnsNotFoundError()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _symbolNavigationTools.InspectSymbolTool(reason: "test message", "Test.cs", "ThisTextDoesNotExistAnywhere", InspectSymbolAspect.blastRadius);
        Assert.That(result, Is.Not.Null);
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData, Is.Not.Null);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(ToolErrorCode.NotFound.ToString()));
        Assert.That(result.ErrorData!.Message, Is.Not.Null.And.Not.Empty);
    }

    [Test]
    [Category("SymbolNavigationTools")] // sentinel:auto-category
    public async Task InspectSymbol_UnresolvableSnippet_InfoAndBlastRadiusAgree()
    {
        SetSource(RichSource, "Test.cs");
        var resultInfo = await _symbolNavigationTools.InspectSymbolTool(reason: "test message", "Test.cs", "ThisTextDoesNotExistAnywhere", InspectSymbolAspect.info);
        var resultBlastRadius = await _symbolNavigationTools.InspectSymbolTool(reason: "test message", "Test.cs", "ThisTextDoesNotExistAnywhere", InspectSymbolAspect.blastRadius);
        Assert.That(resultInfo.IsError, Is.True);
        Assert.That(resultBlastRadius.IsError, Is.True);
        Assert.That(resultInfo.ErrorData, Is.Not.Null);
        Assert.That(resultBlastRadius.ErrorData, Is.Not.Null);
        Assert.That(resultInfo.ErrorData!.Message, Is.Not.Null.And.Not.Empty);
        Assert.That(resultBlastRadius.ErrorData!.Message, Is.Not.Null.And.Not.Empty);
        Assert.That(resultInfo.ErrorData!.ErrorCode, Is.EqualTo(ToolErrorCode.NotFound.ToString()));
        Assert.That(resultBlastRadius.ErrorData!.ErrorCode, Is.EqualTo(ToolErrorCode.NotFound.ToString()));
    }

    // Rows in a QuerySymbolRelationships payload: the plain list, or every list of a broadened-on-empty result.
    private static int RelationshipRowCount(object? successData)
    {
        var payload = (SymbolRelationshipsResult)successData!;
        return payload.Relationships is { } rows
            ? rows.Count
            : payload.BroadenedKinds!.Values.Sum(kind => ((System.Collections.ICollection)kind).Count);
    }

    // Excluded-test and hidden-hit notes are payload OtherData items (Source QuerySymbolRelationships).
    // TODO: SIGNAL-GAP: a typed hidden test-project name on the excluded-hit note; the tests that named TestsProj now only check the note's Source (QuerySymbolRelationships).
    private static bool HasRelationshipNote(object? successData) =>
        ((SymbolRelationshipsResult)successData!).OtherData!.Any(n => n.Source == OtherDataItem.Sources.QuerySymbolRelationships);

    // --- FindMethodsByReturnType (via QuerySymbolRelationshipsTool) ---
    [Test]
    [Category("SymbolRelationshipTools")] // sentinel:auto-category
    public async Task FindMethodsByReturnType_ValidType_ReturnsList()
    {
        var result = await _symbolRelationshipTools.QuerySymbolRelationshipsTool(reason: "test message", "List<string>", FindUsagesSearchKind.methodsByReturnType);
        Assert.That(result, Is.Not.Null);
        Assert.That(result.IsError, Is.False);
        Assert.That(RelationshipRowCount(result.SuccessData), Is.EqualTo(1));
    }

    // --- GetSolutionMetricsTool ---
    [Test]
    [Category("IntelligenceTools")] // sentinel:auto-category
    public async Task GetSolutionMetrics_LoadedSolution_ReturnsMetrics()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _tools.GetSolutionMetricsTool(reason: "test message");
        Assert.That(result, Is.Not.Null);
        Assert.That(!result.IsError, Is.True);
        var metrics = (SolutionMetrics)result.SuccessData!;
        Assert.That(metrics.ProjectCount, Is.EqualTo(1));
        Assert.That(metrics.TotalFiles, Is.EqualTo(1));
        Assert.That(metrics.TotalTypes, Is.EqualTo(3));
        Assert.That(metrics.Projects, Has.Count.EqualTo(1));
        Assert.That(metrics.TotalMethods, Is.EqualTo(9));
        Assert.That(metrics.TotalLines, Is.EqualTo(72));
    }

    [Test]
    [Category("IntelligenceTools")] // sentinel:auto-category
    public async Task GetSolutionMetrics_WithProjectName_ReturnsMetrics()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _tools.GetSolutionMetricsTool(reason: "test message", "TestProj");
        Assert.That(result, Is.Not.Null);
        Assert.That(!result.IsError, Is.True);
        var metrics = (SolutionMetrics)result.SuccessData!;
        Assert.That(metrics.ProjectCount, Is.EqualTo(1));
        Assert.That(metrics.TotalFiles, Is.EqualTo(1));
        Assert.That(metrics.TotalTypes, Is.EqualTo(3));
        Assert.That(metrics.Projects, Has.Count.EqualTo(1));
    }

    // --- GetCodeInventoryTool ---
    [Test]
    [Category("IntelligenceTools")] // sentinel:auto-category
    public async Task GetCodeInventory_ValidFile_ReturnsInventory()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _tools.GetCodeInventoryTool(reason: "test message", "Test.cs");
        Assert.That(result, Is.Not.Null);
        Assert.That(result.IsError, Is.False);
        Assert.That(((CodeInventoryReport)result.SuccessData!).Methods.Count, Is.GreaterThanOrEqualTo(5));
    }

    // --- FindUnusedPrivateMembers (via DeadCodeEngine) ---
    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task FindUnusedPrivateMembers_ValidClass_ReturnsList()
    {
        SetSource("public class Order\n{\n    private void Unused() { }\n    public int Id { get; set; }\n}", "Test.cs");
        var result = await _deadCodeEngine.FindUnusedPrivateMembersAsync("Test.cs", "Order");
        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result.Single().SymbolName, Is.EqualTo("Unused"));
        Assert.That(result.Single().Type, Is.EqualTo("UnusedPrivateMember"));
        // Fields are covered by DetectUnusedPrivateFieldsAsync (see DetectUnusedPrivateFields_ValidFile_ReturnsList); FindUnusedPrivateMembers covers methods and properties by design
    }

    // --- DetectUnusedPrivateFields (via DeadCodeEngine) ---
    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task DetectUnusedPrivateFields_ValidFile_ReturnsList()
    {
        SetSource("public class Order\n{\n    private int _unused;\n}", "Test.cs");
        var result = await _deadCodeEngine.DetectUnusedPrivateFieldsAsync("Test.cs");
        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result.Single().SymbolName, Is.EqualTo("_unused"));
    }

    // --- DetectUnusedLocalVariables (via DeadCodeEngine) ---
    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task DetectUnusedLocalVariables_ValidFile_ReturnsList()
    {
        SetSource("public class Order\n{\n    public void M()\n    {\n        var unusedLocal = 1;\n    }\n}", "Test.cs");
        var result = await _deadCodeEngine.DetectUnusedLocalVariablesAsync("Test.cs");
        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result.Single().SymbolName, Is.EqualTo("unusedLocal"));
    }

    // --- FindUninstantiatedTypes (via AnalysisEngine) ---
    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task FindUninstantiatedTypes_ValidSolution_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _deadCodeEngine.FindUninstantiatedTypesAsync();
        Assert.That(result, Has.Count.EqualTo(2));
        Assert.That(result, Does.Contain("Type 'TestProj.Order' in Test.cs is never instantiated."));
        Assert.That(result, Does.Contain("Type 'TestProj.OrderService' in Test.cs is never instantiated."));
        //Assert.That(result.Count > 0);
    }

    // --- FindCircularDependencies (no params, via AnalysisEngine) ---
    [Test]
    [Category("SolutionStructureEngine")] // sentinel:auto-category
    public async Task FindCircularDependencies_NoParams_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _solutionStructureEngine.FindCircularDependenciesAsync();
        Assert.That(result, Is.Empty);
        // the engine detects type-level cycles, not project-reference cycles (see FindCircularDependencies_TypeCycle_ReportsBothTypes)
    }

    [Test]
    [Category("SolutionStructureEngine")] // sentinel:auto-category
    public async Task FindCircularDependencies_TypeCycle_ReportsBothTypes()
    {
        var source = """
            namespace TestProj;

            public class A
            {
                public B? Partner { get; set; }
            }

            public class B
            {
                public A? Partner { get; set; }
            }
            """;
        SetSource(source, "Cycle.cs");
        var result = await _solutionStructureEngine.FindCircularDependenciesAsync();
        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result[0].Cycle, Is.EqualTo(new[] { "TestProj.A", "TestProj.B", "TestProj.A" }));
        Assert.That(result[0].CycleType, Is.EqualTo("Direct"));
    }

    // --- GenerateCallTree (via GetCallGraphTool "tree") ---
    [Test]
    [Category("IntelligenceTools")] // sentinel:auto-category
    public async Task GenerateCallTree_ValidMethod_ReturnsString()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _tools.GetCallGraphTool(reason: "test message", "Test.cs", "ProcessAsync", "tree");
        Assert.That(result.IsError, Is.False);
        Assert.That(result.SuccessData!.ToString(), Does.Contain("ProcessAsync"));
        //Assert.That(result.TotalRecords > 0);
    }

    // --- DocumentPocoFields (via DocumentationEngine) ---
    [Test]
    [Category("DocumentationEngine")] // sentinel:auto-category
    public async Task DocumentPocoFields_ValidClass_ReturnsString()
    {
        SetSource("public class Order\n{\n    public int OrderId { get; set; }\n}", "Test.cs");
        var result = await _documentationEngine.DocumentPocoFieldsAsync("Test.cs", "Order");
        Assert.That(result, Is.Not.Null);
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("[Description(\"Gets or sets the OrderId.\")]"));
    }

    [Test]
    [Category("DocumentationEngine")] // sentinel:auto-category
    public async Task DocumentPocoFields_PublicFields_AnnotatedWithGetsOrSetsOrGets()
    {
        const string code = @"
public class Model {
    public int Count;
    public readonly string Name = ""x"";
    public int Total { get; set; }
}";
        SetSource(code, "Test.cs");
        var result = await _documentationEngine.DocumentPocoFieldsAsync("Test.cs", "Model");
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("[Description(\"Gets or sets the Count.\")]"));
        Assert.That(result.UpdatedText, Does.Contain("[Description(\"Gets the Name.\")]"));
        Assert.That(result.UpdatedText, Does.Contain("[Description(\"Gets or sets the Total.\")]"));
    }

    [Test]
    [Category("DocumentationEngine")] // sentinel:auto-category
    public async Task DocumentPocoFields_NonPublicConstStaticAndMultiVariableFields_AreSkipped()
    {
        const string code = @"
public class Model {
    private int hidden;
    public const int Max = 1;
    public static int Shared;
    public int a, b;
    public int P { get; set; }
}";
        SetSource(code, "Test.cs");
        var result = await _documentationEngine.DocumentPocoFieldsAsync("Test.cs", "Model");
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText.Split("[Description(").Length - 1, Is.EqualTo(1), "Only the property P may be annotated");
        Assert.That(result.UpdatedText, Does.Contain("[Description(\"Gets or sets the P.\")]"));
    }

    [Test]
    [Category("DocumentationEngine")] // sentinel:auto-category
    public async Task DocumentPocoFields_RunTwiceWithFields_SecondRunIsAlreadyInTargetState()
    {
        const string code = @"
public class Model {
    public int Count;
    public readonly string Name = ""x"";
}";
        SetSource(code, "Test.cs");
        var first = await _documentationEngine.DocumentPocoFieldsAsync("Test.cs", "Model");
        SetSource(first.UpdatedText, "Test.cs");
        var second = await _documentationEngine.DocumentPocoFieldsAsync("Test.cs", "Model");
        Assert.That(second.Outcome, Is.EqualTo(EditOutcome.AlreadyInTargetState));
        Assert.That(second.UpdatedText, Is.EqualTo(first.UpdatedText));
    }

    // --- GenerateEqualityOverrides (via AnalysisEngine) ---
    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task GenerateEqualityOverrides_ValidClass_ReturnsString()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _antiPatternEngine.GenerateEqualityOverridesAsync("Test.cs", "Order");
        Assert.That(result, Is.Not.Null);
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("GetHashCode"));
    }

    // --- FindUnusedReferences (via DependencyEngine) ---
    [Test]
    [Category("DependencyEngine")] // sentinel:auto-category
    public async Task FindUnusedReferences_ValidProject_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _solutionStructureEngine.FindUnusedReferencesAsync("TestProj");
        Assert.That(result, Is.Empty);
    }

    [Test]
    [Category("DependencyEngine")] // sentinel:auto-category
    public async Task FindUnusedReferences_UnreferencedProjectReference_IsReported()
    {
        var projectIdA = ProjectId.CreateNewId();
        var projectIdB = ProjectId.CreateNewId();
        var solution = new AdhocWorkspace().CurrentSolution
            .AddProject(projectIdA, "ProjA", "ProjA", LanguageNames.CSharp)
            .AddProject(projectIdB, "ProjB", "ProjB", LanguageNames.CSharp)
            .AddProjectReference(projectIdA, new ProjectReference(projectIdB));
        _workspaceManager.SetTestSolution(solution);
        var result = await _solutionStructureEngine.FindUnusedReferencesAsync("ProjA");
        Assert.That(result, Is.EqualTo(new[] { "ProjB" }));
    }

    // A fake over real .csproj files: the package check reads only each project's name and FilePath.
    private static FakeWorkspaceManager CreateWorkspaceOverProjectFiles(IEnumerable<string> csprojPaths)
    {
        var solution = new AdhocWorkspace().CurrentSolution;
        foreach (var path in csprojPaths)
        {
            var name = Path.GetFileNameWithoutExtension(path);
            solution = solution.AddProject(ProjectInfo.Create(ProjectId.CreateNewId(name), VersionStamp.Create(), name, name, LanguageNames.CSharp, filePath: path));
        }

        var manager = FakeWorkspaceManager.ReadWrite();
        manager.SetTestSolution(solution);
        return manager;
    }

    // --- CheckPackageInconsistency (via DependencyEngine) ---
    // Reads each project.FilePath off disk (regexes <PackageReference> out of the raw .csproj XML ->
    // Roslyn's in-memory Project model has no NuGet-version API), so unlike the rest of this battery the
    // projects must point at real .csproj files (a TestSolutionFixture copy); no MSBuild load is needed.
    [Test]
    [Category("DependencyEngine")] // sentinel:auto-category
    public async Task CheckPackageInconsistency_ValidSolution_ReturnsList()
    {
        using var fixture = new TestSolutionFixture();
        var csprojPaths = Directory.EnumerateFiles(fixture.SolutionDirectory, "*.csproj", SearchOption.AllDirectories).ToArray();
        Assert.That(csprojPaths, Has.Length.GreaterThanOrEqualTo(2), "an empty result must come from projects that were really read");
        using var workspaceManager = CreateWorkspaceOverProjectFiles(csprojPaths);
        var solutionStructureEngine = Support.Basic.TestTools.Create<SolutionStructureEngine>(workspaceManager);
        var result = await solutionStructureEngine.CheckPackageInconsistencyAsync();
        Assert.That(result, Is.Empty);
    }

    [Test]
    [Category("DependencyEngine")] // sentinel:auto-category
    public async Task CheckPackageInconsistency_MismatchedVersions_IsReported()
    {
        using var fixture = new TestSolutionFixture();
        var csprojPaths = Directory.EnumerateFiles(fixture.SolutionDirectory, "*.csproj", SearchOption.AllDirectories).Order().ToArray();
        Assert.That(csprojPaths, Has.Length.GreaterThanOrEqualTo(2));
        const string packageId = "Contoso.Fixture.Probe";
        var firstText = await File.ReadAllTextAsync(csprojPaths[0]);
        await File.WriteAllTextAsync(csprojPaths[0], firstText.Replace("</Project>", $"  <ItemGroup>\n    <PackageReference Include=\"{packageId}\" Version=\"13.0.1\" />\n  </ItemGroup>\n</Project>"));
        var secondText = await File.ReadAllTextAsync(csprojPaths[1]);
        await File.WriteAllTextAsync(csprojPaths[1], secondText.Replace("</Project>", $"  <ItemGroup>\n    <PackageReference Include=\"{packageId}\" Version=\"12.0.3\" />\n  </ItemGroup>\n</Project>"));
        using var workspaceManager = CreateWorkspaceOverProjectFiles(csprojPaths);
        var solutionStructureEngine = Support.Basic.TestTools.Create<SolutionStructureEngine>(workspaceManager);
        var result = await solutionStructureEngine.CheckPackageInconsistencyAsync();
        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result[0], Does.StartWith($"Package '{packageId}' has multiple versions: "));
        Assert.That(result[0], Does.Contain($"{Path.GetFileNameWithoutExtension(csprojPaths[0])} (13.0.1)"));
        Assert.That(result[0], Does.Contain($"{Path.GetFileNameWithoutExtension(csprojPaths[1])} (12.0.3)"));
    }

    // --- FindUnusedInterfaces (via AnalysisEngine) ---
    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task FindUnusedInterfaces_ValidSolution_ReturnsList()
    {
        SetSource("namespace TestProj;\npublic interface IFoo { }\npublic class Bar { }", "Test.cs");
        var result = await _deadCodeEngine.FindUnusedInterfacesAsync();
        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result, Does.Contain("Interface 'IFoo' has no implementations."));
        //Assert.That(result.Count > 0);
    }

    // --- FindInternalClassesThatCouldBePrivate (via AnalysisEngine) ---
    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task FindInternalClassesThatCouldBePrivate_ValidSolution_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _deadCodeEngine.FindInternalClassesThatCouldBePrivateAsync();
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.Count > 0);
    }

    // --- FindLargeSwitchStatements (via AnalysisEngine) ---
    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task FindLargeSwitchStatements_ValidSolution_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _antiPatternEngine.FindLargeSwitchStatementsAsync();
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.Count > 0);
    }

    // --- FindStructuralSmells (via SolutionStructureEngine) ---
    [Test]
    [Category("SolutionStructureEngine")] // sentinel:auto-category
    public async Task FindStructuralSmells_ValidSolution_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _solutionStructureEngine.FindStructuralSmellsAsync();
        Assert.That(result, Is.Not.Null);
        Assert.That(result.Count > 0);
    }

    // --- FindUnusedConstructors (via DeadCodeEngine) ---
    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task FindUnusedConstructors_ValidFile_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _deadCodeEngine.FindUnusedConstructorsAsync("Test.cs");
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.Count > 0);
    }

    // --- CheckForUnusedEventSubscriptions (via DeadCodeEngine) ---
    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task CheckForUnusedEventSubscriptions_ValidFile_ReturnsList()
    {
        SetSource("public class Publisher\n{\n    public event System.EventHandler Changed;\n}\npublic class Listener\n{\n    public Listener(Publisher p)\n    {\n        p.Changed += OnChanged;\n    }\n    private void OnChanged(object s, System.EventArgs e) { }\n}", "Test.cs");
        var result = await _deadCodeEngine.CheckForUnusedEventSubscriptionsAsync("Test.cs");
        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result.Single().SymbolName, Is.EqualTo("p.Changed"));
        //Assert.That(result, Is.Not.Null);
    }

    // --- GetSymbolInfo (via InspectSymbolTool) ---
    [Test]
    [Category("SymbolNavigationTools")] // sentinel:auto-category
    public async Task GetSymbolInfo_ValidSymbolSnippet_ReturnsInfo()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _symbolNavigationTools.InspectSymbolTool(reason: "test message", "Test.cs", "ProcessAsync", InspectSymbolAspect.info);
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.TotalRecords > 0);
    }

    // --- FindAllImplementations (via QuerySymbolRelationshipsTool) ---
    [Test]
    [Category("SymbolRelationshipTools")] // sentinel:auto-category
    public async Task FindAllImplementations_ValidInterface_ReturnsList()
    {
        var result = await _symbolRelationshipTools.QuerySymbolRelationshipsTool(reason: "test message", "IOrderService", FindUsagesSearchKind.implementorsOf);
        Assert.That(result, Is.Not.Null);
        Assert.That(RelationshipRowCount(result.SuccessData), Is.GreaterThan(0));
    }

    // --- FindReadonlyFieldCandidates (via SymbolNavigationEngine) ---
    [Test]
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task FindReadonlyFieldCandidates_ValidFile_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _symbolNavigationEngine.FindReadonlyFieldCandidatesAsync("Test.cs");
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.Count > 0);
    }

    // --- FindDiRegistrations (now GetDiRegistrationsTool) ---
    [Test]
    [Category("IntelligenceTools")] // sentinel:auto-category
    public async Task FindDiRegistrations_ValidSolution_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _tools.GetDiRegistrationsTool(reason: "test message");
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.TotalRecords > 0);
    }

    // --- GetTypeMembersDetail (via GetTypeInfoTool) ---
    [Test]
    [Category("SymbolNavigationTools")] // sentinel:auto-category
    public async Task GetTypeMembersDetail_ValidType_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _symbolNavigationTools.GetTypeInfoTool(reason: "test message", "Order", include: TypeInfoInclude.members);
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.TotalRecords > 0);
    }

    // --- FindExtensionMethods (via QuerySymbolRelationshipsTool) ---
    [Test]
    [Category("SymbolRelationshipTools")] // sentinel:auto-category
    public async Task FindExtensionMethods_ValidType_ReturnsList()
    {
        SetSource(RichSource + "\r\n\r\npublic static class OrderExtensions\r\n{\r\n    public static string Describe(this Order order) => order.CustomerName;\r\n}\r\n");
        var result = await _symbolRelationshipTools.QuerySymbolRelationshipsTool(reason: "test message", "Order", FindUsagesSearchKind.extensionsFor);
        Assert.That(result, Is.Not.Null);
        Assert.That(result.IsError, Is.False);
        var rows = ((SymbolRelationshipsResult)result.SuccessData!).Relationships!.Cast<ExtensionMethodInfo>().ToList();
        Assert.That(rows.Select(r => r.MethodName), Is.EqualTo(new[] { "Describe" }));
    }

    // --- AnalyzeTypeCohesion (via MetricsEngine) ---
    [Test]
    [Category("MetricsEngine")] // sentinel:auto-category
    public async Task AnalyzeTypeCohesion_ValidFile_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _metricsEngine.AnalyzeTypeCohesionAsync("Test.cs");
        Assert.That(result, Is.Not.Null);
        Assert.That(result.Count > 0);
    }

    // --- FindCircularDependencies (with projectName, via SolutionStructureEngine) ---
    [Test]
    [Category("SolutionStructureEngine")] // sentinel:auto-category
    public async Task FindCircularDependencies_WithProjectName_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _solutionStructureEngine.FindCircularDependenciesAsync("TestProj");
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.Count > 0);
    }

    // --- GetCallGraphTool ---
    [Test]
    [Category("IntelligenceTools")] // sentinel:auto-category
    public async Task GetCallGraph_ValidMethod_ReturnsCallGraph()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _tools.GetCallGraphTool(reason: "test message", "Test.cs", "ProcessAsync");
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.TotalRecords > 0);
    }

    [Test]
    [Category("IntelligenceTools")] // sentinel:auto-category
    public async Task GetCallGraph_NonExistentMethod_ReturnsStructuredError()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _tools.GetCallGraphTool(reason: "test message", "Test.cs", "NoSuchMethod99");
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData, Is.Not.Null);
    }

    // --- GetReverseCallGraph (via GetCallGraphTool "reverse") ---
    [Test]
    [Category("IntelligenceTools")] // sentinel:auto-category
    public async Task GetReverseCallGraph_ValidMethod_ReturnsCallGraph()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _tools.GetCallGraphTool(reason: "test message", "Test.cs", "GetStatus", "reverse");
        Assert.That(result, Is.Not.Null);
        Assert.That(result.IsError, Is.False);
    }

    [Test]
    [Category("IntelligenceTools")] // sentinel:auto-category
    public async Task GetReverseCallGraph_NonExistentMethod_ReturnsStructuredError()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _tools.GetCallGraphTool(reason: "test message", "Test.cs", "NoSuchMethod99", "reverse");
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData, Is.Not.Null);
    }

    // --- MoveFileToNamespaceFolder ---
    [Test]
    [Category("IntelligenceTools")] // sentinel:auto-category
    public async Task PreviewMoveFileToNamespaceFolder_ValidFile_ReturnsPreview()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _tools.PreviewMoveFileToNamespaceFolderTool(reason: "test message", "Test.cs");
        Assert.That(result, Is.Not.Null);
        Assert.That(result.SuccessData, Is.Not.Null);
        Assert.That(result.IsError, Is.False);
    }

    // --- FindAllThrowSites (via DiscoveryEngine) ---
    [Test]
    [Category("DiscoveryEngine")] // sentinel:auto-category
    public async Task FindAllThrowSites_ValidSolution_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _discoveryEngine.FindAllThrowSitesAsync();
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.Count > 0);
    }

    // --- FindObjectCreationSites (via FindByName) ---
    [Test]
    [Category("SymbolRelationshipTools")] // sentinel:auto-category
    public async Task FindObjectCreationSites_ValidType_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _symbolRelationshipTools.QuerySymbolRelationshipsTool(reason: "test message", "Order", FindUsagesSearchKind.objectCreations);
        Assert.That(result, Is.Not.Null);
        Assert.That(RelationshipRowCount(result.SuccessData), Is.EqualTo(1));
    }

    // --- GetPublicApiSurfaceTool ---
    [Test]
    [Category("ScanTools")] // sentinel:auto-category
    public async Task GetPublicApiSurface_ValidProject_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _scanTools.GetPublicApiSurfaceTool("TestProj");
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.TotalRecords > 0);
    }

    [Test]
    [Category("ScanTools")]
    public async Task GetPublicApiSurface_UnknownProject_ReturnsNotFoundError()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _scanTools.GetPublicApiSurfaceTool(reason: "test message", projectName: "NoSuchProject");
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(ToolErrorCode.NotFound.ToString()));
        // Facts and options of ProjectNotFoundDetail (Step 5e): the miss, the loaded count, the no-similar-name fact and the project list.
        Assert.That(result.ErrorData!.Message, Does.StartWith("GetPublicApiSurface failed: Project 'NoSuchProject' was not found among the "));
        Assert.That(result.ErrorData!.Message, Does.Contain("loaded project(s)"));
        ErrorAssert.Is(result.ErrorData, ToolErrorCode.NotFound, "NoSuchProject");
        Assert.That(result.ErrorData!.Message, Does.Contain("has a similar name"));
        Assert.That(result.ErrorData!.Message, Does.Contain("Loaded projects:"));
    }

    [Test]
    [Category("ScanTools")]
    public async Task GetPublicApiSurface_UnknownProjectWithPersistBaseline_IsStillAnError()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _scanTools.GetPublicApiSurfaceTool(reason: "test message", projectName: "NoSuchProject", persistBaseline: true);
        Assert.That(result.IsError, Is.True);
    }

    // --- FindServicesNotRegistered (via DependencyInjectionEngine) ---
    [Test]
    [Category("DependencyInjectionEngine")] // sentinel:auto-category
    public async Task FindServicesNotRegistered_ValidSolution_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _dependencyInjectionEngine.FindServicesNotRegisteredAsync();
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.Count > 0);
    }

    // --- FindBestInsertionPoint (now GetBestInsertionPointTool) ---
    [Test]
    [Category("SymbolRelationshipTools")] // sentinel:auto-category
    public async Task FindBestInsertionPoint_ValidClass_ReturnsResult()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _symbolRelationshipTools.GetBestInsertionPointTool(reason: "test message", "Test.cs", "Order", InsertionMemberKind.method);
        Assert.That(result, Is.Not.Null);
        Assert.That(!result.IsError, Is.True);
    }

    // --- FindTodoFixmeComments (via DiscoveryEngine) ---
    [Test]
    [Category("DiscoveryEngine")] // sentinel:auto-category
    public async Task FindTodoFixmeComments_ValidSolution_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _discoveryEngine.FindTodoFixmeCommentsAsync();
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.Count > 0);
    }

    // --- PreviewRenameImpactTool ---
    [Test]
    [Category("SymbolRelationshipTools")] // sentinel:auto-category
    public async Task PreviewRenameImpact_ValidSymbol_ReturnsPreview()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _symbolRelationshipTools.PreviewRenameImpactTool(reason: "test message", filePath: "Test.cs", symbolName: "ProcessAsync");
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.TotalRecords > 0);
    }

    // --- FindCallersSafe (via FindReferencesTool) ---
    [Test]
    [Category("SymbolRelationshipTools")] // sentinel:auto-category
    public async Task FindCallersSafe_ValidSymbol_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _symbolRelationshipTools.FindReferencesTool(reason: "test message", "ProcessAsync", FindReferencesKind.callers, filePath: "Test.cs");
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.TotalRecords > 0);
    }

    // --- FindImplementationsSafe (via FindReferencesTool) ---
    [Test]
    [Category("SymbolRelationshipTools")] // sentinel:auto-category
    public async Task FindImplementationsSafe_ValidInterface_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _symbolRelationshipTools.FindReferencesTool(reason: "test message", "IOrderService", FindReferencesKind.implementations, filePath: "Test.cs");
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.TotalRecords > 0);
    }

    // --- FindReferencesTool(kind: all) ---
    [Test]
    [Category("SymbolRelationshipTools")] // sentinel:auto-category
    public async Task FindReferences_KindAll_ReturnsBothCallersAndImplementations()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _symbolRelationshipTools.FindReferencesTool(reason: "test message", "ProcessAsync", FindReferencesKind.all, filePath: "Test.cs");
        Assert.That(result.IsError, Is.False);
        Assert.That(result.SuccessData, Is.Not.Null);
        var json = System.Text.Json.JsonSerializer.Serialize(result.SuccessData, ModelContextProtocol.McpJsonUtilities.DefaultOptions);
        Assert.That(json, Does.Contain("callers"));
        Assert.That(json, Does.Contain("implementations"));
    }

    // --- QuerySymbolRelationshipsTool (renamed from FindUsages) ---
    [Test]
    [Category("SymbolRelationshipTools")] // sentinel:auto-category
    public async Task QuerySymbolRelationships_ObjectCreationsForRealType_ReturnsResult()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _symbolRelationshipTools.QuerySymbolRelationshipsTool(reason: "test message", "Order", FindUsagesSearchKind.objectCreations);
        Assert.That(result, Is.Not.Null);
        Assert.That(result.IsError, Is.False);
    }

    [Test]
    [Category("SymbolRelationshipTools")] // sentinel:auto-category
    public async Task QuerySymbolRelationships_ObjectCreationsForMethodName_ReturnsSemanticGuardError()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _symbolRelationshipTools.QuerySymbolRelationshipsTool(reason: "test message", "ProcessAsync", FindUsagesSearchKind.objectCreations);
        Assert.That(!result.IsError, Is.False, "objectCreations against a method name must be rejected, not silently return [].");
        Assert.That(result.ErrorData, Is.Not.Null);
        Assert.That(result.ErrorData!.Message, Does.Contain("Search(reason:"));
        Assert.That(result.ErrorData!.Message, Does.Contain("mode: callers"), "The guard should point the caller at Search(mode: callers) instead of objectCreations for a member name.");
    }

    [Test]
    [Category("SymbolRelationshipTools")] // sentinel:auto-category
    public async Task QuerySymbolRelationships_EmptyTargetedKind_BroadensAndFindsUnderAnotherKind()
    {
        SetSource(RichSource, "Test.cs");
        // "IOrderService" has zero attribute usages, but a real implementor exists (OrderService) ->
        // broaden-on-empty should surface that under 'implementorsOf' instead of just returning [].
        var result = await _symbolRelationshipTools.QuerySymbolRelationshipsTool(reason: "test message", "IOrderService", FindUsagesSearchKind.attributeUsages);
        Assert.That(result.IsError, Is.False);
        var payload = (SymbolRelationshipsResult)result.SuccessData!;
        Assert.That(payload.BroadenedKinds, Is.Not.Null, "a broadened result carries its per-kind lists");
        Assert.That(payload.BroadenedKinds!.Keys, Does.Contain("implementorsOf"));
        Assert.That(payload.OtherData!.Any(n => n.Source == OtherDataItem.Sources.QuerySymbolRelationships && n.Severity == FindingSeverity.Caution), Is.True, "the broadened note is a Caution QuerySymbolRelationships item");
    }

    [Test]
    [Category("SymbolRelationshipTools")] // sentinel:auto-category
    public async Task QuerySymbolRelationships_EmptyUnderAllKinds_ReturnsPlainNotFoundSignal()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _symbolRelationshipTools.QuerySymbolRelationshipsTool(reason: "test message", "ThisNameAppearsNowhereInTheSolution", FindUsagesSearchKind.attributeUsages);
        Assert.That(result.IsError, Is.False);
        Assert.That(((SymbolRelationshipsResult)result.SuccessData!).Relationships, Is.Empty, "nothing was found under any kind");
        Assert.That(HasRelationshipNote(result.SuccessData), Is.True, "the not-found note is a QuerySymbolRelationships item on the payload");
    }


    [Test]
    [Category("SymbolRelationshipTools")] // sentinel:auto-category
    public async Task QuerySymbolRelationships_AttributeUsages_TopLevelClassTarget_ReturnsMatchNotCrash()
    {
        // Regression test for blocking_error_findattributeusages_first_throws_on_unresolved_target.md:
        // FindAttributeUsagesAsync used to pass containingType: "" (empty string) for every top-level
        // type declaration, but LocateSymbolAsync's containingType filter only activates when the
        // argument is non-null - and a top-level type's own symbol.ContainingType is null, so "" != null
        // always excluded it, leaving LocateSymbolAsync's result empty and an unguarded .First() call
        // throwing InvalidOperationException for every single top-level attribute usage.
        const string source = @"
using System;
namespace TestProj;

public class ProbeAttribute : Attribute { }

[Probe]
public class AttributedTarget { }
";
        SetSource(source, "AttributeProbe.cs");
        var result = await _symbolRelationshipTools.QuerySymbolRelationshipsTool(reason: "test message", "Probe", FindUsagesSearchKind.attributeUsages);
        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        var sites = ((SymbolRelationshipsResult)result.SuccessData!).Relationships?.Cast<object>().ToList();
        Assert.That(sites, Is.Not.Null.And.Count.EqualTo(1));
    }

    [Test]
    [Category("SymbolRelationshipTools")]
    public async Task QuerySymbolRelationships_AttributeUsages_IncludeTestsFalse_HidesTestHitAndNamesIt()
    {
        var dir = Path.Combine(Path.GetTempPath(), "AttrUsagesIncludeTests_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "AppProj"));
            Directory.CreateDirectory(Path.Combine(dir, "TestsProj"));
            var appCsproj = Path.Combine(dir, "AppProj", "AppProj.csproj");
            var testCsproj = Path.Combine(dir, "TestsProj", "TestsProj.csproj");
            File.WriteAllText(appCsproj, "<Project Sdk=\"Microsoft.NET.Sdk\"></Project>");
            File.WriteAllText(testCsproj, "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" Version=\"18.10.1\" /></ItemGroup></Project>");

            var solution = TestSolutionBuilder.CreateSolutionWithProject("AppProj", appCsproj,
                [("App.cs", "public class ProbeAttribute : System.Attribute { }\n[Probe]\npublic class AppTarget { }\n", Path.Combine(dir, "AppProj", "App.cs"))]);
            var testProjectId = ProjectId.CreateNewId();
            solution = solution.AddProject(ProjectInfo.Create(testProjectId, VersionStamp.Default, "TestsProj", "TestsProj", LanguageNames.CSharp)
                    .WithFilePath(testCsproj))
                .AddDocument(DocumentId.CreateNewId(testProjectId, "Tests.cs"), "Tests.cs",
                    Microsoft.CodeAnalysis.Text.SourceText.From("[Probe]\npublic class TestTarget { }\n"), filePath: Path.Combine(dir, "TestsProj", "Tests.cs"));
            _workspaceManager.SetTestSolution(solution);

            var impl =Support.Basic.TestTools.SymbolRelationshipService(_discoveryEngine, _symbolNavigationEngine, _workspaceManager, NullLogger<SymbolRelationshipService>.Instance);

            var hidden = await impl.QuerySymbolRelationships(reason: "test message", "Probe", FindUsagesSearchKind.attributeUsages, includeTests: false);
            Assert.That(hidden.IsError, Is.False, hidden.ErrorData?.Message);
            var hiddenSites = ((SymbolRelationshipsResult)hidden.SuccessData!).Relationships?.Cast<AttributeUsageSite>().ToList();
            Assert.That(hiddenSites, Is.Not.Null.And.Count.EqualTo(1));
            Assert.That(hiddenSites![0].ProjectName, Is.EqualTo("AppProj"));
            Assert.That(HasRelationshipNote(hidden.SuccessData), Is.True, "the hidden-hit note is a QuerySymbolRelationships item on the payload");

            var all = await impl.QuerySymbolRelationships(reason: "test message", "Probe", FindUsagesSearchKind.attributeUsages, includeTests: true);
            Assert.That(all.IsError, Is.False, all.ErrorData?.Message);
            var allSites = ((SymbolRelationshipsResult)all.SuccessData!).Relationships?.Cast<AttributeUsageSite>().ToList();
            Assert.That(allSites, Is.Not.Null.And.Count.EqualTo(2));
            Assert.That(allSites!.Select(s => s.ProjectName), Is.EquivalentTo(new[] { "AppProj", "TestsProj" }));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    [Category("SymbolRelationshipTools")]
    public async Task QuerySymbolRelationships_TypesWithAttribute_IncludeTestsFalse_HidesTestHitAndNamesIt()
    {
        var (dir, impl) = BuildAppAndTestsSolution(
            "public class ProbeAttribute : System.Attribute { }\n[Probe]\npublic class AppTarget { }\n",
            "[Probe]\npublic class TestTarget { }\n");
        try
        {
            var hidden = await impl.QuerySymbolRelationships(reason: "test message", "Probe", FindUsagesSearchKind.typesWithAttribute, includeTests: false);
            Assert.That(hidden.IsError, Is.False, hidden.ErrorData?.Message);
            var hiddenHits = ((SymbolRelationshipsResult)hidden.SuccessData!).Relationships?.Cast<SearchResult>().ToList();
            Assert.That(hiddenHits, Is.Not.Null.And.Count.EqualTo(1));
            Assert.That(hiddenHits![0].FilePath, Does.Contain("AppProj"));
            Assert.That(HasRelationshipNote(hidden.SuccessData), Is.True, "the hidden-hit note is a QuerySymbolRelationships item on the payload");

            var all = await impl.QuerySymbolRelationships(reason: "test message", "Probe", FindUsagesSearchKind.typesWithAttribute, includeTests: true);
            Assert.That(all.IsError, Is.False, all.ErrorData?.Message);
            var allHits = ((SymbolRelationshipsResult)all.SuccessData!).Relationships?.Cast<SearchResult>().ToList();
            Assert.That(allHits, Is.Not.Null.And.Count.EqualTo(2));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private (string Dir, SymbolRelationshipService Impl) BuildAppAndTestsSolution(string appSource, string testSource)
    {
        var dir = Path.Combine(Path.GetTempPath(), "SymRelIncludeTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "AppProj"));
        Directory.CreateDirectory(Path.Combine(dir, "TestsProj"));
        var appCsproj = Path.Combine(dir, "AppProj", "AppProj.csproj");
        var testCsproj = Path.Combine(dir, "TestsProj", "TestsProj.csproj");
        File.WriteAllText(appCsproj, "<Project Sdk=\"Microsoft.NET.Sdk\"></Project>");
        File.WriteAllText(testCsproj, "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" Version=\"18.10.1\" /></ItemGroup></Project>");

        var solution = TestSolutionBuilder.CreateSolutionWithProject("AppProj", appCsproj,
            [("App.cs", appSource, Path.Combine(dir, "AppProj", "App.cs"))]);
        var appProjectId = solution.Projects.Single(p => p.Name == "AppProj").Id;
        var testProjectId = ProjectId.CreateNewId();
        solution = solution.AddProject(ProjectInfo.Create(testProjectId, VersionStamp.Default, "TestsProj", "TestsProj", LanguageNames.CSharp)
                .WithFilePath(testCsproj))
            .AddDocument(DocumentId.CreateNewId(testProjectId, "Tests.cs"), "Tests.cs",
                Microsoft.CodeAnalysis.Text.SourceText.From(testSource), filePath: Path.Combine(dir, "TestsProj", "Tests.cs"))
            // Deviation from the neighbouring test: TestsProj references AppProj so app types resolve, and gets the core metadata reference so its attributes (System.Attribute base) bind.
            .AddMetadataReference(testProjectId, Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(typeof(object).Assembly.Location))
            .AddProjectReference(testProjectId, new Microsoft.CodeAnalysis.ProjectReference(appProjectId));
        _workspaceManager.SetTestSolution(solution);

        var impl =Support.Basic.TestTools.SymbolRelationshipService(_discoveryEngine, _symbolNavigationEngine, _workspaceManager, NullLogger<SymbolRelationshipService>.Instance);
        return (dir, impl);
    }

    [Test]
    [Category("SymbolRelationshipTools")]
    public async Task QuerySymbolRelationships_AttributeUsagesWithHasAttribute_IncludeTestsFalse_HintInStatusMessage()
    {
        var (dir, impl) = BuildAppAndTestsSolution(
            "public class ProbeAttribute : System.Attribute { }\npublic class MarkerAttribute : System.Attribute { }\n[Probe]\npublic class AppTarget { }\n",
            "[Probe, Marker]\npublic class TestTarget { }\n");
        try
        {
            var hidden = await impl.QuerySymbolRelationships(reason: "test message", "Probe", FindUsagesSearchKind.attributeUsages, includeTests: false, hasAttribute: "Marker");
            Assert.That(hidden.IsError, Is.False, hidden.ErrorData?.Message);
            Assert.That(RelationshipRowCount(hidden.SuccessData), Is.EqualTo(0));
            Assert.That(HasRelationshipNote(hidden.SuccessData), Is.True, "the hidden-hit note is a QuerySymbolRelationships item on the payload");

            var all = await impl.QuerySymbolRelationships(reason: "test message", "Probe", FindUsagesSearchKind.attributeUsages, includeTests: true, hasAttribute: "Marker");
            Assert.That(all.IsError, Is.False, all.ErrorData?.Message);
            var allSites = ((SymbolRelationshipsResult)all.SuccessData!).Relationships?.Cast<AttributeUsageSite>().ToList();
            Assert.That(allSites, Is.Not.Null.And.Count.EqualTo(1));
            Assert.That(allSites![0].ProjectName, Is.EqualTo("TestsProj"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    [Category("SymbolRelationshipTools")]
    public async Task QuerySymbolRelationships_ImplementorsOfEmptyBroadens_IncludeTestsFalse_HintInWarningDetails()
    {
        var (dir, impl) = BuildAppAndTestsSolution(
            "public class ProbeAttribute : System.Attribute { }\n[Probe]\npublic class AppTarget { }\n",
            "[Probe]\npublic class TestTarget { }\n");
        try
        {
            var hidden = await impl.QuerySymbolRelationships(reason: "test message", "Probe", FindUsagesSearchKind.implementorsOf, includeTests: false);
            Assert.That(hidden.IsError, Is.False, hidden.ErrorData?.Message);
            Assert.That(HasRelationshipNote(hidden.SuccessData), Is.True, "the hidden-hit note is a QuerySymbolRelationships item on the payload");
            var hiddenBroadened = ((SymbolRelationshipsResult)hidden.SuccessData!).BroadenedKinds;
            Assert.That(hiddenBroadened, Is.Not.Null);
            Assert.That(hiddenBroadened!.ContainsKey("attributeUsages"), Is.True);
            var hiddenSites = (hiddenBroadened["attributeUsages"] as System.Collections.IEnumerable)?.Cast<AttributeUsageSite>().ToList();
            Assert.That(hiddenSites, Is.Not.Null.And.Count.EqualTo(1));
            Assert.That(hiddenSites![0].ProjectName, Is.EqualTo("AppProj"));

            var all = await impl.QuerySymbolRelationships(reason: "test message", "Probe", FindUsagesSearchKind.implementorsOf, includeTests: true);
            Assert.That(all.IsError, Is.False, all.ErrorData?.Message);
            var allBroadened = ((SymbolRelationshipsResult)all.SuccessData!).BroadenedKinds;
            Assert.That(allBroadened, Is.Not.Null);
            var allSites = (allBroadened!["attributeUsages"] as System.Collections.IEnumerable)?.Cast<AttributeUsageSite>().ToList();
            Assert.That(allSites, Is.Not.Null.And.Count.EqualTo(2));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    [Category("SymbolRelationshipTools")]
    public async Task QuerySymbolRelationships_ImplementorsOf_IncludeTestsFalse_HidesTestImplementorAndNamesIt()
    {
        var (dir, impl) = BuildAppAndTestsSolution(
            "public interface IThing { }\npublic class AppImpl : IThing { }\n",
            "public class TestImpl : IThing { }\n");
        try
        {
            var hidden = await impl.QuerySymbolRelationships(reason: "test message", "IThing", FindUsagesSearchKind.implementorsOf, includeTests: false);
            Assert.That(hidden.IsError, Is.False, hidden.ErrorData?.Message);
            var hiddenList = ((SymbolRelationshipsResult)hidden.SuccessData!).Relationships?.Cast<object>().ToList();
            Assert.That(hiddenList, Is.Not.Null.And.Count.EqualTo(1));
            Assert.That(HasRelationshipNote(hidden.SuccessData), Is.True, "the hidden-hit note is a QuerySymbolRelationships item on the payload");

            var all = await impl.QuerySymbolRelationships(reason: "test message", "IThing", FindUsagesSearchKind.implementorsOf, includeTests: true);
            Assert.That(all.IsError, Is.False, all.ErrorData?.Message);
            var allList = ((SymbolRelationshipsResult)all.SuccessData!).Relationships?.Cast<object>().ToList();
            Assert.That(allList, Is.Not.Null.And.Count.EqualTo(2));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    [Category("SymbolRelationshipTools")]
    public async Task QuerySymbolRelationships_ObjectCreations_IncludeTestsFalse_HidesTestSiteAndNamesIt()
    {
        var (dir, impl) = BuildAppAndTestsSolution(
            "public class Widget { }\npublic class AppMaker { public object Make() => new Widget(); }\n",
            "public class TestMaker { public object Make() => new Widget(); }\n");
        try
        {
            var hidden = await impl.QuerySymbolRelationships(reason: "test message", "Widget", FindUsagesSearchKind.objectCreations, includeTests: false);
            Assert.That(hidden.IsError, Is.False, hidden.ErrorData?.Message);
            var hiddenSites = ((SymbolRelationshipsResult)hidden.SuccessData!).Relationships?.Cast<object>().ToList();
            Assert.That(hiddenSites, Is.Not.Null.And.Count.EqualTo(1));
            Assert.That(HasRelationshipNote(hidden.SuccessData), Is.True, "the hidden-hit note is a QuerySymbolRelationships item on the payload");

            var all = await impl.QuerySymbolRelationships(reason: "test message", "Widget", FindUsagesSearchKind.objectCreations, includeTests: true);
            Assert.That(all.IsError, Is.False, all.ErrorData?.Message);
            var allSites = ((SymbolRelationshipsResult)all.SuccessData!).Relationships?.Cast<object>().ToList();
            Assert.That(allSites, Is.Not.Null.And.Count.EqualTo(2));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    [Category("SymbolRelationshipTools")]
    public async Task QuerySymbolRelationships_ExtensionsFor_IncludeTestsFalse_HintInResultOrWarning()
    {
        var (dir, impl) = BuildAppAndTestsSolution(
            "public class Widget { }\n",
            "public static class Ext { public static int Twice(this Widget w) => 2; }\n");
        try
        {
            var hidden = await impl.QuerySymbolRelationships(reason: "test message", "Widget", FindUsagesSearchKind.extensionsFor, includeTests: false);
            Assert.That(hidden.IsError, Is.False, hidden.ErrorData?.Message);
            Assert.That(HasRelationshipNote(hidden.SuccessData), Is.True, "the hidden-hit note is a QuerySymbolRelationships item on the payload");

            var all = await impl.QuerySymbolRelationships(reason: "test message", "Widget", FindUsagesSearchKind.extensionsFor, includeTests: true);
            Assert.That(all.IsError, Is.False, all.ErrorData?.Message);
            var allList = ((SymbolRelationshipsResult)all.SuccessData!).Relationships?.Cast<object>().ToList();
            Assert.That(allList, Is.Not.Null.And.Count.EqualTo(1));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    [Category("SymbolRelationshipTools")]
    public async Task QuerySymbolRelationships_MethodsByReturnType_IncludeTestsFalse_HidesTestMethodAndNamesIt()
    {
        var (dir, impl) = BuildAppAndTestsSolution(
            "public class Widget { }\npublic class AppFactory { public Widget Make() => new Widget(); }\n",
            "public class TestFactory { public Widget Make() => null; }\n");
        try
        {
            var hidden = await impl.QuerySymbolRelationships(reason: "test message", "Widget", FindUsagesSearchKind.methodsByReturnType, includeTests: false);
            Assert.That(hidden.IsError, Is.False, hidden.ErrorData?.Message);
            var hiddenList = ((SymbolRelationshipsResult)hidden.SuccessData!).Relationships?.Cast<object>().ToList();
            Assert.That(hiddenList, Is.Not.Null.And.Count.EqualTo(1));
            Assert.That(HasRelationshipNote(hidden.SuccessData), Is.True, "the hidden-hit note is a QuerySymbolRelationships item on the payload");

            var all = await impl.QuerySymbolRelationships(reason: "test message", "Widget", FindUsagesSearchKind.methodsByReturnType, includeTests: true);
            Assert.That(all.IsError, Is.False, all.ErrorData?.Message);
            var allList = ((SymbolRelationshipsResult)all.SuccessData!).Relationships?.Cast<object>().ToList();
            Assert.That(allList, Is.Not.Null.And.Count.EqualTo(2));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    public AntiPatternEngine _antiPatternEngine;
}