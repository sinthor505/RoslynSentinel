using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Services.Basic;

/// <summary>Renders the thread-safety engine's facts into sentences.</summary>
public sealed class ThreadSafetyHintRendering : IEngineHintRenderer<ThreadSafetyHint>
{
    private const string ToolName = "GetMethodSource";
    private const string Tail = " shows the method as declared.";

    public string? Render(ThreadSafetyHint fact)
    {
        if (!HintRenderContext.IsCallable(ToolName))
        {
            return null;
        }

        return fact.Key switch
        {
            ThreadSafetyHintKey.MethodHasNoBlockBody => ToolCallHint.Call(ToolName, ("filePath", fact.FilePath), ("methodName", fact.MethodName)) + Tail,
            _ => null,
        };
    }
}
