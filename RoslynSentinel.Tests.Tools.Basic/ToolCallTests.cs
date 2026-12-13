using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Tools.Basic;

/// <summary>
/// Tests for ToolCall.RunAsync: a returned value becomes a success result, a coded ToolException keeps its code, an
/// unexpected exception maps to the Exception code, and cancellation propagates to the caller.
/// </summary>
[TestFixture]
public class ToolCallTests
{
    private sealed record Payload(string Name);

    [Test]
    [Description("A call that returns a value is wrapped as a success result carrying that same instance")]
    public async Task Success_WrapsTheDto()
    {
        var payload = new Payload("value");

        var result = await ToolCall.RunAsync<Payload>("test_tool", NullLogger.Instance, () => Task.FromResult(payload));

        Assert.That(result.IsError, Is.False);
        Assert.That(result.SuccessData, Is.SameAs(payload));
        Assert.That(result.ErrorData, Is.Null);
    }

    [Test]
    [Description("A ToolException thrown by the call keeps its own error code in the result")]
    public async Task ToolException_KeepsItsCode()
    {
        var result = await ToolCall.RunAsync<string>(
            "test_tool",
            NullLogger.Instance,
            () => throw new ToolNotFoundException("no such target"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(ToolErrorCode.NotFound));
    }

    [Test]
    [Description("A ResultErrorException thrown by the call carries its finished ResultError to the wire unchanged")]
    public async Task CarriedError_ReachesWireUnchanged()
    {
        var error = new ResultError(ToolErrorCode.NotFound, "carried error message");

        var result = await ToolCall.RunAsync<string>(
            "test_tool",
            NullLogger.Instance,
            () => throw new ResultErrorException(error));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData, Is.SameAs(error));
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(ToolErrorCode.NotFound));
    }

    [Test]
    [Description("An unexpected exception thrown by the call is reported with the generic Exception code")]
    public async Task UnexpectedException_IsException()
    {
        var result = await ToolCall.RunAsync<string>(
            "test_tool",
            NullLogger.Instance,
            () => throw new InvalidOperationException("unexpected"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(ToolErrorCode.Exception));
    }

    [Test]
    [Description("An OperationCanceledException thrown by the call is rethrown rather than folded into a result")]
    public async Task Cancellation_IsRethrown()
    {
        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await ToolCall.RunAsync<string>(
                "test_tool",
                NullLogger.Instance,
                () => throw new OperationCanceledException()));
    }
}
