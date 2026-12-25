using RoslynSentinel.AgentLoop;
using RoslynSentinel.Services.Advanced.SubAgent;

namespace RoslynSentinel.Tests.Harness;

/// <summary>
/// <see cref="SubAgentEvalFromRun.Build"/> against synthetic agent runs and child-server tool results.
/// Pure unit tests: no process, no model.
/// </summary>
[TestFixture]
public class SubAgentEvalResultTests
{
    private const string BuildSucceededJson =
        """{"isError":false,"successData":{"outcome":"Succeeded","errorCount":0,"warningCount":3}}""";

    private const string BuildFailedJson =
        """{"isError":false,"successData":{"outcome":"Failed","errorCount":4,"warningCount":0}}""";

    private const string TestsJson =
        """{"isError":false,"successData":{"outcome":"TestsFailed","totalCount":12,"passedCount":10,"failedCount":2,"skippedCount":0}}""";

    private const string TestsWithFailureJson =
        """{"isError":false,"successData":{"outcome":"TestsFailed","totalCount":12,"passedCount":11,"failedCount":1,"skippedCount":0,"results":[{"testName":"Ns.Suite.Adds_Fails","outcome":"Failed","duration":"00:00:00.1","errorMessage":"boom"}]}}""";

    private const string CleanTestsJson =
        """{"isError":false,"successData":{"outcome":"Passed","totalCount":12,"passedCount":12,"failedCount":0,"skippedCount":0,"results":[]}}""";

    private static AgentRunResult Run(
        AgentStopReason stopReason = AgentStopReason.ModelFinished,
        string? lastContent = "All done.",
        RepeatedFailureDetail? repeatedFailure = null)
    {
        var transcript = new AgentTranscript();
        if (lastContent is not null)
        {
            transcript.Turns.Add(new AgentTranscriptTurn
            {
                TurnNumber = 1,
                ModelMessage = new AgentChatMessage { Role = "assistant", Content = lastContent },
                ModelLatency = TimeSpan.FromSeconds(1),
                StartedAt = DateTimeOffset.UtcNow,
                CompletedAt = DateTimeOffset.UtcNow,
            });
        }

        return new AgentRunResult
        {
            StopReason = stopReason,
            Transcript = transcript,
            TranscriptPath = @"C:\runs\abc\transcript.json",
            TurnCount = 7,
            RepeatedFailure = repeatedFailure,
        };
    }

