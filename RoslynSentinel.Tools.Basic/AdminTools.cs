using System.ComponentModel;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.ToolSurface;

using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tools.Basic;

// Operator-adjacent tools: ExternalFileDriftTool (status/list/acknowledge external-change state and
// the session-halt latch) and McpServerControlTool (process lifecycle). Always visible in claude-lean
// (ToolClassRegistry.ClaudeLeanToolNames).
[McpServerToolType]
public class AdminTools
{
    private readonly IWorkspaceManager _workspaceManager;
    private readonly RespawnPolicy _respawn;
    private readonly TestInstanceLauncher _testInstances;
    private readonly ActiveToolSurface? _activeToolSurface;
    private readonly ResponseGatedProcessExit? _gatedExit;
    private readonly TabToolsetStateStore? _tabToolsetState;
    private readonly ToolsetService? _toolsetService;
    private readonly ILogger _logger;
    private readonly ExternalFileDriftService _externalFileDrift;

    // Property names are the wire contract: camelCase, nulls omitted.
    internal static readonly System.Text.Json.JsonSerializerOptions TestInstanceJson = new(SharedJsonOptions.Default)
    {
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    /// <param name="hostOptions">Supplies the effective --respawn value for the StopServer text; null (tests) means Auto.</param>
    /// <param name="testInstances">Owns the test-instance registry; null (tests) builds a private one.</param>
    /// <param name="activeToolSurface">Supplies this server's toolset or --mode string, the default surface of a launched test instance; null means claude-lean.</param>
    /// <param name="gatedExit">Exits the process after StopServer's response is written (the outgoing-message filter drives it); null (tests, hosts without the filter) falls back to the blind-timer <see cref="ProcessExitScheduler"/>.</param>
    /// <param name="tabToolsetState">Persists the toolset set a StopServer restart starts with; null (not launched by the MCP launcher) makes toolsets/keepToolsets a no-op with a message.</param>
    /// <param name="toolsetService">Supplies the currently enabled toolsets for StopServer's keepToolsets=true; null means none.</param>
    /// <param name="externalFileDrift">Runs the ExternalFileDrift operations; null (tests) builds one over <paramref name="workspaceManager"/>.</param>
    public AdminTools(IWorkspaceManager workspaceManager, SentinelHostOptions? hostOptions = null, TestInstanceLauncher? testInstances = null, ActiveToolSurface? activeToolSurface = null, ResponseGatedProcessExit? gatedExit = null, TabToolsetStateStore? tabToolsetState = null, ToolsetService? toolsetService = null, ILogger<AdminTools>? logger = null, ExternalFileDriftService? externalFileDrift = null)
    {
        _externalFileDrift = externalFileDrift ?? new ExternalFileDriftService(workspaceManager);
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        _gatedExit = gatedExit;
        _workspaceManager = workspaceManager;
        _respawn = hostOptions?.Respawn ?? RespawnPolicy.Auto;
        _testInstances = testInstances ?? new TestInstanceLauncher(workspaceManager, new BuildEngine(workspaceManager));
        _activeToolSurface = activeToolSurface;
        _tabToolsetState = tabToolsetState;
        _toolsetService = toolsetService;
    }

    [UnrecoverableBreaker(UnrecoverableBreakerAccess.Allowed)]
    [McpServerTool(Name = "ExternalFileDrift")]
    [Produces(DataTag.ResultOnly)]
    [Description("Inspect and clear external file drift: a tracked file changed on disk outside this server. Drift is listed for visibility and does not halt writes; a file you read or edited that drifted is refused with StaleRead until you re-read it with ReadFile. operation Status = whether the session is halted (true only after an unrecoverable breaker trip) plus the tracked count. List = tracked file paths. Acknowledge = remove files from the visibility list: pass files (from List) with acknowledgeScope ConfirmWithListedFiles (default), or acknowledgeScope ConfirmAll with no files; it does not change whether a write is allowed. Files you did not name stay listed. LedgerList/LedgerFix/LedgerRelease resolve an open MoveMember ledger that refuses unrelated writes.")]
    public SentinelCallToolResult<string> ExternalFileDriftTool(
    [Description(ToolParams.Reason)] ToolCallReason reason,
    [Description("Status, List, Acknowledge, LedgerList, LedgerFix or LedgerRelease. List shows the files drift detection has listed.")] ExternalFileDriftOperation operation,
    [Description("Only for Acknowledge with ConfirmWithListedFiles: names or relative paths (CSV or JSON array) from List.")] string? files = null,
    [Description("Only for Acknowledge. ConfirmWithListedFiles (default): remove only the named files from the visibility list; refused when files is empty. ConfirmAll: remove every listed file; pass no files.")] ExternalFileDriftAcknowledgeScope acknowledgeScope = ExternalFileDriftAcknowledgeScope.ConfirmWithListedFiles,
    [Description("Only for LedgerFix: entry ids (CSV or JSON array) from LedgerList.")] string? entryIds = null,
    CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;

        return ToolCall.Run("ExternalFileDrift", _logger, () => _externalFileDrift.ExternalFileDrift(operation, files, acknowledgeScope, entryIds));
    }

    private static SentinelCallToolResult<string> Ok(string text) => new() { IsError = false, SuccessData = text };

    private static SentinelCallToolResult<string> Refused(string errorCode, string message) =>
        new() { IsError = true, ErrorData = new ResultError(errorCode, message) };

    public enum McpServerControlOperation
    {
        GetServerStatus,
        StopServer,
        LaunchTestInstance,
        StopTestInstance,
        ListTestInstances
    }

    /// <summary>
    /// Single-member enum used as a schema-visible confirmation token: the emitted JSON schema lists
    /// <c>ConfirmServerStop</c> as the only accepted value, so a caller can see the guard in the
    /// tool listing instead of discovering a magic string from a refusal.
    /// </summary>
    public enum McpServerStopConfirmation
    {
        ConfirmServerStop
    }

    private static string TestInstanceError(ResultError error) =>
    System.Text.Json.JsonSerializer.Serialize(new
    {
        isError = true,
        errorData = error
    }, TestInstanceJson);

    /// <summary>
    /// String form of <see cref="ControlTestInstancesResultAsync"/>: the success payload at the root, or
    /// <c>{ isError, errorData }</c> carrying a <see cref="ResultError"/>. Drops facts. Public so tests can drive it.
    /// </summary>
    // TODO: retire the string-returning wrapper once the tests assert the envelope (Phase 4.2)
    public async Task<string> ControlTestInstancesAsync(
        McpServerControlOperation operation, TestInstanceBuildMode? build, string? toolset, string? tools, int? pid, CancellationToken cancellationToken, string? additionalTools = null)
    {
        var result = await ControlTestInstancesResultAsync(operation, build, toolset, tools, pid, cancellationToken, additionalTools);
        return result.IsError
            ? TestInstanceError(result.ErrorData!)
            : System.Text.Json.JsonSerializer.Serialize(result.SuccessData, TestInstanceJson);
    }

    /// <summary>
    /// LaunchTestInstance / StopTestInstance / ListTestInstances as an envelope. A <see cref="SentinelException"/> keeps
    /// the <see cref="ResultError"/> (Facts intact); the launch success carries the typed <see cref="LaunchedTestInstance"/>
    /// (Facts readable by the marshaller); Stop and List succeed with the parsed JSON projection.
    /// </summary>
    public Task<SentinelCallToolResult<object>> ControlTestInstancesResultAsync(
        McpServerControlOperation operation, TestInstanceBuildMode? build, string? toolset, string? tools, int? pid, CancellationToken cancellationToken, string? additionalTools = null)
        => ToolCall.RunAsync("McpServerControl", _logger, () => ControlTestInstancesValueAsync(operation, build, toolset, tools, pid, cancellationToken, additionalTools));

    private async Task<object> ControlTestInstancesValueAsync(
    McpServerControlOperation operation, TestInstanceBuildMode? build, string? toolset, string? tools, int? pid, CancellationToken cancellationToken, string? additionalTools)
    {
        try
        {
            switch (operation)
            {
                case McpServerControlOperation.LaunchTestInstance:
                    if (LaunchSurfaceRefusal(toolset, tools) is { } refusal)
                    {
                        throw new ResultErrorException(refusal);
                    }

                    var surface = TestInstanceSurface.ForLaunch(toolset, tools, _activeToolSurface?.ToolsetName, _activeToolSurface?.Source, _activeToolSurface?.ModeArg);
                    var launch = LaunchOverride ?? _testInstances.LaunchAsync;
                    return await launch(build ?? TestInstanceBuildMode.Auto, surface, additionalTools, cancellationToken);

                case McpServerControlOperation.StopTestInstance:
                    var stopped = _testInstances.Stop(pid);
                    return FromTestInstanceText(System.Text.Json.JsonSerializer.Serialize(new
                    {
                        stopped,
                        note = stopped.Count == 0 ? "No test instances were running." : $"Stopped {stopped.Count} test instance(s).",
                    }, TestInstanceJson));

                case McpServerControlOperation.ListTestInstances:
                    var instances = _testInstances.List();
                    return FromTestInstanceText(System.Text.Json.JsonSerializer.Serialize(new
                    {
                        instances,
                        note = instances.Count == 0 ? $"No test instances are running. Start one with {ToolCallHint.Call("McpServerControl", ("operation", "LaunchTestInstance"))}." : null,
                    }, TestInstanceJson));

                default:
                    throw new InvalidArgumentException($"Unknown operation '{operation}'.");
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not SentinelException)
        {
            // Never leak the raw exception text or a stack trace: name the type only.
            throw new ResultErrorException(new ResultError(FailureCode.Exception, $"McpServerControl {operation} failed unexpectedly ({ex.GetType().Name}). Check the server log for details."));
        }
    }

    /// <summary>Replaces <see cref="TestInstanceLauncher.LaunchAsync"/> in tests, which would otherwise start a server process.</summary>
    internal Func<TestInstanceBuildMode, TestInstanceSurface, string?, CancellationToken, Task<LaunchedTestInstance>>? LaunchOverride { get; set; }

    // The refusals a launch makes before the launcher runs: both surface arguments, or a name that is no shipped toolset.
    private static ResultError? LaunchSurfaceRefusal(string? toolset, string? tools)
    {
        if (string.IsNullOrWhiteSpace(toolset))
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(tools))
        {
            return new ResultError(FailureCode.InvalidArgument,
                "Pass 'toolset' or 'tools', not both: 'toolset' names one shipped toolset, 'tools' lists tool or class names. Nothing was launched.");
        }

        var name = toolset.Trim();
        if (ToolsetFileLoader.TryLoadShipped(name) is not null)
        {
            return null;
        }

        var shipped = ToolsetFileLoader.ShippedNames;
        var closest = NameCandidates.Rank(name, shipped, candidate => candidate).Select(hit => hit.Item).ToList();
        var message = $"'{name}' is not a shipped toolset name. Shipped toolsets: {string.Join(", ", shipped)}. "
            + "Tool or class names go in 'tools'. Nothing was launched.";
        if (closest.Count > 0)
        {
            message += $" Closest: {ToolCallHint.Call("McpServerControl", ("operation", "LaunchTestInstance"), ("toolset", closest[0]))}.";
        }

        return new ResultError(FailureCode.InvalidArgument, message,
            StructuredDetail: [new UnknownToolsetDetail(name, closest.Count > 0 ? closest : shipped)]);
    }

    private static readonly System.Text.Json.JsonSerializerOptions ResultErrorJson = new(System.Text.Json.JsonSerializerDefaults.Web);

    /// <summary>
    /// Maps the text <see cref="ControlTestInstancesAsync"/> returns onto a tool outcome: non-JSON text (the
    /// unknown-operation message) is InvalidArgument; <c>{ isError: true, errorData }</c> throws the error;
    /// any other JSON payload is success data, with the payload shape unchanged.
    /// </summary>
    private static object FromTestInstanceText(string text)
    {
        System.Text.Json.JsonDocument document;
        try
        {
            document = System.Text.Json.JsonDocument.Parse(text);
        }
        catch (System.Text.Json.JsonException)
        {
            throw new InvalidArgumentException(text);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind == System.Text.Json.JsonValueKind.Object
                && root.TryGetProperty(WireKeys.IsError, out var isError)
                && isError.ValueKind == System.Text.Json.JsonValueKind.True)
            {
                ResultError? error = null;
                if (root.TryGetProperty(WireKeys.ErrorData, out var errorData))
                {
                    try
                    {
                        error = System.Text.Json.JsonSerializer.Deserialize<ResultError>(errorData, ResultErrorJson);
                    }
                    catch (System.Text.Json.JsonException)
                    {
                        // Fall through to the fixed message below; never surface the parser's exception text.
                    }
                }

                throw new ResultErrorException(error ?? new ResultError(FailureCode.Exception, "McpServerControl returned an error that could not be read. Check the server log for details."));
            }

            return root.Clone();
        }
    }

