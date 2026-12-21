using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Common.CallGuards;

namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// Orientation-breaker and file-miss texts name no tool: their next steps travel as typed facts (HaltHint,
/// FileNotFoundHint), and the renderers apply the callable check. IsCallable is that check.
/// </summary>
[TestFixture]
[Category("WorkspaceTools")] // sentinel:auto-category
public class CallableToolHintTests
{
    private static ActiveToolSurface Surface(IReadOnlySet<string>? allowedToolNames, params string[] activeClasses)
        => new("test", new HashSet<string>(), new HashSet<string>(), new HashSet<string>(), new HashSet<string>(activeClasses), null, allowedToolNames);

    private static Solution SolutionWithoutTheRequestedFile()
    {
        var workspace = new AdhocWorkspace();
        var project = workspace.AddProject("P", LanguageNames.CSharp);
        workspace.AddDocument(project.Id, "Other.cs", SourceText.From("class A { }"));
        return workspace.CurrentSolution;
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
        System.Reflection.Assembly.Load("RoslynSentinel.Tools.Core");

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

    // ---- OrientationCircuitBreaker ----

    private static OrientationCircuitBreaker TrippedBreaker()
    {
        var breaker = new OrientationCircuitBreaker(NullLogger.Instance, tripThreshold: 2);
        breaker.RecordSearchOutcome(0);
        Assert.That(breaker.RecordSearchOutcome(0), Is.True, "the second zero-match search trips it");
        return breaker;
    }

    [Test]
    public void OrientationBreaker_Tripped_CarriesTheListFact_AndNamesNoTool()
    {
        var breaker = TrippedBreaker();

        Assert.That(breaker.Facts, Is.EqualTo(new[] { new HaltHint(HaltHintKey.ListWorkspace) }));
        foreach (var tool in new[] { "ListSolutionItems", "ListAll", "GetFileOutline", "ReadFile", "Search" })
        {
            Assert.That(breaker.StateMessage(), Does.Not.Contain(tool));
        }
    }

    [Test]
    public void OrientationBreaker_NotTripped_HasNoMessageAndNoFacts()
    {
        var breaker = new OrientationCircuitBreaker(NullLogger.Instance, tripThreshold: 2);

        Assert.That(breaker.StateMessage(), Is.Null);
        Assert.That(breaker.Facts, Is.Empty);
    }
}
