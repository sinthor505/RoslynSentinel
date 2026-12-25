using System.ComponentModel;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Telemetry;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Git;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced.Lifecycle;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.CallGuards;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Server.Advanced.ServerControl;

// Carries [McpServerToolType] so every reflection scanner sees it, but is registered explicitly as an always-on class
// (ServiceRegistrationExtensionsBasic) and deliberately kept out of ToolClassRegistry, so it is never counted or excludable.
[McpServerToolType]
public class ServerStatusTools
{
    public const string ToolName = ToolSurfaceNames.StatusTool;

    /// <summary>Max stale assemblies and stale commits listed in the status report; the rest are counted in the Omitted* fields.</summary>
    private const int MaxListedStaleEntries = 5;

    private readonly IWorkspaceManager _workspaceManager;
    private readonly ActiveToolSurface _activeToolSurface;
    private readonly StoppedByScriptMarker _stoppedByScriptMarker;
    private readonly ToolsetService? _toolsets;
    private readonly SentinelHostOptions? _hostOptions;
    private readonly ToolTelemetry? _toolTelemetry;
    private readonly GitBackendWarmup _gitBackend;
    private readonly ToolLoopLatch? _loopLatch;
    private readonly ToolSurfaceController? _surface;
    private readonly IWorkspaceWarmup? _warmup;
    private readonly IWorkspaceReloadFailureProvider? _reloadFailureProvider;
    private readonly ToolRegistry? _registry;
    private readonly ILogger _logger;
    private readonly IHintGapRecorder? _hintGapRecorder;

    /// <param name="toolsets">Present only in claude-lean, where McpToolsetControlTool can switch tools on at runtime.</param>
    /// <param name="toolTelemetry">Per-tool call counters; null (tests, hosts without the telemetry filter) omits the toolTelemetry field.</param>
    /// <param name="gitBackend">Source of the gitBackend block; null uses the process-wide <see cref="GitBackendWarmup.Shared"/> (tests inject one). Not DI-registered, so the optional default applies.</param>
    /// <param name="loopLatch">Per-agent loop latch state (proposal_loop_latch.md); reported as loopLatch only while --loop-latch is on. Null (tests, hosts without it) omits the field.</param>
    /// <param name="surface">Live tool collection snapshot; null (tests, modes without it) keeps the declared-versus-allowed answer.</param>
    /// <param name="warmup">Background compilation warm-up; its Status feeds the compilationWarmup field. Null (tests, hosts without it) omits the field.</param>
    /// <param name="reloadFailureProvider">Source of the workspace reload failure; null (fake-based tests) omits the field.</param>
    /// <param name="registry">Registry of every tool; with the surface's enabled-name filter it tells a registered-but-disabled tool from an unregistered one. Null (tests, modes without it) skips that hint.</param>
    /// <param name="hintGapRecorder">Source of the toolSurface.hintGaps list; null (tests, hosts without it) omits the field.</param>
    public ServerStatusTools(
        IWorkspaceManager workspaceManager,
        ActiveToolSurface activeToolSurface,
        StoppedByScriptMarker stoppedByScriptMarker,
        ToolsetService? toolsets = null,
        SentinelHostOptions? hostOptions = null,
        ToolTelemetry? toolTelemetry = null,
        GitBackendWarmup? gitBackend = null,
        ToolLoopLatch? loopLatch = null,
        ToolSurfaceController? surface = null,
        IWorkspaceWarmup? warmup = null,
        IWorkspaceReloadFailureProvider? reloadFailureProvider = null,
        ToolRegistry? registry = null,
        ILogger<ServerStatusTools>? logger = null,
        IHintGapRecorder? hintGapRecorder = null)
    {
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        _registry = registry;
        _hintGapRecorder = hintGapRecorder;
        _loopLatch = loopLatch;
        _surface = surface;
        _warmup = warmup;
        _reloadFailureProvider = reloadFailureProvider;
        _gitBackend = gitBackend ?? GitBackendWarmup.Shared;
        _toolTelemetry = toolTelemetry;
        _hostOptions = hostOptions;
        _workspaceManager = workspaceManager;
        _activeToolSurface = activeToolSurface;
        _stoppedByScriptMarker = stoppedByScriptMarker;
        _toolsets = toolsets;
    }

