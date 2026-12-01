namespace RoslynSentinel.Common;

public record LargeTypeReport(FilePathWrapper FilePath, string TypeName, int LineCount);
