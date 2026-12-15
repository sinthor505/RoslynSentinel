namespace RoslynSentinel.Common.Lookup;

/// <summary>One same-named symbol that made a by-name lookup ambiguous. The wire carries the rendered fields (Symbol, Location, Call) and Kind; FilePath, Line and the descriptive fields stay in-process (Location states the first two). Counted=false marks a candidate dropped by narrowing (e.g. an interface member). ContainingType is null when there is none; a top-level type carries IsTopLevel and ContainingNamespace instead.</summary>
public sealed record AmbiguousCandidate([property: System.Text.Json.Serialization.JsonIgnore] string FilePath, [property: System.Text.Json.Serialization.JsonIgnore] int Line, string Kind, [property: System.Text.Json.Serialization.JsonIgnore] string Signature, [property: System.Text.Json.Serialization.JsonIgnore] string? ContainingType, [property: System.Text.Json.Serialization.JsonIgnore] string ContextSnippet, [property: System.Text.Json.Serialization.JsonIgnore] string? LineBefore, [property: System.Text.Json.Serialization.JsonIgnore] bool Counted)
{
    /// <summary>The wire form of <see cref="Counted"/>: written only when false.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("counted")]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? CountedOnWire => Counted ? null : false;

    /// <summary>True for a type declared outside any other type.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsTopLevel { get; init; }

    /// <summary>Namespace of a top-level type; null for any other candidate and for the global namespace.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? ContainingNamespace { get; init; }

    /// <summary>Names of the projects that declare or see this candidate when the same name is declared in more than one project; null otherwise and omitted from the wire.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? ProjectNames { get; init; }

    /// <summary>Selector values verified to pick exactly this row; in-process only, rendered at the tool boundary.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<RoslynSentinel.Common.Resolution.CandidateSelection>? Selections { get; init; }

    /// <summary>The rendered symbol name; omitted from the wire when null.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Symbol { get; init; }

    /// <summary>Where the candidate is declared, as path:line (the path alone when the line is unknown).</summary>
    public string Location => Line > 0 ? $"{FilePath}:{Line}" : FilePath;

    /// <summary>The exact retry call for this row; omitted from the wire when null.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Call { get; init; }

    /// <summary>Whether <see cref="Call"/> selects exactly this row; omitted from the wire when null.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? Selects { get; init; }
}
