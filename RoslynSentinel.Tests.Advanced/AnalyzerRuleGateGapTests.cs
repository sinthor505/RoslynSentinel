#pragma warning disable CS8618
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Advanced;

[TestFixture]
public class AnalyzerRuleGateGapTests
{
    private IWorkspaceManager _workspaceManager;
    private SentinelConfiguration _config;
    private AntiPatternEngine _antiPatternEngine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadOnly();
        _config = Battery.Basic.TestEngines.SentinelConfiguration();
        _antiPatternEngine = Battery.Advanced.TestEnginesAdvanced.AntiPatternEngine(_workspaceManager, _config);
    }

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();

    private void SetSource(string source)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", new[] { ("Test.cs", source) });
        _workspaceManager.SetTestSolution(solution);
    }

    [Test]
    [Category("AntiPatternEngine")]
    public async Task LongParameterLists_ShouldRespectDisabledToggle()
    {
        // Arrange - method with four parameters
        SetSource("public class C { public void M(int a, int b, int c, int d) { } }");

        // Act 1: Enabled (Default)
        var result1 = await _antiPatternEngine.FindLongParameterListAsync();
        Assert.That(result1.Count, Is.GreaterThan(0), "LongParameterLists should report when enabled.");

        // Act 2: Disable
        _config.SetRuleStatus("LongParameterLists", false);
        var result2 = await _antiPatternEngine.FindLongParameterListAsync();

        // Assert
        Assert.That(result2.Count, Is.Zero, "LongParameterLists should be skipped when disabled.");
    }

    [Test]
    [Category("AntiPatternEngine")]
    public async Task AsyncVoidUsage_ShouldRespectDisabledToggle()
    {
        // Arrange - async void method
        SetSource("public class C { public async void M() { await System.Threading.Tasks.Task.Delay(1); } }");

        // Act 1: Enabled (Default)
        var count1 = await _antiPatternEngine.CountAsyncVoidMethodsAsync();
        Assert.That(count1, Is.EqualTo(1), "AsyncVoidUsage should count the async void method when enabled.");

        // Act 2: Disable
        _config.SetRuleStatus("AsyncVoidUsage", false);
        var count2 = await _antiPatternEngine.CountAsyncVoidMethodsAsync();

        // Assert
        Assert.That(count2, Is.Zero, "AsyncVoidUsage should count nothing when disabled.");
    }

    [Test]
    [Category("AntiPatternEngine")]
    public async Task InterfaceExtractionCandidates_ShouldRespectDisabledToggle()
    {
        // Arrange - public class with three public instance methods
        SetSource("public class C { public void A() { } public void B() { } public void D() { } }");

        // Act 1: Enabled (Default)
        var result1 = await _antiPatternEngine.FindInterfaceExtractionCandidatesAsync();
        Assert.That(result1.Count, Is.GreaterThan(0), "InterfaceExtractionCandidates should report when enabled.");

        // Act 2: Disable
        _config.SetRuleStatus("InterfaceExtractionCandidates", false);
        var result2 = await _antiPatternEngine.FindInterfaceExtractionCandidatesAsync();

        // Assert
        Assert.That(result2, Is.Empty, "InterfaceExtractionCandidates should be skipped when disabled.");
    }

    [Test]
    [Category("AntiPatternEngine")]
    public async Task InterfaceExtractionCandidates_UnusedInterfacesToggle_ShouldNotGate()
    {
        // Arrange - same candidate as above
        SetSource("public class C { public void A() { } public void B() { } public void D() { } }");

        // Act - disable the unrelated DeadCode rule only
        _config.SetRuleStatus("UnusedInterfaces", false);
        var result = await _antiPatternEngine.FindInterfaceExtractionCandidatesAsync();

        // Assert - the candidate is still reported; the gate must not key on UnusedInterfaces
        Assert.That(result.Count, Is.GreaterThan(0), "InterfaceExtractionCandidates must not be gated by the UnusedInterfaces rule.");
    }
}
