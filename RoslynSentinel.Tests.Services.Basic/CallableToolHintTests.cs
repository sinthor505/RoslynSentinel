using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Core.Navigation;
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

    private static Solution SolutionWithoutTheRequestedFile()
    {
        var workspace = new AdhocWorkspace();
        var project = workspace.AddProject("P", LanguageNames.CSharp);
        workspace.AddDocument(project.Id, "Other.cs", SourceText.From("class A { }"));
        return workspace.CurrentSolution;
    }

    private static DocumentLookupResult NotFoundWithoutCandidates()
        => new(DocumentLookupStatus.NotFound, "Missing.cs", null, [], 3);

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
