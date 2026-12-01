namespace RoslynSentinel.Common;

public record DeadCodeReport(FilePathWrapper FilePath, string SymbolName, int Line, int Column, string Type);
