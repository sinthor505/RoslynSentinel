using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Engines.Advanced.Meta;

namespace RoslynSentinel.Tools.Experimental.Meta;

/// <summary>
/// Result of <c>UnwrapResultEnvelope</c>: the applied change, the methods it converted and the ones it refused.
/// When nothing is written <see cref="Applied"/> is null and <see cref="Converted"/> is empty.
/// </summary>
public sealed record ResultUnwrapResult
{
    /// <summary>The applied (or dry-run) change; null when nothing was written.</summary>
    public required AppliedChangeSummary? Applied { get; init; }

    /// <summary>Names of the converted methods; empty when nothing was written.</summary>
    public required IReadOnlyList<string> Converted { get; init; }

    /// <summary>Methods left unchanged, each with the reason.</summary>
    public required IReadOnlyList<ResultUnwrapRefusal> Refused { get; init; }

    /// <summary>Test call sites wrapped in TestCall.Run (toolForwarders mode); null or empty in serviceMethods mode.</summary>
    public IReadOnlyList<TestCallSite>? WrappedCallSites { get; init; }

    /// <summary>Test call sites left for a manual fix, each with its shape (toolForwarders mode); null or empty in serviceMethods mode.</summary>
    public IReadOnlyList<TestCallSite>? ManualCallSites { get; init; }

    /// <summary>Follow-ups the rewrite leaves to the caller, such as a logger field with no uses left (toolForwarders mode); null or empty otherwise.</summary>
    public IReadOnlyList<string>? Notes { get; init; }
}
