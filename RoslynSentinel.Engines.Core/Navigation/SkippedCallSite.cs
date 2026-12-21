using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Core.Navigation;

public record SkippedCallSite(FilePathWrapper FilePath, int LineNumber, string Reason);
