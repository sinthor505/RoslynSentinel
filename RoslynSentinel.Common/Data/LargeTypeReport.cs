using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Common.Data;

public record LargeTypeReport(FilePathWrapper FilePath, string TypeName, int LineCount);
