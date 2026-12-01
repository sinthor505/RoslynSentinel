namespace RoslynSentinel.Common;

public record ReferenceInfo(
    FilePathWrapper FilePath,
    int Line,
    int Column,
    string Preview
);
