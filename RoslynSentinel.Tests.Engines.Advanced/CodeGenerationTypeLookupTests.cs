using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Advanced;

// plan_resolver_reads_and_ratchet Step 16: the clone hierarchy scan and the decorator resolve their type through TypeNameLookup.
[TestFixture]
public sealed class CodeGenerationTypeLookupTests
{
    private const string Source = "namespace App { public interface IThing { void Run(); } public class Thing : IThing { public void Run() { } } }";

    private FakeWorkspaceManager _workspaceManager = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Thing.cs", Source)]));
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private CloneDetectionEngine Clones() => Support.Advanced.TestToolsAdvanced.Create<CloneDetectionEngine>(_workspaceManager);

    private CodeGenerationEngine Generation() => Support.Advanced.TestToolsAdvanced.Create<CodeGenerationEngine>(_workspaceManager);

    [Test]
    public async Task CloneScan_FoundTypeWithoutDuplicates_ReturnsNoGroups()
    {
        var result = await Clones().FindDuplicateBlocksInHierarchyAsync("IThing");

        Assert.That(result.Groups, Is.Empty);
    }

    [Test]
    public async Task CloneScan_MissingType_IsNotFound()
    {
        var engine = Clones();

        var ex = await Assert.ThrowsAsync<ToolNotFoundException>(() => engine.FindDuplicateBlocksInHierarchyAsync("Missing"));

        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Type));
    }

    [Test]
    public async Task Decorator_DottedInterfaceName_NamesTheClassFromTheSymbol()
    {
        var result = await Generation().GenerateDecoratorClassAsync("App.IThing");

        Assert.That(result.ClassName, Is.EqualTo("LoggingThingDecorator"));
    }

    [Test]
    public async Task Decorator_MissingInterface_IsNotFound()
    {
        var engine = Generation();

        var ex = await Assert.ThrowsAsync<ToolNotFoundException>(() => engine.GenerateDecoratorClassAsync("IMissing"));

        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Type));
    }
}
