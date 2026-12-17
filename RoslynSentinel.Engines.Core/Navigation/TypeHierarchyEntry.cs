namespace RoslynSentinel.Engines.Core.Navigation;

public record TypeHierarchyEntry(
    string TypeName,
    string? FilePath,
    int? Line,
    string Kind
);
