namespace RoslynSentinel.Common;

public record InterfaceCandidateReport(FilePathWrapper FilePath, string ClassName, List<string> PublicMethods);
