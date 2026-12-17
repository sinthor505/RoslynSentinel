using RoslynSentinel.Engines.BuildTest;

namespace RoslynSentinel.Tests.Tools.Basic.BuildRunTest;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public class GateBusyDetailTests
{
    [Test]
    public void From_CopiesTheThreeSlots()
    {
        var startedUtc = new DateTime(2026, 12, 9, 10, 30, 0, DateTimeKind.Utc);
        var busy = new BuildGateBusyException(BuildGateOperation.RunTest, startedUtc, BuildGateOperation.FullBuild);

        GateBusyDetail detail = GateBusyDetail.From(busy);

        Assert.That(detail.InFlightOperation, Is.EqualTo(BuildGateOperation.RunTest));
        Assert.That(detail.InFlightStartedUtc, Is.EqualTo(startedUtc));
        Assert.That(detail.RequestedOperation, Is.EqualTo(BuildGateOperation.FullBuild));
    }

    [Test]
    public void Serialize_WritesTheOperationNames()
    {
        var detail = new GateBusyDetail(BuildGateOperation.RunTest, null, BuildGateOperation.FullBuildThrowaway);

        var json = System.Text.Json.JsonSerializer.SerializeToElement(detail);

        Assert.That(json.GetProperty(nameof(GateBusyDetail.InFlightOperation)).GetString(), Is.EqualTo(nameof(BuildGateOperation.RunTest)));
        Assert.That(json.GetProperty(nameof(GateBusyDetail.RequestedOperation)).GetString(), Is.EqualTo(nameof(BuildGateOperation.FullBuildThrowaway)));
    }

    [Test]
    public void From_NullInFlight_KeepsTheNulls()
    {
        var busy = new BuildGateBusyException(null, null, BuildGateOperation.FullBuild);

        GateBusyDetail detail = GateBusyDetail.From(busy);

        Assert.That(detail.InFlightOperation, Is.Null);
        Assert.That(detail.InFlightStartedUtc, Is.Null);
        Assert.That(detail.RequestedOperation, Is.EqualTo(BuildGateOperation.FullBuild));
    }
}