    [McpServerTool(Name = "McpServerControl")]
    [Produces(DataTag.ResultOnly)]
    [Description("Operator control. StopServer needs confirmServerStop. LaunchTestInstance starts an HTTP copy of the working tree, returns url and request snippets (build Auto: only if sources changed). StopTestInstance: pid or all.")]
    public async Task<SentinelCallToolResult<object>> McpServerControlTool(
     [Description(ToolParams.Reason)] ToolCallReason reason,
     McpServerControlOperation operation,
     McpServerStopConfirmation? confirmServerStop = null,
     TestInstanceBuildMode? build = null,
     [Description("LaunchTestInstance: a shipped toolset name. Default: this server's.")]
     string? toolset = null,
     [Description("LaunchTestInstance, instead of toolset: comma-separated tool or class names, or *.")]
     string? tools = null,
     [Description("Comma-separated tool, class or toolset names. LaunchTestInstance: the child's --toolsets. StopServer: added to the restarted server's enabled tools.")]
     string? additionalTools = null,
     [Description("StopServer: false = restart from the configured --toolsets, not the current ones.")]
     bool keepToolsets = true,
     int? pid = null,
     RequestContext<CallToolRequestParams>? requestContext = null,
     CancellationToken cancellationToken = default)
    {
        if (operation is McpServerControlOperation.LaunchTestInstance or McpServerControlOperation.StopTestInstance or McpServerControlOperation.ListTestInstances)
        {
            return await ControlTestInstancesResultAsync(operation, build, toolset, tools, pid, cancellationToken, additionalTools: additionalTools);
        }

        return ToolCall.Run("McpServerControl", _logger, () => ControlServerValue(operation, confirmServerStop, additionalTools, keepToolsets, requestContext, cancellationToken));
    }

