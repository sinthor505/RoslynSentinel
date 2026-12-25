using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// Consumer-path proof for the LocateSymbol not-found text: a symbol missing from the solution must name the similar
/// declared symbols with a prefilled Search call, or say that no similar name exists and orient with ListAll, and the
/// exactMatch=false retry is offered only when the wanted name is a substring of a declared name. Every test calls the
/// real Search(mode: symbol) entry point, which dispatches to LocateSymbol; none calls the builder directly.
/// </summary>
[TestFixture]
[Category("WorkspaceTools")] // sentinel:auto-category
public class LocateSymbolNotFoundCandidateTests
{
    private const string ProjectName = "OrderApp";

    private const string TestSdkCsproj =
        "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <PackageReference Include=\"Microsoft.NET.Test.Sdk\" Version=\"18.10.1\" />\n  </ItemGroup>\n</Project>\n";

    private const string PlainCsproj =
        "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <PackageReference Include=\"Newtonsoft.Json\" Version=\"13.0.3\" />\n  </ItemGroup>\n</Project>\n";

    private const string TestOnlySource = "public class TestMarkerType { }";
    private const string AppSource = "public class AppMarkerType { }";

    private FakeWorkspaceManager _workspaceManager = null!;
    private WorkspaceServiceSet _tools = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadOnly();
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(ProjectName, [
            (OrderPricingFixture.FileName, OrderPricingFixture.Source),
        ]));
        _tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private Task<object> SearchSymbolAsync(string query, bool exactMatch = true) =>
        _tools.Search.Search(reason: "test message", mode: SearchMode.symbol, query: query, exactMatch: exactMatch, includeTests: true, fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Engines.Core.Vocabulary.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, hasAttribute: null, contextLines: 0, ct: default);

    // A symbol search that matched nothing succeeds with no rows: the miss is typed Facts on the result, and its diagnosis is an otherData item.
    private static SymbolSearchResult MissOf(object result)
    {
        Assert.That(ServiceError.IsError(result), Is.False);
        var found = (SymbolSearchResult)result;
        Assert.That(found.Matches, Is.Empty);
        Assert.That(found.OtherData?.Any(item => item.Source == OtherDataItem.Sources.Search) ?? false, Is.True, "the zero-match diagnosis is an otherData item");
        return found;
    }

    // Text of every otherData item: used only where no typed field carries the diagnosis.
    private static string DiagnosisOf(SymbolSearchResult found) =>
        string.Join(" ", (found.OtherData ?? []).Select(item => item.Message));

    [Test]
    public async Task Search_MisspeltMethod_ReportsRetryTargetForTheSimilarMethod()
    {
        var found = MissOf(await SearchSymbolAsync("CalcDsc"));

        var retry = found.Facts.OfType<RetryTargetHint>().Single(hint => hint.Selection.Name == "CalcDisc");
        Assert.That(retry.Selection.ContainerName, Is.EqualTo("OrderPricingCalculator"));
        Assert.That(retry.Selection.FilePath, Does.EndWith(OrderPricingFixture.FileName));
        Assert.That(retry.FailedValue, Is.Null, "a search miss repeats the call by selection, not by a replaced value");
        Assert.That(found.Facts.OfType<RetryInputsHint>(), Is.Empty, "the wanted name is not a substring of a declared name, so no exactMatch retry");
    }

    [Test]
    [Category("MessageTextSubject")]
    public async Task Search_NameDeclaredNowhere_ReportsSymbolListFactAndNoRetry()
    {
        var found = MissOf(await SearchSymbolAsync("ApplyLoyaltyBonus"));

        var list = (SymbolListHint)found.Facts.Single();
        Assert.That(list.ProjectName, Is.Null, "the search was not narrowed to a project");
        Assert.That(found.Facts.OfType<RetryTargetHint>(), Is.Empty);
        Assert.That(found.Facts.OfType<RetryInputsHint>(), Is.Empty);
        // SIGNAL-GAP: the scope count (1 project searched) has no typed field on SymbolSearchResult or its otherData item.
        Assert.That(DiagnosisOf(found), Does.Contain("1 project(s)"), "the scope names the one project searched");
    }

    // Arm H (plan_error_policy_pointer Step 11g): the ambient context is an AsyncLocal, cleared in the finally so no other test sees it.
    [Test]
    public async Task Search_WorkspaceCurrentAndSolutionWideMiss_ReportsNoOrientationFact()
    {
        try
        {
            OperationContext.Set(new OperationContext(null, null, "Search", null, 0) { WorkspaceCurrent = true });

            var found = MissOf(await SearchSymbolAsync("ApplyLoyaltyBonus"));

            Assert.That(found.Facts, Is.Empty, "a settled whole-solution miss on a current workspace has no next step");
        }
        finally
        {
            OperationContext.Set(null);
        }
    }

    [Test]
    public async Task Search_WorkspaceCurrentButNarrowedByProjectName_ReportsSymbolListFactForTheProject()
    {
        try
        {
            OperationContext.Set(new OperationContext(null, null, "Search", null, 0) { WorkspaceCurrent = true });

            var result = await _tools.Search.Search(reason: "test message", mode: SearchMode.symbol, query: "ApplyLoyaltyBonus", projectName: ProjectName, includeTests: true, fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Engines.Core.Vocabulary.SymbolKindFilter.any, containerName: null, containingNamespace: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, hasAttribute: null, contextLines: 0, ct: default);

            var found = MissOf(result);
            var list = (SymbolListHint)found.Facts.Single();
            Assert.That(list.ProjectName, Is.EqualTo(ProjectName));
        }
        finally
        {
            OperationContext.Set(null);
        }
    }

    // Arm I (plan_error_policy_pointer Step 11g): the containingType argument reaches the inventory; the switch is forced per async flow and the context cleared in the finally.
    [Test]
    [Category("MessageTextSubject")]
    public async Task Search_InventorySwitchOnWithContainingType_AppendsTheTypesMembers()
    {
        try
        {
            OperationContext.Set(new OperationContext(null, null, "Search", null, 0) { WorkspaceCurrent = true });
            using var on = NotFoundInventoryOptions.OverrideForCurrentContext(true);

            var result = await _tools.Search.Search(reason: "test message", mode: SearchMode.symbol, query: "ApplyLoyaltyBonus", containerName: "OrderPricingCalculator", includeTests: true, fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Engines.Core.Vocabulary.SymbolKindFilter.any, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, hasAttribute: null, contextLines: 0, ct: default);

            var found = MissOf(result);
            Assert.That(found.Facts.Single(), Is.InstanceOf<SymbolListHint>());
            // SIGNAL-GAP: the member inventory of the containing type has no typed field; only the otherData text carries it.
            Assert.That(DiagnosisOf(found), Does.Contain(" Type `Fixture.OrderPricingCalculator` declares 3 members: CalcDisc, GetTotal, OrderCheckout."));
        }
        finally
        {
            OperationContext.Set(null);
        }
    }

    [Test]
    [Category("MessageTextSubject")]
    public async Task Search_InventorySwitchOffWithContainingType_AppendsNothing()
    {
        try
        {
            OperationContext.Set(new OperationContext(null, null, "Search", null, 0) { WorkspaceCurrent = true });
            using var off = NotFoundInventoryOptions.OverrideForCurrentContext(false);

            var result = await _tools.Search.Search(reason: "test message", mode: SearchMode.symbol, query: "ApplyLoyaltyBonus", containerName: "OrderPricingCalculator", includeTests: true, fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Engines.Core.Vocabulary.SymbolKindFilter.any, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, hasAttribute: null, contextLines: 0, ct: default);

            var found = MissOf(result);
            Assert.That(found.Facts.Single(), Is.InstanceOf<SymbolListHint>());
            // SIGNAL-GAP: the member inventory has no typed field, so its absence is checked on the otherData text.
            Assert.That(DiagnosisOf(found), Does.Not.Contain("declares"));
        }
        finally
        {
            OperationContext.Set(null);
        }
    }

    [Test]
    public async Task Search_SubstringOfDeclaredName_ReportsExactMatchFalseRetryFact()
    {
        // "CalcDis" is a substring of exactly one declared name (CalcDisc): the retry fact names it as the verified first hit.
        var found = MissOf(await SearchSymbolAsync("CalcDis"));

        // A zero-hit result may also carry a verified probe retry; select the exactMatch fact and rule out a repeat of it.
        var retry = found.Facts.OfType<RetryInputsHint>().Single(hint => hint.Set.ContainsKey("exactMatch"));
        Assert.That(retry.Set, Is.EqualTo(new Dictionary<string, string> { ["exactMatch"] = "false" }));
        Assert.That(retry.Remove, Is.Empty);
        Assert.That(retry.FirstHit, Does.Contain("CalcDisc"));
        Assert.That(found.Facts.OfType<RetryInputsHint>().Count(hint => hint.Set.ContainsKey("exactMatch")), Is.EqualTo(1),
            "one exactMatch retry: a second one would repeat the same call");
        Assert.That(found.Facts.OfType<RetryTargetHint>().Select(hint => hint.Selection.Name), Does.Contain("CalcDisc"),
            "the declared name the substring matches is listed as a candidate");
    }

    // Arm H, commit fb239287: TestProjectDetector reads the csproj from disk, so the test project's file must exist. Returns the temp directory for the caller to delete.
    private string SetSolutionWithTestProject()
    {
        var dir = Path.Combine(Path.GetTempPath(), "LocateSymbolNotFoundCandidateTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "TestsProj"));
        Directory.CreateDirectory(Path.Combine(dir, ProjectName));
        File.WriteAllText(Path.Combine(dir, "TestsProj", "TestsProj.csproj"), TestSdkCsproj);
        File.WriteAllText(Path.Combine(dir, ProjectName, ProjectName + ".csproj"), PlainCsproj);

        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestsProj",
            Path.Combine(dir, "TestsProj", "TestsProj.csproj"),
            [("UnitTest1.cs", TestOnlySource, Path.Combine(dir, "TestsProj", "UnitTest1.cs"))]);

        var appProjectId = ProjectId.CreateNewId();
        var appProject = ProjectInfo.Create(appProjectId, VersionStamp.Default, ProjectName, ProjectName, LanguageNames.CSharp)
            .WithFilePath(Path.Combine(dir, ProjectName, ProjectName + ".csproj"));
        solution = solution.AddProject(appProject)
            .AddDocument(DocumentId.CreateNewId(appProjectId, "App.cs"), "App.cs",
                SourceText.From(AppSource), filePath: Path.Combine(dir, ProjectName, "App.cs"));

        _workspaceManager.SetTestSolution(solution);
        return dir;
    }

    // Arm H, commit fb239287: includeTests false in a solution with a test project still counts as whole-solution when the include-tests retry also finds nothing.
    [Test]
    [Category("MessageTextSubject")]
    public async Task Search_IncludeTestsFalseTestProjectMiss_ReportsNoOrientationFact()
    {
        var dir = SetSolutionWithTestProject();
        try
        {
            OperationContext.Set(new OperationContext(null, null, "Search", null, 0) { WorkspaceCurrent = true });

            var found = MissOf(await _tools.Search.Search(reason: "test message", mode: SearchMode.symbol, query: "ApplyLoyaltyBonus", includeTests: false, fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Engines.Core.Vocabulary.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, hasAttribute: null, contextLines: 0, ct: default));

            Assert.That(found.Facts, Is.Empty, "a settled whole-solution miss on a current workspace has no next step");
            // SIGNAL-GAP: the count of excluded test projects has no typed field; only the otherData text carries it.
            Assert.That(DiagnosisOf(found), Does.Contain("test project(s) were also searched and hold no match"));
        }
        finally
        {
            OperationContext.Set(null);
            Directory.Delete(dir, recursive: true);
        }
    }

    // Arm H, commit fb239287: a name the include-tests retry finds is not a whole-solution miss, so no lead and the hidden-declaration note stays.
    [Test]
    [Category("MessageTextSubject")]
    public async Task Search_IncludeTestsFalseTestOnlyName_ReportsSimilarNameFactAndHiddenNote()
    {
        var dir = SetSolutionWithTestProject();
        try
        {
            OperationContext.Set(new OperationContext(null, null, "Search", null, 0) { WorkspaceCurrent = true });

            var found = MissOf(await _tools.Search.Search(reason: "test message", mode: SearchMode.symbol, query: "TestMarkerType", includeTests: false, fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Engines.Core.Vocabulary.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, hasAttribute: null, contextLines: 0, ct: default));

            // The searched App project declares the similar name AppMarkerType, so the candidate fact is the orientation; no whole-solution lead.
            Assert.That(found.Facts.OfType<RetryTargetHint>().Select(hint => hint.Selection.Name), Does.Contain("AppMarkerType"));
            Assert.That(found.Facts.OfType<SymbolListHint>(), Is.Empty);
            // SIGNAL-GAP: the hidden-declaration count and its test project have no typed field; only the otherData text carries them.
            Assert.That(DiagnosisOf(found), Does.Contain("hidden because includeTests is false"));
            Assert.That(found.Facts.OfType<RetryInputsHint>().Any(hint => hint.Set.TryGetValue("includeTests", out var value) && value == "true"), Is.True);
        }
        finally
        {
            OperationContext.Set(null);
            Directory.Delete(dir, recursive: true);
        }
    }

    // Both entry points of a symbol search, with an absolute filePath under the solution root: hint text is not path-rewritten on the wire.
    [TestCase(false, TestName = "SearchSymbol_ZeroHitAfterRename_ReportsEffectInOtherDataWithoutAbsolutePath")]
    [TestCase(true, TestName = "LocateSymbol_ZeroHitAfterRename_ReportsEffectInOtherDataWithoutAbsolutePath")]
    public async Task ZeroHitAfterRename_ReportsEffectInOtherDataWithoutAbsolutePath(bool viaLocateSymbol)
    {
        var root = Path.Combine(Path.GetTempPath(), "LocateSymbolZeroHit_" + Guid.NewGuid().ToString("N"));
        var file = Path.Combine(root, ProjectName, OrderPricingFixture.FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, OrderPricingFixture.Source);
        try
        {
            using var workspace = new AdhocWorkspace();
            workspace.AddSolution(SolutionInfo.Create(SolutionId.CreateNewId(), VersionStamp.Create(), Path.Combine(root, "T.slnx")));
            var project = workspace.AddProject(ProjectName, LanguageNames.CSharp);
            _workspaceManager.SetTestSolution(project.AddDocument(OrderPricingFixture.FileName, SourceText.From(OrderPricingFixture.Source), filePath: file).Project.Solution);

            var index = new EditEffectIndex();
            var writer = new OperationContext("agent-1", null, "RenameSymbol", "rename", 0) { SessionId = "s1" };
            writer.AssignOperationId("a76e9f1c");
            writer.RecordEffect(EditEffectKind.Renamed, "N.Foo.CalcDsc", "M:N.Foo.CalcDsc", "CalcDsc", "CalcDisc", null, "Foo.cs");
            writer.CommitPendingEffects(index);
            OperationContext.Set(new OperationContext("me", null, viaLocateSymbol ? "LocateSymbol" : "Search", null, 0) { SessionId = "s1", MissingTerm = "CalcDsc", EditEffects = index });

            using var provider = TestTools.ToolContainer(_workspaceManager);
            object result = viaLocateSymbol
                ? await Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Core.Navigation.SymbolNavigationService>(provider).LocateSymbol(reason: "test message", symbolName: "CalcDsc", filePath: file)
                : await new RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet(WorkspaceHealthMisc: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Core.WorkspaceManagement.WorkspaceHealthMiscService>(provider), WorkspaceBuildTest: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Basic.BuildTest.WorkspaceBuildTestService>(provider), WorkspaceFileEdit: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Basic.FileEdits.WorkspaceFileEditService>(provider), WorkspaceManagement: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Core.WorkspaceManagement.WorkspaceManagementService>(provider), WorkspaceReadNavigation: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Core.Navigation.WorkspaceReadNavigationService>(provider), Search: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Basic.Navigation.SearchService>(provider)).Search.Search(reason: "test message", mode: SearchMode.symbol, query: "CalcDsc", filePath: file, includeTests: true, fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Engines.Core.Vocabulary.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, contextSnippet: null, lineBefore: null, lineAfter: null, hasAttribute: null, contextLines: 0, ct: default);

            var found = MissOf(result);
            var diagnosis = string.Join(" ", (found.OtherData ?? []).Select(item => item.Message));
            Assert.That(diagnosis, Does.Not.Contain(root).IgnoreCase);
            Assert.That(diagnosis, Does.Not.Contain(root.Replace("\\", "\\\\")).IgnoreCase, "paths inside a rendered tool call have doubled backslashes");
            // Stated exactly once: the diagnosis holds the effect (identified by its tool call id), so no finding repeats it. OtherData is null when there is no finding.
            Assert.That(diagnosis.Split("a76e9f1c"), Has.Length.EqualTo(2));
            Assert.That(found.OtherData?.Where(f => f.Source == EditEffectEvidence.FindingSource), Is.Null.Or.Empty);
        }
        finally
        {
            OperationContext.Set(null);
            Directory.Delete(root, recursive: true);
        }
    }
}
