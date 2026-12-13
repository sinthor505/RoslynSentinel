using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Advanced.Data;

public record PathDrivenTestReport(
    string MethodName,
    FilePathWrapper FilePath,
    string ClassName,
    int PathCount,
    List<PathDrivenTestCase> TestCases,
    string GeneratedTestCode,
    string Note = "Generated stubs are starting points - input constraints are inferred heuristically and may not precisely trigger each intended path.");
