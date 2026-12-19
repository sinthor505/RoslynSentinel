using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Analysis;

public record ThrowSiteInfo(FilePathWrapper FilePath, int Line, int Column, string ExceptionType, string ContainingMethod, bool IsInCatch, string? MessageLiteral);
