using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;
using RoslynSentinel.Common.ToolSurface;

namespace RoslynSentinel.Common;

/// <summary>
/// Builds and holds the current <see cref="ToolSurfaceSnapshot"/> of the tools exposed to clients.
/// </summary>
/// <remarks>
/// The snapshot is rebuilt from the live <c>McpServerOptions.ToolCollection</c>. The controller subscribes once to
/// the collection's <c>Changed</c> event (on the first <see cref="Refresh"/> that finds a collection) and refreshes
/// itself whenever the collection changes. A refresh that finds the same fingerprint and enabled toolsets keeps the
/// existing snapshot, so <see cref="ToolSurfaceSnapshot.Version"/> only moves when the surface really changed.
/// </remarks>
public sealed class ToolSurfaceController
{
    private readonly IOptions<McpServerOptions> _serverOptions;
    private readonly IReadOnlyList<string> _schemaPatchNames;
    private readonly ToolRegistry? _registry;
    private readonly ToolSurfaceFilter? _filter;

    // Serializes ApplyToolset calls. Held across the createTool callback and the SDK collection mutation; the
    // collection's Changed handler (Refresh) runs on the applying thread while this gate is held.
    private readonly Lock _applyGate = new();

    // Guards _current/_built/_subscribed only. Lock order is _applyGate -> _lock, never the reverse (an apply's own
    // Changed handler calls Refresh, which takes _lock while the apply holds _applyGate). _lock is never held
    // while calling into the SDK collection or ToolsetService. Refresh reads _runtimeLayer without a lock: the
    // layer is an immutable dictionary replaced wholesale by reference.
    private readonly Lock _lock = new();

    // The runtime toolsets currently on and the tool instances each apply added. Replaced, never mutated.
    private volatile IReadOnlyDictionary<ToolSetName, IReadOnlyList<McpServerTool>> _runtimeLayer =
        new Dictionary<ToolSetName, IReadOnlyList<McpServerTool>>();

    // For tools ApplyNames added through a toolset name: tool name to the requested toolset name. A tool added by
    // its own or its class name has no entry. Replaced, never mutated (Refresh reads it without a lock).
    private volatile IReadOnlyDictionary<string, string> _toolSetByAppliedName =
        new Dictionary<string, string>(StringComparer.Ordinal);

    private volatile ToolSurfaceSnapshot _current = ToolSurfaceSnapshot.Empty;
    private volatile bool _built;
    private bool _subscribed;

    /// <summary>Creates the controller from the server options and optional schema patches.</summary>
    /// <param name="serverOptions">Startup MCP server options that list the registered tools.</param>
    /// <param name="patches">Schema patches registered with the host; null or empty means the default pipeline.</param>
    /// <param name="parameters">Parameter-visibility rules; null means the startup rules from <see cref="ParameterSurface.FromStartup"/>.</param>
    /// <param name="registry">Registry of every tool; required by <see cref="ApplyNames"/>.</param>
    /// <param name="filter">The enabled-name set; required by <see cref="ApplyNames"/>; this controller is its only runtime writer.</param>
    // Changed in place rather than migration-first: with an old and a new constructor side by side,
    // new ToolSurfaceController(options) is CS0121 (ambiguous), and MS.DI would pick the longer one and form a
    // cycle controller -> ToolsetService -> controller. The new parameter is optional and trailing, so the single
    // constructor rule still holds and existing call sites compile unchanged.
    public ToolSurfaceController(IOptions<McpServerOptions> serverOptions, IEnumerable<IToolSchemaPatch>? patches = null,
        ParameterSurface? parameters = null, ToolRegistry? registry = null, ToolSurfaceFilter? filter = null)
    {
        _serverOptions = serverOptions;
        _registry = registry;
        _filter = filter;
        Parameters = parameters ?? ParameterSurface.FromStartup();

        // Mirrors the fallback in McpToolSchemaPatcher.CreateSentinelTool (an empty registration falls back to the
        // defaults), so the snapshot names the pipeline that built the schemas.
        var registered = patches?.OrderBy(p => p.Order).ThenBy(p => p.Name, StringComparer.Ordinal).Select(p => p.Name).ToList()
            ?? new List<string>();
        _schemaPatchNames = registered.Count > 0
            ? registered
            : DefaultToolSchemaPatches.All.Select(p => p.Name).ToList();
    }

