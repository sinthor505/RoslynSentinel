using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Common.Data;

public record CodeInventoryReport(
    FilePathWrapper FilePath,
    List<string> Namespaces,
    List<string> Classes,
    List<string> Interfaces,
    List<string> Methods,
    List<string> Properties
);
