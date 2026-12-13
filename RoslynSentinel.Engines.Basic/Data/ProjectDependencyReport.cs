namespace RoslynSentinel.Engines.Basic.Data;

public record ProjectDependencyReport(
    List<string> ProjectReferences,
    List<string> PackageReferences
);