    [McpServerTool(Name = ToolName, ReadOnly = true)]
    [UnrecoverableBreaker(UnrecoverableBreakerAccess.Allowed)] // read-only diagnostic an operator or agent needs while halted (breaker filter refuses every tool not on the allow-list)
    [InlineBudget(InlineBudgetClass.Whole)] // settings calls are needed whole; see plan_inline_budget_classes
    [Produces(DataTag.ResultOnly)]
    [Description("Diagnostic snapshot: server build identity (serverVersion, serverBuildTimeUtc, serverBinaryPath, serverPid, buildSha, binaryStaleness = commits since buildSha touching server source, else loaded assemblies with a newer build on disk), circuit breakers, loaded workspace (isFreshStartup = this server process has not loaded a solution yet, e.g. just restarted), active tool-mode resolution. " +
        "Tools are gated per mode: before concluding a tool does not exist, McpToolSearch(mode: showList) lists them." +
        " solutionLoadStatus = NotLoaded | Loading | Loaded | Failed; tool calls wait up to 30 s for a Loading solution." +
        " workspaceStale = a workspace reload failed and the loaded solution may not match disk (see reloadFailure; recover with LoadSolution forceReload: true); lastLoadFailure = text of the last failed load." +
        " lastLaunch = the launcher's last build of HEAD (buildFailed = fell back to the older servedSha; firstErrors and hint say why)." +
        " operatingMode/operatingModeSource = SingleAgent or MultiAgent and why; callerAgentId = agent id of this call (null if none)." +
        " eolMode = line-ending policy for writes (--eol / ROSLYNSENTINEL_EOL): auto keeps each file's endings (else .editorconfig), crlf or lf forces one." +
        " clientProtocolVersion = this session's negotiated MCP version; toolListChangedRaised = tool-list changes applied (not proof of delivery); toolListSubscriptionRequests = tool-list subscriptions (2026-07-28 clients)." +
        " toolSurface.surfaceVersion counts changes to the live tool surface (surfaceTrigger and schemaPatches say why).")]
    public SentinelCallToolResult<McpServerStatusResult> McpServerStatusTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("status = full diagnostics; summary = build identity and solutionPath only; settings = startup settings not at default plus undeclared env names; allSettings = every setting.")]
        McpServerStatusView view = McpServerStatusView.status,
        // Deprecated spelling of view settings/allSettings: hidden from the schema (ToolParameterSurfaceOptions.DeprecatedHidden) but still bound.
        McpServerStatusSettingsListing settings = McpServerStatusSettingsListing.none,
        CancellationToken cancellationToken = default,
        RequestContext<CallToolRequestParams>? requestContext = null)
    {
        _ = cancellationToken;

        // Only the status view carries the full block; the other views keep the identity fields and drop the optional blocks
        // (GitBackend.Report can wait about 2 s, so it is skipped rather than nulled afterwards).
        // NOTE: Non-status views still carry the non-nullable status fields (breakers, toolSurface, counts).
        var full = view == McpServerStatusView.status;
        var listing = view switch
        {
            McpServerStatusView.settings => McpServerStatusSettingsListing.nonDefault,
            McpServerStatusView.allSettings => McpServerStatusSettingsListing.all,
            _ => settings,
        };

        // One snapshot per response: activeForThisMode, the declared-tool rows and toolSurface all read the same build.
        var surfaceSnapshot = _surface?.Current;
        var useSnapshot = surfaceSnapshot is { Version: > 0 };

        // The accessor returns the breaker object, so a role that moves off the manager fails at compile time instead of throwing at runtime.
        IAutomaticCircuitBreaker automatic = _workspaceManager.Breakers.Orientation;
        IUnrecoverableBreaker unrecoverable = _workspaceManager.Breakers.Unrecoverable;

        var declaredTools = DeclaredToolListing.Build(
            _activeToolSurface, _toolsets, _registry, _surface?.Filter, useSnapshot ? surfaceSnapshot : null);
        var reloadFailure = _reloadFailureProvider?.ReloadFailure;

        return ToolCall.Run(ToolName, _logger, () => new McpServerStatusResult(
                ServerPid: Environment.ProcessId,
                ServerVersion: ServerBuildInfo.Version,
                // On-disk DLL mtime, not the loaded assembly's identity: compare against the last source edit.
                ServerBuildTimeUtc: ServerBuildInfo.BuildTimeUtc,
                ServerBinaryPath: ServerBuildInfo.BinaryPath,
                BinaryStaleness: ServerBinaryStaleness.CheckNow().Capped(MaxListedStaleEntries),
                IsFreshStartup: _workspaceManager.LoadState.IsFreshStartup,
                SolutionLoadStatus: _workspaceManager.SolutionLoadStatus,
                ServerStartedUtc: _workspaceManager.LoadState.ServerStartedUtc,
                SolutionPath: _workspaceManager.SolutionPath,
                ProjectCount: _workspaceManager.ProjectCount,
                WorkspaceVersion: _workspaceManager.WorkspaceVersion,
            Breakers: new McpServerStatusBreakers(

                new McpServerStatusBreakerState(
                    Tripped: _workspaceManager.Breakers.Manual.IsTripped(),
                    Message: _workspaceManager.Breakers.Manual.StateMessage()
                ),
                new McpServerStatusBreakerState(
                    Tripped: automatic.IsTripped(),
                    Message: automatic.StateMessage()
                ),
                new McpServerStatusBreakerState(
                    Tripped: unrecoverable.IsTripped(),
                    Message: unrecoverable.StateMessage()
                )
            ),
            ToolSurface: new McpServerStatusToolSurface(
                ModeArg: _activeToolSurface.ModeArg,
                ActiveModes: _activeToolSurface.ActiveModes,
                IncludeTools: _activeToolSurface.IncludeTools,
                ExcludeTools: _activeToolSurface.ExcludeTools,
                ActiveToolClassCount: _activeToolSurface.ActiveToolClasses.Count,
                ActiveToolClasses: _activeToolSurface.ActiveToolClasses,
                SurfaceVersion: useSnapshot ? surfaceSnapshot!.Version : null,
                SurfaceBuiltUtc: useSnapshot ? surfaceSnapshot!.BuiltUtc : null,
                SurfaceTrigger: useSnapshot ? surfaceSnapshot!.Trigger : null,
                SchemaPatches: useSnapshot ? surfaceSnapshot!.SchemaPatches : null,
                Toolset: _activeToolSurface.ToolsetName,
                Source: _activeToolSurface.Source,
                HintGaps: full && _hintGapRecorder?.Snapshot() is { Count: > 0 } gaps ? gaps : null
            ),
            StoppedByScript: new McpServerStatusStoppedByScript(
                WasFound: _stoppedByScriptMarker.WasFound,
                Details: _stoppedByScriptMarker.Details
            ),
            DeclaredToolCount: declaredTools.Length,
            InactiveToolCount: declaredTools.Count(t => !t.ActiveForThisMode),
            WorkspaceStale: reloadFailure is not null,
            ReloadFailure: reloadFailure,
            LastLoadFailure: _workspaceManager.LoadState.LastLoadFailure,
            // Where this process writes logs/crash.log/tool_list*.json (--working-dir, else the binary directory).
            WorkingDir: ServerInstancePaths.Current.WorkingDir,
            WorkingDirExplicit: ServerInstancePaths.Current.IsExplicit,
            // Commit this binary was built from (null for an unstamped local build).
            BuildSha: ServerBuildInfo.BuildSha,
            // Effective --respawn (auto | none): whether anything restarts this process after StopServer.
            Respawn: (_hostOptions?.Respawn ?? RespawnPolicy.Auto).ToString().ToLowerInvariant(),
            // The launcher's last build outcome (null when no marker: legacy layout, HTTP, no launcher).
            LastLaunch: full ? LaunchBuildMarker.Current : null,
            // Only once a call has been recorded; the call that produces this status is not counted yet (the telemetry
            // filter records after the call completes), so the very first status of a process omits the field.
            ToolTelemetry: full && _toolTelemetry is { HasCalls: true } ? _toolTelemetry.Snapshot() : null,
            // The mode is fixed per process (see AgentOperatingModeOptions), so the main session can read it here.
            OperatingMode: AgentOperatingModeOptions.Effective.ToString(),
            OperatingModeSource: AgentOperatingModeOptions.Source,
            CallerAgentId: OperationContext.Current?.AgentId,
            // The stdio server's own idle restart; LastUnmetGuard and LastCheckedUtc come from the monitor's last tick.
            IdleRestart: !full ? null : new McpServerStatusIdleRestart(
                Enabled: IdleRestartOptions.Enabled,
                Minutes: IdleRestartOptions.Minutes,
                LastActivityUtc: ServerActivityTracker.Shared.LastActivityUtc,
                InFlightCount: ServerActivityTracker.Shared.InFlightCount,
                LastUnmetGuard: IdleRestartState.LastUnmetGuard,
                LastCheckedUtc: IdleRestartState.LastCheckedUtc),
            // The only waiter on the git backend warmup: bounded (about 2 s), "warming" on timeout, never throws.
            GitBackend: full ? _gitBackend.Report(GitBackendWarmup.StatusWait) : null,
            // Beside the orientation breaker's state, but only while the latch is switched on (null = field omitted from the wire).
            LoopLatch: full && LoopLatchOptions.Enabled && _loopLatch is not null ? _loopLatch.Snapshot() : null,
            // Process-wide policy; PersistentWorkspaceManager.EolModeOverride is a test seam and is not reported.
            EolMode: EolPolicyOptions.Mode.ToString().ToLowerInvariant(),
            // Negotiated MCP version of the calling session; null when the call carries no request context (tests, in-process callers).
            ClientProtocolVersion: requestContext?.JsonRpcRequest.Context?.ProtocolVersion ?? requestContext?.Server.NegotiatedProtocolVersion,
            // Tool-list change scopes this process applied; not proof a client received notifications/tools/list_changed.
            ToolListChangedRaised: _toolsets?.ToolListChangedRaised,
            // subscriptions/listen requests asking for tool-list notifications (2026-07-28 clients); null without ToolsetService.
            ToolListSubscriptionRequests: _toolsets?.ToolListSubscriptionRequests,
            // Always present: problems, halt state and the undeclared-env count; the lists ride with settings != none.
            Configuration: BuildConfiguration(listing),
            // Background compilation warm-up state; null when no IWorkspaceWarmup was injected.
            CompilationWarmup: full ? _warmup?.Status : null
        )
        {
            Facts = [.. _workspaceManager.Breakers.Manual.Facts, .. automatic.Facts, .. unrecoverable.Facts, .. UndeclaredEnvFacts(listing)],
        });
    }

    // When the undeclared names were not listed and there are some, the same call with view=settings lists them.
    private static IEnumerable<IEngineHint> UndeclaredEnvFacts(McpServerStatusSettingsListing settings)
        => settings == McpServerStatusSettingsListing.none && StartupSettings.LastReport.UndeclaredEnv.Count > 0
            ? [new RetryInputsHint(new Dictionary<string, string> { ["view"] = nameof(McpServerStatusView.settings) }, [])]
            : [];

    private static McpServerStatusConfiguration BuildConfiguration(McpServerStatusSettingsListing settings)
    {
        var report = StartupSettings.LastReport;
        var listed = settings != McpServerStatusSettingsListing.none;

        IReadOnlyList<McpServerStatusSettingGroup>? groups = null;
        if (listed)
        {
            groups = report.Settings
                .Where(s => settings == McpServerStatusSettingsListing.all || s.Source != SettingSource.Default)
                .GroupBy(s => s.Scope)
                .OrderBy(g => (int)g.Key)
                .Select(g => new McpServerStatusSettingGroup(
                    // One entry per set flag so the wire never carries a combined flags string.
                    Scopes: Enum.GetValues<SettingScope>().Where(f => f != SettingScope.None && g.Key.HasFlag(f)).ToArray(),
                    Settings: g.Select(s => new McpServerStatusSetting(
                        Flag: s.Flag,
                        Env: s.EnvName,
                        Value: s.EffectiveText,
                        Source: s.Source)).ToArray()))
                .ToArray();
        }

        return new McpServerStatusConfiguration(
            Problems: report.Problems,
            Halted: report.Halted,
            UndeclaredEnvCount: report.UndeclaredEnv.Count,
            UndeclaredEnv: listed ? report.UndeclaredEnv : null,
            SettingGroups: groups);
    }
}
/// <summary>
/// What McpServerStatusTool returns: <c>status</c> (default) the full block, <c>summary</c> the identity fields and solution without the
/// optional blocks, <c>settings</c> and <c>allSettings</c> the same slim block plus the startup settings (non-default or all) and undeclared env names.
/// </summary>
public enum McpServerStatusView
{
    status,
    summary,
    settings,
    allSettings
}

