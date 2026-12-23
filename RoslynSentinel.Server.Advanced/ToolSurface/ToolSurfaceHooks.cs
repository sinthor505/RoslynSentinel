using System.Reflection;

using Microsoft.Extensions.AI;

using ModelContextProtocol.Protocol;

using RoslynSentinel.Common;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Server.Advanced;

/// <summary>
/// Installs the three SDK-bearing implementations behind the static hooks in <c>Common</c>
/// (<see cref="ActiveToolSurface.DeclaredToolSource"/>, <see cref="ToolCallHint.FallbackCatalogFactory"/>,
/// <see cref="ToolResultMarshaller.SdkContentPredicate"/>), so those types name no SDK type themselves.
/// Called from the registration extension that registers <c>ToolSurfaceController</c>, which hosted and console
/// composition both use. The hooks are process-wide statics.
/// </summary>
public static class ToolSurfaceHooks
{
    /// <summary>Sets all three hooks. Idempotent: every call assigns the same implementations.</summary>
    public static void Install()
    {
        ActiveToolSurface.DeclaredToolSource = DeclaredTools;
        ToolCallHint.FallbackCatalogFactory = ToolSignatureCatalogReflection.FromLoadedAssemblies;
        ToolResultMarshaller.SdkContentPredicate = IsSdkContent;
    }

    private static IReadOnlyDictionary<string, string> DeclaredTools(Assembly[] assemblies)
    {
        var byTool = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (toolName, className) in McpToolSchemaPatcher.DiscoverAllDeclaredTools(assemblies))
        {
            byTool.TryAdd(toolName, className);
        }

        return byTool;
    }

    // The shapes the SDK turns into content itself (the former ToolResultMarshaller.Passthrough pattern, minus null and string).
    private static bool IsSdkContent(object? result) =>
        result is ContentBlock or AIContent or CallToolResult or IEnumerable<AIContent> or IEnumerable<ContentBlock>;
}
