using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.RoslynFeatures;

public static class FeatureResultErrors
{
    /// <summary>
    /// Maps a refusal outcome to a <see cref="ResultError"/>. Changed and NoActionOffered are not refusals: passing them is a caller bug
    /// and throws <see cref="ArgumentOutOfRangeException"/>. The message holds facts only (outcome, provider); the offered actions travel
    /// in <see cref="ResultError.StructuredDetail"/>.
    /// </summary>
    public static ResultError ToResultError(FeatureResult result)
    {
        var code = result.Outcome switch
        {
            FeatureOutcome.SelectorNoMatch
                or FeatureOutcome.OptionsRequired
                or FeatureOutcome.UnsupportedChange
                or FeatureOutcome.PathAlreadyExists
                or FeatureOutcome.CaseOnlyRename
                or FeatureOutcome.DivergentLinkedTexts
                or FeatureOutcome.MemberNotFound => FailureCode.TargetIneligible,
            FeatureOutcome.ProviderFailed => FailureCode.ProviderFailed,
            FeatureOutcome.SelectorAmbiguous => FailureCode.Ambiguous,
            FeatureOutcome.ProviderNotFound => FailureCode.NotFound,
            _ => throw new ArgumentOutOfRangeException(nameof(result), result.Outcome, "Not a refusal outcome."),
        };

        var provider = result.Provider is { } key ? $"{key.Kind}/{key.Name}" : "none";
        var message = result.Outcome switch
        {
            FeatureOutcome.SelectorNoMatch or FeatureOutcome.SelectorAmbiguous
                => $"Outcome {result.Outcome} for provider {provider}: the action selector matched {(result.Outcome == FeatureOutcome.SelectorNoMatch ? "no" : "several")} offered actions. The offered actions are in StructuredDetail, each usable as a retry selector.",
            FeatureOutcome.ProviderNotFound
                => $"Outcome {result.Outcome}: provider {provider} is not registered in the Roslyn feature host.",
            _ => $"Outcome {result.Outcome} for provider {provider}.",
        };

        IReadOnlyList<object>? offers = result.Offers.Count > 0 ? result.Offers.Cast<object>().ToList() : null;
        return new ResultError(code, message, StructuredDetail: offers);
    }
}
