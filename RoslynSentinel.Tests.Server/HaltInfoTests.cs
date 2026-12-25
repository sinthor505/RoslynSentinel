using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Server.Advanced.Response;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[Category("HaltInfo")]
public class HaltInfoTests
{
    private UnrecoverableCircuitBreaker _unrecoverable = null!;
    private OrientationCircuitBreaker _orientation = null!;
    private MutationCircuitBreaker _mutation = null!;

    [SetUp]
    public void Setup()
    {
        _unrecoverable = new UnrecoverableCircuitBreaker(NullLogger.Instance);
        _orientation = new OrientationCircuitBreaker(NullLogger.Instance, tripThreshold: 2);
        _mutation = new MutationCircuitBreaker(NullLogger.Instance);
    }

    private void TripUnrecoverable() => _unrecoverable.Trip("T", "id", "diag");

    private void TripOrientation()
    {
        _orientation.RecordSearchOutcome(0);
        _orientation.RecordSearchOutcome(0);
    }

    private void TripMutation()
    {
        for (var i = 0; i < 8; i++)
        {
            _mutation.RecordBatchOutcome(0, 1, 0, 0);
        }
    }

    private HaltInfo? Resolve() => HaltInfo.From(_unrecoverable, _orientation, _mutation);

    [Test]
    public void From_NothingTripped_ReturnsNull()
    {
        Assert.That(Resolve(), Is.Null);
    }

    [Test]
    public void From_UnrecoverableAlone_YieldsUnrecoverable()
    {
        TripUnrecoverable();
        var info = Resolve();
        Assert.That(info, Is.Not.Null);
        Assert.That(info!.Kind, Is.EqualTo("unrecoverable"));
        Assert.That(info.Reason, Is.EqualTo(_unrecoverable.StateMessage()));
        Assert.That(info.Recovery, Is.Not.Empty);
        Assert.That(info.Facts, Is.Empty, "no call clears this halt");
    }

    [Test]
    public void From_OrientationAlone_YieldsOrientation()
    {
        TripOrientation();
        var info = Resolve();
        Assert.That(info, Is.Not.Null);
        Assert.That(info!.Kind, Is.EqualTo("orientation"));
        Assert.That(info.Facts, Is.EqualTo(new[] { new HaltHint(HaltHintKey.ListWorkspace) }));
    }

    [Test]
    public void From_MutationAlone_YieldsMutation()
    {
        TripMutation();
        var info = Resolve();
        Assert.That(info, Is.Not.Null);
        Assert.That(info!.Kind, Is.EqualTo("mutation"));
        Assert.That(info.Facts, Is.EqualTo(new[] { new HaltHint(HaltHintKey.ResetMutationBreaker) }));
    }

    [Test]
    public void From_AllTripped_PrecedenceChainUnrecoverableOrientationMutation()
    {
        TripUnrecoverable();
        TripOrientation();
        TripMutation();
        Assert.That(Resolve()!.Kind, Is.EqualTo("unrecoverable"));

        // Unrecoverable has no reset; simulate it being absent by using fresh instances for the rest of the chain.
        _unrecoverable = new UnrecoverableCircuitBreaker(NullLogger.Instance);
        Assert.That(Resolve()!.Kind, Is.EqualTo("orientation"));

        _orientation.Reset();
        Assert.That(Resolve()!.Kind, Is.EqualTo("mutation"));

        _mutation.Reset();
        Assert.That(Resolve(), Is.Null);
    }

    [Test]
    public void From_Mutation_CarriesTheResetFact_AndARecoveryText()
    {
        TripMutation();
        var info = Resolve();
        Assert.That(info!.Facts, Is.EqualTo(new[] { new HaltHint(HaltHintKey.ResetMutationBreaker) }));
        Assert.That(info.Recovery, Is.Not.Empty.And.Not.Contains("ResetMutationBreaker"));
    }

    [Test]
    public void ThrowIfOpen_Tripped_ExceptionCarriesTheResetFact_AndNamesNoTool()
    {
        TripMutation();
        var refused = Assert.Throws<MutationBreakerOpenException>(() => _mutation.ThrowIfOpen());
        Assert.That(refused!.Facts, Is.EqualTo(new[] { new HaltHint(HaltHintKey.ResetMutationBreaker) }));
        Assert.That(refused.Message, Is.Not.Contains("ResetMutationBreaker"));
    }

    [Test]
    public void From_Orientation_RecoveryEqualsBreakerStateMessage()
    {
        TripOrientation();
        var info = Resolve();
        Assert.That(info!.Recovery, Is.EqualTo(_orientation.StateMessage()));
        Assert.That(info.Recovery, Is.Not.Empty);
    }

}
