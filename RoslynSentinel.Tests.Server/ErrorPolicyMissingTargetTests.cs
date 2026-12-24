using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// Coverage for the missing-target side channel: <see cref="ToolErrorMapper.ToResultError"/> records the kind of a
/// <see cref="NotFoundException"/> on the ambient <see cref="OperationContext"/>, so the error-policy filter can
/// read it after the call returns. The side channel must never change the returned error.
/// </summary>
[TestFixture]
public class ErrorPolicyMissingTargetTests
{
    [TearDown]
    public void ClearAmbientContext() => OperationContext.Set(null);

    private static OperationContext NewContext() => new(null, null, "Probe", null, 0);

    [Test]
    public void ToResultError_ToolNotFoundException_RecordsKind()
    {
        OperationContext.Set(null);
        var baselineMessage = ToolErrorMapper.ToResultError(new NotFoundException("m", "method", "Foo"), null!, "Probe").Message;

        var ctx = NewContext();
        OperationContext.Set(ctx);
        var result = ToolErrorMapper.ToResultError(new NotFoundException("m", "method", "Foo"), null!, "Probe");

        Assert.That(ctx.MissingTargetKind, Is.EqualTo("method"));
        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.Message, Is.EqualTo(baselineMessage));
    }

    [Test]
    public void ToResultError_NotFoundWithNullKind_LeavesKindNull()
    {
        var ctx = NewContext();
        OperationContext.Set(ctx);

        ToolErrorMapper.ToResultError(new NotFoundException("m"), null!, "Probe");

        Assert.That(ctx.MissingTargetKind, Is.Null);
    }

    [Test]
    public void ToResultError_OtherExceptions_DoNotRecord()
    {
        var ctx = NewContext();
        OperationContext.Set(ctx);

        ToolErrorMapper.ToResultError(new InvalidOperationException("x"), null!, "Probe");
        ToolErrorMapper.ToResultError(new AmbiguousTargetException("two matches",
        [
            new AmbiguousCandidate("A.cs", 10, "method", "void Run()", "A", "void Run()", null, true),
            new AmbiguousCandidate("B.cs", 20, "method", "void Run()", "B", "void Run()", null, true),
        ]), null!, "Probe");

        Assert.That(ctx.MissingTargetKind, Is.Null);
    }

    [Test]
    public void ToResultError_NoAmbientContext_DoesNotThrow()
    {
        OperationContext.Set(null);

        Assert.DoesNotThrow(() => ToolErrorMapper.ToResultError(new NotFoundException("m", "document", "a.cs"), null!, "Probe"));
    }

    [Test]
    public async Task FailureHandler_ThrownToolNotFound_RecordsKind()
    {
        var ctx = NewContext();
        OperationContext.Set(ctx);

        await CallToolFailureHandler.InvokeAsync(
            () => ValueTask.FromException<CallToolResult>(new NotFoundException("m", "document", "a.cs")),
            "Probe",
            default);

        Assert.That(ctx.MissingTargetKind, Is.EqualTo("document"));
    }

    [Test]
    public async Task MutationInsideChildTask_IsVisibleThroughTheOuterReference()
    {
        var ctx = NewContext();
        OperationContext.Set(ctx);

        await Task.Run(() => ToolErrorMapper.ToResultError(new NotFoundException("m", "type", "T"), null!, "Probe"));

        Assert.That(ctx.MissingTargetKind, Is.EqualTo("type"));
    }
}
