using System.Text.Json;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Server.Advanced;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// Seam tests for the response slot (docs/current/plans/plan_result_envelope_step8.md, Step 10): each envelope path
/// (returned result through the marshaller, failure through the failure handler, refusal through the breaker filter)
/// parks its envelope on the current call. A call without a context, or a result that is not an envelope, parks nothing.
/// </summary>
[TestFixture]
public sealed class ResponseSlotTests
{
    private static readonly JsonSerializerOptions Options = SentinelToolFactory.WireSerializerOptions;

    private ToolCallContext? _previous;

    [SetUp]
    public void SetUp() => _previous = ToolCallContext.Current;

    [TearDown]
    public void TearDown() => ToolCallContext.Set(_previous);

    [Test]
    public void Marshaller_ParksTheReturnedEnvelope()
    {
        SetFreshContext();
        var envelope = SentinelCallToolResult<string>.Ok("x");

        ToolResultMarshaller.Passthrough(envelope, Options);

        Assert.That(ToolCallContext.Current!.Response, Is.SameAs(envelope));
    }

    [Test]
    public void FailureHandler_ParksTheErrorEnvelope()
    {
        SetFreshContext();

        CallToolFailureHandler.ToFailureResult(new ToolInvalidArgumentException("m"), "X");

        var response = ToolCallContext.Current!.Response;
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.IsError, Is.True);
        Assert.That(response.Code, Is.EqualTo(ToolErrorCode.InvalidArgument));
    }

    [Test]
    public void BuildErrorResult_ParksTheRefusalEnvelope()
    {
        SetFreshContext();

        BreakerFilters.BuildErrorResult(new ResultError(ToolErrorCode.TargetIneligible, "m"));

        Assert.That(ToolCallContext.Current!.Response?.Code, Is.EqualTo(ToolErrorCode.TargetIneligible));
    }

    [Test]
    public void NoContext_SerializesWithoutParking()
    {
        ToolCallContext.Set(null);
        var result = SentinelCallToolResult<string>.Ok("x");

        var text = EnvelopeWire.Serialize(result, Options);

        Assert.That(text, Is.EqualTo(JsonSerializer.Serialize(result, Options.GetTypeInfo(typeof(object)))));
    }

    [Test]
    public void NonEnvelopeResult_IsNotParked()
    {
        SetFreshContext();

        EnvelopeWire.Serialize(new PlainData("x"), Options);

        Assert.That(ToolCallContext.Current!.Response, Is.Null);
    }

    private static void SetFreshContext() =>
        ToolCallContext.Set(new ToolCallContext("agent", "agentType", "ProbeTool", "reason for the test", 1));

    private sealed record PlainData(string Name);
}
