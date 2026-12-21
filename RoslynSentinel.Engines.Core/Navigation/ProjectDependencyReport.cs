namespace RoslynSentinel.Engines.Core.Navigation;

public record ProjectDependencyReport(
    List<string> ProjectReferences,
    List<string> PackageReferences
);

