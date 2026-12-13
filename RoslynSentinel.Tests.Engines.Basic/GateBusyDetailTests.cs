using RoslynSentinel.Engines.BuildTest;

namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public class GateBusyDetailTests
{
    [Test]
    public void From_CopiesTheThreeSlots()
    {
        var startedUtc = new DateTime(2026, 12, 9, 10, 30, 0, DateTimeKind.Utc);
        var busy = new BuildGateBusyException("RunTest", startedUtc, "Build (fullBuild)");

        GateBusyDetail detail = GateBusyDetail.From(busy);

        Assert.That(detail.InFlightOperation, Is.EqualTo("RunTest"));
        Assert.That(detail.InFlightStartedUtc, Is.EqualTo(startedUtc));
        Assert.That(detail.RequestedOperation, Is.EqualTo("Build (fullBuild)"));
    }

    [Test]
    public void From_NullInFlight_KeepsTheNulls()
    {
        var busy = new BuildGateBusyException(null, null, "Build (fullBuild)");

        GateBusyDetail detail = GateBusyDetail.From(busy);

        Assert.That(detail.InFlightOperation, Is.Null);
        Assert.That(detail.InFlightStartedUtc, Is.Null);
        Assert.That(detail.RequestedOperation, Is.EqualTo("Build (fullBuild)"));
    }
}
