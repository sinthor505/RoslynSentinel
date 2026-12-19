using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Analysis;

public record CodeInventoryReport(
    FilePathWrapper FilePath,
    List<string> Namespaces,
    List<string> Classes,
    List<string> Interfaces,
    List<string> Methods,
    List<string> Properties
);
