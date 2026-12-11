using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Services.Basic;

// plan_resolver_reads_and_ratchet Step 16: what QuerySymbolRelationships does with a type name that does not resolve.
[TestFixture]
public sealed class TypeNameLookupToolTests
{
    private const string Source = "public class ProbeAttribute : System.Attribute { }\n[Probe]\npublic class Target { }\npublic interface IEmpty { }\n";

    private FakeWorkspaceManager _workspaceManager = null!;
    private SymbolRelationshipService _service = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Probe.cs", Source)]));
        _service = Support.Basic.TestTools.Create<SymbolRelationshipService>(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    [Test]
    public async Task QueryRelationships_MissingType_StillBroadens()
    {
        var result = await _service.QuerySymbolRelationships(reason: "test message", "Probe", FindUsagesSearchKind.implementorsOf);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(((SymbolRelationshipsResult)result.SuccessData!).BroadenedKinds?.Keys, Does.Contain("attributeUsages"));
    }

    [Test]
    public async Task QueryRelationships_MissingTypeUnderEveryKind_IsNotFound()
    {
        var result = await _service.QuerySymbolRelationships(reason: "test message", "Zzzqqq", FindUsagesSearchKind.implementorsOf);

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(ToolErrorCode.NotFound));
    }

    [Test]
    public async Task QueryRelationships_FoundTypeWithNoImplementors_ReturnsEmptyWithoutBroadening()
    {
        var result = await _service.QuerySymbolRelationships(reason: "test message", "IEmpty", FindUsagesSearchKind.implementorsOf);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var payload = (SymbolRelationshipsResult)result.SuccessData!;
        Assert.That(payload.Relationships, Is.Empty);
        Assert.That(payload.BroadenedKinds, Is.Null);
    }
}
