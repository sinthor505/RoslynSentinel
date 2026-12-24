// LoadSolution path sanitization -> agents sometimes pass solutionPath/baseRepoDir wrapped in
// stray quotes or whitespace (e.g. copied from a shell-quoted example). ResolveSolutionPath must
// strip those before checking File.Exists / combining with base directories, otherwise resolution
// fails with a ToolNotFoundException that embeds the literal quote characters in every candidate.

#pragma warning disable CS8618

using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Tests;

[TestFixture]
public class LoadSolutionPathSanitizationTests
{
    private IWorkspaceManager _workspaceManager = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    [Test]
    public async Task LoadSolutionAsync_AbsolutePathWrappedInQuotes_ResolvesPastFileCheck()
    {
        // An absolute path wrapped in quotes/whitespace must still resolve to the real file
        // (i.e. the quotes must be stripped, not treated as part of the filename), so loading
        // proceeds to MSBuild instead of failing fast with ToolNotFoundException from
        // ResolveSolutionPath. The temp file has no real projects, so MSBuild itself finds
        // nothing to load -> that failure is distinguishable by its message (which names the
        // resolved, unquoted path) from a path-resolution failure (which says "Tried: ...").
        var tempFile = Path.Combine(Path.GetTempPath(), $"RoslynSentinelTests_{Guid.NewGuid()}.sln");
        await File.WriteAllTextAsync(tempFile, "Microsoft Visual Studio Solution File, Format Version 12.00");
        try
        {
            var wrappedPath = $"  '{tempFile}'  ";

            var ex = await Assert.ThrowsAsync<NotFoundException>(
                async () => await _workspaceManager.LoadSolutionAsync(wrappedPath));

            Assert.That(ex!.Message, Does.Contain(tempFile).And.Not.Contain("Tried: "),
                "Failure must come from MSBuild finding no projects in the resolved path, not from path resolution itself.");
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Test]
    public async Task LoadSolutionAsync_RealSolutionOnDisk_LoadsWithNoWorkspaceErrorsAsync()
    {
        using var fixture = new TestSolutionFixture();

        await _workspaceManager.LoadSolutionAsync(fixture.SolutionPath);

        var currentSolution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        Assert.That(currentSolution, Is.Not.Null);
        Assert.That(currentSolution!.Projects.Any(p => p.Name == "ContosoOrders.Core"), Is.True,
            "ContosoOrders.Core should be loaded as a project in the solution.");
        Assert.That(_workspaceManager.Status.GetWorkspaceLoadErrors(), Is.Empty,
            "A real, well-formed solution should load without accumulating workspace errors.");
    }
}
