namespace RoslynSentinel.Engines.Basic.Data;

public record TypeHierarchyEntry(
    string TypeName,
    string? FilePath,
    int? Line,
    string Kind
);
