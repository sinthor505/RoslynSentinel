using System.ComponentModel;

using Microsoft.Extensions.Logging;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Advanced.Meta;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Common.ErrorVocabulary;

namespace RoslynSentinel.Tools.Experimental.Meta;

/// <summary>
/// meta-tool: rewrites this repository's own conventions; not a general C# tool.
/// </summary>
[McpServerToolType]
public class MigrationMetaTools
{
    private const string UnwrapResultEnvelopeToolName = "UnwrapResultEnvelope";

    private readonly ResultUnwrapEngine _resultUnwrapEngine;
    private readonly ToolForwarderUnwrapEngine _toolForwarderUnwrapEngine;
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ILogger<MigrationMetaTools> _logger;
    private readonly ValidationEngine _validationEngine;
    private readonly ValidateAndApplyService _validateAndApply;
    // TODO: unused since the surface parameters went; drop the field and the constructor parameter
    private readonly ActiveToolSurface? _activeToolSurface;

    public MigrationMetaTools(ResultUnwrapEngine resultUnwrapEngine, ToolForwarderUnwrapEngine toolForwarderUnwrapEngine, IWorkspaceManager workspaceManager, ILogger<MigrationMetaTools> logger, ValidationEngine validationEngine, ValidateAndApplyService validateAndApply, ActiveToolSurface? activeToolSurface = null)
    {
        _resultUnwrapEngine = resultUnwrapEngine;
        _toolForwarderUnwrapEngine = toolForwarderUnwrapEngine;
        _workspaceManager = workspaceManager;
        _logger = logger;
        _validationEngine = validationEngine;
        _validateAndApply = validateAndApply;
        _activeToolSurface = activeToolSurface;
    }

    [McpServerTool(Name = UnwrapResultEnvelopeToolName)]
    [Produces(DataTag.ResultOnly)]
    [Description("Rewrites methods of a class that return the result envelope into methods that return the payload and throw on error, and wraps their tool forwarders in ToolCall.RunAsync. Each method is converted whole or listed in refused with the reason. Deleting a catch-all makes cancellation rethrow instead of returning a Cancelled envelope and drops that site's log arguments. Mode toolForwarders unwraps [McpServerTool] forwarders to plain returns, wraps awaited test calls in TestCall.Run and lists other call shapes as manual.")]
    public Task<SentinelCallToolResult<ResultUnwrapResult>> UnwrapResultEnvelope([Description(ToolParams.Reason)] ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, [Consumes(DataTag.ClassName, required: true)] string className, [Description("Methods to convert; omit for every method of the class that returns the result envelope.")][Consumes(DataTag.SymbolName)] string[]? methodNames = null, [Description("rejectAll (default): write nothing if any method is refused. keepValid: convert the methods that can be and report the rest.")] ExtractionErrorPolicy errorPolicy = ExtractionErrorPolicy.rejectAll, [Description("serviceMethods (default): convert service methods that return the envelope. toolForwarders: convert ToolCall forwarders of a tool class and fix its test call sites.")] UnwrapMode mode = UnwrapMode.serviceMethods, [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false, [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false, CancellationToken cancellationToken = default)
    => ToolCall.RunAsync(UnwrapResultEnvelopeToolName, _logger, async () =>
    {
        var path = _workspaceManager.ResolveFromWire(filePath);
        if (mode == UnwrapMode.toolForwarders)
        {
            var forwarderPlan = await _toolForwarderUnwrapEngine.PlanAsync(path, className, methodNames, cancellationToken);
            return await ApplyPlanAsync(forwarderPlan.Changes, forwarderPlan.Converted, forwarderPlan.Refused, forwarderPlan.Wrapped, forwarderPlan.Manual, className, errorPolicy, dryRun, returnDiff, cancellationToken, forwarderPlan.Notes);
        }

        var plan = await _resultUnwrapEngine.PlanAsync(path, className, methodNames, cancellationToken);
        return await ApplyPlanAsync(plan.Changes, plan.Converted, plan.Refused, null, null, className, errorPolicy, dryRun, returnDiff, cancellationToken);
    });

    private async Task<ResultUnwrapResult> ApplyPlanAsync(
    IReadOnlyDictionary<FilePathWrapper, string> planChanges, IReadOnlyList<string> converted, IReadOnlyList<ResultUnwrapRefusal> refused,
    IReadOnlyList<TestCallSite>? wrapped, IReadOnlyList<TestCallSite>? manual, string className,
    ExtractionErrorPolicy errorPolicy, bool dryRun, bool returnDiff, CancellationToken cancellationToken, IReadOnlyList<string>? notes = null)
    {
        if (converted.Count == 0 || (errorPolicy == ExtractionErrorPolicy.rejectAll && refused.Count > 0))
        {
            return new ResultUnwrapResult { Applied = null, Converted = [], Refused = refused, WrappedCallSites = wrapped, ManualCallSites = manual, Notes = notes };
        }

        var changes = new DocumentChangeSet(new Dictionary<FilePathWrapper, string>(planChanges));
        var apply = await _validateAndApply.ValidateAndApplyAsync(
            _validationEngine, _workspaceManager, _logger, changes, UnwrapResultEnvelopeToolName,
            dryRun: dryRun, returnDiff: returnDiff, cancellationToken: cancellationToken,
            describeEditImpact: EditImpactGate.Describer(_workspaceManager, changes));
        if (apply.Error is not null)
        {
            throw new ResultErrorException(apply.Error);
        }

        var affectedFiles = changes.Keys.ToList();
        return new ResultUnwrapResult
        {
            Applied = AppliedChangeSummary.From(apply, affectedFiles, $"Unwrapped the result envelope of {converted.Count} method(s) of '{className}' ({affectedFiles.Count} file(s)).", changedContent: changes),
            Converted = converted,
            Refused = refused,
            WrappedCallSites = wrapped,
            ManualCallSites = manual,
            Notes = notes
        };
    }
}
/// <summary>Which conversion <c>UnwrapResultEnvelope</c> performs.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum UnwrapMode
{
    /// <summary>Convert service methods that return the result envelope (default).</summary>
    serviceMethods,

    /// <summary>Convert [McpServerTool] ToolCall forwarders to plain returns and fix their test call sites.</summary>
    toolForwarders,
}
