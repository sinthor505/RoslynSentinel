using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Engines.Core.Vocabulary;

namespace RoslynSentinel.Tests;

/// <summary>
/// Covers the opt-in <c>restorePackages</c> switch on <see cref="TestSolutionFixture"/>. The default
/// fixture must leave no restore assets in its copy; the opt-in fixture must produce them for
/// ContosoOrders.Tests. The second test runs <c>dotnet restore</c>, so it is categorised as out of process.
/// </summary>
[TestFixture]
[Category("OutOfProcess")]
public class TestSolutionFixtureRestoreTests
{
    // Shared and read-only: no test restores or edits either fixture.
    private TestSolutionFixture _defaultFixture = null!;
    private TestSolutionFixture _restoredFixture = null!;

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        _defaultFixture = new TestSolutionFixture();
        _restoredFixture = new TestSolutionFixture(restorePackages: true);
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _defaultFixture?.Dispose();
        _restoredFixture?.Dispose();
    }

    [Test]
    public void DefaultFixture_HasNoRestoreAssets()
    {
        var assets = Directory.GetFiles(_defaultFixture.SolutionDirectory, "project.assets.json", SearchOption.AllDirectories);
        Assert.That(assets, Is.Empty, "The default fixture must not run restore, but restore assets were found in its copy.");
    }

    [Test]
    public void RestoreFixture_ProducesAssetsForTheTestProject()
    {
        var assetsPath = Path.Combine(_restoredFixture.SolutionDirectory, "ContosoOrders.Tests", "obj", "project.assets.json");
        Assert.That(File.Exists(assetsPath), Is.True, $"Expected restore assets at '{assetsPath}' after restorePackages: true.");
    }

    /// <summary>
    /// Runs the same solution-scope in-memory build that the Build tool uses for level=quickBuild
    /// (BuildEngine.RunQuickBuildAsync) against a freshly loaded copy of the solution.
    /// </summary>
    private static async Task<BuildResult> RunSolutionQuickBuildAsync(string solutionPath)
    {
        var workspaceManager = Support.Basic.TestEngines.PersistentWorkspaceManager(new NullLogger<IWorkspaceManager>());
        try
        {
            await workspaceManager.LoadSolutionAsync(solutionPath, null, TestSolutionFixture.LoadTimeout, CancellationToken.None);
            var buildEngine = Support.Basic.TestTools.Create<BuildEngine>(workspaceManager);
            try
            {
                return await buildEngine.RunQuickBuildAsync(ScopeLevel.solution, null, CancellationToken.None);
            }
            catch (BuildFailedException ex)
            {
                return ex.Result;
            }
            catch (BuildNotRunException ex)
            {
                Assert.Fail("quickBuild did not run: " + ex.Message);
                throw;
            }
        }
        finally
        {
            workspaceManager.Dispose();
        }
    }

    private static bool IsInTestProject(DiagnosticInfo diagnostic) =>
    diagnostic.FilePath.ToString().Contains("ContosoOrders.Tests", StringComparison.OrdinalIgnoreCase) ||
    (diagnostic.Project?.Contains("ContosoOrders.Tests", StringComparison.OrdinalIgnoreCase) ?? false);

    private static string DescribeErrors(BuildResult build) =>
    build.Errors.Count == 0
        ? "none"
        : string.Join("; ", build.Errors.Take(20).Select(e => $"{e.Id} {Path.GetFileName(e.FilePath.ToString())}: {e.Message}"));

    [Test]
    public async Task QuickBuild_DefaultFixture_ReportsCs0246ForXunit()
    {
        // Documents the cause: without restore, the in-memory solution quickBuild cannot resolve Xunit in ContosoOrders.Tests.
        var build = await RunSolutionQuickBuildAsync(_defaultFixture.SolutionPath);

        var testProjectCs0246 = build.Errors.Where(e => e.Id == "CS0246" && IsInTestProject(e)).ToList();
        Assert.That(testProjectCs0246, Is.Not.Empty,
            $"Expected CS0246 in ContosoOrders.Tests without restore. Errors reported: {DescribeErrors(build)}");
    }

    [Test]
    public async Task QuickBuild_RestoredFixture_HasNoCs0246InTheTestProject()
    {
        var build = await RunSolutionQuickBuildAsync(_restoredFixture.SolutionPath);

        var unresolved = build.Errors.Where(e => (e.Id == "CS0246" || e.Id == "CS0234") && IsInTestProject(e)).ToList();
        Assert.That(unresolved, Is.Empty,
            $"Restored fixture still reports unresolved types in ContosoOrders.Tests. Errors reported: {DescribeErrors(build)}");
    }
}
