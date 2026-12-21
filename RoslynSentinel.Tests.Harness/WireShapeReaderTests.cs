using RoslynSentinel.Common.AgentLoop;
using RoslynSentinel.Common.CallGuards;

namespace RoslynSentinel.Tests.Harness;

/// <summary>
/// The in-repo readers of a response body (the latch refusal check and the loop-assist error text) read a
/// single-data shaped body the same as its default-shape twin. Pure unit tests: no process, no model.
/// </summary>
[TestFixture]
public class WireShapeReaderTests
{
    // Default-shape latch refusal (errorData carries the code and message), as golden Latch.miss3.txt.
    private const string LatchDefaultBody =
        """{"isError":true,"errorData":{"errorCode":"TargetIneligible","message":"ReadFile is DISABLED until another tool succeeds: it failed the same way 2 times. Read the current code first with GetFileOutline, GetMethodSource or Search, then choose a different approach."},"workspaceVersion":0}""";

    // The same refusal in single-data shape: error fields at the top level.
    private const string LatchShapedBody =
        """{"isError":true,"errorCode":"TargetIneligible","message":"ReadFile is DISABLED until another tool succeeds: it failed the same way 2 times. Read the current code first with GetFileOutline, GetMethodSource or Search, then choose a different approach.","workspaceVersion":0}""";

    [Test]
    public void LatchRefusal_ShapedBody_IsDetected()
    {
        string? fromDefault = LoopLatchRefusal.RefusalMessage("ReadFile", LatchDefaultBody);
        string? fromShaped = LoopLatchRefusal.RefusalMessage("ReadFile", LatchShapedBody);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(fromDefault, Is.Not.Null);
            Assert.That(fromShaped, Is.Not.Null);
            Assert.That(fromShaped, Is.EqualTo(fromDefault));
        }
    }

    private static AgentToolCall Call(string id) =>
        new() { Id = id, Name = "ReadFile", ArgumentsJson = """{"filePath":"a.cs"}""" };

    // A payload-only failure: isError true, no errorData, the failure detail sits in successData.detail.
    private const string PayloadDefaultBody =
        """{"isError":true,"successData":{"outcome":"Failed","detail":"Compile gate rejected the edit: CS0103 at line 4."},"workspaceVersion":5}""";

    // The same payload in single-data shape: the successData object is under data.
    private const string PayloadShapedBody =
        """{"isError":true,"data":{"outcome":"Failed","detail":"Compile gate rejected the edit: CS0103 at line 4."},"workspaceVersion":5}""";

    // Same detail, a different non-error field: the extracted error text is the detail alone, so this is still a repeat.
    private const string PayloadShapedOtherVersionBody =
        """{"isError":true,"data":{"outcome":"Failed","detail":"Compile gate rejected the edit: CS0103 at line 4."},"workspaceVersion":6}""";

    [Test]
    public void ErrorText_ShapedBody_IsExtracted()
    {
        var tracker = new LoopAssistTracker(new LoopAssistOptions(true, "user"));

        AgentAssist? first = tracker.Observe(Call("c1"), PayloadShapedBody, isError: true);
        AgentAssist? second = tracker.Observe(Call("c2"), PayloadDefaultBody, isError: true);
        AgentAssist? third = tracker.Observe(Call("c3"), PayloadShapedOtherVersionBody, isError: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first, Is.Null);
            Assert.That(second, Is.Not.Null, "the shaped and default bodies extract the same error text, so the second is a repeat");
            Assert.That(second!.RepeatCount, Is.EqualTo(2));
            Assert.That(third, Is.Not.Null, "the extracted text is the detail, not the whole raw body, so a changed workspaceVersion still repeats");
            Assert.That(third!.RepeatCount, Is.EqualTo(3));
        }
    }
}
