using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Tests.Fakes;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
public class MassiveIntelligenceTests
{
    private IWorkspaceManager _workspaceManager;
    private DeadCodeEngine _deadCodeEngine;
    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _deadCodeEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.DeadCodeEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();
    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", new[] { (fileName, source) });
        _workspaceManager.SetTestSolution(solution);
    }

    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task DeadCode_ShouldFindUnusedPrivateFields()
    {
        SetSource("public class C { private int _unused; }", "C.cs");
        var dead = await _deadCodeEngine.DetectUnusedPrivateFieldsAsync("C.cs");
        Assert.That(dead.Count, Is.EqualTo(1));
        Assert.That(dead[0].SymbolName, Is.EqualTo("_unused"));
    }

    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task DeadCode_ShouldIgnoreUsedPrivateFields()
    {
        SetSource("public class C { private int _used; public int Get() => _used; }", "C.cs");
        var dead = await _deadCodeEngine.DetectUnusedPrivateFieldsAsync("C.cs");
        Assert.That(dead.Count, Is.Zero);
    }
}
