using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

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
            () => throw new NotFoundException("no such target"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    [Description("A ResultErrorException thrown by the call carries its finished ResultError to the wire unchanged")]
    public async Task CarriedError_ReachesWireUnchanged()
    {
        var error = new ResultError(FailureCode.NotFound, "carried error message");

        var result = await ToolCall.RunAsync<string>(
            "test_tool",
            NullLogger.Instance,
            () => throw new ResultErrorException(error));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData, Is.SameAs(error));
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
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
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Exception));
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

    private sealed record HintedPayload(IReadOnlyList<ResponseHint>? ResponseHints) : RoslynSentinel.Common.EngineHints.IHasResponseHints;

    private sealed record LogEntry(Microsoft.Extensions.Logging.LogLevel Level, Exception? Thrown, IReadOnlyDictionary<string, object?> State);

    private sealed class RecordingLogger : Microsoft.Extensions.Logging.ILogger
    {
        public List<Microsoft.Extensions.Logging.LogLevel> Levels { get; } = [];

        public List<LogEntry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) {
            Levels.Add(logLevel);
            var pairs = state as IReadOnlyList<KeyValuePair<string, object?>> ?? Array.Empty<KeyValuePair<string, object?>>();
            Entries.Add(new LogEntry(logLevel, exception, pairs.ToDictionary(p => p.Key, p => p.Value)));
        }
    }

    [Test]
    [Description("Run of a call that returns a value is a success result carrying that same instance")]
    public void Run_Value_IsSuccess()
    {
        var payload = new Payload("sync");

        var result = ToolCall.Run<Payload>("test_tool", NullLogger.Instance, () => payload);

        Assert.That(result.IsError, Is.False);
        Assert.That(result.SuccessData, Is.SameAs(payload));
    }

    [Test]
    [Description("Run of a call that throws a ResultErrorException returns the carried ResultError instance unchanged")]
    public void Run_CarriedError_ReturnsSameInstance()
    {
        var error = new ResultError(FailureCode.NotFound, "carried error message");

        var result = ToolCall.Run<string>("test_tool", NullLogger.Instance, () => throw new ResultErrorException(error));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData, Is.SameAs(error));
    }

    [Test]
    [Description("A ResultErrorException thrown through RunAsync is returned without being logged as an error")]
    public async Task RunAsync_CarriedError_IsNotLoggedAsError()
    {
        var logger = new RecordingLogger();
        var error = new ResultError(FailureCode.NotFound, "carried error message");

        var result = await ToolCall.RunAsync<string>("test_tool", logger, () => throw new ResultErrorException(error));

        Assert.That(result.IsError, Is.True);
        Assert.That(logger.Levels, Does.Not.Contain(Microsoft.Extensions.Logging.LogLevel.Error));
    }

    [Test]
    [Description("A call that returns a result envelope instead of a payload is reported as an Exception error")]
    public async Task RunAsync_EnvelopePayload_IsError()
    {
        var result = await ToolCall.RunAsync<SentinelCallToolResult<string>>(
            "test_tool",
            NullLogger.Instance,
            () => Task.FromResult(SentinelCallToolResult<string>.Ok("inner")));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Exception));
    }

    [Test]
    [Description("Hints carried by a payload are lifted onto the result envelope as the same list instance")]
    public async Task RunAsync_PayloadHints_AreOnEnvelope()
    {
        var hints = new List<ResponseHint> { new(ResponseHintKind.Caveat, "hint text") };
        var payload = new HintedPayload(hints);

        var result = await ToolCall.RunAsync<HintedPayload>("test_tool", NullLogger.Instance, () => Task.FromResult(payload));

        Assert.That(result.IsError, Is.False);
        Assert.That(result.Hints, Is.SameAs(hints));
    }

    private static async Task InvokeEntryPointAsync(string entryPoint, Microsoft.Extensions.Logging.ILogger logger, Exception toThrow)
    {
        switch (entryPoint)
        {
            case "RunAsync":
                await ToolCall.RunAsync<string>("test_tool", logger, () => throw toThrow);
                break;
            case "Run":
                ToolCall.Run<string>("test_tool", logger, () => throw toThrow);
                break;
            case "RunPagedAsync":
                await ToolCall.RunPagedAsync<string>("test_tool", logger, () => throw toThrow);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(entryPoint), entryPoint, null);
        }
    }

    [Test]
    [TestCase("RunAsync")]
    [TestCase("Run")]
    [TestCase("RunPagedAsync")]
    [Description("An expected SentinelException-family failure is logged once at Information with the exception, the tool name and the throwing assembly as Source")]
    public async Task FamilyError_LogsBelowErrorWithItsSource(string entryPoint)
    {
        var logger = new RecordingLogger();
        var thrown = new NotFoundException("no such target");

        await InvokeEntryPointAsync(entryPoint, logger, thrown);

        Assert.That(logger.Entries, Has.Count.EqualTo(1));
        var logged = logger.Entries[0];
        Assert.That(logged.Level, Is.EqualTo(Microsoft.Extensions.Logging.LogLevel.Information));
        Assert.That(logged.Thrown, Is.SameAs(thrown));
        Assert.That(logged.State["Tool"], Is.EqualTo("test_tool"));
        Assert.That(logged.State["Source"], Is.EqualTo(typeof(ToolCallTests).Assembly.GetName().Name));
    }

    [Test]
    [TestCase("RunAsync")]
    [TestCase("Run")]
    [TestCase("RunPagedAsync")]
    [Description("An unexpected exception is logged once at Error with the exception, the tool name and the throwing assembly as Source")]
    public async Task UnexpectedException_LogsAtError(string entryPoint)
    {
        var logger = new RecordingLogger();
        var thrown = new InvalidOperationException("unexpected");

        await InvokeEntryPointAsync(entryPoint, logger, thrown);

        Assert.That(logger.Entries, Has.Count.EqualTo(1));
        var logged = logger.Entries[0];
        Assert.That(logged.Level, Is.EqualTo(Microsoft.Extensions.Logging.LogLevel.Error));
        Assert.That(logged.Thrown, Is.SameAs(thrown));
        Assert.That(logged.State["Tool"], Is.EqualTo("test_tool"));
        Assert.That(logged.State["Source"], Is.EqualTo(typeof(ToolCallTests).Assembly.GetName().Name));
    }
}
