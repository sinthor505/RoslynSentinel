namespace RoslynSentinel.Services.Core;

/// <summary>
/// Ambient per-call answer to "is this tool callable on the active surface?". The server sets <see cref="Current"/> once per
/// call; renderers read <see cref="IsCallable"/>. Null means everything is callable.
/// </summary>
public static class HintRenderContext
{
    private static readonly AsyncLocal<Func<string, bool>?> CurrentValue = new();

    public static Func<string, bool>? Current
    {
        get => CurrentValue.Value;
        set => CurrentValue.Value = value;
    }

    public static bool IsCallable(string toolName)
    {
        var current = Current;
        return current is null || current(toolName);
    }
}
