namespace RoslynSentinel.Common;

public record AsyncSafetyReport(FilePathWrapper FilePath, string MethodName, string Reason);
