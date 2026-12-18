using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Tools.Basic;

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
    private WorkspaceTools _tools = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadOnly();
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(ProjectName, [
            (OrderPricingFixture.FileName, OrderPricingFixture.Source),
        ]));
        _tools = TestTools.WorkspaceTools(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private Task<SentinelCallToolResult<object>> SearchSymbolAsync(string query, bool exactMatch = true) =>
        TestCall.Run(() => _tools.SearchSolutionTool(reason: "test message", mode: SearchMode.symbol, query: query, exactMatch: exactMatch, includeTests: true));

    // A symbol search that matched nothing succeeds with no rows; the not-found guidance is its one Caveat hint.
    private static string GuidanceOf(SentinelCallToolResult<object> result)
    {
        Assert.That(result.IsError, Is.False);
        Assert.That(((SymbolSearchResult)result.SuccessData!).Matches, Is.Empty);
        Assert.That(result.Hints, Has.Exactly(1).Items);
        Assert.That(result.Hints![0].Kind, Is.EqualTo(ResponseHintKind.Caveat));
        return result.Hints[0].Text;
    }

    [Test]
    public async Task Search_MisspeltMethod_NamesCandidateWithPrefilledSearchCall()
    {
        var result = await SearchSymbolAsync("CalcDsc");

        var message = GuidanceOf(result);
        Assert.That(message, Does.Contain("CalcDisc"), "the similar declared method is named");
        Assert.That(message, Does.Contain(OrderPricingFixture.FileName), "the candidate's declaring file is named");
        Assert.That(message, Does.Contain("OrderPricingCalculator"), "the candidate's container is named");
        Assert.That(message, Does.Contain(ToolCallHint.Call("Search", ("mode", "symbol"), ("query", "CalcDisc"), ("containerName", "OrderPricingCalculator"), ("filePath", OrderPricingFixture.FileName))),
            "the candidate carries a prefilled Search call");
        Assert.That(message, Does.Not.Contain("Try exactMatch=false"));
    }

    [Test]
    public async Task Search_NameDeclaredNowhere_SaysNoSimilarSymbolAndOrientsWithListAll()
    {
        var result = await SearchSymbolAsync("ApplyLoyaltyBonus");

        var message = GuidanceOf(result);
        Assert.That(message, Does.Contain("1 project(s)"), "the scope names the one project searched");
        Assert.That(message, Does.Contain("No symbol in the solution has a similar name"));
        Assert.That(message, Does.Contain("ListAll"), "the single orientation call is ListAll");
        Assert.That(message, Does.Contain("If it is not in that list, the symbol does not exist in this solution."));
        Assert.That(message, Does.Not.Contain("tell the user"));
        Assert.That(message, Does.Not.Contain("Try exactMatch=false"));
        Assert.That(message, Does.Not.Contain("exactMatch=false would match"));
    }

    // Arm H (plan_error_policy_pointer Step 11g): the ambient context is an AsyncLocal, cleared in the finally so no other test sees it.
    [Test]
    public async Task Search_WorkspaceCurrentAndSolutionWideMiss_LeadsWithTheWellFormedFact()
    {
        try
        {
            ToolCallContext.Set(new ToolCallContext(null, null, "Search", null, 0) { WorkspaceCurrent = true });

            var result = await SearchSymbolAsync("ApplyLoyaltyBonus");

            var message = GuidanceOf(result);
            Assert.That(message, Does.StartWith("Your tool call was well-formed, but symbol `ApplyLoyaltyBonus` does not exist in the solution. Searched 1 project(s), test projects included"));
            Assert.That(message, Does.Not.Contain("ListAll"));
        }
        finally
        {
            ToolCallContext.Set(null);
        }
    }

    [Test]
    public async Task Search_WorkspaceCurrentButNarrowedByProjectName_KeepsTheListAllText()
    {
        try
        {
            ToolCallContext.Set(new ToolCallContext(null, null, "Search", null, 0) { WorkspaceCurrent = true });

            var result = await TestCall.Run(() => _tools.SearchSolutionTool(reason: "test message", mode: SearchMode.symbol, query: "ApplyLoyaltyBonus", projectName: ProjectName, includeTests: true));

            var message = GuidanceOf(result);
            Assert.That(message, Does.Not.Contain("well-formed"));
            Assert.That(message, Does.Contain("If it is not in that list, the symbol does not exist in this solution."));
        }
        finally
        {
            ToolCallContext.Set(null);
        }
    }

    // Arm I (plan_error_policy_pointer Step 11g): the containingType argument reaches the inventory; the switch is forced per async flow and the context cleared in the finally.
    [Test]
    public async Task Search_InventorySwitchOnWithContainingType_AppendsTheTypesMembers()
    {
        try
        {
            ToolCallContext.Set(new ToolCallContext(null, null, "Search", null, 0) { WorkspaceCurrent = true });
            using var on = NotFoundInventoryOptions.OverrideForCurrentContext(true);

            var result = await TestCall.Run(() => _tools.SearchSolutionTool(reason: "test message", mode: SearchMode.symbol, query: "ApplyLoyaltyBonus", containerName: "OrderPricingCalculator", includeTests: true));

            Assert.That(GuidanceOf(result), Does.EndWith(" Type `Fixture.OrderPricingCalculator` declares 3 members: CalcDisc, GetTotal, OrderCheckout."));
        }
        finally
        {
            ToolCallContext.Set(null);
        }
    }

    [Test]
    public async Task Search_InventorySwitchOffWithContainingType_AppendsNothing()
    {
        try
        {
            ToolCallContext.Set(new ToolCallContext(null, null, "Search", null, 0) { WorkspaceCurrent = true });
            using var off = NotFoundInventoryOptions.OverrideForCurrentContext(false);

            var result = await TestCall.Run(() => _tools.SearchSolutionTool(reason: "test message", mode: SearchMode.symbol, query: "ApplyLoyaltyBonus", containerName: "OrderPricingCalculator", includeTests: true));

            Assert.That(GuidanceOf(result), Does.Not.Contain("declares"));
        }
        finally
        {
            ToolCallContext.Set(null);
        }
    }

    [Test]
    public async Task Search_SubstringOfDeclaredName_OffersExactMatchFalseRetry()
    {
        // "CalcDis" is a substring of exactly one declared name (CalcDisc), so the retry hint reports one declaration.
        var result = await SearchSymbolAsync("CalcDis");

        var message = GuidanceOf(result);
        Assert.That(message, Does.Contain("CalcDisc"), "the declared name the substring matches is listed as a candidate");
        Assert.That(message, Does.Contain("exactMatch=false would match 1 declaration(s)"));
        Assert.That(message, Does.Contain(ToolCallHint.Call("Search", ("mode", "symbol"), ("query", "CalcDis"), ("exactMatch", "false"))),
            "the retry is a prefilled Search call with exactMatch false");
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
    public async Task Search_IncludeTestsFalseTestProjectMiss_LeadsWithTheWellFormedFact()
    {
        var dir = SetSolutionWithTestProject();
        try
        {
            ToolCallContext.Set(new ToolCallContext(null, null, "Search", null, 0) { WorkspaceCurrent = true });

            var result = await TestCall.Run(() => _tools.SearchSolutionTool(reason: "test message", mode: SearchMode.symbol, query: "ApplyLoyaltyBonus", includeTests: false));

            var message = GuidanceOf(result);
            Assert.That(message, Does.StartWith("Your tool call was well-formed, but symbol `ApplyLoyaltyBonus` does not exist in the solution."));
            Assert.That(message, Does.Contain("test project(s) were also searched and hold no match"), "the test-project note follows the lead");
            Assert.That(message, Does.Not.Contain("ListAll"));
        }
        finally
        {
            ToolCallContext.Set(null);
            Directory.Delete(dir, recursive: true);
        }
    }

    // Arm H, commit fb239287: a name the include-tests retry finds is not a whole-solution miss, so no lead and the hidden-declaration note stays.
    [Test]
    public async Task Search_IncludeTestsFalseTestOnlyName_KeepsHiddenNoteAndNoLead()
    {
        var dir = SetSolutionWithTestProject();
        try
        {
            ToolCallContext.Set(new ToolCallContext(null, null, "Search", null, 0) { WorkspaceCurrent = true });

            var result = await TestCall.Run(() => _tools.SearchSolutionTool(reason: "test message", mode: SearchMode.symbol, query: "TestMarkerType", includeTests: false));

            var message = GuidanceOf(result);
            Assert.That(message, Does.Contain("hidden because includeTests is false"));
            Assert.That(message, Does.Not.Contain("well-formed"));
        }
        finally
        {
            ToolCallContext.Set(null);
            Directory.Delete(dir, recursive: true);
        }
    }

    // Both entry points of a symbol search, with an absolute filePath under the solution root: hint text is not path-rewritten on the wire.
    [TestCase(false, TestName = "SearchSymbol_ZeroHitAfterRename_SucceedsWithRelativeHintAndEditNote")]
    [TestCase(true, TestName = "LocateSymbol_ZeroHitAfterRename_SucceedsWithRelativeHintAndEditNote")]
    public async Task ZeroHitAfterRename_SucceedsWithRelativeHintAndEditNote(bool viaLocateSymbol)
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
            var writer = new ToolCallContext("agent-1", null, "RenameSymbol", "rename", 0) { SessionId = "s1" };
            writer.AssignToolCallId("a76e9f1c");
            writer.RecordEffect(EditEffectKind.Renamed, "N.Foo.CalcDsc", "M:N.Foo.CalcDsc", "CalcDsc", "CalcDisc", null, "Foo.cs");
            writer.CommitPendingEffects(index);
            ToolCallContext.Set(new ToolCallContext("me", null, viaLocateSymbol ? "LocateSymbol" : "Search", null, 0) { SessionId = "s1", MissingTerm = "CalcDsc", EditEffects = index });

            using var provider = TestTools.ToolContainer(_workspaceManager);
            var result = viaLocateSymbol
                ? await TestCall.Run(() => provider.GetRequiredService<SymbolNavigationTools>().LocateSymbolTool(reason: "test message", symbolName: "CalcDsc", filePath: file))
                : await TestCall.Run(() => provider.GetRequiredService<WorkspaceTools>().SearchSolutionTool(reason: "test message", mode: SearchMode.symbol, query: "CalcDsc", filePath: file, includeTests: true));

            var hint = GuidanceOf(result);
            Assert.That(hint, Does.Not.Contain(root).IgnoreCase);
            Assert.That(hint, Does.Not.Contain(root.Replace("\\", "\\\\")).IgnoreCase, "paths inside a rendered tool call have doubled backslashes");
            // Stated exactly once: the hint holds the effect (identified by its tool call id), so no finding repeats it. OtherData is null when there is no finding.
            Assert.That(hint.Split("a76e9f1c"), Has.Length.EqualTo(2));
            Assert.That(((SymbolSearchResult)result.SuccessData!).OtherData?.Where(f => f.Source == EditEffectEvidence.FindingSource), Is.Null.Or.Empty);
        }
        finally
        {
            ToolCallContext.Set(null);
            Directory.Delete(root, recursive: true);
        }
    }
}
