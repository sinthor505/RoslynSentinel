namespace RoslynSentinel.Common.EngineHints;

/// <summary>
/// Marks a tool payload that carries typed advice for the caller. <c>ToolCall</c> lifts
/// <see cref="ResponseHints"/> onto the result envelope's <c>Hints</c>, kept apart from the payload.
/// </summary>
public interface IHasResponseHints
{
    /// <summary>The advice for the caller; null or empty when there is none.</summary>
    IReadOnlyList<ResponseHint>? ResponseHints { get; }
}
