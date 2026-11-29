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
    private SolutionStructureEngine _structureEngine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadOnly();
        _config = Battery.Basic.TestEngines.SentinelConfiguration();
        _antiPatternEngine = Battery.Advanced.TestEnginesAdvanced.AntiPatternEngine(_workspaceManager, _config);
        _structureEngine = Battery.Basic.TestEngines.SolutionStructureEngine(_workspaceManager, _config);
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

    [Test]
    [Category("SolutionStructureEngine")]
    public async Task VerbositySmells_ShouldRespectDisabledToggle()
    {
        // Arrange - empty array creation and null-check assignment
        SetSource("public class C { int[] a = new int[] { }; string s; void M() { if (s == null) s = \"x\"; } }");

        // Act 1: Enabled (Default)
        var results1 = await _structureEngine.FindStructuralSmellsAsync();
        Assert.That(results1.Any(r => r.Contains("Empty array creation")), Is.True, "VerbositySmells should report empty array creation when enabled.");
        Assert.That(results1.Any(r => r.Contains("Null-check assignment")), Is.True, "VerbositySmells should report null-check assignment when enabled.");

        // Act 2: Disable
        _config.SetRuleStatus("VerbositySmells", false);
        var results2 = await _structureEngine.FindStructuralSmellsAsync();

        // Assert
        Assert.That(results2.Any(r => r.Contains("Empty array creation")), Is.False, "VerbositySmells should skip empty array creation when disabled.");
        Assert.That(results2.Any(r => r.Contains("Null-check assignment")), Is.False, "VerbositySmells should skip null-check assignment when disabled.");
    }

    [Test]
    [Category("SolutionStructureEngine")]
    public async Task VerbositySmells_Disabled_DoesNotGateRedundantTypeSpecification()
    {
        // Arrange - redundant type specification on a local declaration
        SetSource("public class C { void M() { System.Text.StringBuilder sb = new System.Text.StringBuilder(); } }");

        // Act - disable the VerbositySmells rule only
        _config.SetRuleStatus("VerbositySmells", false);
        var results = await _structureEngine.FindStructuralSmellsAsync();

        // Assert - RedundantTypeSpecification is gated by its own rule, not VerbositySmells
        Assert.That(results.Any(r => r.Contains("Redundant type specification")), Is.True, "RedundantTypeSpecification must not be gated by the VerbositySmells rule.");
    }
}