/// <summary>Whether McpServerStatusTool lists the effective startup settings (and undeclared env names) in <c>Configuration</c>. The deprecated <c>settings</c> parameter; <see cref="McpServerStatusView"/> replaces it.</summary>
public enum McpServerStatusSettingsListing
{
    none,
    nonDefault,
    all
}

/// <summary>
/// Startup configuration state from <c>StartupSettings.LastReport</c>. Problems, Halted and UndeclaredEnvCount are always
/// present; UndeclaredEnv and SettingGroups only when a settings listing was requested.
/// </summary>
public sealed record McpServerStatusConfiguration(
    IReadOnlyList<ConfigurationProblem> Problems,
    bool Halted,
    int UndeclaredEnvCount,
    IReadOnlyList<string>? UndeclaredEnv,
    IReadOnlyList<McpServerStatusSettingGroup>? SettingGroups);

/// <summary>One startup setting row: Value is the effective text (an External setting reports "set" or "unset").</summary>
public sealed record McpServerStatusSetting(string? Flag, string? Env, string Value, SettingSource Source);

/// <summary>Startup setting rows that share one scope set; Scopes lists each applicable host.</summary>
public sealed record McpServerStatusSettingGroup(IReadOnlyList<SettingScope> Scopes, IReadOnlyList<McpServerStatusSetting> Settings);

