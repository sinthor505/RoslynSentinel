using RoslynSentinel.Common;
using RoslynSentinel.Common.ToolSurface;

namespace RoslynSentinel.Server.Advanced.ToolSurface;

/// <summary>
/// Name-based tool switching behind <c>McpToolsetControl</c>: resolves tool, class or toolset names, raises the
/// <see cref="RuntimeNamesChanged"/> persistence event and keeps the tools/list_changed counters. The collection
/// mutation lives in <see cref="ToolSurfaceController.ApplyNames"/>, the single writer; this service is a facade over
/// it. The SDK raises <c>notifications/tools/list_changed</c> when the collection changes on a stateful transport, and
/// each apply runs inside one <c>DeferChangedEvents</c> scope, so N tools are one notification.
/// </summary>
public sealed class ToolsetService
{
    private readonly Lock _gate = new();
    private readonly ToolSurfaceController _surface;
    private readonly IDeclaredToolCatalog? _catalog;
    private int _toolListChangedRaised; // guarded by _gate
    private int _toolListSubscriptionRequests; // guarded by _gate

    /// <summary>
    /// Raised after a real name-based enable or disable (not a no-op), outside the lock, with the tool names enabled and
    /// the tool names disabled relative to <see cref="ToolSurfaceFilter.StartupToolNames"/>. A subscriber that throws is
    /// swallowed by <see cref="SetEnabled(IReadOnlyCollection{string}, bool, IReadOnlyDictionary{string, string})"/>.
    /// </summary>
    public event Action<IReadOnlyList<string>, IReadOnlyList<string>>? RuntimeNamesChanged;

    /// <summary>Creates the service over a tool surface controller, which supplies the server options it mutates.</summary>
    /// <param name="surface">The controller whose server options' <c>ToolCollection</c> is mutated.</param>
    /// <param name="catalog">The declared tool catalog <c>SetEnabled</c> resolves against; null makes it throw <see cref="InvalidOperationException"/>.</param>
    public ToolsetService(
        ToolSurfaceController surface,
        IDeclaredToolCatalog? catalog = null)
    {
        _surface = surface;
        _catalog = catalog;
    }

    /// <summary>The tool names runtime toolsets currently have on the live surface. Read from the controller.</summary>
    public IReadOnlyCollection<string> DynamicToolNames => _surface.RuntimeToolNames;

    /// <summary>
    /// Number of SetEnabled calls that mutated the tool collection (added or removed at least one tool). These are the
    /// changes that make the SDK raise notifications/tools/list_changed on a stateful transport; it is not proof that a
    /// client received the notification.
    /// </summary>
    public int ToolListChangedRaised
    {
        get
        {
            lock (_gate)
            {
                return _toolListChangedRaised;
            }
        }
    }

    /// <summary>
    /// Number of subscriptions/listen requests (2026-07-28 and later clients) that asked for notifications/tools/list_changed. Zero with a client on the initialize handshake (2025-11-25 and earlier), which gets the session-wide broadcast instead.
    /// </summary>
    public int ToolListSubscriptionRequests
    {
        get
        {
            lock (_gate)
            {
                return _toolListSubscriptionRequests;
            }
        }
    }

    /// <summary>
    /// Called by the incoming message filter for each subscriptions/listen request whose notifications.toolsListChanged is true.
    /// </summary>
    public void RecordToolListSubscriptionRequest()
    {
        lock (_gate)
        {
            _toolListSubscriptionRequests++;
        }
    }

