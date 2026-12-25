// Coverage for documentation-comment IDs as the symbolName of SymbolNavigationEngine.LocateSymbolAsync (engine layer)
// and SymbolNavigationService.LocateSymbol (impl layer). An ID names one declaration exactly; a miss offers the real IDs.

using System.IO;

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Tests;

using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Category("WorkspaceTools")]
public class LocateSymbolDocCommentIdTests
{
    private const string AppSource =
        "namespace Acme { public class Box<T> { } public class Runner { public void Run() { } public void Run(int count) { } public int Size { get; } } public class Other { public void Run(int count) { } } }";

    private const string PlainCsproj = "<Project Sdk=\"Microsoft.NET.Sdk\">\n</Project>\n";

    private string _dir = string.Empty;
    private IWorkspaceManager _workspaceManager = null!;
    private SymbolNavigationEngine _engine = null!;
    private SymbolNavigationService _impl = null!;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "LocateSymbolDocCommentIdTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_dir, "AppProj"));
        var csprojPath = Path.Combine(_dir, "AppProj", "AppProj.csproj");
        File.WriteAllText(csprojPath, PlainCsproj);

        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = TestTools.Create<SymbolNavigationEngine>(_workspaceManager);
        _impl = new SymbolNavigationService(
            _engine,
            TestTools.Create<ImpactAnalyzer>(_workspaceManager),
            _workspaceManager,
            NullLogger<SymbolNavigationService>.Instance);

        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "AppProj",
            csprojPath,
            [("App.cs", AppSource, Path.Combine(_dir, "AppProj", "App.cs"))]);

        _workspaceManager.SetTestSolution(solution);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    // ---- Engine layer ----

    [Test]
    public async Task Engine_TypeId_ReturnsThatType()
    {
        var locations = (await _engine.LocateSymbolAsync("T:Acme.Runner")).Matches;

        Assert.That(locations.Count, Is.EqualTo(1));
        Assert.That(locations[0].SymbolName, Is.EqualTo("Runner"));
    }

    [Test]
    public async Task Engine_GenericTypeId_ReturnsThatType()
    {
        var locations = (await _engine.LocateSymbolAsync("T:Acme.Box`1")).Matches;

        Assert.That(locations.Count, Is.EqualTo(1));
        Assert.That(locations[0].SymbolName, Is.EqualTo("Box"));
    }

    [Test]
    public async Task Engine_MethodId_ReturnsOnlyThatOverload()
    {
        const string query = "M:Acme.Runner.Run(System.Int32)";

        var locations = (await _engine.LocateSymbolAsync(query)).Matches;

        Assert.That(locations.Count, Is.EqualTo(1));
        Assert.That(locations[0].DocCommentId, Is.EqualTo(query));
    }

    [Test]
    public async Task Engine_PropertyId_ReturnsThatProperty()
    {
        var locations = (await _engine.LocateSymbolAsync("P:Acme.Runner.Size")).Matches;

        Assert.That(locations.Count, Is.EqualTo(1));
        Assert.That(locations[0].SymbolName, Is.EqualTo("Size"));
    }

    [Test]
    public async Task Engine_IdWithMismatchedKindFilter_ReturnsNothing()
    {
        var locations = (await _engine.LocateSymbolAsync("T:Acme.Runner", symbolKind: "method")).Matches;

        Assert.That(locations, Is.Empty);
    }

    // ---- Impl layer ----

    [Test]
    public async Task Impl_UnknownOverloadId_ZeroHitOffersTheRealIds()
    {
        const string failedId = "M:Acme.Runner.Run(System.String)";

        var result = await _impl.LocateSymbol(reason: "test message", symbolName: failedId);

        Assert.That(ServiceError.IsError(result), Is.False);
        var located = (SymbolSearchResult)result;
        Assert.That(located.Matches, Is.Empty);
        var correctedIds = located.Facts.OfType<RetryTargetHint>()
            .Where(hint => hint.FailedValue == failedId)
            .Select(hint => hint.CorrectedValue)
            .ToList();
        Assert.That(
            correctedIds.Any(id => id == "M:Acme.Runner.Run(System.Int32)" || id == "M:Acme.Runner.Run"),
            Is.True,
            "the miss must offer the real overload id as a retry target");
    }
}
