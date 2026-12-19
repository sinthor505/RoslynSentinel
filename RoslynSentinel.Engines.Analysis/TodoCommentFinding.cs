using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Analysis;

public record TodoCommentFinding(FilePathWrapper FilePath, int Line, string Kind, string Text);
