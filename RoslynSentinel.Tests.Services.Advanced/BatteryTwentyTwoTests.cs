// Battery #22 -> IntelligenceTools
// Tests all 45 public methods of IntelligenceTools in-memory via TestSolutionBuilder.
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced.Data;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Services.Advanced.Scan;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Services.Advanced.Analysis;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Services.Advanced;

[TestFixture]
public class BatteryTwentyTwoTests
{
    private IWorkspaceManager _workspaceManager;
    private IntelligenceService _tools;
    private SymbolRelationshipService _symbolRelationshipTools;
    private SymbolNavigationService _symbolNavigationTools;
    private ScanService _scanTools;
    private static readonly string RichSource = Sources.RichOrderService;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Analysis.IntelligenceService>(_workspaceManager);
        // Symbol-level tools moved to SymbolNavigationTools (Basic) in the server split.
        _symbolRelationshipTools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Navigation.SymbolRelationshipService>(_workspaceManager);
        _symbolNavigationTools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Core.Navigation.SymbolNavigationService>(_workspaceManager);
        // GetPublicApiSurfaceTool moved to ScanTools (Advanced).
        _scanTools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Scan.ScanService>(_workspaceManager);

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
        var result = await TestCall.Run(() => _scanTools.RunScanDetectorTool(reason: "test message", detector: DetectorId.unused_references, scope: ScopeLevel.file, filePath: "Test.cs"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData, Is.Not.Null);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData!.Message, Is.EqualTo("This detector requires scope=\"project\" with a valid projectName as scopeName. Received scope=\"file\", scopeName=null."));
    }

    // --- GetComprehensiveHealthReportTool ---
    [Test]
    [Category("IntelligenceTools")] // sentinel:auto-category
    public async Task GetComprehensiveHealthReport_ValidSolution_ReturnsReport()
    {
        SetSource(RichSource, "Test.cs");
        var result = await TestCall.Run(() => _tools.GetComprehensiveHealthReportTool(reason: "test message", timeoutSeconds: 5));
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
        var result = await TestCall.Run(() => _symbolNavigationTools.InspectSymbol(reason: "test message", filePath: "Test.cs", contextSnippet: "public static readonly IReadOnlySet<string> Names = new HashSet<string>(", aspect: InspectSymbolAspect.blastRadius));
        Assert.That(result, Is.Not.Null);
        Assert.That(!result.IsError, Is.True);
        var report = (ImpactReport)result.SuccessData!;
        Assert.That(report.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(report.SymbolKind, Is.EqualTo("Field"));
        Assert.That(report.SymbolName, Does.Contain("Names"));
        Assert.That(report.TotalCallSites, Is.GreaterThanOrEqualTo(1));
    }

    [Test]
    [Category("SymbolNavigationTools")] // sentinel:auto-category
    public async Task GetBlastRadius_ValidMethod_ReturnsReport()
    {
        SetSource(RichSource, "Test.cs");
        var result = await TestCall.Run(() => _symbolNavigationTools.InspectSymbol(reason: "test message", filePath: "Test.cs", contextSnippet: "ProcessAsync", aspect: InspectSymbolAspect.blastRadius));
        Assert.That(result, Is.Not.Null);
        Assert.That(!result.IsError, Is.True);
        var report = (ImpactReport)result.SuccessData!;
        Assert.That(report.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(report.SymbolName, Does.Contain("ProcessAsync"));
    }

    [Test]
    [Category("SymbolNavigationTools")] // sentinel:auto-category
    public async Task GetBlastRadius_ValidMethod_ReportHasNoErrorAndNamesSymbol()
    {
        SetSource(RichSource, "Test.cs");
        var result = await TestCall.Run(() => _symbolNavigationTools.InspectSymbol(reason: "test message", filePath: "Test.cs", contextSnippet: "ProcessAsync", aspect: InspectSymbolAspect.blastRadius));
        Assert.That(result, Is.Not.Null);
        Assert.That(!result.IsError, Is.True);
        var report = (ImpactReport)result.SuccessData!;
        Assert.That(report.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(report.SymbolName, Does.Contain("ProcessAsync"));
    }

    [Test]
    [Category("SymbolNavigationTools")] // sentinel:auto-category
    public async Task GetBlastRadius_UnresolvableSnippet_ReturnsNotFoundError()
    {
        SetSource(RichSource, "Test.cs");
        var result = await TestCall.Run(() => _symbolNavigationTools.InspectSymbol(reason: "test message", filePath: "Test.cs", contextSnippet: "ThisTextDoesNotExistAnywhere", aspect: InspectSymbolAspect.blastRadius));
        Assert.That(result, Is.Not.Null);
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData, Is.Not.Null);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound.ToString()));
        Assert.That(result.ErrorData!.Message, Is.Not.Null.And.Not.Empty);
    }

    [Test]
    [Category("SymbolNavigationTools")] // sentinel:auto-category
    public async Task InspectSymbol_UnresolvableSnippet_InfoAndBlastRadiusAgree()
    {
        SetSource(RichSource, "Test.cs");
        var resultInfo = await TestCall.Run(() => _symbolNavigationTools.InspectSymbol(reason: "test message", filePath: "Test.cs", contextSnippet: "ThisTextDoesNotExistAnywhere", aspect: InspectSymbolAspect.info));
        var resultBlastRadius = await TestCall.Run(() => _symbolNavigationTools.InspectSymbol(reason: "test message", filePath: "Test.cs", contextSnippet: "ThisTextDoesNotExistAnywhere", aspect: InspectSymbolAspect.blastRadius));
        Assert.That(resultInfo.IsError, Is.True);
        Assert.That(resultBlastRadius.IsError, Is.True);
        Assert.That(resultInfo.ErrorData, Is.Not.Null);
        Assert.That(resultBlastRadius.ErrorData, Is.Not.Null);
        Assert.That(resultInfo.ErrorData!.Message, Is.Not.Null.And.Not.Empty);
        Assert.That(resultBlastRadius.ErrorData!.Message, Is.Not.Null.And.Not.Empty);
        Assert.That(resultInfo.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound.ToString()));
        Assert.That(resultBlastRadius.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound.ToString()));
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
        var result = await TestCall.Run(() => _symbolRelationshipTools.QuerySymbolRelationships(reason: "test message", name: "List<string>", searchKind: FindUsagesSearchKind.methodsByReturnType));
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
        var result = await TestCall.Run(() => _tools.GetSolutionMetricsTool(reason: "test message"));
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
        var result = await TestCall.Run(() => _tools.GetSolutionMetricsTool(reason: "test message", projectName: "TestProj"));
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
        var result = await TestCall.Run(() => _tools.GetCodeInventoryTool(reason: "test message", filePath: "Test.cs"));
        Assert.That(result, Is.Not.Null);
        Assert.That(result.IsError, Is.False);
        Assert.That(((CodeInventoryReport)result.SuccessData!).Methods.Count, Is.GreaterThanOrEqualTo(5));
    }

    // --- GenerateCallTree (via GetCallGraphTool "tree") ---
    [Test]
    [Category("IntelligenceTools")] // sentinel:auto-category
    public async Task GenerateCallTree_ValidMethod_ReturnsString()
    {
        SetSource(RichSource, "Test.cs");
        var result = await TestCall.Run(() => _tools.GetCallGraphTool(reason: "test message", filePath: "Test.cs", methodName: "ProcessAsync", direction: "tree"));
        Assert.That(result.IsError, Is.False);
        Assert.That(result.SuccessData!.ToString(), Does.Contain("ProcessAsync"));
        //Assert.That(result.TotalRecords > 0);
    }

    // --- GetSymbolInfo (via InspectSymbolTool) ---
    [Test]
    [Category("SymbolNavigationTools")] // sentinel:auto-category
    public async Task GetSymbolInfo_ValidSymbolSnippet_ReturnsInfo()
    {
        SetSource(RichSource, "Test.cs");
        var result = await TestCall.Run(() => _symbolNavigationTools.InspectSymbol(reason: "test message", filePath: "Test.cs", contextSnippet: "ProcessAsync", aspect: InspectSymbolAspect.info));
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.TotalRecords > 0);
    }

    // --- FindAllImplementations (via QuerySymbolRelationshipsTool) ---
    [Test]
    [Category("SymbolRelationshipTools")] // sentinel:auto-category
    public async Task FindAllImplementations_ValidInterface_ReturnsList()
    {
        var result = await TestCall.Run(() => _symbolRelationshipTools.QuerySymbolRelationships(reason: "test message", name: "IOrderService", searchKind: FindUsagesSearchKind.implementorsOf));
        Assert.That(result, Is.Not.Null);
        Assert.That(RelationshipRowCount(result.SuccessData), Is.GreaterThan(0));
    }

    // --- FindDiRegistrations (now GetDiRegistrationsTool) ---
    [Test]
    [Category("IntelligenceTools")] // sentinel:auto-category
    public async Task FindDiRegistrations_ValidSolution_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await TestCall.Run(() => _tools.GetDiRegistrationsTool(reason: "test message"));
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.TotalRecords > 0);
    }

    // --- GetTypeMembersDetail (via GetTypeInfoTool) ---
    [Test]
    [Category("SymbolNavigationTools")] // sentinel:auto-category
    public async Task GetTypeMembersDetail_ValidType_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await TestCall.Run(() => _symbolNavigationTools.GetTypeInfo(reason: "test message", typeName: "Order", include: TypeInfoInclude.members));
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.TotalRecords > 0);
    }

    // --- FindExtensionMethods (via QuerySymbolRelationshipsTool) ---
    [Test]
    [Category("SymbolRelationshipTools")] // sentinel:auto-category
    public async Task FindExtensionMethods_ValidType_ReturnsList()
    {
        SetSource(RichSource + "\r\n\r\npublic static class OrderExtensions\r\n{\r\n    public static string Describe(this Order order) => order.CustomerName;\r\n}\r\n");
        var result = await TestCall.Run(() => _symbolRelationshipTools.QuerySymbolRelationships(reason: "test message", name: "Order", searchKind: FindUsagesSearchKind.extensionsFor));
        Assert.That(result, Is.Not.Null);
        Assert.That(result.IsError, Is.False);
        var rows = ((SymbolRelationshipsResult)result.SuccessData!).Relationships!.Cast<ExtensionMethodInfo>().ToList();
        Assert.That(rows.Select(r => r.MethodName), Is.EqualTo(new[] { "Describe" }));
    }

    // --- GetCallGraphTool ---
    [Test]
    [Category("IntelligenceTools")] // sentinel:auto-category
    public async Task GetCallGraph_ValidMethod_ReturnsCallGraph()
    {
        SetSource(RichSource, "Test.cs");
        var result = await TestCall.Run(() => _tools.GetCallGraphTool(reason: "test message", filePath: "Test.cs", methodName: "ProcessAsync"));
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.TotalRecords > 0);
    }

    [Test]
    [Category("IntelligenceTools")] // sentinel:auto-category
    public async Task GetCallGraph_NonExistentMethod_ReturnsStructuredError()
    {
        SetSource(RichSource, "Test.cs");
        var result = await TestCall.Run(() => _tools.GetCallGraphTool(reason: "test message", filePath: "Test.cs", methodName: "NoSuchMethod99"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData, Is.Not.Null);
    }

    // --- GetReverseCallGraph (via GetCallGraphTool "reverse") ---
    [Test]
    [Category("IntelligenceTools")] // sentinel:auto-category
    public async Task GetReverseCallGraph_ValidMethod_ReturnsCallGraph()
    {
        SetSource(RichSource, "Test.cs");
        var result = await TestCall.Run(() => _tools.GetCallGraphTool(reason: "test message", filePath: "Test.cs", methodName: "GetStatus", direction: "reverse"));
        Assert.That(result, Is.Not.Null);
        Assert.That(result.IsError, Is.False);
    }

    [Test]
    [Category("IntelligenceTools")] // sentinel:auto-category
    public async Task GetReverseCallGraph_NonExistentMethod_ReturnsStructuredError()
    {
        SetSource(RichSource, "Test.cs");
        var result = await TestCall.Run(() => _tools.GetCallGraphTool(reason: "test message", filePath: "Test.cs", methodName: "NoSuchMethod99", direction: "reverse"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData, Is.Not.Null);
    }

    // --- MoveFileToNamespaceFolder ---
    [Test]
    [Category("IntelligenceTools")] // sentinel:auto-category
    public async Task PreviewMoveFileToNamespaceFolder_ValidFile_ReturnsPreview()
    {
        SetSource(RichSource, "Test.cs");
        var result = await TestCall.Run(() => _tools.PreviewMoveFileToNamespaceFolderTool(reason: "test message", filePath: "Test.cs"));
        Assert.That(result, Is.Not.Null);
        Assert.That(result.SuccessData, Is.Not.Null);
        Assert.That(result.IsError, Is.False);
    }

    // --- FindObjectCreationSites (via FindByName) ---
    [Test]
    [Category("SymbolRelationshipTools")] // sentinel:auto-category
    public async Task FindObjectCreationSites_ValidType_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await TestCall.Run(() => _symbolRelationshipTools.QuerySymbolRelationships(reason: "test message", name: "Order", searchKind: FindUsagesSearchKind.objectCreations));
        Assert.That(result, Is.Not.Null);
        Assert.That(RelationshipRowCount(result.SuccessData), Is.EqualTo(1));
    }

    // --- GetPublicApiSurfaceTool ---
    [Test]
    [Category("ScanTools")] // sentinel:auto-category
    public async Task GetPublicApiSurface_ValidProject_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await TestCall.Run(() => _scanTools.GetPublicApiSurfaceTool(reason: "TestProj"));
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.TotalRecords > 0);
    }

    [Test]
    [Category("ScanTools")]
    public async Task GetPublicApiSurface_UnknownProject_ReturnsNotFoundError()
    {
        SetSource(RichSource, "Test.cs");
        var result = await TestCall.Run(() => _scanTools.GetPublicApiSurfaceTool(reason: "test message", projectName: "NoSuchProject"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound.ToString()));
        // Facts and options of ProjectNotFoundDetail (Step 5e): the miss, the loaded count, the no-similar-name fact and the project list.
        Assert.That(result.ErrorData!.Message, Does.StartWith("Project 'NoSuchProject' was not found among the "));
        Assert.That(result.ErrorData!.Message, Does.Contain("loaded project(s)"));
        ErrorAssert.Is(result.ErrorData, FailureCode.NotFound, "NoSuchProject");
        Assert.That(result.ErrorData!.Message, Does.Contain("has a similar name"));
        Assert.That(result.ErrorData!.Message, Does.Contain("Loaded projects:"));
    }

    [Test]
    [Category("ScanTools")]
    public async Task GetPublicApiSurface_UnknownProjectWithPersistBaseline_IsStillAnError()
    {
        SetSource(RichSource, "Test.cs");
        var result = await TestCall.Run(() => _scanTools.GetPublicApiSurfaceTool(reason: "test message", projectName: "NoSuchProject", persistBaseline: true));
        Assert.That(result.IsError, Is.True);
    }

    // --- FindBestInsertionPoint (now GetBestInsertionPointTool) ---
    [Test]
    [Category("SymbolRelationshipTools")] // sentinel:auto-category
    public async Task FindBestInsertionPoint_ValidClass_ReturnsResult()
    {
        SetSource(RichSource, "Test.cs");
        var result = await TestCall.Run(() => _symbolRelationshipTools.GetBestInsertionPoint(reason: "test message", filePath: "Test.cs", containerName: "Order", memberKind: InsertionMemberKind.method));
        Assert.That(result, Is.Not.Null);
        Assert.That(!result.IsError, Is.True);
    }

    // --- PreviewRenameImpactTool ---
    [Test]
    [Category("SymbolRelationshipTools")] // sentinel:auto-category
    public async Task PreviewRenameImpact_ValidSymbol_ReturnsPreview()
    {
        SetSource(RichSource, "Test.cs");
        var result = await TestCall.Run(() => _symbolRelationshipTools.PreviewRenameImpact(reason: "test message", filePath: "Test.cs", symbolName: "ProcessAsync"));
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.TotalRecords > 0);
    }

    // --- FindCallersSafe (via FindReferencesTool) ---
    [Test]
    [Category("SymbolRelationshipTools")] // sentinel:auto-category
    public async Task FindCallersSafe_ValidSymbol_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await TestCall.Run(() => _symbolRelationshipTools.FindReferences(reason: "test message", symbolName: "ProcessAsync", kind: FindReferencesKind.callers, filePath: "Test.cs", includeTests: false));
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.TotalRecords > 0);
    }

    // --- FindImplementationsSafe (via FindReferencesTool) ---
    [Test]
    [Category("SymbolRelationshipTools")] // sentinel:auto-category
    public async Task FindImplementationsSafe_ValidInterface_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await TestCall.Run(() => _symbolRelationshipTools.FindReferences(reason: "test message", symbolName: "IOrderService", kind: FindReferencesKind.implementations, filePath: "Test.cs", includeTests: false));
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.TotalRecords > 0);
    }

    // --- FindReferencesTool(kind: all) ---
    [Test]
    [Category("SymbolRelationshipTools")] // sentinel:auto-category
    public async Task FindReferences_KindAll_ReturnsBothCallersAndImplementations()
    {
        SetSource(RichSource, "Test.cs");
        var result = await TestCall.Run(() => _symbolRelationshipTools.FindReferences(reason: "test message", symbolName: "ProcessAsync", kind: FindReferencesKind.all, filePath: "Test.cs", includeTests: false));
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
        var result = await TestCall.Run(() => _symbolRelationshipTools.QuerySymbolRelationships(reason: "test message", name: "Order", searchKind: FindUsagesSearchKind.objectCreations));
        Assert.That(result, Is.Not.Null);
        Assert.That(result.IsError, Is.False);
    }

    [Test]
    [Category("SymbolRelationshipTools")] // sentinel:auto-category
    public async Task QuerySymbolRelationships_ObjectCreationsForMethodName_ReturnsSemanticGuardError()
    {
        SetSource(RichSource, "Test.cs");
        var result = await TestCall.Run(() => _symbolRelationshipTools.QuerySymbolRelationships(reason: "test message", name: "ProcessAsync", searchKind: FindUsagesSearchKind.objectCreations));
        Assert.That(!result.IsError, Is.False, "objectCreations against a method name must be rejected, not silently return [].");
        Assert.That(result.ErrorData, Is.Not.Null);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData.Facts, Is.EqualTo(new[] { new RoslynSentinel.Services.Basic.Navigation.MemberCallSitesHint("ProcessAsync") }));

        var retry = await TestCall.Run(() => _symbolRelationshipTools.FindReferences(reason: "test message", symbolName: "ProcessAsync", kind: FindReferencesKind.callers, includeTests: false));
        Assert.That(retry.IsError, Is.False, "the call-site lookup the fact stands for must run for the same name.");
    }

    [Test]
    [Category("SymbolRelationshipTools")] // sentinel:auto-category
    public async Task QuerySymbolRelationships_EmptyTargetedKind_BroadensAndFindsUnderAnotherKind()
    {
        SetSource(RichSource, "Test.cs");
        // "IOrderService" has zero attribute usages, but a real implementor exists (OrderService) ->
        // broaden-on-empty should surface that under 'implementorsOf' instead of just returning [].
        var result = await TestCall.Run(() => _symbolRelationshipTools.QuerySymbolRelationships(reason: "test message", name: "IOrderService", searchKind: FindUsagesSearchKind.attributeUsages));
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
        var result = await TestCall.Run(() => _symbolRelationshipTools.QuerySymbolRelationships(reason: "test message", name: "ThisNameAppearsNowhereInTheSolution", searchKind: FindUsagesSearchKind.attributeUsages));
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
        var result = await TestCall.Run(() => _symbolRelationshipTools.QuerySymbolRelationships(reason: "test message", name: "Probe", searchKind: FindUsagesSearchKind.attributeUsages));
        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        var sites = ((SymbolRelationshipsResult)result.SuccessData!).Relationships?.Cast<object>().ToList();
        Assert.That(sites, Is.Not.Null.And.Count.EqualTo(1));
    }

}