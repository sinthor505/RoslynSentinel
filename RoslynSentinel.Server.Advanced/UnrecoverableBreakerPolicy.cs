using System.Reflection;

using ModelContextProtocol.Server;
using RoslynSentinel.Tools.Core.CallGuards;

namespace RoslynSentinel.Server.Advanced;

/// <summary>
/// Policy for determining which tool names are allowed during an unrecoverable breaker trip.
/// Uses reflection to discover tool methods marked with [UnrecoverableBreaker(Allowed)].
/// </summary>
public static class UnrecoverableBreakerPolicy
{
    private static readonly Lazy<HashSet<string>> AllowedToolNamesInternal = new(
        () => BuildAllowedToolNames(),
        LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    /// Returns the set of tool names allowed during an unrecoverable breaker trip.
    /// </summary>
    public static IReadOnlyCollection<string> AllowedToolNames => AllowedToolNamesInternal.Value;

    /// <summary>
    /// Determines whether a tool name is allowed during an unrecoverable breaker trip.
    /// </summary>
    /// <param name="toolName">The tool name to check (null or empty returns false).</param>
    /// <returns>True if the tool is allowed; false otherwise.</returns>
    public static bool IsAllowed(string? toolName)
    {
        if (string.IsNullOrEmpty(toolName))
            return false;

        return AllowedToolNamesInternal.Value.Contains(toolName);
    }

    /// <summary>
    /// Discovers all tool methods with [UnrecoverableBreaker(Allowed)] by reflecting over loaded assemblies.
    /// </summary>
    private static HashSet<string> BuildAllowedToolNames()
    {
        var result = new HashSet<string>(StringComparer.Ordinal);

        try
        {
            var assemblies = AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => a.GetName().Name?.StartsWith("RoslynSentinel.") ?? false);

            foreach (var assembly in assemblies)
            {
                Type[] types;
                try
                {
                    types = assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    // Use only the types that loaded successfully
                    types = ex.Types.Where(t => t != null).ToArray()!;
                }

                foreach (var type in types)
                {
                    var toolTypeAttr = type.GetCustomAttribute<McpServerToolTypeAttribute>();
                    if (toolTypeAttr == null)
                        continue;

                    var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance);
                    foreach (var method in methods)
                    {
                        var toolAttr = method.GetCustomAttribute<McpServerToolAttribute>();
                        if (toolAttr == null)
                            continue;

                        var breakerAttr = method.GetCustomAttribute<UnrecoverableBreakerAttribute>();
                        if (breakerAttr?.Access == UnrecoverableBreakerAccess.Allowed)
                        {
                            var toolName = toolAttr.Name ?? method.Name;
                            if (!string.IsNullOrEmpty(toolName))
                            {
                                result.Add(toolName);
                            }
                        }
                    }
                }
            }
        }
        catch
        {
            // If reflection fails, return empty set (safe default: refuse all)
        }

        return result;
    }
}
