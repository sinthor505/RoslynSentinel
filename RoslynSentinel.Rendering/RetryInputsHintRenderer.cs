using RoslynSentinel.Services.Basic.Navigation;

namespace RoslynSentinel.Rendering;

/// <summary>
/// Renders <see cref="RetryInputsHint"/> into the caller's own call with the changed inputs. Records a pending reason when the original
/// call or tool name is unknown, so no repeat call can be built.
/// </summary>
public sealed class RetryInputsHintRenderer : FactRenderer<RetryInputsHint>
{
    /// <summary>Purpose text for the caller's own call repeated with the inputs changed.</summary>
    public const string Purpose = "to repeat your call with these inputs changed.";

    /// <summary>Purpose text for the repeated call when the changed call was verified; the {0} slot is the first hit.</summary>
    public const string PurposeWithFirstHit = "to repeat your call with these inputs changed; the first hit is {0}.";

    /// <summary>Pending reason for changed inputs whose original call or tool name is unknown.</summary>
    public const string NoCallPendingReason = "inputs were changed but the original call or tool name is unknown, so no repeat call can be built";

    /// <summary>Two sample facts: a value set with nothing removed, and a removal with a verified first hit.</summary>
    protected override IReadOnlyList<RetryInputsHint> SampleFacts =>
    [
        new(new Dictionary<string, string> { ["exactMatch"] = "false" }, []),
        new(new Dictionary<string, string>(), ["fileGlob"], "Sample.cs"),
    ];

    /// <inheritdoc />
    protected override IReadOnlyList<ResponseHint> Render(RetryInputsHint fact, RenderContext context)
    {
        if (string.IsNullOrEmpty(context.ToolName) || context.CallArguments is null)
        {
            NextSteps.Pending(context, NoCallPendingReason);
            return [];
        }

        var purpose = fact.FirstHit is null ? Purpose : string.Format(PurposeWithFirstHit, fact.FirstHit);
        var hint = CallBuilder.SameCall(context, purpose, fact.Set, fact.Remove);
        return hint is null ? [] : [hint];
    }
}