    private object ControlServerValue(
        McpServerControlOperation operation,
        McpServerStopConfirmation? confirmServerStop,
        string? additionalTools,
        bool keepToolsets,
        RequestContext<CallToolRequestParams>? requestContext,
        CancellationToken cancellationToken)
    {
        // Children are killed before the exit so a stopped server never leaves test instances behind. requestContext is
        // the SDK-injected request (excluded from the schema, see SentinelToolFactory.AugmentedServiceTypes); its JSON-RPC id
        // is what the outgoing-message filter waits for. Without it (direct calls in tests) or without the gate, the exit
        // falls back to the blind timer. McpServerControl is not task-eligible (TaskEnabledToolsHelper), so the id is always
        // the one answered with this call's own response; if it ever became task-augmented the response would be a task
        // handle for that id and the gate's fallback timer would end the process instead.
        IReadOnlyList<string> added = Array.Empty<string>();
        if (operation == McpServerControlOperation.StopServer && !string.IsNullOrWhiteSpace(additionalTools))
        {
            added = additionalTools.Split(',').Select(name => name.Trim()).Where(name => name.Length > 0).ToList();
            try
            {
                // Checked before the stop so an unknown name stops nothing; the saved state holds the resolved tool names.
                _toolsetService?.ResolveNames(added);
            }
            catch (ToolsetValidationException ex)
            {
                var unknown = ex.Problems
                    .Select(p => p.Candidates.Count > 0 ? $"'{p.Name}' (closest: {string.Join(", ", p.Candidates)})" : $"'{p.Name}'")
                    .ToList();
                throw new InvalidArgumentException($"Not a tool, class or toolset name: {string.Join(", ", unknown)}. The server was not stopped.");
            }
            catch (InvalidOperationException)
            {
                // No declared tool catalog on this service: the names are saved as given and checked at restore.
            }
        }

        var stopLine = string.Empty;
        var requestId = requestContext?.JsonRpcRequest.Id;
        var result = ControlServerResult(operation, confirmServerStop, () =>
        {
            _testInstances.KillAll();
            stopLine = ApplyStopToolsets(_tabToolsetState, _toolsetService, keepToolsets, added);
            if (_gatedExit is not null && requestId is { } id)
            {
                _gatedExit.ExpectResponseTo(id);
            }
            else
            {
                ProcessExitScheduler.Schedule();
            }
        }, _workspaceManager.SolutionPath, _respawn, cancellationToken);

        if (result.IsError)
        {
            throw new ResultErrorException(result.ErrorData!);
        }

        return stopLine.Length == 0 ? result.SuccessData! : $"{result.SuccessData} {stopLine}";
    }

