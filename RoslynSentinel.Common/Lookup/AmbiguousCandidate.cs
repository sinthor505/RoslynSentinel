namespace RoslynSentinel.Common.Lookup;

/// <summary>One same-named symbol that made a by-name lookup ambiguous. The wire carries the rendered fields (Symbol, Location, Call); the descriptive fields stay in-process. Counted=false marks a candidate dropped by narrowing (e.g. an interface member). ContainingType is null when there is none; a top-level type carries IsTopLevel and ContainingNamespace instead.</summary>
public sealed record AmbiguousCandidate(string FilePath, int Line, string Kind, [property: System.Text.Json.Serialization.JsonIgnore] string Signature, [property: System.Text.Json.Serialization.JsonIgnore] string? ContainingType, [property: System.Text.Json.Serialization.JsonIgnore] string ContextSnippet, [property: System.Text.Json.Serialization.JsonIgnore] string? LineBefore, [property: System.Text.Json.Serialization.JsonIgnore] bool Counted)
{
    // TODO: filePath and line are still on the wire beside location; Q37's wire field list omits them (owner call).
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

    /// <summary>Where the candidate is declared; omitted from the wire when null.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Location { get; init; }

    /// <summary>The exact retry call for this row; omitted from the wire when null.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Call { get; init; }

    /// <summary>Whether <see cref="Call"/> selects exactly this row; omitted from the wire when null.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? Selects { get; init; }
}
