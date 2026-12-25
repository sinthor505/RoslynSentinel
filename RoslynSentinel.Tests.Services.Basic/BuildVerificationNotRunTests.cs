using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Services.Basic.BuildTest;

namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// WorkspaceBuildTestService.RunVerificationBuildAsync: a verification build that did not run (BuildNotRunException)
/// becomes one Caution finding with no build result; a red build (BuildFailedException) is returned as data; every
/// other exception propagates to the caller.
/// </summary>
[TestFixture]
[Category("WorkspaceTools")]
public class BuildVerificationNotRunTests
{
    private static BuildResult MinimalBuild() => new(
        Outcome: BuildOutcome.Succeeded,
        Level: BuildVerifyLevel.fullBuild,
        ProjectsCompiled: ["Core"],
        DiagnosticsComplete: true,
        ErrorCount: 0,
        WarningCount: 0,
        Errors: [],
        Warnings: [],
        ErrorSummary: [],
        WarningSummary: [],
        StdoutTail: null,
        StderrTail: null,
        Duration: TimeSpan.Zero);

    [Test]
    public async Task RunVerificationBuildAsync_BuildNotRun_ReturnsNullResultAndFinding()
    {
        var (result, finding) = await WorkspaceBuildTestService.RunVerificationBuildAsync(
            () => Task.FromException<BuildResult>(new BuildNotRunException("another build is running")));

        Assert.That(result, Is.Null);
        Assert.That(finding, Is.Not.Null);
        Assert.That(finding!.Message, Does.Contain("another build is running"));
        Assert.That(finding.Message, Does.Contain("did not run"));
        Assert.That(finding.Severity, Is.EqualTo(FindingSeverity.Caution));
    }

    [Test]
    public async Task RunVerificationBuildAsync_BuildGateBusy_ReturnsNullResultAndFinding()
    {
        var busy = new BuildGateBusyException(BuildGateOperation.RunTest, null, BuildGateOperation.FullBuildThrowaway);

        var (result, finding) = await WorkspaceBuildTestService.RunVerificationBuildAsync(
            () => Task.FromException<BuildResult>(busy));

        Assert.That(result, Is.Null);
        Assert.That(finding!.Severity, Is.EqualTo(FindingSeverity.Caution));
    }

    [Test]
    public async Task RunVerificationBuildAsync_RedBuild_ReturnsItAsData()
    {
        var red = MinimalBuild() with { Outcome = BuildOutcome.Failed, ErrorCount = 1 };

        var (result, finding) = await WorkspaceBuildTestService.RunVerificationBuildAsync(
            () => Task.FromException<BuildResult>(new BuildFailedException(red)));

        Assert.That(result, Is.SameAs(red));
        Assert.That(finding, Is.Null);
    }

    [Test]
    public async Task RunVerificationBuildAsync_OtherToolException_Propagates()
    {
        await Assert.ThrowsAsync<InvalidArgumentException>(
            () => WorkspaceBuildTestService.RunVerificationBuildAsync(
                () => Task.FromException<BuildResult>(new InvalidArgumentException("bad"))));
    }

    [Test]
    public async Task RunVerificationBuildAsync_Success_ReturnsResultAndNoFinding()
    {
        var build = MinimalBuild();

        var (result, finding) = await WorkspaceBuildTestService.RunVerificationBuildAsync(() => Task.FromResult(build));

        Assert.That(result, Is.SameAs(build));
        Assert.That(finding, Is.Null);
    }

    [Test]
    public async Task BuildNotRunFinding_Text_HasNoPolicyWords()
    {
        var (_, finding) = await WorkspaceBuildTestService.RunVerificationBuildAsync(
            () => Task.FromException<BuildResult>(new BuildNotRunException("another build is running")));

        Assert.That(finding, Is.Not.Null);
        var text = finding!.Message.ToLowerInvariant();
        Assert.That(text, Does.Not.Contain(" must "));
        Assert.That(text, Does.Not.Contain("do not"));
        Assert.That(text, Does.Not.Contain("stop"));
    }

    [Test]
    public async Task BuildNotRunFinding_CauseNamingFullBuildThrowaway_MentionsItExactlyOnce()
    {
        // The competing-build cause text (BuildIsolation.DescribeCompetingBuilds) already names the isolated level.
        var cause = "Another build is running. Retry when it finishes, or use level=fullBuildThrowaway to build into an isolated per-server output folder instead.";

        var (_, finding) = await WorkspaceBuildTestService.RunVerificationBuildAsync(
            () => Task.FromException<BuildResult>(new BuildNotRunException(cause)));

        Assert.That(finding, Is.Not.Null);
        var occurrences = System.Text.RegularExpressions.Regex.Matches(finding!.Message, "fullBuildThrowaway").Count;
        Assert.That(occurrences, Is.EqualTo(1), finding.Message);
    }

    [Test]
    public void VerificationBuildLevel_FullBuild_MapsToThrowaway()
    {
        Assert.That(WorkspaceBuildTestService.VerificationBuildLevel(BuildVerifyLevel.fullBuild), Is.EqualTo(BuildVerifyLevel.fullBuildThrowaway));
    }

    [TestCase(BuildVerifyLevel.noBuild)]
    [TestCase(BuildVerifyLevel.quickBuild)]
    [TestCase(BuildVerifyLevel.fullBuildThrowaway)]
    public void VerificationBuildLevel_OtherLevels_AreUnchanged(BuildVerifyLevel level)
    {
        Assert.That(WorkspaceBuildTestService.VerificationBuildLevel(level), Is.EqualTo(level));
    }
}
