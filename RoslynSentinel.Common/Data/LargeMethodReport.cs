using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Common.Data;

public record LargeMethodReport(FilePathWrapper FilePath, string TypeName, string MethodName, int LineCount);
