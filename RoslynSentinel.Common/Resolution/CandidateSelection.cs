namespace RoslynSentinel.Common.Resolution;

/// <summary>Selector values verified to pick exactly one candidate row. In-process only; never serialized.</summary>
public sealed record CandidateSelection
{
    /// <summary>Type that holds the candidate; null when the retry does not need it.</summary>
    public string? ContainerName { get; init; }

    /// <summary>Value for the tool's name parameter, with a signature for overloads (<c>Run(int)</c>).</summary>
    public string? Name { get; init; }

    /// <summary>Source line that picks the candidate; null when the retry does not need it.</summary>
    public string? ContextSnippet { get; init; }

    /// <summary>Source line before the one that picks the candidate; null when the retry does not need it.</summary>
    public string? LineBefore { get; init; }

    /// <summary>Value for <c>preferredTarget</c>; null when the retry does not need it.</summary>
    public string? PreferredTarget { get; init; }

    /// <summary>Value for <c>symbolKind</c>; null when the retry does not need it.</summary>
    public string? SymbolKind { get; init; }

    /// <summary>Value for <c>lineNumber</c>; null when the retry does not need it.</summary>
    public int? LineNumber { get; init; }

    /// <summary>Set only when the retry must name the row's own file.</summary>
    public string? FilePath { get; init; }
}
