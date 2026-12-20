using System.Collections.Generic;
using System.Text.Json;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Migration;
using RoslynSentinel.Tools.Advanced;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="AsyncMigrationHint"/> into the call, or the sentence, for the next migration step.</summary>
public sealed class AsyncMigrationHintRenderer : FactRenderer<AsyncMigrationHint>
{
    /// <summary>Purpose text for the AddCancellationToken call.</summary>
    public const string AddCancellationTokenPurpose =
        "to add a CancellationToken parameter to the existing overload; removing that overload and repeating the call is the other route.";

    /// <summary>One sample per key.</summary>
    protected override IReadOnlyList<AsyncMigrationHint> SampleFacts =>
    [
        new AsyncMigrationHint(AsyncMigrationHintKey.AddCancellationToken, FilePath: "Sample.cs", MethodName: "RunAsync"),
    ];

    /// <summary>
    /// Renders the AddCancellationToken call when the file and method are known, else the sentence naming its input; empty
    /// when the tool is not callable.
    /// </summary>
    /// <param name="fact">The migration fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(AsyncMigrationHint fact, RenderContext context)
    {
        if (!context.IsCallable(AddCancellationTokenCallArgs.ToolName))
        {
            return [];
        }

        if (fact.FilePath is null || fact.MethodName is null)
        {
            var text = $"{AddCancellationTokenCallArgs.ToolName} adds a CancellationToken parameter to an async method that lacks one; "
                + "its targets entries take filePath and methodNames.";
            return [new ResponseHint(ResponseHintKind.Caveat, text)];
        }

        var targets = JsonSerializer.Serialize(
            new[] { new BatchTarget { FilePath = fact.FilePath, MethodNames = [fact.MethodName] } },
            JsonSerializerOptions.Web);
        var hint = CallBuilder.Call(context, AddCancellationTokenPurpose, AddCancellationTokenCallArgs.Targets(targets));
        return hint is null ? [] : [hint];
    }
}
