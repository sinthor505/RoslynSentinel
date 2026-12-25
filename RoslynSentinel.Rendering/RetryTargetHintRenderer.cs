using System.Text.Json;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Resolution;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>
/// Renders <see cref="RetryTargetHint"/> into the caller's own call for the corrected target, else into a symbol search for the target's name.
/// The result never names a tool that is not callable in the active toolset.
/// </summary>
public sealed class RetryTargetHintRenderer : FactRenderer<RetryTargetHint>
{
    /// <summary>Purpose text for the caller's own call repeated with the corrected target.</summary>
    public const string RepeatPurpose = "to repeat your call for the target that was probably meant.";

    /// <summary>Purpose text for the symbol search used when the caller's own call cannot be repeated.</summary>
    public const string SearchPurpose = TargetNotFoundHintRenderer.SymbolPurpose;

    /// <summary>One sample fact: a selection by name alone.</summary>
    protected override IReadOnlyList<RetryTargetHint> SampleFacts =>
    [
        new(new CandidateSelection { Name = "Sample" }),
    ];

    /// <inheritdoc />
    protected override IReadOnlyList<ResponseHint> Render(RetryTargetHint fact, RenderContext context)
    {
        var arguments = RepeatedArguments(fact, context);
        if (arguments is not null && !IsSameCall(arguments, context.CallArguments!))
        {
            return [new ResponseHint(ResponseHintKind.NextCall, RepeatPurpose) { Tool = context.ToolName!, Arguments = arguments }];
        }

        var search = CallBuilder.Call(
            context,
            SearchPurpose,
            SearchCallArgs.Mode(TargetNotFoundHintRenderer.SymbolMode),
            SearchCallArgs.Query(fact.Selection.Name!));
        return search is null ? [] : [search];
    }

    // The arguments of the caller's own call with the target corrected; null when the call cannot be repeated.
    private static IReadOnlyDictionary<string, string>? RepeatedArguments(RetryTargetHint fact, RenderContext context)
    {
        var toolName = context.ToolName;
        if (string.IsNullOrEmpty(toolName) || context.CallArguments is null || !context.IsCallable(toolName))
        {
            return null;
        }

        if (fact.FailedValue is null)
        {
            var selected = CandidateCallRenderer.SelectingArguments([fact.Selection], toolName, context.CallArguments);
            return selected?.Where(pair => pair.Key != "reason").ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        }

        if (fact.CorrectedValue is null)
        {
            return null;
        }

        var kept = Keep(context.CallArguments);
        var matches = kept.Where(pair => pair.Value == fact.FailedValue).Select(pair => pair.Key).ToList();
        if (matches is not [var target])
        {
            return null;
        }

        kept[target] = fact.CorrectedValue;
        return kept;
    }

    // The arguments a repeated call keeps: every original argument except the reason and null values.
    private static Dictionary<string, string> Keep(IReadOnlyDictionary<string, JsonElement> original)
    {
        var kept = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in original)
        {
            if (name == "reason" || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            {
                continue;
            }

            kept[name] = ArgumentText(value);
        }

        return kept;
    }

    private static bool IsSameCall(IReadOnlyDictionary<string, string> arguments, IReadOnlyDictionary<string, JsonElement> original)
    {
        var kept = Keep(original);
        return kept.Count == arguments.Count && kept.All(pair => arguments.TryGetValue(pair.Key, out var value) && value == pair.Value);
    }

    // The same rule as CandidateCallRenderer.ArgumentText: a string's value, else the raw text.
    private static string ArgumentText(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();
}
