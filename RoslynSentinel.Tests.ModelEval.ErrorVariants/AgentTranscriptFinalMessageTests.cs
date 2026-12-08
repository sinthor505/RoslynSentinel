// AgentTranscript.FinalMessage: the answer a SubAgent or PlanStepRunner reports is the last turn's
// Content, falling back to its ReasoningContent when Content is blank. These tests pin that choice,
// so a model that puts its whole answer in reasoning is not reported as an empty success.

using RoslynSentinel.Common;
using RoslynSentinel.Common.AgentLoop;

namespace RoslynSentinel.Tests.ModelEval.ErrorVariants;

[TestFixture]
public class AgentTranscriptFinalMessageTests
{
    [Test]
    public void NoTurns_FinalMessageIsEmptyAndNotFromReasoning()
    {
        var transcript = new AgentTranscript();

        Assert.That(transcript.FinalMessage(), Is.EqualTo(""));
        Assert.That(transcript.FinalMessageIsFromReasoning(), Is.False);
    }

    [Test]
    public void LastTurnWithContent_ReturnsContentNotReasoning()
    {
        var transcript = TranscriptWith(Assistant("answer", "thinking"));

        Assert.That(transcript.FinalMessage(), Is.EqualTo("answer"));
        Assert.That(transcript.FinalMessageIsFromReasoning(), Is.False);
    }

    [Test]
    public void NullContent_FallsBackToReasoning()
    {
        var transcript = TranscriptWith(Assistant(null, "thinking"));

        Assert.That(transcript.FinalMessage(), Is.EqualTo("thinking"));
        Assert.That(transcript.FinalMessageIsFromReasoning(), Is.True);
    }

    [Test]
    public void WhitespaceContent_FallsBackToReasoning()
    {
        var transcript = TranscriptWith(Assistant("  \n", "thinking"));

        Assert.That(transcript.FinalMessage(), Is.EqualTo("thinking"));
        Assert.That(transcript.FinalMessageIsFromReasoning(), Is.True);
    }

    [Test]
    public void BothBlank_ReturnsEmptyAndNotFromReasoning()
    {
        var transcript = TranscriptWith(Assistant("  ", null));

        Assert.That(transcript.FinalMessage(), Is.EqualTo(""));
        Assert.That(transcript.FinalMessageIsFromReasoning(), Is.False);
    }

    [Test]
    public void OnlyTheLastTurnCounts_EarlierContentIsIgnored()
    {
        var transcript = TranscriptWith(Assistant("earlier", null), Assistant("", null));

        Assert.That(transcript.FinalMessage(), Is.EqualTo(""));
        Assert.That(transcript.FinalMessageIsFromReasoning(), Is.False);
    }

    [Test]
    public void BareThinkTagsOnly_IsEmptyAndNotFromReasoning()
    {
        var transcript = TranscriptWith(Assistant("<think>\n", "<think> "));

        Assert.That(transcript.FinalMessage(), Is.EqualTo(""));
        Assert.That(transcript.FinalMessageIsFromReasoning(), Is.False);
    }

    [Test]
    public void ClosedThinkBlockBeforeAnswer_IsStripped()
    {
        var transcript = TranscriptWith(Assistant("<think>plan</think>answer", null));

        Assert.That(transcript.FinalMessage(), Is.EqualTo("answer"));
        Assert.That(transcript.FinalMessageIsFromReasoning(), Is.False);
    }

    [Test]
    public void ThinkTagsInContent_FallBackToReasoningText()
    {
        var transcript = TranscriptWith(Assistant("<think>\n", "thinking"));

        Assert.That(transcript.FinalMessage(), Is.EqualTo("thinking"));
        Assert.That(transcript.FinalMessageIsFromReasoning(), Is.True);
    }

    [Test]
    public void UnclosedThinkTagAfterAnswer_IsStripped()
    {
        var transcript = TranscriptWith(Assistant("answer </think>", null));

        Assert.That(transcript.FinalMessage(), Is.EqualTo("answer"));
        Assert.That(transcript.FinalMessageIsFromReasoning(), Is.False);
    }

    [Test]
    public void FinalMessageIfFinished_ModelFinishedWithContent_ReturnsContent()
    {
        var transcript = TranscriptWith(Assistant("answer", null));
        transcript.StopReason = AgentStopReason.ModelFinished;

        Assert.That(transcript.FinalMessageIfFinished(), Is.EqualTo("answer"));
    }

    [Test]
    public void FinalMessageIfFinished_NullStopReason_ReturnsContent()
    {
        var transcript = TranscriptWith(Assistant("answer", null));

        Assert.That(transcript.FinalMessageIfFinished(), Is.EqualTo("answer"));
    }

    [Test]
    public void FinalMessageIfFinished_TurnCapExceeded_ReturnsEmpty()
    {
        var transcript = TranscriptWith(Assistant("mid-task message", null));
        transcript.StopReason = AgentStopReason.TurnCapExceeded;

        Assert.That(transcript.FinalMessageIfFinished(), Is.EqualTo(""));
    }

    [Test]
    public void FinalMessageIfFinished_WallClockCapWithReasoningOnly_ReturnsEmpty()
    {
        var transcript = TranscriptWith(Assistant(null, "mid-task reasoning"));
        transcript.StopReason = AgentStopReason.WallClockCapExceeded;

        Assert.That(transcript.FinalMessageIfFinished(), Is.EqualTo(""));
    }

    [Test]
    public void FinalMessageIfFinished_StreamTruncated_ReturnsEmpty()
    {
        var transcript = TranscriptWith(Assistant("partial answer", null));
        transcript.StopReason = AgentStopReason.StreamTruncated;

        Assert.That(transcript.FinalMessageIfFinished(), Is.EqualTo(""));
    }

    private static AgentChatMessage Assistant(string? content, string? reasoning) =>
        new() { Role = "assistant", Content = content, ReasoningContent = reasoning };

    private static AgentTranscript TranscriptWith(params AgentChatMessage[] messages)
    {
        var transcript = new AgentTranscript();
        var now = DateTimeOffset.UtcNow;
        for (var i = 0; i < messages.Length; i++)
        {
            transcript.Turns.Add(new AgentTranscriptTurn
            {
                TurnNumber = i + 1,
                ModelMessage = messages[i],
                ModelLatency = TimeSpan.Zero,
                StartedAt = now,
                CompletedAt = now,
            });
        }

        return transcript;
    }
}
