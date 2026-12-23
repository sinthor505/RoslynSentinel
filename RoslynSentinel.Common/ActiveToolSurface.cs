using RoslynSentinel.Common.ToolSurface;

namespace RoslynSentinel.Common;

public record ActiveToolSurface
{
    /// <summary>Snapshot of what --mode/--include-tools/--exclude-tools resolved to at startup,
    /// captured once so an always-active tool (see SentinelServerStatusTools.McpServerStatus in
    /// RoslynSentinel.Tools.Basic) can report the same values the startup guidance message in
    /// ServerStartupHelpers.DescribeNoActiveToolsFailure is built from, without needing a restart
    /// or a second implementation.</summary>
    public string ModeArg
    {
        get;
    }
    public IReadOnlySet<string> ActiveModes
    {
        get;
    }
    public IReadOnlySet<string> IncludeTools
    {
        get;
    }
    public IReadOnlySet<string> ExcludeTools
    {
        get;
    }
    public IReadOnlySet<string> ActiveToolClasses
    {
        get;
    }
    /// <summary>Tool class name -> the --mode values that enable it (empty when unknown). Lets
    /// McpServerStatus tell a caller how to enable a gated tool; the registry itself lives in
    /// Server.Advanced, which Tools.Basic cannot reference.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> ClassModes
    {
        get;
    }

    /// <summary>Name of the toolset that resolved this surface, or null when none was named.</summary>
    public string? ToolsetName
    {
        get;
    }

    /// <summary>Where the resolved toolset came from (see ToolSurfaceSource), or null when unknown.</summary>
    public ToolSurfaceSource? Source
    {
        get;
    }

    /// <summary>Per-tool allow-list in effect (the exclusive claude-lean mode), or null when every
    /// tool of every active class is registered. A tool is active only if its class is active AND,
    /// when this is non-null, its name is listed here.</summary>
    public IReadOnlySet<string>? AllowedToolNames => _liveFilter?.EnabledToolNames ?? _allowedToolNames;

    private readonly IReadOnlySet<string>? _allowedToolNames;

    // Set by WithLiveFilter; when present it is the allow-list, read on every use so runtime changes show.
    private ToolSurfaceFilter? _liveFilter;

    /// <summary>Returns a copy whose allow-list is the live enabled set of <paramref name="filter"/> instead of the names
    /// captured at construction, so McpServerStatus and IsCallable follow runtime enable and disable.</summary>
    public ActiveToolSurface WithLiveFilter(ToolSurfaceFilter filter) => this with { _liveFilter = filter };

    public bool IsToolAllowed(string toolName) =>
        _liveFilter is { } filter ? filter.IsEnabled(toolName) : _allowedToolNames is null || _allowedToolNames.Contains(toolName);

    /// <summary>True when a call to <paramref name="toolName"/> can be served by this server. Two rules, either suffices:
    /// the startup rule (<see cref="IsToolAllowed"/> accepts the name AND either the tool is in
    /// <see cref="ToolSurfaceNames.AlwaysAvailable"/> or a class declaring it is in <see cref="ActiveToolClasses"/>), or,
    /// once the live snapshot is built, a snapshot row for the tool whose origin is a runtime toolset (switched on
    /// through McpToolsetControl or restored at startup by --toolsets). Before the first snapshot (or on a surface not
    /// bound with <see cref="WithLiveSnapshot"/>) only the startup rule applies. Error and hint text uses it to avoid
    /// telling a model to call a tool it cannot see.</summary>
    public bool IsCallable(string toolName)
    {
        return IsCallableByStartupConfiguration(toolName)
            || _liveSnapshot?.Invoke()?.Find(toolName) is { Origin: ToolSurfaceOrigin.RuntimeToolset };
    }