    /// <summary>The enabled-name set this controller writes, or null when it was built without one.</summary>
    public ToolSurfaceFilter? Filter => _filter;

    /// <summary>The parameter-visibility rules this controller applies when it builds a snapshot.</summary>
    public ParameterSurface Parameters { get; }

    /// <summary>Builds the startup tools: requests in order, each request's types in order, each type's own declared [McpServerTool] methods in McpToolSchemaPatcher.ToolMethodsOf order, skipping names allowList rejects. Static: it never resolves a controller.</summary>
    /// <param name="requests">The startup requests, one per registration method, in tools/list order.</param>
    /// <param name="allowList">Optional allow list; a tool whose name it rejects is skipped. Null means no filtering.</param>
    /// <param name="services">Service provider used to construct the tool classes; no controller is resolved from it.</param>
    /// <returns>The startup tools in tools/list order.</returns>
    [Obsolete("Use ToolSurfaceFilter")]
    public static IReadOnlyList<McpServerTool> BuildStartupTools(IEnumerable<ToolSurfaceStartupRequest> requests, ToolAllowList? allowList, IServiceProvider services)
    {
        var tools = new List<McpServerTool>();
        foreach (var request in requests)
        {
            foreach (var type in request.ToolTypes)
            {
                foreach (var (method, _) in McpToolSchemaPatcher.ToolMethodsOf(type, allowList))
                {
                    tools.Add(McpToolSchemaPatcher.CreateSentinelTool(method, type, services));
                }
            }
        }

        return tools;
    }

    /// <summary>
    /// The most recently built snapshot. While no refresh has yet found a tool collection (a host that never
    /// started), each read retries the build with trigger <c>firstRead</c>.
    /// </summary>
    public ToolSurfaceSnapshot Current
    {
        get
        {
            if (!_built)
            {
                Refresh("firstRead");
            }

            return _current;
        }
    }

    /// <summary>The committed snapshot, or null while no refresh has found a tool collection. Unlike Current it never
    /// triggers a build.</summary>
    public ToolSurfaceSnapshot? CurrentIfBuilt
    {
        get
        {
            // Read _current once. Refresh sets _built before it assigns _current, so during the first build _built can
            // be true while _current still holds ToolSurfaceSnapshot.Empty (version 0). Do not key on _built here.
            var snapshot = _current;
            return snapshot.Version > 0 ? snapshot : null;
        }
    }

