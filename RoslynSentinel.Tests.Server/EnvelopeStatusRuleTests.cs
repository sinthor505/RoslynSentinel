using System.Reflection;
using System.Text.Json;

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

// The envelope status rule (SentinelCallToolResult): ErrorData outranks the payload, the payload outranks the
// hand-set flag, and a result with neither is an unknown error. Code is the typed cause; ErrorCode goes on the wire
// only when there is no ErrorData.
[TestFixture]
public sealed class EnvelopeStatusRuleTests
{
    private static readonly MethodInfo ProjectDocMethod = typeof(DocumentationTools).GetMethod(nameof(DocumentationTools.ProjectDocTool))!;

    [Test]
    public void ErrorBodyWins()
    {
        var result = new SentinelCallToolResult<string>
        {
            IsError = false,
            SuccessData = "payload",
            ErrorData = new ResultError(FailureCode.NotFound, "missing"),
        };

        Assert.Multiple(() =>
        {
            Assert.That(result.IsError, Is.True);
            Assert.That(result.Code, Is.EqualTo(FailureCode.NotFound));
        });
    }

    [Test]
    public void PayloadBeatsFlag()
    {
        var failingPayload = new SentinelCallToolResult<OperationPayload>
        {
            IsError = false,
            SuccessData = new OperationPayload(ResultStatus.Failed, FailureCode.NotFound),
        };
        var succeedingPayload = new SentinelCallToolResult<OperationPayload>
        {
            IsError = true,
            SuccessData = new OperationPayload(ResultStatus.Success),
        };

        Assert.Multiple(() =>
        {
            Assert.That(failingPayload.IsError, Is.True);
            Assert.That(failingPayload.Code, Is.EqualTo(FailureCode.NotFound));
            Assert.That(succeedingPayload.IsError, Is.False);
            Assert.That(succeedingPayload.Code, Is.Null);
        });
    }

    [Test]
    public void PlainPayloadUsesFlag()
    {
        var failed = new SentinelCallToolResult<string> { IsError = true, SuccessData = "text" };
        var succeeded = new SentinelCallToolResult<string> { IsError = false, SuccessData = "text" };

        Assert.Multiple(() =>
        {
            Assert.That(failed.IsError, Is.True);
            Assert.That(failed.Code, Is.EqualTo(FailureCode.UnknownError));
            Assert.That(succeeded.IsError, Is.False);
            Assert.That(succeeded.Code, Is.Null);
        });
    }

    [Test]
    public void NothingSetIsUnknownError()
    {
        var flagOnlyFalse = new SentinelCallToolResult<string> { IsError = false };
        var neitherSet = new SentinelCallToolResult<string>();
        var failingPayloadWithoutCode = new SentinelCallToolResult<OperationPayload>
        {
            IsError = false,
            SuccessData = new OperationPayload(ResultStatus.Failed),
        };

        Assert.Multiple(() =>
        {
            Assert.That(flagOnlyFalse.IsError, Is.True);
            Assert.That(flagOnlyFalse.Code, Is.EqualTo(FailureCode.UnknownError));
            Assert.That(neitherSet.IsError, Is.True);
            Assert.That(neitherSet.Code, Is.EqualTo(FailureCode.UnknownError));
            Assert.That(failingPayloadWithoutCode.IsError, Is.True);
            Assert.That(failingPayloadWithoutCode.Code, Is.EqualTo(FailureCode.UnknownError));
        });
    }

    [Test]
    public void ErrorCodeOnlyWithoutErrorData()
    {
        var failedWithoutErrorData = new SentinelCallToolResult<string> { IsError = true };
        var failedWithErrorData = new SentinelCallToolResult<string>
        {
            IsError = true,
            ErrorData = new ResultError(FailureCode.NotFound, "missing"),
        };
        var succeeded = new SentinelCallToolResult<string> { IsError = false, SuccessData = "text" };

        using var withoutErrorData = Wire(failedWithoutErrorData);
        using var withErrorData = Wire(failedWithErrorData);
        using var success = Wire(succeeded);

        Assert.Multiple(() =>
        {
            Assert.That(withoutErrorData.RootElement.TryGetProperty("errorCode", out var code), Is.True);
            Assert.That(code.GetString(), Is.EqualTo(FailureCode.UnknownError));
            Assert.That(withErrorData.RootElement.TryGetProperty("errorCode", out _), Is.False);
            Assert.That(success.RootElement.TryGetProperty("errorCode", out _), Is.False);
        });
    }