    /// <summary>
    /// Core of <see cref="McpServerControlTool"/>, with the process-exit side effect injected so tests can verify the
    /// confirmation guard without terminating the test host. Status and stop texts are success data; the unconfirmed-stop
    /// refusal is ConfirmationRequired (and never calls <c>scheduleExit</c>); an unknown operation is InvalidArgument.
    /// </summary>
    public static SentinelCallToolResult<string> ControlServerResult(
        McpServerControlOperation operation,
        McpServerStopConfirmation? confirmServerStop,
        Action scheduleExit,
        string? loadedSolutionPath = null,
        RespawnPolicy respawn = RespawnPolicy.Auto,
        CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;

        if (operation == McpServerControlOperation.GetServerStatus)
        {
            return Ok($"Running. PID={Environment.ProcessId}, path={System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName}");
        }

        if (operation == McpServerControlOperation.StopServer)
        {
            if (confirmServerStop != McpServerStopConfirmation.ConfirmServerStop)
            {
                return Refused(FailureCode.ConfirmationRequired, "Refused: operation=StopServer requires confirmServerStop=ConfirmServerStop. "
                    + "Re-issue the call with that parameter to stop the server; nothing was stopped.");
            }

            // scheduleExit is the LAST step before returning: the full response text, including the dirty-source check
            // (`git status`, up to 5 s), is built first, so a slow git can no longer delay the response past the exit.
            if (respawn == RespawnPolicy.None)
            {
                // --respawn=none (the HTTP default): no launcher or client restarts this process.
                var stays = $"Stopping. This instance stays down: nothing will restart it, so there is no fresh instance to call {ToolCallHint.Call("LoadSolution")} on. "
                    + $"To get another test instance, call {ToolCallHint.Call("McpServerControl", ("operation", "LaunchTestInstance"))} from your own session.";
                scheduleExit();
                return Ok(stays);
            }

            var loadHint = string.IsNullOrWhiteSpace(loadedSolutionPath)
                ? $"call {ToolCallHint.Call("LoadSolution")}"
                : $"call {ToolCallHint.Call("LoadSolution", ("solutionPath", loadedSolutionPath))}";
            var stopping = "Stopping. VS Code will rebuild the server binary and spawn a fresh instance on your next tool call. "
                + $"The fresh instance starts with no solution loaded: {loadHint} before any other tool.";
            // The respawn builds committed HEAD only, so flag server source that has uncommitted edits.
            var dirty = string.IsNullOrWhiteSpace(loadedSolutionPath)
                ? null
                : ServerBinaryStaleness.DescribeUncommittedServerSource(Path.GetDirectoryName(loadedSolutionPath) ?? string.Empty);
            var text = dirty is null ? stopping : $"{stopping} Warning: {dirty}";
            scheduleExit();
            return Ok(text);
        }

        return Refused(FailureCode.InvalidArgument, $"Unknown operation '{operation}'. Valid operations: GetServerStatus, StopServer, LaunchTestInstance, StopTestInstance, ListTestInstances.");
    }