    /// <summary>
    /// Applies one runtime toolset: enable adds the tools <paramref name="createTool"/> builds for
    /// <paramref name="toolNames"/>, disable removes exactly the instances this controller added for the set.
    /// The only writer of runtime tools to the live collection.
    /// </summary>
    /// <param name="toolSet">The toolset being switched.</param>
    /// <param name="enabled">True to enable the set, false to disable it.</param>
    /// <param name="toolNames">Tool names the set declares for this server flavor.</param>
    /// <param name="createTool">
    /// Builds the tool for a name, or returns null when it cannot be built. Not called for a name already present
    /// in the collection. It runs under the apply gate and must not call back into this controller.
    /// </param>
    /// <returns>What the switch did.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="toolSet"/> is not a defined toolset.</exception>
    /// <exception cref="InvalidOperationException">The server has no tool collection to mutate.</exception>
    [Obsolete("Use ApplyNames")]
    public ToolsetChange ApplyToolset(ToolSetName toolSet, bool enabled, IReadOnlyList<string> toolNames,
        Func<string, McpServerTool?> createTool)
    {
        if (!Enum.IsDefined(toolSet))
        {
            throw new ArgumentOutOfRangeException(nameof(toolSet), toolSet, $"Unknown toolset. Valid values: {string.Join(", ", Enum.GetNames<ToolSetName>())}.");
        }

        var collection = _serverOptions.Value.ToolCollection
            ?? throw new InvalidOperationException("The server exposes no mutable tool collection, so toolsets cannot be switched at runtime.");

        ToolsetChange result;
        lock (_applyGate)
        {
            var layer = _runtimeLayer;
            bool isOn = layer.ContainsKey(toolSet);
            var added = new List<string>();
            var removed = new List<string>();
            var unavailable = new List<string>();

            if (enabled && !isOn)
            {
                var built = new List<McpServerTool>();
                foreach (var name in toolNames)
                {
                    if (collection.TryGetPrimitive(name, out _))
                    {
                        unavailable.Add(name);
                        continue;
                    }

                    var tool = createTool(name);
                    if (tool is null)
                    {
                        unavailable.Add(name);
                        continue;
                    }

                    built.Add(tool);
                }

                // Built first, added second: a creation failure above leaves the surface and layer untouched.
                using (collection.DeferChangedEvents())
                {
                    var addedTools = new List<McpServerTool>();
                    foreach (var tool in built)
                    {
                        if (collection.TryAdd(tool))
                        {
                            added.Add(tool.ProtocolTool.Name);
                            addedTools.Add(tool);
                        }
                        else
                        {
                            unavailable.Add(tool.ProtocolTool.Name);
                        }
                    }

                    // The layer is replaced before the scope is disposed: disposing raises Changed, and the
                    // handler's Refresh reads the layer, so it must already be consistent (A2 ordering guarantee).
                    var next = new Dictionary<ToolSetName, IReadOnlyList<McpServerTool>>(layer)
                    {
                        [toolSet] = addedTools,
                    };
                    _runtimeLayer = next;
                }
            }
            else if (!enabled && isOn)
            {
                using (collection.DeferChangedEvents())
                {
                    foreach (var tool in layer[toolSet])
                    {
                        if (collection.Remove(tool))
                        {
                            removed.Add(tool.ProtocolTool.Name);
                        }
                    }

                    // Same ordering as the enable branch: the layer is replaced before the scope is disposed.
                    var next = new Dictionary<ToolSetName, IReadOnlyList<McpServerTool>>(layer);
                    next.Remove(toolSet);
                    _runtimeLayer = next;
                }
            }

            var current = _runtimeLayer;
            result = new ToolsetChange(
                ToolSet: toolSet,
                Enabled: current.ContainsKey(toolSet),
                Changed: enabled != isOn,
                AddedTools: added,
                RemovedTools: removed,
                UnavailableTools: unavailable,
                EnabledToolSets: current.Keys.OrderBy(s => s).ToArray(),
                ActiveTools: collection.PrimitiveNames.OrderBy(n => n, StringComparer.Ordinal).ToArray());
        }

        // A zero-tool apply (every member unavailable) moves no tool, so the collection's Changed never fires and
        // the snapshot would keep a stale EnabledToolSets and version. A normal apply's Changed handler already
        // refreshed, so this refresh finds no difference. The _built guard keeps the startup path unchanged: applies
        // before the hosted service's first Refresh build no snapshot.
        if (result.Changed && _built)
        {
            Refresh("toolsetApplied");
        }

        return result;
    }

