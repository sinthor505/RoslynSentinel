using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Common.Data;

public record AsyncSafetyReport(FilePathWrapper FilePath, string MethodName, string Reason);
