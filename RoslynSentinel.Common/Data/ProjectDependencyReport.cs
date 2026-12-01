namespace RoslynSentinel.Common.Data;

public record ProjectDependencyReport(
    List<string> ProjectReferences,
    List<string> PackageReferences
);

