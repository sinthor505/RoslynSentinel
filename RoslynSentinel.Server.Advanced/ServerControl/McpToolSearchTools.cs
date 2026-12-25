using System.ComponentModel;
using System.Text.Json;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Paging;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.CallGuards;
using RoslynSentinel.Tools.Core.Hints;
using RoslynSentinel.Tools.Core.Metadata;

namespace RoslynSentinel.Server.Advanced.ServerControl;

// An always-on class (ToolClassRegistry.AlwaysOnToolClasses), like ServerStatusTools: never counted or excludable.
[McpServerToolType]
public class McpToolSearchTools
{
    public const string ToolName = ToolSurfaceNames.SearchTool;

    /// <summary>Most tool names one showSchemas call accepts.</summary>
    public const int MaxSchemaNames = 8;

    private readonly ActiveToolSurface _activeToolSurface;
    private readonly ToolRegistry _registry;
    private readonly ToolsetService? _toolsets;
    private readonly ToolSurfaceController? _surface;

    /// <param name="activeToolSurface">The resolved startup surface.</param>
    /// <param name="registry">Every registered tool with its served schema.</param>
    /// <param name="toolsets">Source of the runtime-enabled names; null without one.</param>
    /// <param name="surface">Live tool collection snapshot; null (tests, modes without it) keeps the declared-versus-allowed answer.</param>
    public McpToolSearchTools(
        ActiveToolSurface activeToolSurface,
        ToolRegistry registry,
        ToolsetService? toolsets = null,
        ToolSurfaceController? surface = null)
    {
        _activeToolSurface = activeToolSurface;
        _registry = registry;
        _toolsets = toolsets;
        _surface = surface;
    }

    [McpServerTool(Name = ToolName, ReadOnly = true)]
    [UnrecoverableBreaker(UnrecoverableBreakerAccess.Allowed)] // read-only lookup an operator or agent needs while halted
    [InlineBudget(InlineBudgetClass.Whole)] // a schema is only usable whole
    [Produces(DataTag.ResultOnly)]
    [Description("Lists this server's tools and returns their input schemas, including tools not active in this mode. " +
        "It does not enable a tool; McpToolsetControl does.")]
    public McpToolSearchResult McpToolSearchTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("showList: one row per declared tool. showSchemas: description and inputSchema of toolNames.")]
        McpToolSearchMode mode,
        [Description("showSchemas: comma-separated tool names, case-sensitive, at most 8.")]
        string? toolNames = null,
        [Description("showList: case-insensitive substring of tool or class name.")]
        string? nameFilter = null,
        CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;

        // Refusals throw; the call-tool filter (CallToolFailureHandler) maps them to the failure envelope.
        return Search(mode, toolNames, nameFilter);
    }

    private McpToolSearchResult Search(McpToolSearchMode mode, string? toolNames, string? nameFilter)
    {
        var names = (toolNames ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var hasFilter = !string.IsNullOrWhiteSpace(nameFilter);

        if (mode == McpToolSearchMode.showList && names.Length > 0)
        {
            throw new InvalidArgumentException("toolNames applies to mode showSchemas only. " + SchemasCall(names));
        }

        if (mode == McpToolSearchMode.showSchemas && hasFilter)
        {
            throw new InvalidArgumentException("nameFilter applies to mode showList only. "
                + (names.Length > 0 ? SchemasCall(names) : ListCall(nameFilter)));
        }

        if (mode == McpToolSearchMode.showSchemas && names.Length == 0)
        {
            throw new InvalidArgumentException("showSchemas needs toolNames. " + ListCall(null));
        }

        if (names.Length > MaxSchemaNames)
        {
            throw new InvalidArgumentException($"showSchemas accepts at most {MaxSchemaNames} names, got {names.Length}. " + SchemasCall(names));
        }

        // One snapshot per response: the rows and the hidden-parameter fields read the same build.
        var current = _surface?.Current;
        var snapshot = current is { Version: > 0 } ? current : null;
        var rows = DeclaredToolListing.Build(_activeToolSurface, _toolsets, _registry, _surface?.Filter, snapshot);

        return mode == McpToolSearchMode.showList
            ? new McpToolSearchResult(
                Tools: rows.Where(t => DeclaredToolListing.MatchesNameFilter(t, nameFilter)).ToArray(),
                HiddenParameterGroups: snapshot?.HiddenParameterGroups is { Count: > 0 } groups ? groups : null,
                UnmatchedHideRules: snapshot?.UnmatchedHideRules is { Count: > 0 } unmatched ? unmatched : null)
            : ShowSchemas(names, rows);
    }

    private McpToolSearchResult ShowSchemas(string[] names, McpDeclaredTool[] rows)
    {
        // Names are unique among shipped tools; DistinctBy only guards against probe classes of a test process.
        var known = rows.Where(t => _registry.IsRegistered(t.Name)).DistinctBy(t => t.Name).ToDictionary(t => t.Name, StringComparer.Ordinal);
        var schemas = new List<McpToolSchema>();
        var unknown = new List<McpUnknownToolName>();
        foreach (var name in names)
        {
            if (known.TryGetValue(name, out var row) && _registry.Find(name) is { } tool)
            {
                var served = tool.ProtocolTool;
                schemas.Add(new McpToolSchema(name, served.Description, served.InputSchema, row.ActiveForThisMode, row.EnabledBy));
            }
            else
            {
                unknown.Add(new McpUnknownToolName(name, NameCandidates.Rank(name, known.Keys, k => k).Select(c => c.Item).ToArray()));
            }
        }

        return new McpToolSearchResult(Schemas: schemas, UnknownNames: unknown.Count > 0 ? unknown : null);
    }

    private static string ListCall(string? nameFilter) =>
        ToolCallHint.Call(ToolName, ("mode", nameof(McpToolSearchMode.showList)), ("nameFilter", string.IsNullOrWhiteSpace(nameFilter) ? null! : nameFilter));

    // The first MaxSchemaNames of the supplied names, so the offered call is always accepted.
    private static string SchemasCall(string[] names) =>
        ToolCallHint.Call(ToolName, ("mode", nameof(McpToolSearchMode.showSchemas)), ("toolNames", string.Join(",", names.Take(MaxSchemaNames))));
}

/// <summary>What McpToolSearch returns.</summary>
public enum McpToolSearchMode
{
    showList,
    showSchemas
}

/// <summary>
/// Success payload of McpToolSearch. showList sets Tools and, when a live snapshot has entries, the two hidden-parameter
/// fields; showSchemas sets Schemas and, when a name is not a tool, UnknownNames.
/// </summary>
public sealed record McpToolSearchResult(
    IReadOnlyList<McpDeclaredTool>? Tools = null,
    IReadOnlyList<McpToolSchema>? Schemas = null,
    IReadOnlyList<McpUnknownToolName>? UnknownNames = null,
    IReadOnlyList<HiddenParameterGroup>? HiddenParameterGroups = null,
    IReadOnlyList<ParameterVisibilityRule>? UnmatchedHideRules = null);

/// <summary>One tool's served description and input schema, with whether this mode serves it.</summary>
public sealed record McpToolSchema(string Name, string? Description, JsonElement InputSchema, bool Active, string? EnabledBy = null);

/// <summary>A requested name that is not a tool, with the closest tool names.</summary>
public sealed record McpUnknownToolName(string Name, IReadOnlyList<string> Suggestions);
