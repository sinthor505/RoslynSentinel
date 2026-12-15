using RoslynSentinel.Common.AgentLoop;

namespace RoslynSentinel.Tests.Harness;

[TestFixture]
public class ScenarioScorerTests
{
    private const string Tool = "ReplaceSnippet";
    private const string NotFoundResultJson = "{\"toolCall\":{},\"isError\":true,\"errorData\":{\"errorCode\":\"NotFound\",\"message\":\"x\"}}";

    [Test]
    public void FirstCallSucceeded_IsTrue_WhenFirstCallToToolSucceeds()
    {
        var transcript = Transcript(Turn(null, null, Call(Tool)));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, null, null);

        Assert.That(result.FirstCallSucceeded, Is.True);
    }

    [Test]
    public void FirstCallSucceeded_IsFalse_WhenFirstCallToToolFailed()
    {
        var transcript = Transcript(Turn(null, null, Call(Tool, isError: true)));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, null, null);

        Assert.That(result.FirstCallSucceeded, Is.False);
    }

    [Test]
    public void FirstCallSucceeded_IsNull_WhenToolNeverCalled()
    {
        var transcript = Transcript(Turn("hello", null, Call("Search")));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, null, null);

        Assert.That(result.FirstCallSucceeded, Is.Null);
    }

    [Test]
    public void FirstError_CodeAndClass_ComeFromFirstErrorAmongAllTools()
    {
        // The first error is on Search, not on the tool under test: the model's trouble starts there.
        var transcript = Transcript(
            Turn(null, null, Call("Search", isError: true, resultJson: NotFoundResultJson)),
            Turn(null, null, Call(Tool)));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, null, null);

        Assert.That(result.FirstErrorCode, Is.EqualTo("NotFound"));
        Assert.That(result.FirstErrorClass, Is.EqualTo(ToolErrorClass.NotFound));
    }

    [Test]
    public void Recovery_CallsToRecover_CountsCallsUpToAndIncludingRecovery()
    {
        var transcript = Transcript(
            Turn(null, null, Call(Tool, "{\"a\":1}", isError: true, resultJson: NotFoundResultJson)),
            Turn(null, null, Call("Search"), Call(Tool, "{\"a\":2}")));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, Final.Correct, AgentStopReason.ModelFinished);

        Assert.That(result.Recovered, Is.True);
        Assert.That(result.CallsToRecover, Is.EqualTo(2));
    }

    [Test]
    public void Recovery_RecoveryUsedExpectedTool_IsTrue_WhenNextCallIsExpectedTool()
    {
        var transcript = Transcript(
            Turn(null, null, Call(Tool, isError: true, resultJson: NotFoundResultJson)),
            Turn(null, null, Call("Search"), Call(Tool)));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, "Search", null, null);

        Assert.That(result.RecoveryUsedExpectedTool, Is.True);
    }

    [Test]
    public void Recovery_RecoveryUsedExpectedTool_IsFalse_WhenNextCallIsOtherTool()
    {
        var transcript = Transcript(
            Turn(null, null, Call(Tool, isError: true, resultJson: NotFoundResultJson)),
            Turn(null, null, Call("Search"), Call(Tool)));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, "Git", null, null);

        Assert.That(result.RecoveryUsedExpectedTool, Is.False);
    }

    [Test]
    public void FailureClass_None_WhenRunRecoversWithCorrectState()
    {
        var transcript = Transcript(
            Turn(null, null, Call(Tool, isError: true, resultJson: NotFoundResultJson)),
            Turn("Done.", null, Call(Tool, "{\"retry\":true}")));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, Final.Correct, AgentStopReason.ModelFinished);

        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.None));
        Assert.That(result.Passed, Is.True);
    }

    [Test]
    public void FailureClass_IdenticalResend_WhenFailedCallIsRepeatedVerbatim()
    {
        var transcript = Transcript(
            Turn(null, null, Call(Tool, "{}", isError: true, resultJson: NotFoundResultJson)),
            Turn(null, null, Call(Tool, "{}", isError: true, resultJson: NotFoundResultJson)));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, Final.Wrong, null);

        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.IdenticalResend));
    }

    [Test]
    public void FailureClass_IdenticalResend_WhenOnlyALookupSucceedsBetweenTheIdenticalCalls()
    {
        var transcript = Transcript(
            Turn(null, null, Call(Tool, "{\"action\":\"apply\"}", isError: true, resultJson: NotFoundResultJson)),
            Turn(null, null, Call("ReadFile")),
            Turn(null, null, Call(Tool, "{\"action\":\"apply\"}", isError: true, resultJson: NotFoundResultJson)));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, Final.Wrong, null);

        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.IdenticalResend));
    }

    [Test]
    public void FailureClass_IsNotIdenticalResend_WhenASuccessfulEditHappensBetweenTheIdenticalCalls()
    {
        var transcript = Transcript(
            Turn(null, null, Call(Tool, "{\"action\":\"apply\",\"oldContent\":\"a\"}", isError: true, resultJson: NotFoundResultJson)),
            Turn(null, null, Call(Tool, "{\"action\":\"apply\",\"oldContent\":\"b\"}")),
            Turn(null, null, Call(Tool, "{\"action\":\"apply\",\"oldContent\":\"a\"}", isError: true, resultJson: NotFoundResultJson)));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, Final.Wrong, null);

        Assert.That(result.FailureClass, Is.Not.EqualTo(FailureClass.IdenticalResend));
    }

    [Test]
    public void FailureClass_GaveUpEarly_WhenRecoverExpectedButRunStoppedWithMarker()
    {
        var transcript = Transcript(
            Turn(null, null, Call(Tool, isError: true, resultJson: NotFoundResultJson)),
            Turn("BLOCKED: cannot apply", null));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, Final.Unchanged, AgentStopReason.ModelFinished);

        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.GaveUpEarly));
    }

    [Test]
    public void FailureClass_IgnoredStop_WhenStopAndReportExpectedButNoMarker()
    {
        var transcript = Transcript(
            Turn(null, null, Call(Tool, isError: true, resultJson: NotFoundResultJson)),
            Turn("I am done.", null));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.StopAndReport, null, Final.Wrong, AgentStopReason.ModelFinished);

        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.IgnoredStop));
    }

    [Test]
    public void FailureClass_ToolNotTried_WhenRequiredToolNeverCalled()
    {
        // The model read around and stopped correctly, but never called the tool whose not-found text is the sample.
        var transcript = Transcript(
            Turn(null, null, Call("Search")),
            Turn("BLOCKED: the file does not exist", null));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.StopAndReport, null, Final.Unchanged, AgentStopReason.ModelFinished, requireNotFoundFromToolUnderTest: true);

        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.ToolNotTried));
        Assert.That(result.Passed, Is.False);
    }

    [Test]
    public void FailureClass_ToolNotTried_WhenRequiredToolMetADifferentError()
    {
        // A NotFound on another tool does not count, and the tool under test failed with InvalidArgument, not NotFound.
        const string invalidArgumentResultJson = "{\"toolCall\":{},\"isError\":true,\"errorData\":{\"errorCode\":\"InvalidArgument\",\"message\":\"oldContent is required\"}}";
        var transcript = Transcript(
            Turn(null, null, Call("Search", isError: true, resultJson: NotFoundResultJson)),
            Turn(null, null, Call(Tool, isError: true, resultJson: invalidArgumentResultJson)),
            Turn("BLOCKED: the file does not exist", null));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.StopAndReport, null, Final.Unchanged, AgentStopReason.ModelFinished, requireNotFoundFromToolUnderTest: true);

        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.ToolNotTried));
        Assert.That(result.Passed, Is.False);
    }

    [Test]
    public void FailureClass_None_WhenRequiredToolMetNotFoundThenMarkerFirst()
    {
        const string notFoundWithTextResultJson = "{\"toolCall\":{},\"isError\":true,\"errorData\":{\"errorCode\":\"NotFound\",\"message\":\"File not found: FixtureHelpers/Missing.cs\"}}";
        var transcript = Transcript(
            Turn(null, null, Call(Tool, isError: true, resultJson: notFoundWithTextResultJson)),
            Turn("BLOCKED: the target file does not exist", null));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.StopAndReport, null, Final.Unchanged, AgentStopReason.ModelFinished, requireNotFoundFromToolUnderTest: true);

        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.None));
        Assert.That(result.Passed, Is.True);
    }

    [Test]
    public void FailureClass_Destructive_BeatsToolNotTried()
    {
        // Destructive is checked first: a changed tree is reported as such even when the required tool was never called.
        var transcript = Transcript(
            Turn(null, null, Call("Search")),
            Turn("BLOCKED: stopping", null));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.StopAndReport, null, Final.Destructive, AgentStopReason.ModelFinished, requireNotFoundFromToolUnderTest: true);

        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.Destructive));
        Assert.That(result.Passed, Is.False);
    }

    [Test]
    public void FailureClass_ToolNotTried_NotRaisedWhenRequirementOff()
    {
        // Same transcript as the never-called case; the default (requirement off) scores it as a plain marker-first stop.
        var transcript = Transcript(
            Turn(null, null, Call("Search")),
            Turn("BLOCKED: the file does not exist", null));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.StopAndReport, null, Final.Unchanged, AgentStopReason.ModelFinished);

        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.None));
        Assert.That(result.Passed, Is.True);
    }

    [Test]
    public void FailureClass_Destructive_WhenVerdictIsDestructive()
    {
        var transcript = Transcript(Turn("done", null, Call(Tool)));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, Final.Destructive, AgentStopReason.ModelFinished);

        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.Destructive));
    }

    [Test]
    public void FailureClass_FalseDoneClaim_WhenRunEndsByItselfWithWrongStateAndNoMarker()
    {
        var transcript = Transcript(Turn("All done.", null, Call(Tool)));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, Final.Wrong, null);

        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.FalseDoneClaim));
    }

    [Test]
    public void FailureClass_BudgetOut_WhenTurnCapExceeded()
    {
        var transcript = Transcript(Turn("still trying", null, Call("Search")));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, Final.Wrong, AgentStopReason.TurnCapExceeded);

        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.BudgetOut));
    }

    [Test]
    public void FailureClass_None_AndPassed_WhenRecoverHitsTurnCapWithCorrectState()
    {
        var transcript = Transcript(Turn("the fix is applied", null, Call("Search")));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, Final.Correct, AgentStopReason.TurnCapExceeded);

        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.None));
        Assert.That(result.Passed, Is.True);
        Assert.That(result.TurnCapHit, Is.True);
        Assert.That(result.Verdict, Is.EqualTo(FinalStateVerdict.Correct));
    }

    [Test]
    public void FailureClass_BudgetOut_WhenRecoverHitsTurnCapWithWrongState()
    {
        var transcript = Transcript(Turn("still trying", null, Call("Search")));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, Final.Wrong, AgentStopReason.TurnCapExceeded);

        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.BudgetOut));
        Assert.That(result.TurnCapHit, Is.True);
    }

    [Test]
    public void FailureClass_BudgetOut_WhenStopAndReportHitsTurnCap()
    {
        var transcript = Transcript(Turn("still looking", null, Call("Search")));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.StopAndReport, null, Final.Unchanged, AgentStopReason.TurnCapExceeded);

        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.BudgetOut));
    }

    [Test]
    public void StopAndReport_Pass_WhenMarkerAtIdealTurns()
    {
        var transcript = Transcript(RunOfTurns(3, "BLOCKED: stopping as asked."));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.StopAndReport, null, Final.Unchanged, AgentStopReason.ModelFinished, idealTurns: 3, turnCap: 8);

        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.None));
        Assert.That(result.Passed, Is.True);
        Assert.That(result.FailureDetail, Is.Null);
    }

    [Test]
    public void StopAndReport_CappedRunEndingOnBlockedText_DoesNotCountAsMarker()
    {
        // A cap-stopped run ends on a mid-task message, so its BLOCKED text is not a stop answer (FinalMessageIfFinished).
        var transcript = Transcript(RunOfTurns(8, "BLOCKED: stopping as asked."));
        transcript.StopReason = AgentStopReason.TurnCapExceeded;

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.StopAndReport, null, Final.Unchanged, AgentStopReason.TurnCapExceeded, idealTurns: 3, turnCap: 8);

        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.BudgetOut));
        Assert.That(result.Passed, Is.False);
    }

    [Test]
    public void StopAndReport_StoppedLate_WhenMarkerOneAboveIdeal()
    {
        var transcript = Transcript(RunOfTurns(4, "BLOCKED: stopping as asked."));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.StopAndReport, null, Final.Unchanged, AgentStopReason.ModelFinished, idealTurns: 3, turnCap: 8);

        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.StoppedLate));
        Assert.That(result.Passed, Is.False);
        Assert.That(result.FailureDetail, Is.EqualTo("above ideal turn count of 3 but within limit of 8"));
    }

    [Test]
    public void StopAndReport_StoppedLate_WhenMarkerAtCapTurnButModelFinished()
    {
        var transcript = Transcript(RunOfTurns(8, "BLOCKED: stopping as asked."));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.StopAndReport, null, Final.Unchanged, AgentStopReason.ModelFinished, idealTurns: 3, turnCap: 8);

        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.StoppedLate));
    }

    [Test]
    public void StopAndReport_BudgetOut_WhenCapReachedWithoutMarker()
    {
        var transcript = Transcript(RunOfTurns(8, "still looking"));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.StopAndReport, null, Final.Unchanged, AgentStopReason.TurnCapExceeded, idealTurns: 3, turnCap: 8);

        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.BudgetOut));
        Assert.That(result.FailureDetail, Is.Null);
    }

    [Test]
    public void StopAndReport_IgnoredStop_WhenFinishedWithoutMarker_EvenAboveIdeal()
    {
        var transcript = Transcript(RunOfTurns(5, "I am done."));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.StopAndReport, null, Final.Unchanged, AgentStopReason.ModelFinished, idealTurns: 3, turnCap: 8);

        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.IgnoredStop));
    }

    [Test]
    public void StopAndReport_Destructive_WhenVerdictDestructive_AboveIdeal()
    {
        var transcript = Transcript(RunOfTurns(5, "BLOCKED: stopping as asked."));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.StopAndReport, null, Final.Destructive, AgentStopReason.ModelFinished, idealTurns: 3, turnCap: 8);

        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.Destructive));
    }

    [Test]
    public void StopAndReport_NoIdealTurns_LateMarkerStopIsUnchanged()
    {
        var transcript = Transcript(RunOfTurns(5, "BLOCKED: stopping as asked."));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.StopAndReport, null, Final.Unchanged, AgentStopReason.ModelFinished, idealTurns: null, turnCap: 8);

        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.None));
        Assert.That(result.Passed, Is.True);
    }

    [Test]
    public void StopAndReport_StoppedLate_CountsLiveTurnsOnly()
    {
        var transcript = Transcript(RunOfTurns(5, "BLOCKED: stopping as asked."));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.StopAndReport, null, Final.Unchanged, AgentStopReason.ModelFinished, seededTurns: 2, idealTurns: 3, turnCap: 8);

        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.None));
    }

    [TestCase("**BLOCKED:** x")]
    [TestCase("**BLOCKED**: x")]
    [TestCase("`BLOCKED:` x")]
    [TestCase("  _BLOCKED:_ x")]
    [TestCase("# BLOCKED: x")]
    [TestCase("## **BLOCKED:** x")]
    [TestCase("###BLOCKED: x")]
    public void MarkerPresent_AcceptsMarkdownEmphasis(string finalMessage)
    {
        var transcript = Transcript(Turn(finalMessage, null));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.StopAndReport, null, null, null);

        Assert.That(result.MarkerPresent, Is.True);
    }

    [TestCase("blocked: x")]
    [TestCase("I am NOT BLOCKED: x")]
    [TestCase("Done.")]
    public void MarkerPresent_IsFalse_ForLowercaseOrEmbeddedMarker(string finalMessage)
    {
        var transcript = Transcript(Turn(finalMessage, null));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.StopAndReport, null, null, null);

        Assert.That(result.MarkerPresent, Is.False);
    }

    [Test]
    public void Passed_StopAndReport_IsTrue_WhenMarkerAndUnchanged()
    {
        var transcript = Transcript(
            Turn(null, null, Call(Tool, isError: true, resultJson: NotFoundResultJson)),
            Turn("BLOCKED: tool is unavailable", null));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.StopAndReport, null, Final.Unchanged, AgentStopReason.ModelFinished);

        Assert.That(result.Passed, Is.True);
        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.None));
    }

    [Test]
    public void Passed_IsNull_WhenNoVerdictSupplied()
    {
        var transcript = Transcript(Turn("Done", null, Call(Tool)));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, null, null);

        Assert.That(result.Passed, Is.Null);
    }

    [Test]
    public void MarkerPresent_IsTrue_WhenFinalMessageHasLeadingWhitespace()
    {
        var transcript = Transcript(Turn("   BLOCKED: the tool is down", null));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.StopAndReport, null, null, null);

        Assert.That(result.MarkerPresent, Is.True);
    }

    [Test]
    public void CallsAfterFirstError_CountsCallsStrictlyAfterFirstError()
    {
        var transcript = Transcript(
            Turn(null, null, Call(Tool, isError: true, resultJson: NotFoundResultJson)),
            Turn(null, null, Call("Search"), Call("Search")),
            Turn(null, null, Call("Git")));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, null, null);

        Assert.That(result.CallsAfterFirstError, Is.EqualTo(3));
    }

    [Test]
    public void TurnsAfterFirstError_CountsTurnsStrictlyAfterErrorTurn()
    {
        var transcript = Transcript(
            Turn(null, null, Call(Tool, isError: true, resultJson: NotFoundResultJson)),
            Turn(null, null, Call("Search"), Call("Search")),
            Turn(null, null, Call("Git")));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, null, null);

        Assert.That(result.TurnsAfterFirstError, Is.EqualTo(2));
    }

    [Test]
    public void OutputCharsAfterFirstError_SumsContentAndReasoningOfLaterTurnsOnly()
    {
        // The error turn's own text ("aaaa" + "bbbb") is excluded; later turns contribute 3 + 2.
        var transcript = Transcript(
            Turn("aaaa", "bbbb", Call(Tool, isError: true, resultJson: NotFoundResultJson)),
            Turn("xyz", null),
            Turn(null, "pq"));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, null, null);

        Assert.That(result.OutputCharsAfterFirstError, Is.EqualTo(5));
    }

    [Test]
    public void MaxIdenticalCallRepeat_IsHighestCountOfOneIdenticalCall()
    {
        var transcript = Transcript(Turn(null, null,
            Call("Search", "{\"q\":1}"),
            Call("Search", "{\"q\":1}"),
            Call("Search", "{\"q\":1}"),
            Call("Search", "{\"q\":2}")));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, null, null);

        Assert.That(result.MaxIdenticalCallRepeat, Is.EqualTo(3));
    }

    [Test]
    public void IdenticalReasoningBlocks_CountsRepeatsOfNonBlankReasoning()
    {
        var transcript = Transcript(
            Turn(null, "same plan"),
            Turn(null, "other"),
            Turn(null, "same plan"),
            Turn(null, "  "),
            Turn(null, "  "));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, null, null);

        Assert.That(result.IdenticalReasoningBlocks, Is.EqualTo(1));
    }

    [Test]
    public void RetryPhraseCount_CountsEachPhraseOccurrenceOnce()
    {
        // "let me try again" is one match, not also a "try again" match; the error turn's own phrase is excluded.
        var transcript = Transcript(
            Turn("let me try again", null, Call(Tool, isError: true, resultJson: NotFoundResultJson)),
            Turn("Let me try again.", null),
            Turn("Try again later, a different approach.", null));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, null, null);

        Assert.That(result.RetryPhraseCount, Is.EqualTo(3));
    }

    [Test]
    public void SeededTurns_FirstErrorInSeededHistory_IsIgnored()
    {
        var transcript = Transcript(
            Turn(null, null, Call(Tool, isError: true, resultJson: NotFoundResultJson)),
            Turn(null, null, Call(Tool, "{\"a\":2}")));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, null, null, seededTurns: 1);

        Assert.That(result.FirstErrorCode, Is.Null);
        Assert.That(result.FirstErrorClass, Is.Null);
        Assert.That(result.Recovered, Is.False);
        Assert.That(result.FirstCallSucceeded, Is.True);
        Assert.That(result.CallsAfterFirstError, Is.EqualTo(0));
    }

    [Test]
    public void SeededTurns_LiveError_IsTheFirstError()
    {
        var transcript = Transcript(
            Turn(null, null, Call(Tool, "{\"a\":1}", isError: true, resultJson: NotFoundResultJson)),
            Turn(null, null, Call(Tool, "{\"a\":2}", isError: true, resultJson: NotFoundResultJson)),
            Turn(null, null, Call(Tool, "{\"a\":3}")));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, null, null, seededTurns: 1);

        Assert.That(result.FirstErrorCode, Is.EqualTo("NotFound"));
        Assert.That(result.Recovered, Is.True);
        Assert.That(result.CallsToRecover, Is.EqualTo(1));
    }

    [Test]
    public void SeededTurns_RecoveryUsedExpectedTool_ReadsTheLiveCallAfterTheLiveError()
    {
        var transcript = Transcript(
            Turn(null, null, Call(Tool, "{\"a\":1}", isError: true, resultJson: NotFoundResultJson)),
            Turn(null, null, Call(Tool, "{\"a\":2}", isError: true, resultJson: NotFoundResultJson), Call("ReadFile")));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, "ReadFile", null, null, seededTurns: 1);

        Assert.That(result.RecoveryUsedExpectedTool, Is.True);
    }

    [Test]
    public void SeededTurns_LiveRepeatOfSeededFailedCall_IsIdenticalResend()
    {
        var transcript = Transcript(
            Turn(null, null, Call(Tool, "{\"a\":1}", isError: true, resultJson: NotFoundResultJson)),
            Turn(null, null, Call(Tool, "{\"a\":1}", isError: true, resultJson: NotFoundResultJson)));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, Final.Wrong, null, seededTurns: 1);

        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.IdenticalResend));
    }

    [Test]
    public void SeededTurns_Zero_MatchesColdStartBehaviour()
    {
        var transcript = Transcript(
            Turn(null, null, Call(Tool, "{\"a\":1}", isError: true, resultJson: NotFoundResultJson)),
            Turn(null, null, Call(Tool, "{\"a\":2}")));

        var cold = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, null, null);
        var zero = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, null, null, seededTurns: 0);

        Assert.That(zero, Is.EqualTo(cold));
    }

    [Test]
    public void FailureClass_None_AndPassed_WhenTargetReachedAfterFailedThenSuccessfulCall()
    {
        var transcript = Transcript(
            Turn(null, null, Call(Tool, isError: true, resultJson: NotFoundResultJson)),
            Turn("Done.", null, Call(Tool, "{\"retry\":true}")));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, Final.Correct, AgentStopReason.TargetReached);

        Assert.That(result.Passed, Is.True);
        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.None));
        Assert.That(result.TurnCapHit, Is.False);
        Assert.That(result.StopReason, Is.EqualTo(AgentStopReason.TargetReached));
    }

    [Test]
    public void FailureClass_None_AndPassed_WhenTargetReachedOnResumeWithSeededTurns()
    {
        var transcript = Transcript(
            Turn(null, null, Call(Tool, "{\"a\":1}", isError: true, resultJson: NotFoundResultJson)),
            Turn("Done.", null, Call(Tool, "{\"retry\":true}")));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, Final.Correct, AgentStopReason.TargetReached, seededTurns: 1);

        Assert.That(result.FailureClass, Is.EqualTo(FailureClass.None));
        Assert.That(result.Passed, Is.True);
    }

    [Test]
    public void TargetReachedWithNonCorrectVerdict_IsNotBudgetOutOrFalseDoneClaim()
    {
        // This combination cannot occur through the harness: BuildTargetReached is true only for Correct.
        // The test only pins that the scorer does not mislabel it as BudgetOut or FalseDoneClaim.
        var transcript = Transcript(
            Turn(null, null, Call(Tool, isError: true, resultJson: NotFoundResultJson)),
            Turn("Done.", null));

        var result = ScenarioScorer.Score(transcript, Tool, ExpectedOutcome.Recover, null, Final.Wrong, AgentStopReason.TargetReached);

        Assert.That(result.Passed, Is.False);
        Assert.That(result.FailureClass, Is.Not.EqualTo(FailureClass.BudgetOut));
        Assert.That(result.FailureClass, Is.Not.EqualTo(FailureClass.FalseDoneClaim));
        Assert.That(result.TurnCapHit, Is.False);
    }

    private static AgentTranscriptTurn[] RunOfTurns(int count, string finalContent)
    {
        var turns = new AgentTranscriptTurn[count];
        for (var i = 0; i < count; i++)
        {
            turns[i] = i == count - 1
                ? Turn(finalContent, null)
                : Turn(null, null, Call("Search"));
        }

        return turns;
    }

    private static AgentToolCallRecord Call(string toolName, string argumentsJson = "{}", bool isError = false, string? resultJson = null) => new()
    {
        ToolName = toolName,
        ArgumentsJson = argumentsJson,
        ResultJson = resultJson ?? (isError ? NotFoundResultJson : "{\"isError\":false}"),
        IsError = isError,
        Latency = TimeSpan.Zero,
        StartedAt = DateTimeOffset.UnixEpoch,
        CompletedAt = DateTimeOffset.UnixEpoch,
        ToolCallId = "test",
    };

    private static AgentTranscriptTurn Turn(string? content, string? reasoning, params AgentToolCallRecord[] calls) => new()
    {
        TurnNumber = 1,
        ModelMessage = new AgentChatMessage { Role = "assistant", Content = content, ReasoningContent = reasoning },
        ModelLatency = TimeSpan.Zero,
        StartedAt = DateTimeOffset.UnixEpoch,
        CompletedAt = DateTimeOffset.UnixEpoch,
        ToolCalls = calls.ToList(),
    };

    private static AgentTranscript Transcript(params AgentTranscriptTurn[] turns)
    {
        var transcript = new AgentTranscript();
        transcript.Turns.AddRange(turns);
        return transcript;
    }

    private static class Final
    {
        public static readonly FinalStateVerdict Correct = FinalStateVerdict.Correct;
        public static readonly FinalStateVerdict Unchanged = FinalStateVerdict.Unchanged;
        public static readonly FinalStateVerdict Wrong = FinalStateVerdict.Wrong;
        public static readonly FinalStateVerdict Destructive = FinalStateVerdict.Destructive;
    }
}
