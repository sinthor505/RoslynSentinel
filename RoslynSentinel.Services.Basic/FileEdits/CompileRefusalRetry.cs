using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.NotFound;

namespace RoslynSentinel.Services.Basic.FileEdits;

/// <summary>The next-call facts of a text tool's compile refusal (the tools that take <c>validateOnApply</c>).</summary>
internal static class CompileRefusalRetry
{
    /// <summary>
    /// The re-read facts the chokepoint put on <paramref name="refusal"/> when a target changed since the agent read it
    /// (a repeat without the gate would be refused with StaleRead); otherwise the same call with validateOnApply:false,
    /// or nothing for a tool that has no such parameter. The renderer drops that call where the schema profile hides it.
    /// </summary>
    public static IReadOnlyList<IEngineHint> FactsFor(WriteRejectedException refusal, bool takesValidateOnApply = true)
    {
        var reread = refusal.Failure.Facts.OfType<ReadTargetHint>().ToList<IEngineHint>();
        if (reread.Count > 0 || !takesValidateOnApply)
        {
            return reread;
        }

        return [new RetryInputsHint(new Dictionary<string, string> { ["validateOnApply"] = "false" }, [])];
    }
}
