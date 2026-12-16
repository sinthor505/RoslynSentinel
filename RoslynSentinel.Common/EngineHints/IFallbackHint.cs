namespace RoslynSentinel.Common.EngineHints;

/// <summary>A fact rendered only when no other fact of the call rendered a hint.</summary>
public interface IFallbackHint : IEngineHint
{
}
