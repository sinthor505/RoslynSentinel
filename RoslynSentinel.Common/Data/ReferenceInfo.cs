using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Common.Data;

public record ReferenceInfo(
    FilePathWrapper FilePath,
    int Line,
    int Column,
    string Preview
);
