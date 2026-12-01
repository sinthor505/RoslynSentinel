namespace RoslynSentinel.Common.Data;

public record TypeHierarchyEntry(
    string TypeName,
    string? FilePath,
    int? Line,
    string Kind
);
