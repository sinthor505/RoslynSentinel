namespace RoslynSentinel.Common.EngineHints;

/// <summary>A fact rendered only when no other fact of the call rendered a hint.</summary>
public interface IFallbackHint : IEngineHint
{
    /// <summary>False when the reporter wants this fact rendered in its place beside the other facts of the call.</summary>
    bool IsFallback => true;
}
