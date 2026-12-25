using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Tools.Basic;

/// <summary>
/// Tests for ServiceError: a failing call yields the error a tool would report, a succeeding call is refused by
/// ExpectAsync, cancellation propagates, and IsError reads null and self-reporting failure payloads as errors.
/// </summary>
[TestFixture]
public class ServiceErrorTests
{
    [Test]
    [Description("An async call that throws a sentinel exception yields the error ToolErrorMapper gives that exception")]
    public async Task ExpectAsync_ThrowingCall_ReturnsMappedError()
    {
        var exception = new NotFoundException("missing");
        var expected = ToolErrorMapper.ToResultError(exception, "test");

        var error = await ServiceError.ExpectAsync<string>(() => throw exception);

        Assert.That(error.ErrorCode, Is.EqualTo(expected.ErrorCode));
    }

    [Test]
    [Description("An async call that throws a ResultErrorException yields the finished error it carries, unchanged")]
    public async Task ExpectAsync_ResultErrorException_ReturnsItsError()
    {
        var carried = new ResultError(FailureCode.NotFound, "missing");
        var exception = new ResultErrorException(carried);

        var error = await ServiceError.ExpectAsync<string>(() => throw exception);

        Assert.That(error, Is.SameAs(carried));
    }

    [Test]
    [Description("ExpectAsync on a call that succeeds fails the test with InvalidOperationException")]
    public async Task ExpectAsync_SucceedingCall_Throws()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ServiceError.ExpectAsync(() => Task.FromResult("ok")));
    }

    [Test]
    [Description("A sync call that throws a sentinel exception yields the error ToolErrorMapper gives that exception")]
    public void Expect_SyncThrowingCall_ReturnsMappedError()
    {
        var exception = new NotFoundException("missing");
        var expected = ToolErrorMapper.ToResultError(exception, "test");

        var error = ServiceError.Expect<int>(() => throw exception);

        Assert.That(error.ErrorCode, Is.EqualTo(expected.ErrorCode));
    }

    [Test]
    [Description("A cancelled async call propagates OperationCanceledException instead of being mapped to an error")]
    public async Task ExpectAsync_Cancellation_Propagates()
    {
        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await ServiceError.ExpectAsync(() => Task.FromException<string>(new OperationCanceledException())));
    }

    [Test]
    [Description("CaptureAsync on a call that succeeds returns null")]
    public async Task CaptureAsync_SucceedingCall_ReturnsNull()
    {
        var error = await ServiceError.CaptureAsync(() => Task.FromResult("ok"));

        Assert.That(error, Is.Null);
    }

    [Test]
    [Description("IsError reads null and a payload reporting its own failure as errors, and a plain object as not an error")]
    public void IsError_NullAndFailingPayload_AreErrors_PlainPayloadIsNot()
    {
        Assert.That(ServiceError.IsError(null), Is.True);
        Assert.That(ServiceError.IsError(new FailedPayload()), Is.True);
        Assert.That(ServiceError.IsError(new object()), Is.False);
    }

    private sealed record FailedPayload : IOperationResult
    {
        public ResultStatus Status => ResultStatus.NotFound;
    }
}
