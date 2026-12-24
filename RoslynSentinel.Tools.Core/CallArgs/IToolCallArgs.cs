namespace RoslynSentinel.Tools.Core.CallArgs;

/// <summary>Marks a type that builds typed arguments for one tool's call.</summary>
/// <remarks>Declared in its target-home namespace while the file sits in Common (plan_render_hints_at_top_layer, D36).</remarks>
public interface IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    static abstract string ToolName { get; }
}
