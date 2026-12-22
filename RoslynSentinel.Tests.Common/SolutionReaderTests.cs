using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Workspace;

namespace RoslynSentinel.Tests.Common;

// SolutionReader contract: GetCurrentSolutionAsync returns the solution the kernel published, GetDocumentTextAsync
// reads the text of the document tracked at a file path, and ResolveFromWire resolves a relative wire path against the
// directory of the loaded solution file. The solution paths are only compared as strings; nothing is written to disk.
[TestFixture]
public class SolutionReaderTests
{
    private static string SolutionPathUnder(string name) =>
        Path.Combine(Path.GetTempPath(), "SolutionReaderTests", name, "Sample.sln");

    private static Solution NewSolution(AdhocWorkspace workspace, string solutionPath) =>
        workspace.AddSolution(SolutionInfo.Create(SolutionId.CreateNewId(), VersionStamp.Create(), filePath: solutionPath));

    [Test]
    public async Task GetCurrentSolutionAsync_AfterPublish_ReturnsPublishedSolution()
    {
        using var kernel = new WorkspaceKernel(NullLogger.Instance);
        var reader = new SolutionReader(kernel, new WorkspaceLoadTracker(kernel));
        using var workspace = new AdhocWorkspace();
        var published = NewSolution(workspace, SolutionPathUnder("publish"));
        kernel.PublishForTest(published);

        var result = await reader.GetCurrentSolutionAsync(CancellationToken.None);

        Assert.That(result, Is.SameAs(published));
    }

    [Test]
    public async Task GetDocumentTextAsync_KnownDocument_ReturnsText()
    {
        using var kernel = new WorkspaceKernel(NullLogger.Instance);
        var reader = new SolutionReader(kernel, new WorkspaceLoadTracker(kernel));
        using var workspace = new AdhocWorkspace();
        var sourcePath = Path.Combine(Path.GetTempPath(), "SolutionReaderTests", "document", "Sample.cs");
        const string sourceText = "public class Sample { }";
        var project = NewSolution(workspace, SolutionPathUnder("document")).AddProject("Sample", "Sample", LanguageNames.CSharp);
        var document = project.AddDocument("Sample.cs", sourceText, null, sourcePath);
        kernel.PublishForTest(document.Project.Solution);

        var text = await reader.GetDocumentTextAsync(new FilePathWrapper(sourcePath), ReadSource.Committed, CancellationToken.None);

        Assert.That(text, Is.EqualTo(sourceText));
    }

    [Test]
    public void ResolveFromWire_RelativePath_ResolvesAgainstSolutionRoot()
    {
        using var kernel = new WorkspaceKernel(NullLogger.Instance);
        var reader = new SolutionReader(kernel, new WorkspaceLoadTracker(kernel));
        using var workspace = new AdhocWorkspace();
        var solutionPath = SolutionPathUnder("wire");
        kernel.PublishForTest(NewSolution(workspace, solutionPath));
        var relative = Path.Combine("src", "Sample.cs");
        var expected = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(solutionPath)!, relative));

        var resolved = reader.ResolveFromWire(relative);

        Assert.That(resolved.Validated, Is.True);
        Assert.That(resolved.Absolute, Is.EqualTo(expected).IgnoreCase);
    }
}
