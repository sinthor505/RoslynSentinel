using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Advanced.Data;

public record DeadCodeReport(FilePathWrapper FilePath, string SymbolName, int Line, int Column, string Type);
