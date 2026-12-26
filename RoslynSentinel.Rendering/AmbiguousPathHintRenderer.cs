using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Rendering;

/// <summary>
/// Renders <see cref="AmbiguousPathHint"/> into one repeat of the caller's own call per candidate, with the argument that held the
/// bare name set to that candidate's path. Records a pending reason when no argument of the call is known to hold the name.
/// </summary>
public sealed class AmbiguousPathHintRenderer : FactRenderer<AmbiguousPathHint>
{
    /// <summary>Pending reason when the call is unknown or none of its arguments holds the bare name.</summary>
    public const string NoArgumentPendingReason = "no argument of the call holds the ambiguous file name, so no repeat call can be built";

    /// <summary>One sample: a bare name with two candidates (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<AmbiguousPathHint> SampleFacts =>
    [
        new("Sample.cs", [@"C:\repo\A\Sample.cs", @"C:\repo\B\Sample.cs"]),
    ];

    /// <inheritdoc />
    protected override IReadOnlyList<ResponseHint> Render(AmbiguousPathHint fact, RenderContext context)
    {
        var hints = new List<ResponseHint>();
        foreach (var candidate in fact.CandidatePaths)
        {
            var set = ArgumentsNaming(context, fact.RequestedName, candidate);
            if (set.Count == 0)
            {
                break;
            }

            var hint = CallBuilder.SameCall(context, RetryInputsHintRenderer.Purpose, set, []);
            if (hint is not null)
            {
                hints.Add(hint);
            }
        }

        if (hints.Count == 0)
        {
            NextSteps.Pending(context, NoArgumentPendingReason);
        }

        return hints;
    }

    // The arguments to change: every one holding exactly the name (also inside an array or object, as in a batch edit); failing that,
    // the single top-level string whose file name is the name (a path that does not exist, read as its bare name).
    private static Dictionary<string, string> ArgumentsNaming(RenderContext context, string name, string candidate)
    {
        var set = new Dictionary<string, string>(StringComparer.Ordinal);
        if (context.CallArguments is null)
        {
            return set;
        }

        var arguments = context.CallArguments.Where(pair => pair.Key != "reason").ToList();
        foreach (var (key, value) in arguments)
        {
            if (value.ValueKind == JsonValueKind.String)
            {
                if (Holds(value.GetString()!, name))
                {
                    set[key] = candidate;
                }
            }
            else if (value.ValueKind is JsonValueKind.Array or JsonValueKind.Object)
            {
                var node = JsonNode.Parse(value.GetRawText())!;
                if (Replace(node, name, candidate))
                {
                    set[key] = node.ToJsonString();
                }
            }
        }

        if (set.Count > 0)
        {
            return set;
        }

        var byFileName = arguments
            .Where(pair => pair.Value.ValueKind == JsonValueKind.String && Holds(Path.GetFileName(pair.Value.GetString()!), name))
            .Select(pair => pair.Key)
            .ToList();
        if (byFileName is [var only])
        {
            set[only] = candidate;
        }

        return set;
    }

    private static bool Holds(string value, string name) => string.Equals(value.Trim(), name, StringComparison.OrdinalIgnoreCase);

    private static bool Replace(JsonNode node, string name, string candidate)
    {
        var children = node switch
        {
            JsonObject obj => obj.Select(pair => (Child: pair.Value, Set: (Action<string>)(path => obj[pair.Key] = path))).ToList(),
            JsonArray array => array.Select((child, index) => (Child: child, Set: (Action<string>)(path => array[index] = path))).ToList(),
            _ => [],
        };

        var replaced = false;
        foreach (var (child, set) in children)
        {
            if (child is JsonValue value && value.TryGetValue<string>(out var text))
            {
                if (Holds(text, name))
                {
                    set(candidate);
                    replaced = true;
                }
            }
            else if (child is not null)
            {
                replaced |= Replace(child, name, candidate);
            }
        }

        return replaced;
    }
}
