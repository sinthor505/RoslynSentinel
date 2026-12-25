using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Advanced.Data;

public record PathDrivenTestReport(
    string MethodName,
    FilePathWrapper FilePath,
    string ClassName,
    int PathCount,
    List<PathDrivenTestCase> TestCases,
    string GeneratedTestCode);