    /// <summary>
    /// Enables or disables registered tools by name on the live surface: the filter is updated and the live
    /// collection gets (enable) or loses (disable) the tool, in one change scope (one tools/list_changed).
    /// </summary>
    /// <param name="toolNames">Tool names to switch; a name no registered tool carries is ignored.</param>
    /// <param name="enabled">True to enable, false to disable.</param>
    /// <param name="requestedToolSets">
    /// On enable, the toolset name each tool was requested through; a tool without an entry was named itself. Recorded
    /// only for a tool this call adds, so a tool already on keeps its first attribution. Disabling clears it.
    /// </param>
    /// <returns>What the call did; names it could not apply are in <c>Refused</c>.</returns>
    /// <exception cref="InvalidOperationException">The controller was built without a registry or filter, or the server has no tool collection.</exception>
    public ToolSurfaceChange ApplyNames(IReadOnlyCollection<string> toolNames, bool enabled,
        IReadOnlyDictionary<string, string>? requestedToolSets = null)
    {
        var registry = _registry;
        var filter = _filter;
        if (registry is null || filter is null)
        {
            throw new InvalidOperationException("This controller was built without a tool registry and filter, so tools cannot be switched by name.");
        }

        // Read before any filter.Set: reading the collection builds the options, which must not pre-add the tool.
        var collection = _serverOptions.Value.ToolCollection
            ?? throw new InvalidOperationException("The server exposes no mutable tool collection, so tools cannot be switched at runtime.");

        ToolSurfaceChange result;
        lock (_applyGate)
        {
            var added = new List<string>();
            var removed = new List<string>();
            var refused = new List<string>();
            bool changed = false;

            using (collection.DeferChangedEvents())
            {
                var attribution = new Dictionary<string, string>(_toolSetByAppliedName, StringComparer.Ordinal);
                foreach (var name in toolNames.Distinct(StringComparer.Ordinal))
                {
                    if (!enabled && (name == ToolSurfaceNames.StatusTool || name == ToolSurfaceNames.ControlTool))
                    {
                        refused.Add(name);
                        continue;
                    }

                    if (enabled && filter.LockedToolNames.Contains(name))
                    {
                        refused.Add(name);
                        continue;
                    }

                    var tool = registry.Find(name);
                    if (tool is null)
                    {
                        // Unknown names are ignored; validation belongs to the resolver.
                        continue;
                    }

                    changed |= filter.Set(name, enabled);
                    if (enabled)
                    {
                        if (collection.TryAdd(tool))
                        {
                            added.Add(name);
                            changed = true;
                            if (requestedToolSets is not null && requestedToolSets.TryGetValue(name, out var requestedSet))
                            {
                                attribution[name] = requestedSet;
                            }
                        }
                    }
                    else
                    {
                        attribution.Remove(name);
                        if (collection.TryGetPrimitive(name, out var live) && collection.Remove(live))
                        {
                            removed.Add(name);
                            changed = true;
                        }
                    }
                }

                // Replaced before the scope is disposed: disposing raises Changed, and Refresh reads it.
                _toolSetByAppliedName = attribution;
            }

            result = new ToolSurfaceChange(
                Names: toolNames.ToArray(),
                Enabled: enabled,
                Changed: changed,
                AddedTools: added,
                RemovedTools: removed,
                Refused: refused,
                ActiveTools: collection.PrimitiveNames.OrderBy(n => n, StringComparer.Ordinal).ToArray());
        }

        // Same guard as ApplyToolset: a change that moved no tool never raised Changed, so refresh explicitly.
        if (result.Changed && _built)
        {
            Refresh("toolsApplied");
        }

        return result;
    }

    /// <summary>The runtime toolsets currently on, in enum order.</summary>
    public IReadOnlyList<ToolSetName> RuntimeToolSets => _runtimeLayer.Keys.OrderBy(s => s).ToArray();

    /// <summary>The tool names runtime toolsets currently have on the live surface, ordinal order.</summary>
    public IReadOnlyCollection<string> RuntimeToolNames => _runtimeLayer.Values
        .SelectMany(tools => tools.Select(t => t.ProtocolTool.Name))
        .Concat(FilterRuntimeNames())
        .Distinct(StringComparer.Ordinal)
        .OrderBy(n => n, StringComparer.Ordinal)
        .ToArray();

    // Names the filter has enabled beyond its startup set (what ApplyNames added); empty without a filter.
    private IEnumerable<string> FilterRuntimeNames() =>
        _filter is null ? [] : _filter.EnabledToolNames.Where(n => !_filter.StartupToolNames.Contains(n));

    /// <summary>Rebuilds the snapshot and returns it; <paramref name="trigger"/> records the cause.</summary>
    /// <param name="trigger">Short label describing why the surface was rebuilt.</param>
    public ToolSurfaceSnapshot Refresh(string trigger)
    {
        var collection = _serverOptions.Value.ToolCollection;
        if (collection is null)
        {
            // No tools to describe yet; leave _built false so a later call retries. Read the field, not Current.
            return _current;
        }

        bool subscribe;
        lock (_lock)
        {
            subscribe = !_subscribed;
            _subscribed = true;
        }

        if (subscribe)
        {
            // Subscribed before gathering so a change between the gather and the subscribe cannot be missed.
            // The SDK raises Changed on the mutating thread (McpServerPrimitiveCollection.cs:92-122), so a handler
            // that threw would fail the caller's SetEnabled/TryAdd; swallow, and log nothing from the hot path.
            collection.Changed += (_, _) =>
            {
                try
                {
                    Refresh("toolCollectionChanged");
                }
                catch
                {
                    // Swallowed on purpose: see above.
                }
            };
        }

        // Gather first, outside the controller lock (see _lock). The layer is read once, without a lock.
        var layer = _runtimeLayer;
        var layerSetByTool = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (set, layerTools) in layer.OrderBy(kv => kv.Key))
        {
            foreach (var layerTool in layerTools)
            {
                // TryAdd, not ToDictionary: two sets sharing a tool name must not throw; the first set wins.
                layerSetByTool.TryAdd(layerTool.ProtocolTool.Name, set.ToString());
            }
        }

