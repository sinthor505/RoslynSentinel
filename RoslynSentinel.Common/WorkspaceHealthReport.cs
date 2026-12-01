using RoslynSentinel.Common.BuildModel;

namespace RoslynSentinel.Common;

/// <summary>
/// Workspace health report from <see cref="MsToolAugmentEngine.GetWorkspaceHealthAsync"/>.
/// Fixes false-negative from standard roslyn-diagnose.
/// </summary>
public record WorkspaceHealthReport(
    bool IsOperational,
    bool HasLoadedSolution,
    string? LoadedSolutionPath,
    int ProjectCount,
    int DocumentCount,
    List<string> LoadErrors,
    string Summary,
    int StaleDocumentCount = 0,
    bool RequiresReload = false,
    List<string>? SampleStaleFiles = null,
    BuildResult? BuildVerification = null,
    bool IsFreshStartup = false,
    DateTime? ServerStartedUtc = null);
