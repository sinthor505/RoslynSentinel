using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Core.Navigation;

public record ReferenceInfo(
    FilePathWrapper FilePath,
    int Line,
    int Column,
    string Preview
);
