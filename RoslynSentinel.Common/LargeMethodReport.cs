namespace RoslynSentinel.Common;

public record LargeMethodReport(FilePathWrapper FilePath, string TypeName, string MethodName, int LineCount);
