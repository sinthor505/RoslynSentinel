using Microsoft.CodeAnalysis;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Resolution;

namespace RoslynSentinel.Tests.Engines.Core;

/// <summary>
/// ScopedDocumentLookup resolves the documents a scoped tool call names. Covers a file linked into two projects (one Document
/// per project), the file and project intersection, Exact versus Contains project matching, the whole-solution default, and
/// the NotFoundException for an unknown file or project.
/// </summary>
[TestFixture]
[Category("Resolution")]
public class ScopedDocumentLookupTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ScopedDocumentLookupTests");
    private static readonly string SharedPath = Path.Combine(Root, "Shared", "Shared.cs");

    // Shared.cs is one file linked into Core.Alpha and Core.Beta; Tools.Gamma holds only GammaOnly.cs.
    private static Solution BuildSolution() => TestSolutionBuilder.CreateSolution(
        Root,
        new TestProjectSpec("Core.Alpha", [], [new TestSourceFile("Shared.cs", "public class Shared { }", SharedPath), new TestSourceFile("AlphaOnly.cs", "public class AlphaOnly { }")]),
        new TestProjectSpec("Core.Beta", [], [new TestSourceFile("Shared.cs", "public class Shared { }", SharedPath), new TestSourceFile("BetaOnly.cs", "public class BetaOnly { }")]),
        new TestProjectSpec("Tools.Gamma", [], [new TestSourceFile("GammaOnly.cs", "public class GammaOnly { }")]));

    private static string ProjectNameOf(Document document) => document.Project.Name;

    [Test]
    public void FileOnly_ReturnsOneDocumentPerLinkingProject()
    {
        var documents = ScopedDocumentLookup.RequireDocuments(BuildSolution(), new FilePathWrapper(SharedPath), null, ProjectNameMatch.Exact);

        Assert.That(documents.Select(ProjectNameOf), Is.EquivalentTo(new[] { "Core.Alpha", "Core.Beta" }));
        Assert.That(documents.Select(d => d.FilePath), Is.All.EqualTo(SharedPath));
    }

    [Test]
    public void FileAndExactProject_ReturnsTheFileDocumentInThatProjectOnly()
    {
        var documents = ScopedDocumentLookup.RequireDocuments(BuildSolution(), new FilePathWrapper(SharedPath), "Core.Alpha", ProjectNameMatch.Exact);

        Assert.That(documents.Select(ProjectNameOf), Is.EqualTo(new[] { "Core.Alpha" }));
    }

    [Test]
    public void FileAndProjectThatDoesNotHoldIt_ReturnsEmpty()
    {
        var documents = ScopedDocumentLookup.RequireDocuments(BuildSolution(), new FilePathWrapper(SharedPath), "Tools.Gamma", ProjectNameMatch.Exact);

        Assert.That(documents, Is.Empty);
    }

    [Test]
    public void Exact_MatchesTheWholeNameIgnoringCase()
    {
        var solution = BuildSolution();

        var documents = ScopedDocumentLookup.RequireDocuments(solution, new FilePathWrapper(string.Empty), "CORE.alpha", ProjectNameMatch.Exact);
        Assert.That(documents.Select(ProjectNameOf).Distinct(), Is.EqualTo(new[] { "Core.Alpha" }));
        Assert.That(documents, Has.Count.EqualTo(2));

        var ex = Assert.Throws<NotFoundException>(() => ScopedDocumentLookup.RequireDocuments(solution, new FilePathWrapper(string.Empty), "Core", ProjectNameMatch.Exact));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Project));
    }

    [Test]
    public void Contains_MatchesAPartOfTheNameIgnoringCase()
    {
        var documents = ScopedDocumentLookup.RequireDocuments(BuildSolution(), new FilePathWrapper(string.Empty), "core", ProjectNameMatch.Contains);

        Assert.That(documents.Select(ProjectNameOf).Distinct(), Is.EquivalentTo(new[] { "Core.Alpha", "Core.Beta" }));
        Assert.That(documents, Has.Count.EqualTo(4));
    }

    [Test]
    public void NeitherFileNorProject_ReturnsEveryDocumentOfTheSolution()
    {
        var documents = ScopedDocumentLookup.RequireDocuments(BuildSolution(), new FilePathWrapper(string.Empty), null, ProjectNameMatch.Exact);

        Assert.That(documents, Has.Count.EqualTo(5));
    }

    [Test]
    public void UnknownFile_ThrowsNotFound()
    {
        var missing = new FilePathWrapper(Path.Combine(Root, "Nowhere", "Missing.cs"));

        var ex = Assert.Throws<NotFoundException>(() => ScopedDocumentLookup.RequireDocuments(BuildSolution(), missing, null, ProjectNameMatch.Exact));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Document));
    }

    [TestCase(ProjectNameMatch.Exact)]
    [TestCase(ProjectNameMatch.Contains)]
    public void UnknownProject_ThrowsNotFound(ProjectNameMatch match)
    {
        var ex = Assert.Throws<NotFoundException>(() => ScopedDocumentLookup.RequireDocuments(BuildSolution(), new FilePathWrapper(string.Empty), "Nope", match));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Project));
    }
}
