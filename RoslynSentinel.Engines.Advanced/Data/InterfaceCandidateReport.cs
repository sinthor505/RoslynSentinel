using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Advanced.Data;

public record InterfaceCandidateReport(FilePathWrapper FilePath, string ClassName, List<string> PublicMethods);
