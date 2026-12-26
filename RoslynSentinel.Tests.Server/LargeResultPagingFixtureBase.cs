using System.Reflection;
using System.Text.Json;

using ModelContextProtocol;

using RoslynSentinel.Common.Paging;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Server.Advanced.ServerControl;
using RoslynSentinel.Tools.Basic;

using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// Shared setup of the GetLargeResult paging fixtures: a fake workspace rooted in a fresh temp directory, the
/// GetLargeResult tool under test (plus the WorkspaceTools that produce results), and the wire serialization the page budget is measured with.
/// </summary>
public abstract class LargeResultPagingFixtureBase
{
    protected static readonly JsonSerializerOptions Wire = SentinelToolFactory.NullOmittingSdkOptions;
    protected static readonly MethodInfo AnyMethod = typeof(LargeResultPagingFixtureBase).GetMethod(nameof(AnyMethodTarget), BindingFlags.NonPublic | BindingFlags.Static)!;

    // The configured default page budget minus the page safety margin: a whole page response must never exceed it.
    // A property, so a fixture that reconfigures the budget does not leave a value read at type initialization behind.
    protected static int PageBudget => LargeResultHelper.DefaultBudgetChars - LargeResultHelper.PageSafetyMarginChars;

    protected IWorkspaceManager _workspaceManager = null!;
    protected WorkspaceTools _tools = null!;
    protected LargeResultTools _largeResults = null!;
    protected string _tempDir = string.Empty;

    /// <summary>Prefix of the temp directory name; its length feeds into the absolute paths a page envelope carries.</summary>
    protected abstract string TempDirPrefix
    {
        get;
    }

    [SetUp]
    public void SetUp()
    {
        var fake = FakeWorkspaceManager.ReadWrite();
        // The fixtures write their source files to the real disk.
        fake.Files.ReadThroughToDisk = true;
        _workspaceManager = fake;
        _tempDir = Path.Combine(Path.GetTempPath(), TempDirPrefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _workspaceManager.SolutionPath = Path.Combine(_tempDir, "Test.sln");
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", []));
        _tools = Support.Basic.TestTools.WorkspaceTools(_workspaceManager);
        _largeResults = TestLargeResultTools.Create(_workspaceManager);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager.Dispose();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private static void AnyMethodTarget()
    {
    }

    protected static int WireLength(object result) =>
        JsonSerializer.Serialize(result, Wire.GetTypeInfo(typeof(object))).Length;
}
