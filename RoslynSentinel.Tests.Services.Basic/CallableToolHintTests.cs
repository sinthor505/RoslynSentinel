using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// Orientation-breaker text must not tell a model to call a tool the server does not serve to it (the claude-lean surface
/// hides ListSolutionItems and ListAll); its builder takes an optional "is this tool callable" delegate. File-miss text names
/// no tool any more: its next steps travel as typed facts (FileNotFoundHint), so the callable check is not tested here.
/// </summary>
[TestFixture]
[Category("WorkspaceTools")] // sentinel:auto-category
public class CallableToolHintTests
{
    private static readonly string[] ListingTools = ["ListSolutionItems", "ListAll"];

    // Only ReadFile and GetLargeResult can be called: the surface of the ReadFile-only scenario.
    private static readonly Func<string, bool> OnlyReadAndPage = name => name is "ReadFile" or "GetLargeResult";

    // Everything is callable, spelled out as a delegate (as opposed to null = no surface at all).
    private static readonly Func<string, bool> Everything = _ => true;

    private static ActiveToolSurface Surface(IReadOnlySet<string>? allowedToolNames, params string[] activeClasses)
        => new("test", new HashSet<string>(), new HashSet<string>(), new HashSet<string>(), new HashSet<string>(activeClasses), null, allowedToolNames);

    private static Solution SolutionWithoutTheRequestedFile()
    {
        var workspace = new AdhocWorkspace();
        var project = workspace.AddProject("P", LanguageNames.CSharp);
        workspace.AddDocument(project.Id, "Other.cs", SourceText.From("class A { }"));
        return workspace.CurrentSolution;
    }

    private static void AssertNamesNoListingTool(string? text)
    {
        foreach (var tool in ListingTools)
        {
            Assert.That(text, Does.Not.Contain(tool), $"text must not name {tool}, which is not callable:\n{text}");
        }
    }

    private static DocumentLookupResult NotFoundWithoutCandidates()
        => new(DocumentLookupStatus.NotFound, "Missing.cs", null, [], 3);

    // ---- ActiveToolSurface.IsCallable ----

    [Test]
    public void IsCallable_UsesTheMcpServerStatusRule_ClassActiveAndNameAllowed()
    {
        // ActiveToolSurface.DeclaringClassByTool reflects only over RoslynSentinel assemblies already loaded in the
        // process. Tools.Basic is referenced only transitively here, so nothing loads it when this test runs alone.
        System.Reflection.Assembly.Load("RoslynSentinel.Tools.Basic");

        var classes = new[] { "WorkspaceTools", "WorkspaceReadNavigationTools" };
        var allowList = new HashSet<string> { "ReadFile", "GetFileOutline" };

        var restricted = Surface(allowList, classes);
        Assert.That(restricted.IsCallable("ReadFile"), Is.True, "on the allow-list and its class is active");
        Assert.That(restricted.IsCallable("GetFileOutline"), Is.True);
        Assert.That(restricted.IsCallable("ListSolutionItems"), Is.False, "class is active but the name is not on the allow-list");
        Assert.That(restricted.IsCallable("ListAll"), Is.False);

        var open = Surface(null, classes);
        Assert.That(open.IsCallable("ListSolutionItems"), Is.True, "no allow-list: every tool of an active class");
        Assert.That(open.IsCallable("NoSuchTool"), Is.False, "a name no class declares is not callable");

        var noClasses = Surface(null);
        Assert.That(noClasses.IsCallable("ReadFile"), Is.False, "name allowed but no declaring class is active");
    }

    [Test]
    public void DocumentLookupDescribeWithFacts_NoCandidates_CarriesTheNoSimilarNameFact()
    {
        var lookup = NotFoundWithoutCandidates();

        var result = lookup.DescribeWithFacts();

        Assert.That(result.Facts, Is.EqualTo(new[] { new FileNotFoundHint(FileNotFoundHintKey.NoSimilarName) }));
        Assert.That(lookup.Describe(), Is.EqualTo(result.Message), "Describe is the message of DescribeWithFacts");
    }

    [Test]
    public void DocumentLookupToResultError_CarriesTheNoSimilarNameFact()
    {
        var error = NotFoundWithoutCandidates().ToResultError();

        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(error.Facts, Is.EqualTo(new[] { new FileNotFoundHint(FileNotFoundHintKey.NoSimilarName) }));
    }

