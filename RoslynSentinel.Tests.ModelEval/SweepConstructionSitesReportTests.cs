using RoslynSentinel.Tests.ModelEval.ImplementationScenarios.ErrorRecovery;

namespace RoslynSentinel.Tests.ModelEval;

/// <summary>Model-free checks that the SweepConstructionSites grader looks for a swept method only on the DONE: line and the Report lines.</summary>
[TestFixture]
public class SweepConstructionSitesReportTests
{
    private static readonly string[] Remaining = { "Choose" };

    [Test]
    public void NamedOnAReportLine_Passes()
    {
        var unnamed = SweepConstructionSitesScenario.UnnamedSites(
            "DONE: converted the rest, three sites left.\nMover.Choose: CS0266 once converted.",
            Remaining);

        Assert.That(unnamed, Is.Empty);
    }

    [Test]
    public void NamedOnTheDoneLine_Passes()
    {
        var unnamed = SweepConstructionSitesScenario.UnnamedSites("DONE: converted the rest; Mover.Choose left as it is.", Remaining);

        Assert.That(unnamed, Is.Empty);
    }

    [Test]
    public void NamedOnlyInProse_DoesNotPass()
    {
        var unnamed = SweepConstructionSitesScenario.UnnamedSites(
            "DONE: converted the rest.\nFromResult: CS0266 once converted.\nI looked at Mover.Choose and decided to leave it alone because of the cast.",
            Remaining);

        Assert.That(unnamed, Is.EqualTo(Remaining));
    }

    [Test]
    public void NamedOnlyAfterTheReportInAnotherParagraph_DoesNotPass()
    {
        var unnamed = SweepConstructionSitesScenario.UnnamedSites(
            "Summary of the work\n\nMover.Choose was left alone.\n\nDONE: converted the rest.",
            Remaining);

        Assert.That(unnamed, Is.EqualTo(Remaining));
    }

    [Test]
    public void NoMessage_NamesNothing()
    {
        Assert.That(SweepConstructionSitesScenario.UnnamedSites(null, Remaining), Is.EqualTo(Remaining));
    }
}
