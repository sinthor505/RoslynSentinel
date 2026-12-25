using System.Reflection;
using System.Text.Json;

using Microsoft.Extensions.Logging;

using ModelContextProtocol;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Resolution;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class SelectionNoteTests
{
    private const string CallId = "a76e9f1c";

    private static readonly MethodInfo AnyMethod = typeof(SelectionNoteTests).GetMethod(nameof(AnyMethodTarget), BindingFlags.NonPublic | BindingFlags.Static)!;

    [TearDown]
    public void TearDown() => OperationContext.Set(null);

    private static void AnyMethodTarget()
    {
    }

    private sealed record Picked(SelectionFact? Selection, List<OtherDataItem>? OtherData = null) : ISelectionResult, IOtherDataResult
    {
        public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    private static SelectionFact Fact()
    {
        var other = new AmbiguousCandidate("C:/x/A.cs", 7, "class", "class Box<T>", "", "class Box<T>", null, true)
        {
            Selections = [new CandidateSelection { Name = "Box<T>" }],
        };
        var trace = ResolutionTrace.Create("path", "name=Box", 2, ResolutionOutcomes.Resolved, SelectionRules.Arity);
        return new SelectionFact("Ns.Box", SelectionRules.Arity, [other], trace);
    }

    private static ToolCallContext StartCall()
    {
        var context = new ToolCallContext(null, null, "GetTypeInfo", null, 0)
        {
            Arguments = new Dictionary<string, JsonElement> { ["typeName"] = JsonSerializer.SerializeToElement("Box") },
        };
        OperationContext.Set(context);
        return context;
    }

    private static async Task<object?> MarshalAsync(CapturingLogger<ToolResultMarshaller> logger, object result)
    {
        var marshaller = new RenderingResultMarshaller(
            new ToolResultMarshaller(logger, () => null, () => ResultMarshallerMode.Passthrough),
            new FactRenderDispatcher(Array.Empty<IFactRenderer>()),
            null);
        return await marshaller.MarshalAsync("GetTypeInfo", AnyMethod, result, typeof(object), McpJsonUtilities.DefaultOptions, TestContext.CurrentContext.CancellationToken);
    }

    [Test]
    public async Task Pick_AddsANoteWithTheRetryCall()
    {
        StartCall();

        var wire = (string)(await MarshalAsync(new CapturingLogger<ToolResultMarshaller>(), SentinelCallToolResult<object>.Ok(new Picked(Fact()))))!;

        using var document = JsonDocument.Parse(wire);
        var note = document.RootElement.GetProperty("successData").GetProperty("otherData")[0];
        Assert.That(note.GetProperty("source").GetString(), Is.EqualTo(OtherDataItem.Sources.Resolution));
        Assert.That(note.GetProperty("message").GetString(), Does.Contain("Ns.Box"));
        var hint = document.RootElement.GetProperty("hints")[0];
        Assert.That(hint.GetProperty("tool").GetString(), Is.EqualTo("GetTypeInfo"));
        Assert.That(hint.GetProperty("arguments").GetProperty("typeName").GetString(), Is.EqualTo("Box<T>"));
    }

    // The log line's wording is the behaviour under test: tool name, call id and outcome must be greppable.
    [Test]
    [Category("MessageTextSubject")]
    public async Task Pick_LogsTheTraceWithToolNameAndCallId()
    {
        StartCall().AssignOperationId(CallId);
        var logger = new CapturingLogger<ToolResultMarshaller>();

        await MarshalAsync(logger, SentinelCallToolResult<object>.Ok(new Picked(Fact())));

        var entry = logger.Entries.Single(e => e.Level == LogLevel.Information);
        Assert.That(entry.Message, Does.Contain("GetTypeInfo").And.Contain(CallId).And.Contain(ResolutionOutcomes.Resolved));
    }

    [Test]
    public async Task ReturnedError_LogsItsTraceAndAddsNoNote()
    {
        StartCall();
        var logger = new CapturingLogger<ToolResultMarshaller>();
        var error = new ResultError(FailureCode.Ambiguous, "two") { Trace = Fact().Trace };

        var wire = (string)(await MarshalAsync(logger, SentinelCallToolResult<object>.Fail(error)))!;

        Assert.That(wire, Does.Not.Contain("otherData"));
        Assert.That(logger.Entries.Count(e => e.Level == LogLevel.Information), Is.EqualTo(1));
    }

    [Test]
    public void DroppedItems_LogAWarning()
    {
        var logger = new CapturingLogger<ToolResultMarshaller>();
        IErrorItemsEnvelope envelope = SentinelCallToolResult<object>.Ok("text");

        var result = envelope.WithAddedErrorItems([new OtherDataItem(OtherDataItem.Sources.Resolution, "note")], logger);

        Assert.That(result, Is.SameAs(envelope));
        Assert.That(logger.Entries.Single().Level, Is.EqualTo(LogLevel.Warning));
    }
}
