using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Services.Core;

/// <summary>Renders a result's engine hint facts into its text. Returns the same instance when there are no facts.</summary>
public interface IResultHintApplier<TResult> where TResult : IHasEngineHints
{
    TResult ApplyHints(TResult result);
}
