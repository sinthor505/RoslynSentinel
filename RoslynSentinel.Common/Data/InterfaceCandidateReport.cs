using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Common.Data;

public record InterfaceCandidateReport(FilePathWrapper FilePath, string ClassName, List<string> PublicMethods);
