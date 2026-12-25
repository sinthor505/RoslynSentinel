
namespace RoslynSentinel.Server.Advanced;

/// <summary>
/// The hand-kept tool class lists. Which tools a launch serves is the toolset files' decision; these only say which
/// classes a toolset's <c>*</c> skips.
/// </summary>
public static class ToolClassRegistry
{
    /// <summary>
    /// Tool classes a toolset's <c>*</c> skips: they are served only by a toolset that names them. A policy choice kept by hand.
    /// </summary>
    public static readonly IReadOnlySet<string> OptInClasses = new HashSet<string>(["CodeTransformTools", "EditSnippetsTools", "ToolsetControlTools", "DeclarationTools", "ParameterEditTools"], StringComparer.Ordinal);

    /// <summary>
    /// Tool classes selected in every launch; not registry classes, so never counted or excludable.
    /// </summary>
    public static readonly IReadOnlySet<string> AlwaysOnToolClasses = new HashSet<string>(["ServerStatusTools", "McpToolSearchTools"], StringComparer.Ordinal);
}