    private bool IsCallableByStartupConfiguration(string toolName)
    {
        if (!IsToolAllowed(toolName))
        {
            return false;
        }

        // An always-available tool's class is served outside ActiveToolClasses.
        if (ToolSurfaceNames.AlwaysAvailable.Contains(toolName))
        {
            return true;
        }

        // Each tool name is declared by exactly one class, as in McpServerStatus.
        return DeclaringClassByTool().TryGetValue(toolName, out var className) && ActiveToolClasses.Contains(className);
    }

    /// <summary>Returns a copy whose IsCallable also counts tools a runtime toolset added, read from liveSnapshot
    /// (null while no snapshot is built). The copy is made with a record with-expression, so every other member
    /// carries over.</summary>
    public ActiveToolSurface WithLiveSnapshot(Func<ToolSurfaceSnapshot?> liveSnapshot) => this with { _liveSnapshot = liveSnapshot };

    // A with-copy, so constructor parameters a later plan adds (plan_json_toolset_definitions.md Step 22) carry over.
    // Record equality now includes the delegate; nothing compares ActiveToolSurface values.
    // Read by IsCallable for the runtime-toolset rule.
    private Func<ToolSurfaceSnapshot?>? _liveSnapshot;

    private static readonly Lock DeclaringClassesLock = new();
    private static int _declaringClassesAssemblyCount = -1;
    private static IReadOnlyDictionary<string, string> _declaringClassByTool = new Dictionary<string, string>();

    /// <summary>Tool name -> declaring class name, reflected once per set of loaded RoslynSentinel assemblies
    /// (the same discovery McpServerStatus runs); rebuilt only if an assembly loads later. The discovery comes from
    /// <see cref="DeclaredToolSource"/>.</summary>
    public static IReadOnlyDictionary<string, string> DeclaringClassByTool()
    {
        var assemblies = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => a.GetName().Name?.StartsWith("RoslynSentinel", StringComparison.Ordinal) == true)
            .ToArray();
        lock (DeclaringClassesLock)
        {
            if (assemblies.Length != _declaringClassesAssemblyCount)
            {
                var source = DeclaredToolSource;
                if (source is not null)
                {
                    var map = source(assemblies);
                    _declaringClassByTool = map;
                }
                else
                {
                    // TODO: Step 6 of plan_sdk_free_below_tools deletes this SDK-backed fallback and makes the default an empty map.
                    var byTool = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (var (toolName, className) in McpToolSchemaPatcher.DiscoverAllDeclaredTools(assemblies))
                    {
                        byTool.TryAdd(toolName, className);
                    }

                    _declaringClassByTool = byTool;
                }

                _declaringClassesAssemblyCount = assemblies.Length;
            }

            return _declaringClassByTool;
        }
    }

    /// <summary>
    /// Hook installed at server startup (<c>ToolSurfaceHooks.Install</c> in Server.Advanced): maps tool name to declaring
    /// class name for the given assemblies, so this type needs no SDK reflection of its own. Process-wide static, like
    /// <c>ToolCallHint.Current</c>. Unset: the SDK-backed discovery below is used until Step 6 of plan_sdk_free_below_tools.
    /// </summary>
    public static Func<System.Reflection.Assembly[], IReadOnlyDictionary<string, string>>? DeclaredToolSource
    {
        get; set;
    }

    public ActiveToolSurface(
        string modeArg,
        IReadOnlySet<string> activeModes,
        IReadOnlySet<string> includeTools,
        IReadOnlySet<string> excludeTools,
        IReadOnlySet<string> activeToolClasses,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? classModes = null,
        IReadOnlySet<string>? allowedToolNames = null,
        string? toolsetName = null,
        ToolSurfaceSource? source = null)
    {
        _allowedToolNames = allowedToolNames;
        ToolsetName = toolsetName;
        Source = source;
        ModeArg = modeArg;
        ActiveModes = activeModes;
        IncludeTools = includeTools;
        ExcludeTools = excludeTools;
        ActiveToolClasses = activeToolClasses;
        ClassModes = classModes ?? new Dictionary<string, IReadOnlyList<string>>();
    }
}
