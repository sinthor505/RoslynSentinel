using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Protocol;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Modernization;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Services.Advanced.Asyncify;
using RoslynSentinel.Tests.Engines.Advanced;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Advanced;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

public static class RefusalRetryCallAssertions
{
    private static readonly MethodInfo AnyMethod = typeof(RefusalRetryCallAssertions).GetMethod(nameof(AnyMethodTarget), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static void AnyMethodTarget()
    {
    }

    // callArguments is the caller's own call as the server records it on ToolCallContext; a RetryTargetHint renders as that call
    // with the corrected target. Null keeps the call without arguments, as before.
    internal static async Task<JsonDocument> MarshalAsync(object envelope, string toolName = "Member", IReadOnlyDictionary<string, object?>? callArguments = null)
    {
        var marshaller = new RenderingResultMarshaller(
            new ToolResultMarshaller(NullLogger<ToolResultMarshaller>.Instance),
            new FactRenderDispatcher(new IFactRenderer[] { new ReadTargetHintRenderer(), new FieldSplitHintRenderer(), new RetryTargetHintRenderer() }),
            null);
        if (callArguments is not null)
        {
            OperationContext.Set(new ToolCallContext(null, null, toolName, "miss text test", 0)
            {
                Arguments = callArguments.ToDictionary(pair => pair.Key, pair => JsonSerializer.SerializeToElement(pair.Value), StringComparer.Ordinal),
            });
        }

        try
        {
            var wire = await marshaller.MarshalAsync(
                toolName, AnyMethod, envelope, envelope.GetType(), SentinelToolFactory.WireSerializerOptions, CancellationToken.None);
            return JsonDocument.Parse((string)wire!);
        }
        finally
        {
            if (callArguments is not null)
            {
                OperationContext.Set(null);
            }
        }
    }

    internal static JsonElement ReadFileArguments(JsonDocument wire) => CallArguments(wire, "ReadFile");

    internal static JsonElement CallArguments(JsonDocument wire, string tool)
    {
        Assert.That(wire.RootElement.TryGetProperty("hints", out var hints), Is.True, "the response carries no hints");
        var calls = hints.EnumerateArray()
            .Where(hint => hint.TryGetProperty("tool", out var name) && name.GetString() == tool)
            .ToList();
        Assert.That(calls, Has.Count.EqualTo(1));
        return calls[0].GetProperty("arguments");
    }

    // A misspelt-target refusal carries one RetryTargetHint per near name (exactly `candidate` here) and renders it as the
    // caller's own call with the target argument corrected; every other argument is kept as the caller passed it.
    internal static async Task AssertRetryCallAsync(SentinelCallToolResult<object> result, string toolName, string paramName, string path, string wanted, string candidate, string transform)
    {
        Assert.That(
            result.ErrorData!.Facts!.OfType<RetryTargetHint>().Select(hint => (hint.Selection.Name, hint.FailedValue, hint.CorrectedValue)).ToList(),
            Is.EqualTo(new[] { (candidate, wanted, candidate) }));
        using var wire = await MarshalAsync(result, toolName, new Dictionary<string, object?>
        {
            ["reason"] = "miss text test",
            ["filePath"] = path,
            [paramName] = wanted,
            ["transform"] = transform,
        });
        var arguments = CallArguments(wire, toolName);
        Assert.Multiple(() =>
        {
            Assert.That(arguments.GetProperty("filePath").GetString(), Is.EqualTo(path));
            Assert.That(arguments.GetProperty(paramName).GetString(), Is.EqualTo(candidate));
            Assert.That(arguments.GetProperty("transform").GetString(), Is.EqualTo(transform));
        });
    }

}
