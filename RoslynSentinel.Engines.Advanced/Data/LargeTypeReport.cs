using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Advanced.Data;

public record LargeTypeReport(FilePathWrapper FilePath, string TypeName, int LineCount);
