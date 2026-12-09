namespace RoslynSentinel.Common;

/// <summary>One same-named symbol that made a by-name lookup ambiguous; retry with FilePath + ContextSnippet (+ LineBefore when present). Counted=false marks a candidate dropped by narrowing (e.g. an interface member); FilePath alone selects it. ContainingType is null when there is none; a top-level type carries IsTopLevel and ContainingNamespace instead.</summary>
public sealed record AmbiguousCandidate(string FilePath, int Line, string Kind, string Signature, [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ContainingType, string ContextSnippet, string? LineBefore, bool Counted)
{
    /// <summary>True for a type declared outside any other type; omitted from the wire otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsTopLevel { get; init; }

    /// <summary>Namespace of a top-level type; null for any other candidate and for the global namespace.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ContainingNamespace { get; init; }

    /// <summary>Names of the projects that declare or see this candidate when the same name is declared in more than one project; null otherwise and omitted from the wire.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? ProjectNames { get; init; }
}