        var filterRuntimeNames = FilterRuntimeNames().ToHashSet(StringComparer.Ordinal);
        var toolSetByAppliedName = _toolSetByAppliedName;
        var declaringClasses = ActiveToolSurface.DeclaringClassByTool();

        var tools = new List<(ToolSurfaceTool Row, string Schema)>();
        foreach (var tool in collection)
        {
            var name = tool.ProtocolTool.Name;
            var schemaElement = tool.ProtocolTool.InputSchema;
            var schemaText = schemaElement.ValueKind == JsonValueKind.Undefined ? string.Empty : schemaElement.GetRawText();

            // A tool that a runtime apply added is RuntimeToolset; its set is the layer's, else the toolset name
            // ApplyNames was asked for (null when the tool or its class was named).
            bool inLayer = layerSetByTool.TryGetValue(name, out var layerSet);
            bool isRuntime = inLayer || filterRuntimeNames.Contains(name);
            string? toolSetName = inLayer ? layerSet : isRuntime ? toolSetByAppliedName.GetValueOrDefault(name) : null;

            var row = new ToolSurfaceTool(
                name,
                declaringClasses.TryGetValue(name, out var className) ? className : string.Empty,
                isRuntime ? ToolSurfaceOrigin.RuntimeToolset : ToolSurfaceOrigin.Startup,
                toolSetName,
                ListedParameterNames(schemaElement),
                StrippedToolParameters.For(tool));
            tools.Add((row, schemaText));
        }

        tools.Sort((a, b) => string.CompareOrdinal(a.Row.Name, b.Row.Name));

        // Computed outside the lock: the rules are pure over the sorted rows.
        var rows = tools.Select(t => t.Row).ToList();
        var hiddenGroups = Parameters.AttributeHidden(rows);
        var unmatched = Parameters.UnmatchedHideRules(rows);

        var enabledToolSets = layer.Keys.OrderBy(s => s).Select(s => s.ToString()).ToList();
        var fingerprint = ComputeFingerprint(tools);

        lock (_lock)
        {
            _built = true;
            var current = _current;
            if (current.Version > 0
                && current.Fingerprint == fingerprint
                && current.EnabledToolSets.SequenceEqual(enabledToolSets))
            {
                return current;
            }

            var next = new ToolSurfaceSnapshot(
                current.Version + 1,
                DateTime.UtcNow,
                trigger,
                fingerprint,
                rows,
                enabledToolSets,
                _schemaPatchNames,
                Parameters,
                hiddenGroups,
                unmatched);
            _current = next;
            return next;
        }
    }

    private static List<string> ListedParameterNames(JsonElement schema)
    {
        var names = new List<string>();
        if (schema.ValueKind == JsonValueKind.Object
            && schema.TryGetProperty("properties", out var properties)
            && properties.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in properties.EnumerateObject())
            {
                names.Add(property.Name);
            }
        }

        names.Sort(StringComparer.Ordinal);
        return names;
    }

    private static string ComputeFingerprint(List<(ToolSurfaceTool Row, string Schema)> sortedTools)
    {
        var text = new StringBuilder();
        foreach (var (row, schema) in sortedTools)
        {
            // The attribution is part of the fingerprint so a pure attribution change moves the version.
            text.Append(row.Name).Append('\0').Append(schema).Append('\0').Append(row.ToolSet ?? "").Append('\0');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))).ToLowerInvariant();
    }
}
