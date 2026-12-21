namespace RoslynSentinel.Tools.Core;

/// <summary>
/// Return type for <c>describe_advanced_tool_options</c>. Contains the reference enumeration
/// (valid values, field tables, transform catalogues) that was removed from tool
/// descriptions to reduce per-session schema token cost.
/// </summary>
public sealed class ToolOptionsResult
{
    /// <summary>Human-readable reference table (operation×field lists, transform names, etc.).</summary>
    public string? Description
    {
        get; set;
    }

    /// <summary>Machine-readable map of option key -> field-list or value list.</summary>
    public Dictionary<string, object>? StructuredOptions
    {
        get; set;
    }

    /// <summary>True when the requested tool has an options table; false when the tool name is not in the covered set.</summary>
    public bool HasOptionsTable
    {
        get; set;
    }

    /// <summary>The tool names that have an options table. Set only when <see cref="HasOptionsTable"/> is false.</summary>
    public IReadOnlyList<string>? CoveredTools
    {
        get; set;
    }
}
