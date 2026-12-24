using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Server.Advanced.ToolSurface;

namespace RoslynSentinel.Server.Advanced;

/// <summary>
/// Installs the SDK-bearing implementation behind the static hook in <c>Common</c>
/// (<see cref="ToolCallHint.FallbackCatalogFactory"/>), so that type names no SDK type itself.
/// Called from the registration extension that registers <c>ToolSurfaceController</c>, which hosted and console
/// composition both use. The hook is a process-wide static.
/// </summary>
public static class ToolSurfaceHooks
{
    /// <summary>Sets the hook. Idempotent: every call assigns the same implementation.</summary>
    public static void Install()
    {
        ToolCallHint.FallbackCatalogFactory = ToolSignatureCatalogReflection.FromLoadedAssemblies;
    }
}
