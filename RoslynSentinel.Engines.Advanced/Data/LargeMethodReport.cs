using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Advanced.Data;

public record LargeMethodReport(FilePathWrapper FilePath, string TypeName, string MethodName, int LineCount);