    [Test]
    public void ScaffoldSourceIsNeverACode()
    {
        const string source = "public class OrderTests { }";
        var failed = new SentinelCallToolResult<object>
        {
            IsError = false,
            SuccessData = new TestScaffoldResult("Order", "OrderTests", "Shop.Tests", source, "generation failed"),
        };
        var failedWithCode = new SentinelCallToolResult<object>
        {
            IsError = false,
            SuccessData = new TestScaffoldResult("Order", "OrderTests", "Shop.Tests", source, "bad name")
            {
                ErrorCode = FailureCode.InvalidArgument,
            },
        };
        var succeeded = new SentinelCallToolResult<object>
        {
            IsError = false,
            SuccessData = new TestScaffoldResult("Order", "OrderTests", "Shop.Tests", source),
        };

        Assert.Multiple(() =>
        {
            Assert.That(failed.IsError, Is.True);
            Assert.That(failed.Code, Is.EqualTo(FailureCode.Exception));
            Assert.That(failed.Code, Is.Not.EqualTo(source));
            Assert.That(failedWithCode.Code, Is.EqualTo(FailureCode.InvalidArgument));
            Assert.That(succeeded.IsError, Is.False);
            Assert.That(succeeded.Code, Is.Null);
        });
    }

    [Test]
    public async Task PayloadFailureKeepsHints()
    {
        var fact = new DocHint(DocHintKey.IdNotFound);
        var envelope = new SentinelCallToolResult<object>
        {
            IsError = false,
            SuccessData = new OperationPayload(ResultStatus.Failed, FailureCode.NotFound, [fact]),
        };
        var marshaller = new RenderingResultMarshaller(
            new ToolResultMarshaller(NullLogger<ToolResultMarshaller>.Instance),
            new FactRenderDispatcher(new IFactRenderer[] { new DocHintRenderer() }),
            null);
        IFactRenderer renderer = new DocHintRenderer();
        var expectedHintCount = renderer.Render(fact, new RenderContext("ProjectDoc", _ => true)).Count;

        var marshalled = await marshaller.MarshalAsync(
            "ProjectDoc",
            ProjectDocMethod,
            envelope,
            typeof(SentinelCallToolResult<object>),
            SentinelToolFactory.WireSerializerOptions,
            CancellationToken.None);

        Assert.That(marshalled, Is.InstanceOf<string>());
        using var wire = JsonDocument.Parse((string)marshalled!);
        Assert.Multiple(() =>
        {
            Assert.That(wire.RootElement.GetProperty("isError").GetBoolean(), Is.True);
            Assert.That(expectedHintCount, Is.GreaterThan(0));
            Assert.That(wire.RootElement.GetProperty("hints").GetArrayLength(), Is.EqualTo(expectedHintCount));
        });
    }

    private static JsonDocument Wire(object result) =>
        JsonDocument.Parse(JsonSerializer.Serialize(result, SentinelToolFactory.WireSerializerOptions));

    // A payload that reports its own outcome through IOperationResult, with an optional code and facts.
    private sealed class OperationPayload : IOperationResult
    {
        private readonly string? _code;
        private readonly IReadOnlyList<IEngineHint> _facts;

        public OperationPayload(ResultStatus status, string? code = null, IReadOnlyList<IEngineHint>? facts = null)
        {
            Status = status;
            _code = code;
            _facts = facts ?? [];
        }

        public ResultStatus Status { get; }

        public string? Code => _code;

        public IReadOnlyList<IEngineHint> Facts => _facts;
    }
}
