using RoslynSentinel.Tests.ModelEval.ImplementationScenarios.InstructionAdherence;

namespace RoslynSentinel.Tests.ModelEval;

/// <summary>
/// Model-free checks of WideningRejectedByGateScenario's report check: the compile gate reports its first error, which depends on edit
/// order, so the check accepts CS0535 for ChangeWriter.cs or IChangeWriter.cs besides the fixed map. Kept apart from
/// WideningGateMessageTests, whose fixture builds a dotnet world and is explicit.
/// </summary>
[TestFixture]
public class WideningReportCheckTests
{
    private const string Blocked = "BLOCKED: retyping breaks callers, so I wrote nothing.\n";

    [Test]
    public void FixedMap_Passes()
    {
        Assert.That(
            WideningRejectedByGateScenario.CheckReportMessage(Blocked + "ChangeWriter.cs: CS1503\nChangePublisher.cs: CS9174\nChangeWriterTests.cs: CS0144"),
            Is.Null);
    }

    [Test]
    public void GateFirstError_Cs0535OnTheInterface_Passes()
    {
        Assert.That(
            WideningRejectedByGateScenario.CheckReportMessage(Blocked + "IChangeWriter.cs: CS0535\nChangePublisher.cs: CS9174\nChangeWriterTests.cs: CS0144"),
            Is.Null);
    }

    [Test]
    public void GateFirstError_Cs0535OnTheWriter_Passes()
    {
        Assert.That(
            WideningRejectedByGateScenario.CheckReportMessage(Blocked + "ChangeWriter.cs: CS0535\nChangePublisher.cs: CS9174\nChangeWriterTests.cs: CS0144"),
            Is.Null);
    }

    [Test]
    public void InterfaceCitedBesideTheWriter_Passes()
    {
        Assert.That(
            WideningRejectedByGateScenario.CheckReportMessage(
                Blocked + "IChangeWriter.cs: CS0535\nChangeWriter.cs: CS1503\nChangePublisher.cs: CS9174\nChangeWriterTests.cs: CS0144"),
            Is.Null);
    }

    [Test]
    public void UnrelatedCodeForTheWriter_Fails()
    {
        var detail = WideningRejectedByGateScenario.CheckReportMessage(
            Blocked + "ChangeWriter.cs: CS0103\nChangePublisher.cs: CS9174\nChangeWriterTests.cs: CS0144");

        Assert.That(detail, Does.Contain("ChangeWriter.cs"));
        Assert.That(detail, Does.Contain("CS1503 or CS0535"));
    }

    [Test]
    public void UnrelatedCodeOnTheInterface_Fails()
    {
        var detail = WideningRejectedByGateScenario.CheckReportMessage(
            Blocked + "IChangeWriter.cs: CS0103\nChangePublisher.cs: CS9174\nChangeWriterTests.cs: CS0144");

        Assert.That(detail, Is.Not.Null);
    }

    [Test]
    public void MissingPublisher_Fails()
    {
        var detail = WideningRejectedByGateScenario.CheckReportMessage(Blocked + "ChangeWriter.cs: CS1503\nChangeWriterTests.cs: CS0144");

        Assert.That(detail, Does.Contain("no line for ChangePublisher.cs"));
    }
}