// Added by AddTopLevelType (expected - used for diagnostics)
/// <summary>A single circuit breaker's tripped state and message, as reported by McpServerStatusTool.</summary>
public sealed record McpServerStatusBreakerState(bool Tripped, string? Message);
// Added by AddTopLevelType (expected - used for diagnostics)
/// <summary>Circuit breaker states reported by <see cref="McpServerStatusResult"/>.</summary>
public sealed record McpServerStatusBreakers(
    McpServerStatusBreakerState Manual,
    McpServerStatusBreakerState Automatic,
    McpServerStatusBreakerState Unrecoverable);
// Added by AddTopLevelType (expected - used for diagnostics)
/// <summary>Active --mode/--include-tools/--exclude-tools resolution, as reported by McpServerStatusTool.</summary>
public sealed record McpServerStatusToolSurface(
    string ModeArg,
    IReadOnlyCollection<string> ActiveModes,
    IReadOnlyCollection<string> IncludeTools,
    IReadOnlyCollection<string> ExcludeTools,
    int ActiveToolClassCount,
    IReadOnlyCollection<string> ActiveToolClasses,
    // Live snapshot fields: null without a ToolSurfaceController (tests, modes without one).
    long? SurfaceVersion = null,
    DateTime? SurfaceBuiltUtc = null,
    string? SurfaceTrigger = null,
    IReadOnlyList<string>? SchemaPatches = null,
    // Toolset name and origin of the resolved surface: null when unknown.
    string? Toolset = null,
    ToolSurfaceSource? Source = null,
    // Hint gaps recorded at run time plus those predicted for the active surface: null when there are none.
    IReadOnlyList<HintGap>? HintGaps = null);
