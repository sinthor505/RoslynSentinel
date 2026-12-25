using RoslynSentinel.Common.ToolSurface;

namespace RoslynSentinel.Engines.BuildTest;

/// <summary>Which child server flag chooses a test instance's tool surface.</summary>
public enum TestInstanceSurfaceKind
{
    Toolset,
    Tools,
    LegacyMode
}

/// <summary>The tool surface a test instance is launched with.</summary>
/// <param name="Kind">The flag the value goes to.</param>
/// <param name="Value">A comma-separated list of shipped toolset names or of tool or class names, or a legacy mode string.</param>
public sealed record TestInstanceSurface(TestInstanceSurfaceKind Kind, string Value)
{
    /// <summary>The surface for a launch: the caller's <paramref name="toolset"/> or <paramref name="tools"/>; with neither,
    /// the parent's shipped toolset, else its legacy mode, else claude-lean.</summary>
    public static TestInstanceSurface ForLaunch(string? toolset, string? tools, string? parentToolset, ToolSurfaceSource? parentSource, string? parentModeArg)
    {
        if (!string.IsNullOrWhiteSpace(toolset))
        {
            return new TestInstanceSurface(TestInstanceSurfaceKind.Toolset, toolset.Trim());
        }

        if (!string.IsNullOrWhiteSpace(tools))
        {
            return new TestInstanceSurface(TestInstanceSurfaceKind.Tools, tools.Trim());
        }

        if (parentSource == ToolSurfaceSource.Shipped && !string.IsNullOrWhiteSpace(parentToolset))
        {
            return new TestInstanceSurface(TestInstanceSurfaceKind.Toolset, parentToolset);
        }

        // TODO: LegacyMode pass-through for a parent started with --mode; remove with the legacy flags (JSON toolsets P4).
        return string.IsNullOrWhiteSpace(parentModeArg)
            ? new TestInstanceSurface(TestInstanceSurfaceKind.Toolset, ToolSurfaceNames.ClaudeLean)
            : new TestInstanceSurface(TestInstanceSurfaceKind.LegacyMode, parentModeArg);
    }

    /// <summary>The <c>mode</c> a launch result reports; null unless the child got <c>--mode</c>.</summary>
    public string? ReportedMode => Kind == TestInstanceSurfaceKind.LegacyMode ? Value : null;

    /// <summary>The <c>toolset</c> a launch result reports. A tools list is the child's inline toolset.</summary>
    public string? ReportedToolset => Kind switch
    {
        TestInstanceSurfaceKind.Toolset => Value,
        TestInstanceSurfaceKind.Tools => ToolSurfaceNames.Inline,
        _ => null,
    };
}

/// <summary>How <c>McpServerControl(LaunchTestInstance)</c> obtains the server binary: Auto reuses the throwaway
/// build output when it is newer than every server source file and rebuilds otherwise; Always rebuilds; Skip
/// never builds and fails when there is no output.</summary>
public enum TestInstanceBuildMode
{
    Auto,
    Always,
    Skip
}

/// <summary>Where the launched server binary came from. The wire payload is rendered as JSON text by the
/// string-returning McpServerControl tool, so it carries no IOperationResult status.</summary>
/// <param name="OutputPath">Directory holding RoslynSentinel.Server.Advanced.dll.</param>
/// <param name="BuildTimeUtc">Write time of the server dll.</param>
/// <param name="GitSha">Short HEAD sha of the solution's repository; null when git is unavailable.</param>
/// <param name="IsDirty">True when server folders have uncommitted changes (the build may include them); null when unknown.</param>
/// <param name="Rebuilt">True when this launch ran a build; false when an existing output was reused.</param>
public sealed record TestInstanceBuildSource(string OutputPath, DateTime BuildTimeUtc, string? GitSha, bool? IsDirty, bool Rebuilt);

/// <summary>Files a test instance writes. Read them when a request fails or the instance misbehaves.</summary>
/// <param name="Stdout">Captured stdout of the child process.</param>
/// <param name="Stderr">Captured stderr of the child process.</param>
/// <param name="ServerLogDir">The child's own Serilog directory (inside its working directory).</param>
public sealed record TestInstanceLogPaths(string Stdout, string Stderr, string ServerLogDir);

/// <summary>Paste-ready PowerShell requests for driving a test instance out of band.</summary>
/// <param name="Note">One sentence: why raw requests are used and how to stop the instance.</param>
/// <param name="ToolsList">A tools/list request.</param>
/// <param name="ToolsCall">A tools/call request (McpServerStatus with a reason argument).</param>
public sealed record TestInstanceHowToCall(string Note, string ToolsList, string ToolsCall);

/// <summary>The McpServerControl(LaunchTestInstance) payload.</summary>
public sealed record LaunchedTestInstance(
    string Url,
    int Pid,
    string? Mode,
    string SolutionPath,
    string WorkingDir,
    TestInstanceBuildSource BuildSource,
    TestInstanceLogPaths LogPaths,
    TestInstanceHowToCall HowToCall,
    string? Toolset = null) : RoslynSentinel.Common.EngineHints.IHasFacts
{
    /// <summary>Facts the launcher reports for the renderer; never serialized (the marshaller reads them off SuccessData).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<RoslynSentinel.Common.EngineHints.IEngineHint> Facts { get; init; } = [];
}

/// <summary>One row of ListTestInstances (and the element StopTestInstance reports).</summary>
/// <param name="IsAlive">False when the process has exited; such rows are reported once and then pruned.</param>
public sealed record RunningTestInstance(
    int Pid,
    string Url,
    string? Mode,
    string SolutionPath,
    string WorkingDir,
    DateTime StartedUtc,
    double UptimeSeconds,
    string ExePath,
    bool IsAlive,
    string? Toolset = null);
