using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Basic;

public record SkippedCallSite(FilePathWrapper FilePath, int LineNumber, string Reason);
