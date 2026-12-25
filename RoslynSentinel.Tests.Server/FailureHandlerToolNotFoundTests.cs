using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Server.Advanced;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// Coverage for the missing-target side channel on the call-tool failure path: when a tool throws
/// <see cref="NotFoundException"/>, <see cref="CallToolFailureHandler"/> records its kind on the ambient
/// <see cref="OperationContext"/> for the error-policy filter.
/// </summary>
[TestFixture]
public class FailureHandlerToolNotFoundTests
{
    [TearDown]
    public void ClearAmbientContext() => OperationContext.Set(null);

    private static OperationContext NewContext() => new(null, null, "Probe", null, 0);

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
}
