using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Advanced.Data;

public record AsyncSafetyReport(FilePathWrapper FilePath, string MethodName, string Reason);