    /// <summary>
    /// Records the toolset state a restarted server starts with, for StopServer. Static so tests can call it directly
    /// (the confirmed-stop path calls Environment.Exit). Returns the text appended to the StopServer response.
    /// </summary>
    public static string ApplyStopToolsets(TabToolsetStateStore? store, ToolsetService? toolsetService, bool keepToolsets, IReadOnlyList<string> added)
    {
        if (store is null)
        {
            if (!keepToolsets || added.Count > 0)
            {
                return "additionalTools/keepToolsets had no effect: this server has no --tab-state-dir (not started by the MCP launcher).";
            }

            if (toolsetService?.GetRuntimeDelta() is not { } unsaved || unsaved.Enabled.Count + unsaved.Disabled.Count == 0)
            {
                return string.Empty;
            }

            var text = "Tools changed at runtime are not kept: this server has no --tab-state-dir.";
            if (unsaved.Enabled.Count > 0)
            {
                text += $" Enabled: {string.Join(", ", unsaved.Enabled)}.";
            }

            if (unsaved.Disabled.Count > 0)
            {
                text += $" Disabled: {string.Join(", ", unsaved.Disabled)}.";
            }

            return text;
        }

        if (!keepToolsets && added.Count == 0)
        {
            store.Clear();
            return "Tools after restart: configured --toolsets.";
        }

        IReadOnlyCollection<string> addedTools = added;
        if (added.Count > 0)
        {
            try
            {
                addedTools = toolsetService?.ResolveNames(added) ?? addedTools;
            }
            catch (Exception ex) when (ex is ToolsetValidationException or InvalidOperationException)
            {
                // Unresolvable here (the caller validated first): saved as given, dropped with a warning at restore.
            }
        }

        IReadOnlyList<string> baseEnabled = store.ConfiguredEnabledTools;
        IReadOnlyList<string> baseDisabled = store.ConfiguredDisabledTools;
        if (keepToolsets && toolsetService?.GetRuntimeDelta() is { } delta)
        {
            baseEnabled = delta.Enabled;
            baseDisabled = delta.Disabled;
        }

        var enabled = baseEnabled.Union(addedTools, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var disabled = baseDisabled.Where(name => !addedTools.Contains(name, StringComparer.Ordinal)).Order(StringComparer.Ordinal).ToList();
        store.Save(enabled, disabled);
        var names = enabled.Count == 0 ? "none" : string.Join(", ", enabled);
        return $"Tools enabled beyond the startup surface after restart: {names}.";
    }
}
