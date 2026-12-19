using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Tests.Common;

/// <summary>
/// The not-loaded error and <see cref="SolutionNotLoadedMessage.FactsFor"/> give the NotLoaded key, and none while the startup
/// load is still running. The wait-timeout and cancelled keys are set at their throw sites (SubAgentModelRunTests, SolutionLoadStatusTests).
/// </summary>
[TestFixture]
public class SolutionNotLoadedFactTests
{
    private static readonly DateTime Started = new(2026, 10, 4, 14, 2, 0, DateTimeKind.Utc);

    [Test]
    public void Exception_CarriesTheNotLoadedFactByDefault()
    {
        var exception = new SolutionNotLoadedException();

        Assert.That(exception.Facts, Is.EqualTo(new[] { new SolutionNotLoadedHint(SolutionNotLoadedHintKey.NotLoaded) }));
    }

    [Test]
    public void FactsFor_NoState_IsNotLoaded()
    {
        Assert.That(SolutionNotLoadedMessage.FactsFor(null), Is.EqualTo(new[] { new SolutionNotLoadedHint(SolutionNotLoadedHintKey.NotLoaded) }));
    }

    [Test]
    public void FactsFor_FreshStartOrEarlierLoad_IsNotLoaded()
    {
        var expected = new[] { new SolutionNotLoadedHint(SolutionNotLoadedHintKey.NotLoaded) };

        Assert.That(SolutionNotLoadedMessage.FactsFor(new SolutionLoadState(Started, null)), Is.EqualTo(expected));
        Assert.That(SolutionNotLoadedMessage.FactsFor(new SolutionLoadState(Started, Started.AddMinutes(1), LoadInProgress: true)), Is.EqualTo(expected));
    }

    [Test]
    public void FactsFor_StartupLoadStillRunning_HasNoFact()
    {
        var state = new SolutionLoadState(Started, null, LoadInProgress: true);

        Assert.That(SolutionNotLoadedMessage.FactsFor(state), Is.Empty);
    }
}
