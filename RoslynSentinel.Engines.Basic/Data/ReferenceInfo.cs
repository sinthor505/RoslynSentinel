using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Basic.Data;

public record ReferenceInfo(
    FilePathWrapper FilePath,
    int Line,
    int Column,
    string Preview
);