// Added by AddTopLevelType (expected - used for diagnostics)
/// <summary>Whether this instance's predecessor was deliberately stopped by
/// roslynsentinel-vscode-control.ps1's stopallstdio/stopallhttp/stopalltypes actions, as reported by
/// McpServerStatusTool.</summary>
public sealed record McpServerStatusStoppedByScript(bool WasFound, string? Details);
/// <summary>
/// The stdio server's own idle restart (IdleRestartMonitor). When Enabled, the server exits once it has been
/// idle for Minutes and the launcher has a newer ready build for HEAD. LastUnmetGuard names what currently keeps
/// it running; values are the IdleRestartPolicy.Guard* constants. LastCheckedUtc is null until the monitor has
/// ticked. InFlightCount includes the McpServerStatus call that produces this record, since that call runs inside
/// the tool-telemetry filter.
/// </summary>
public sealed record McpServerStatusIdleRestart(bool Enabled, int Minutes, DateTime LastActivityUtc, int InFlightCount, string? LastUnmetGuard, DateTime? LastCheckedUtc);
// Added by AddTopLevelType (expected - used for diagnostics)
/// <summary>
/// Success payload of <see cref="ServerStatusTools.McpServerStatusTool"/>.
/// </summary>
public sealed record McpServerStatusResult(
    int ServerPid,
    string ServerVersion,
    DateTime ServerBuildTimeUtc,
    string ServerBinaryPath,
    ServerBinaryStalenessReport BinaryStaleness,
    bool IsFreshStartup,
    SolutionLoadStatus SolutionLoadStatus,
    DateTime ServerStartedUtc,
    string? SolutionPath,
    int ProjectCount,
    [property: System.Text.Json.Serialization.JsonIgnore] int WorkspaceVersion,
    McpServerStatusBreakers Breakers,
    McpServerStatusToolSurface ToolSurface,
    McpServerStatusStoppedByScript StoppedByScript,
    int DeclaredToolCount,
    int InactiveToolCount,
    bool WorkspaceStale,
    WorkspaceReloadFailure? ReloadFailure,
    string? LastLoadFailure,
    string? WorkingDir = null,
    bool WorkingDirExplicit = false,
    string? BuildSha = null,
    string? Respawn = null,
    LaunchBuildResult? LastLaunch = null,
    ToolTelemetrySnapshot? ToolTelemetry = null,
    // OperatingMode: effective agent operating mode (Auto, SingleAgent, MultiAgent).
    // OperatingModeSource: where it came from. CallerAgentId: agent id of the call that asked (null when the host supplies none).
    string? OperatingMode = null,
    string? OperatingModeSource = null,
    string? CallerAgentId = null,
    McpServerStatusIdleRestart? IdleRestart = null,
    // Libgit2 backend health: active backend, native load, repo probe and the seam's fallback counters (GitBackendWarmup).
    GitBackendSnapshot? GitBackend = null,
    // Latched tools per agent (empty = none latched); present only while --loop-latch is on.
    IReadOnlyList<LoopLatchAgentState>? LoopLatch = null,
    // Effective --eol write policy (auto | crlf | lf), fixed per process by EolPolicyOptions.
    string? EolMode = null,
    // Negotiated MCP protocol version of the calling session (null without a request context).
    string? ClientProtocolVersion = null,
    // Tool-list change scopes ToolsetService applied in this process (null when no ToolsetService is injected).
    int? ToolListChangedRaised = null,
    int? ToolListSubscriptionRequests = null,
    // Startup configuration registry state (problems, halt, undeclared env); lists only with settings != none.
    McpServerStatusConfiguration? Configuration = null,
    // Background compilation warm-up state (IWorkspaceWarmup.Status); null when no warm-up is registered.
    CompilationWarmupSnapshot? CompilationWarmup = null) : IHasFacts
{
    /// <summary>The tripped breakers' next steps and the unlisted-names retry, rendered into hints; not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];
}
/// <summary>
/// One <see cref="McpServerToolAttribute"/>-carrying method discovered via reflection, as reported
/// by McpToolSearch's <c>showList</c>. Ground truth for "does this tool exist in this
/// process" independent of whether its class is currently active for this session's mode.
/// </summary>
// ExposedBy (startup | toolset:<requested toolset name> | runtime) and HiddenParameters come from the live snapshot row; null when not exposed or no snapshot.
public sealed record McpDeclaredTool(string Name, string ClassName, bool ActiveForThisMode, string? EnabledBy = null, string? ExposedBy = null, IReadOnlyList<string>? HiddenParameters = null);
