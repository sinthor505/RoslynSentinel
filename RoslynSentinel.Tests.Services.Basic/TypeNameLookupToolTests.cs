using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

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
        var result = await TestCall.Run(() => _service.QuerySymbolRelationships(reason: "test message", "Probe", FindUsagesSearchKind.implementorsOf));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(((SymbolRelationshipsResult)result.SuccessData!).BroadenedKinds?.Keys, Does.Contain("attributeUsages"));
    }

    [Test]
    public async Task QueryRelationships_MissingTypeUnderEveryKind_IsNotFound()
    {
        var result = await TestCall.Run(() => _service.QuerySymbolRelationships(reason: "test message", "Zzzqqq", FindUsagesSearchKind.implementorsOf));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task QueryRelationships_FoundTypeWithNoImplementors_ReturnsEmptyWithoutBroadening()
    {
        var result = await TestCall.Run(() => _service.QuerySymbolRelationships(reason: "test message", "IEmpty", FindUsagesSearchKind.implementorsOf));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var payload = (SymbolRelationshipsResult)result.SuccessData!;
        Assert.That(payload.Relationships, Is.Empty);
        Assert.That(payload.BroadenedKinds, Is.Null);
    }

    private void LoadTwoNamespaces() => _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj",
    [
        ("A.cs", "namespace A { public interface IFoo { } public class FromA : IFoo { } }"),
        ("B.cs", "namespace B { public interface IFoo { } public class FromB : IFoo { } }"),
    ]));

    [Test]
    public async Task ContainerName_SelectsNamespace()
    {
        LoadTwoNamespaces();

        var ambiguous = await TestCall.Run(() => _service.QuerySymbolRelationships(reason: "test message", "IFoo", FindUsagesSearchKind.implementorsOf));
        var result = await TestCall.Run(() => _service.QuerySymbolRelationships(reason: "test message", "IFoo", FindUsagesSearchKind.implementorsOf, containerName: "B"));

        Assert.That(ambiguous.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        var rows = ambiguous.ErrorData!.StructuredDetail!.OfType<AmbiguousCandidate>().ToList();
        Assert.That(rows.Select(r => r.Selections![0].ContainerName), Is.EquivalentTo(new[] { "A", "B" }));
        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var implementations = ((SymbolRelationshipsResult)result.SuccessData!).Relationships!.Cast<ImplementationInfo>().ToList();
        Assert.That(implementations, Has.Count.EqualTo(1));
        Assert.That(implementations[0].TypeName, Does.EndWith("FromB"));
    }

    [Test]
    public async Task ContainerName_WrongKind_IsInvalidArgument()
    {
        var result = await TestCall.Run(() => _service.QuerySymbolRelationships(reason: "test message", "Probe", FindUsagesSearchKind.attributeUsages, containerName: "A"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public async Task ContainerName_Miss_IsNotFoundWithoutBroadening()
    {
        var result = await TestCall.Run(() => _service.QuerySymbolRelationships(reason: "test message", "Probe", FindUsagesSearchKind.implementorsOf, containerName: "Nope"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task GetTypeInfo_ContainerName_SelectsNamespace()
    {
        LoadTwoNamespaces();
        var navigation = Support.Basic.TestTools.Create<SymbolNavigationService>(_workspaceManager);

        var result = await TestCall.Run(() => navigation.GetTypeInfo(reason: "test message", "IFoo", containerName: "B"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var payload = (TypeInfoResult)result.SuccessData!;
        Assert.That(payload.Hierarchy.ImplementingTypes, Has.Count.EqualTo(1));
        Assert.That(payload.Hierarchy.ImplementingTypes[0].TypeName, Does.EndWith("FromB"));
    }
}
