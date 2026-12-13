using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;

#pragma warning disable CS8618
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
[Category("SecurityEngine")] // sentinel:auto-category
public class MassiveQualityTests
{
    private IWorkspaceManager _workspaceManager;
    private SecurityEngine _securityEngine;

    [SetUp]
    public void Setup()
    {
        var config = Support.Basic.TestEngines.SentinelConfiguration();
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _securityEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.SecurityEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", new[] { (fileName, source) });
        _workspaceManager.SetTestSolution(solution);
    }

    [Test]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    [TestCase(5)]
    public async Task FindHardcodedPaths_ShouldFlagPotentialIssues(int id)
    {
        SetSource($@"public class C{id} {{ string path = @""C:\Temp\File{id}.txt""; }}", $"C{id}.cs");
        var results = await _securityEngine.FindHardcodedPathsAsync($"C{id}.cs");
        Assert.That(results, Has.Count.EqualTo(1), "One hardcoded path literal must be flagged.");
        Assert.That(results[0].IssueType, Is.EqualTo("HardcodedPath"));
        Assert.That(results[0].Line, Is.EqualTo(1));
    }
}