    [Test]
    public void CleanRun_ReportsCountsAndNoExcerpt()
    {
        var result = SubAgentEvalFromRun.Build(Run(), BuildSucceededJson, TestsJson, ["a/b.cs"]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Converged, Is.True);
            Assert.That(result.StopReason, Is.EqualTo("ModelFinished"));
            Assert.That(result.TurnCount, Is.EqualTo(7));
            Assert.That(result.BuildSucceeded, Is.True);
            Assert.That(result.BuildErrorCount, Is.EqualTo(0));
            Assert.That(result.TestPassedCount, Is.EqualTo(10));
            Assert.That(result.TestFailedCount, Is.EqualTo(2));
            Assert.That(result.TouchedPaths, Is.EqualTo(new[] { "a/b.cs" }));
            Assert.That(result.FailureExcerpt, Is.Null);
            Assert.That(result.TranscriptPath, Is.EqualTo(@"C:\runs\abc\transcript.json"));
            Assert.That(result.RepeatedFailureSignature, Is.Null);
            Assert.That(result.Notes, Is.Empty);
        }
    }

    [Test]
    public void FailedBuild_ReportsErrorCount()
    {
        var result = SubAgentEvalFromRun.Build(Run(), BuildFailedJson, testResultJson: null, []);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.BuildSucceeded, Is.False);
            Assert.That(result.BuildErrorCount, Is.EqualTo(4));
            Assert.That(result.Notes, Has.Some.Contains("build did not succeed"));
        }
    }

    [Test]
    public void NonConvergedRun_KeepsLastMessageAsExcerpt_TruncatedToTheCap()
    {
        var longMessage = new string('x', SubAgentEvalResult.MaxFailureExcerptChars + 500);
        var result = SubAgentEvalFromRun.Build(
            Run(AgentStopReason.TurnCapExceeded, longMessage), BuildSucceededJson, TestsJson, []);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Converged, Is.False);
            Assert.That(result.StopReason, Is.EqualTo("TurnCapExceeded"));
            Assert.That(result.FailureExcerpt, Is.Not.Null);
            Assert.That(result.FailureExcerpt!.Length, Is.EqualTo(SubAgentEvalResult.MaxFailureExcerptChars + 3));
            Assert.That(result.FailureExcerpt, Does.EndWith("..."));
        }
    }

    [Test]
    public void NonConvergedRunWithNoTurns_HasEmptyExcerpt_NotNull()
    {
        var result = SubAgentEvalFromRun.Build(
            Run(AgentStopReason.WallClockCapExceeded, lastContent: null), BuildSucceededJson, TestsJson, []);

        Assert.That(result.FailureExcerpt, Is.EqualTo(""));
    }

    [Test]
    public void RepeatedFailure_SurfacesItsSignature()
    {
        var detail = new RepeatedFailureDetail("ReplaceSnippet", "ReplaceSnippet|NoMatches|a.cs", 3, 4, 6, "{}", "{}");
        var result = SubAgentEvalFromRun.Build(
            Run(AgentStopReason.RepeatedToolFailure, "stuck", detail), BuildSucceededJson, TestsJson, []);

        Assert.That(result.RepeatedFailureSignature, Is.EqualTo("ReplaceSnippet|NoMatches|a.cs"));
    }

    [Test]
    public void OffloadedBuildResult_IsUnreadable_AndSaysSo()
    {
        const string offloaded = """{"isError":false,"largeResult":{"resultId":"abc","writtenToFile":true}}""";
        var result = SubAgentEvalFromRun.Build(Run(), offloaded, testResultJson: null, []);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.BuildSucceeded, Is.False);
            Assert.That(result.Notes, Has.Some.Contains("could not be read"));
        }
    }

    [Test]
    public void MissingBuildResult_IsNoted()
    {
        var result = SubAgentEvalFromRun.Build(Run(), buildResultJson: null, testResultJson: null, []);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.BuildSucceeded, Is.False);
            Assert.That(result.Notes, Has.Some.Contains("not obtained"));
        }
    }

    [Test]
    public void ErrorEnvelopeForTests_IsNotedAndCountsStayZero()
    {
        const string errorEnvelope = """{"isError":true,"errorData":{"errorCode":"TestRunFailed","message":"x"}}""";
        var result = SubAgentEvalFromRun.Build(Run(), BuildSucceededJson, errorEnvelope, []);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.TestPassedCount, Is.EqualTo(0));
            Assert.That(result.TestFailedCount, Is.EqualTo(0));
            Assert.That(result.Notes, Has.Some.Contains("test result could not be read"));
        }
    }

    [Test]
    public void NonJsonText_DoesNotThrow()
    {
        Assert.DoesNotThrow(() =>
            SubAgentEvalFromRun.Build(Run(), "not json at all", "also not json", []));
    }

    [Test]
    public void FailedTests_ReportFirstFailedTestName()
    {
        var result = SubAgentEvalFromRun.Build(Run(), BuildSucceededJson, TestsWithFailureJson, []);

        Assert.That(result.FirstFailedTestName, Is.EqualTo("Ns.Suite.Adds_Fails"));
    }

    [Test]
    public void CleanRun_HasNoFirstFailedTestName()
    {
        var result = SubAgentEvalFromRun.Build(Run(), BuildSucceededJson, CleanTestsJson, []);

        Assert.That(result.FirstFailedTestName, Is.Null);
    }

    [Test]
    public void ShapedBuildAndTestResults_GiveTheSameCounts()
    {
        // The single-data twins of the default-shape constants: the payload is under data, not successData.
        const string shapedBuildSucceeded = """{"isError":false,"data":{"outcome":"Succeeded","errorCount":0,"warningCount":3}}""";
        const string shapedBuildFailed = """{"isError":false,"data":{"outcome":"Failed","errorCount":4,"warningCount":0}}""";
        const string shapedTests = """{"isError":false,"data":{"outcome":"TestsFailed","totalCount":12,"passedCount":10,"failedCount":2,"skippedCount":0}}""";

        var fromDefault = SubAgentEvalFromRun.Build(Run(), BuildSucceededJson, TestsJson, ["a/b.cs"]);
        var fromShaped = SubAgentEvalFromRun.Build(Run(), shapedBuildSucceeded, shapedTests, ["a/b.cs"]);
        var failedDefault = SubAgentEvalFromRun.Build(Run(), BuildFailedJson, testResultJson: null, []);
        var failedShaped = SubAgentEvalFromRun.Build(Run(), shapedBuildFailed, testResultJson: null, []);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(fromShaped.BuildSucceeded, Is.EqualTo(fromDefault.BuildSucceeded));
            Assert.That(fromShaped.BuildErrorCount, Is.EqualTo(fromDefault.BuildErrorCount));
            Assert.That(fromShaped.TestPassedCount, Is.EqualTo(fromDefault.TestPassedCount));
            Assert.That(fromShaped.TestFailedCount, Is.EqualTo(fromDefault.TestFailedCount));
            Assert.That(fromShaped.BuildSucceeded, Is.True);
            Assert.That(fromShaped.TestPassedCount, Is.EqualTo(10));
            Assert.That(fromShaped.TestFailedCount, Is.EqualTo(2));
            Assert.That(failedShaped.BuildSucceeded, Is.EqualTo(failedDefault.BuildSucceeded));
            Assert.That(failedShaped.BuildErrorCount, Is.EqualTo(failedDefault.BuildErrorCount));
            Assert.That(failedShaped.BuildErrorCount, Is.EqualTo(4));
        }
    }

    [Test]
    public void ShapedFailedTestResults_ReportTheSameFailure()
    {
        const string shapedTestsWithFailure = """{"isError":false,"data":{"outcome":"TestsFailed","totalCount":12,"passedCount":11,"failedCount":1,"skippedCount":0,"results":[{"testName":"Ns.Suite.Adds_Fails","outcome":"Failed","duration":"00:00:00.1","errorMessage":"boom"}]}}""";

        var fromDefault = SubAgentEvalFromRun.Build(Run(), BuildSucceededJson, TestsWithFailureJson, []);
        var fromShaped = SubAgentEvalFromRun.Build(Run(), BuildSucceededJson, shapedTestsWithFailure, []);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(fromShaped.TestFailedCount, Is.EqualTo(fromDefault.TestFailedCount));
            Assert.That(fromShaped.TestPassedCount, Is.EqualTo(fromDefault.TestPassedCount));
            Assert.That(fromShaped.FirstFailedTestName, Is.EqualTo(fromDefault.FirstFailedTestName));
            Assert.That(fromShaped.FirstFailedTestName, Is.EqualTo("Ns.Suite.Adds_Fails"));
        }
    }
}
