using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Analysis;

public record AttributeUsageSite(string AttributeName, string[] Attributes, string? SymbolId, string TargetKind, string TargetName, string ContainingType, string? ContainingNamespace, string? ProjectName, FilePathWrapper FilePath, int Line);