    /// <summary>
    /// Switches the tools named by <paramref name="names"/> (tool, class or toolset names) on or off. Idempotent.
    /// The names are resolved with <see cref="ToolsetResolver.ResolveNames"/> and applied by
    /// <see cref="ToolSurfaceController.ApplyNames"/>; the returned change carries the requested names.
    /// </summary>
    /// <param name="names">Tool, class or toolset names.</param>
    /// <param name="enabled">True to enable, false to disable.</param>
    /// <param name="restoredToolSets">
    /// Tool name to the toolset name a saved run enabled it through; used for a tool that <paramref name="names"/> names
    /// directly, when no requested toolset covers it. Null for none.
    /// </param>
    /// <exception cref="ToolsetValidationException">An entry is not a tool, class or toolset name; nothing was changed. The problems carry candidates.</exception>
    /// <exception cref="InvalidOperationException">The service has no declared tool catalog, or the server has no tool collection or filter.</exception>
    public ToolSurfaceChange SetEnabled(IReadOnlyCollection<string> names, bool enabled,
        IReadOnlyDictionary<string, string>? restoredToolSets = null)
    {
        ArgumentNullException.ThrowIfNull(names);
        var catalog = _catalog
            ?? throw new InvalidOperationException("This toolset service was built without a declared tool catalog, so tools cannot be switched by name.");

        // Throws ToolsetValidationException before any change when an entry is unknown.
        var resolved = ToolsetResolver.ResolveNames(names, ToolsetFileLoader.TryLoadShipped, catalog);
        // The first requested name that covers a tool decides its attribution; a tool or class name leaves it without a set.
        var firstCover = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            var toolSet = ToolsetResolver.IsToolsetName(name, ToolsetFileLoader.TryLoadShipped, catalog) ? name : null;
            foreach (var tool in ToolsetResolver.ResolveNames([name], ToolsetFileLoader.TryLoadShipped, catalog))
            {
                firstCover.TryAdd(tool, toolSet);
            }
        }

        var requestedToolSets = firstCover.Where(p => p.Value is not null)
            .ToDictionary(p => p.Key, p => p.Value!, StringComparer.Ordinal);
        if (restoredToolSets is not null)
        {
            foreach (var (tool, toolSet) in restoredToolSets)
            {
                if (resolved.Contains(tool))
                {
                    requestedToolSets.TryAdd(tool, toolSet);
                }
            }
        }

        var applied = _surface.ApplyNames(resolved.Order(StringComparer.Ordinal).ToArray(), enabled, requestedToolSets);
        var result = applied with { Names = names.ToArray() };
        lock (_gate)
        {
            if (result.AddedTools.Count + result.RemovedTools.Count > 0)
            {
                _toolListChangedRaised++;
            }
        }

        if (result.Changed && GetRuntimeDelta() is var (added, removed))
        {
            try
            {
                RuntimeNamesChanged?.Invoke(added, removed);
            }
            catch
            {
                // Persistence subscribers must never fail a toolset switch.
            }
        }

        return result;
    }

    /// <summary>
    /// Resolves tool, class or toolset names to tool names without changing the surface.
    /// </summary>
    /// <exception cref="ToolsetValidationException">An entry is not a tool, class or toolset name; the problems carry candidates.</exception>
    /// <exception cref="InvalidOperationException">The service has no declared tool catalog.</exception>
    public IReadOnlySet<string> ResolveNames(IReadOnlyCollection<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        var catalog = _catalog
            ?? throw new InvalidOperationException("This toolset service was built without a declared tool catalog, so tool names cannot be resolved.");
        return ToolsetResolver.ResolveNames(names, ToolsetFileLoader.TryLoadShipped, catalog);
    }

    /// <summary>
    /// The toolset name each runtime-enabled tool was requested through, from the live surface snapshot; a tool named by
    /// itself or its class has no entry. Empty when the surface has no tool collection yet.
    /// </summary>
    public IReadOnlyDictionary<string, string> GetRuntimeToolSets() =>
        _surface.Current.Tools
            .Where(t => t.Origin == ToolSurfaceOrigin.RuntimeToolset && t.ToolSet is not null)
            .ToDictionary(t => t.Name, t => t.ToolSet!, StringComparer.Ordinal);

    /// <summary>
    /// The tool names enabled and the tool names disabled at runtime, relative to <see cref="ToolSurfaceFilter.StartupToolNames"/>;
    /// null when the server has no enabled-name filter.
    /// </summary>
    public (IReadOnlyList<string> Enabled, IReadOnlyList<string> Disabled)? GetRuntimeDelta()
    {
        if (_surface.Filter is not { } filter)
        {
            return null;
        }

        var enabledNow = filter.EnabledToolNames;
        var added = enabledNow.Where(n => !filter.StartupToolNames.Contains(n)).Order(StringComparer.Ordinal).ToArray();
        var removed = filter.StartupToolNames.Where(n => !enabledNow.Contains(n)).Order(StringComparer.Ordinal).ToArray();
        return (added, removed);
    }
}
