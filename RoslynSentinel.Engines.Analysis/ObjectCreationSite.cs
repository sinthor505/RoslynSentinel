using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Analysis;

public record ObjectCreationSite(FilePathWrapper FilePath, int Line, int Column, string TypeName, string ContainingMethod, int ArgumentCount);
