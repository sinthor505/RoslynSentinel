namespace RoslynSentinel.Server.Advanced;

/// <summary>
/// Structured detail for an off-surface tool error: the tool names the live surface serves, in ordinal order, so the
/// caller can choose a tool it can call. Carried as an item of <c>errorData.structuredDetail</c>.
/// </summary>
/// <param name="ServedTools">The enabled tool names on the live surface, sorted ordinally.</param>
public sealed record ServedToolsDetail(IReadOnlyList<string> ServedTools);