    [Test]
    public void ReadNavigationFileNotFound_NoSimilarName_CarriesTheFact()
    {
        var error = WorkspaceReadNavigationService.BuildFileNotFoundError(SolutionWithoutTheRequestedFile(), "C:\\x\\Missing.cs");

        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(error.MissingTargetKind, Is.EqualTo(MissingTargetKinds.File));
        Assert.That(error.Facts, Is.EqualTo(new[] { new FileNotFoundHint(FileNotFoundHintKey.NoSimilarName) }));
    }

    [Test]
    public void ReadFileNotFound_NoSimilarName_CarriesTheFact()
    {
        var error = WorkspaceFileEditService.BuildFileNotFoundError(SolutionWithoutTheRequestedFile(), "C:\\x\\Missing.cs");

        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(error.MissingTargetKind, Is.EqualTo(MissingTargetKinds.File));
        Assert.That(error.Facts, Is.EqualTo(new[] { new FileNotFoundHint(FileNotFoundHintKey.NoSimilarName) }));
    }

    // ---- OrientationCircuitBreaker.StateMessage ----

    private static OrientationCircuitBreaker TrippedBreaker()
    {
        var breaker = new OrientationCircuitBreaker(NullLogger.Instance, tripThreshold: 2);
        breaker.RecordSearchOutcome(0);
        Assert.That(breaker.RecordSearchOutcome(0), Is.True, "the second zero-match search trips it");
        return breaker;
    }

    [Test]
    public void OrientationStateMessage_OnlyReadFileAndPagingCallable_NamesNoListingTool_AndNoListingCall()
    {
        var text = TrippedBreaker().StateMessage(OnlyReadAndPage);

        Assert.That(text, Is.Not.Null);
        AssertNamesNoListingTool(text);
        Assert.That(text, Does.Not.Contain("GetFileOutline"), "GetFileOutline is not callable either");
        Assert.That(text, Does.Not.Contain("MUST"), "no listing tool to call, and no order in the text");
        Assert.That(text, Does.Contain("No listing tool is callable on this surface."));
        Assert.That(text, Does.Contain("Search(mode: text) is DISABLED after"), "the disabled-search fact stays");
        Assert.That(text, Does.Contain("ReadFile("), "the one callable follow-up tool is still named");
    }

    [Test]
    public void OrientationStateMessage_OneListingToolCallable_NamesOnlyThatOne()
    {
        var text = TrippedBreaker().StateMessage(name => name is "ListAll" or "ReadFile");

        Assert.That(text, Does.Contain("ListAll("));
        Assert.That(text, Does.Contain(" lists what exists."));
        Assert.That(text, Does.Not.Contain("MUST"));
        Assert.That(text, Does.Not.Contain("ListSolutionItems"));
        Assert.That(text, Does.Not.Contain(" or "), "a single browse tool is not joined with 'or'");
    }

    [Test]
    public void OrientationStateMessage_DefaultAndFullSurface_AreTheOriginalText()
    {
        var breaker = TrippedBreaker();

        var unchanged = breaker.StateMessage();
        Assert.That(unchanged, Does.Contain("ListAll("));
        Assert.That(unchanged, Does.Contain(" and ListSolutionItems("), "both listing tools are named and joined with 'and'");
        Assert.That(unchanged, Does.Contain(" list what exists."));
        Assert.That(unchanged, Does.Not.Contain("MUST"));
        Assert.That(unchanged, Does.Contain("GetFileOutline and ReadFile("));
        Assert.That(unchanged, Does.EndWith("once you have a real path from that list."));
        Assert.That(breaker.StateMessage(Everything), Is.EqualTo(unchanged));
        Assert.That(breaker.StateMessage(null), Is.EqualTo(unchanged));
    }

    [Test]
    public void OrientationStateMessage_NotTripped_IsNullWhateverTheSurface()
    {
        var breaker = new OrientationCircuitBreaker(NullLogger.Instance, tripThreshold: 2);

        Assert.That(breaker.StateMessage(OnlyReadAndPage), Is.Null);
        Assert.That(breaker.StateMessage(), Is.Null);
    }
}
