using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.Core.Support;

/// <summary>The rewritten content of an augmented tool operation. A failure throws, so a returned result is a success.</summary>
public record MsAugmentResult(string UpdatedContent) : IOperationSuccess
{
    // TODO: remove MsAugmentResult.IsError and .Error once no test reads them.
    /// <summary>Always false; kept until the remaining test assertions drop it.</summary>
    [Obsolete("A returned MsAugmentResult is a success; a failure throws.")]
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => false;

    /// <summary>Always null; kept until the remaining test assertions drop it.</summary>
    [Obsolete("A returned MsAugmentResult is a success; a failure throws.")]
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Error => null;

    public static MsAugmentResult Ok(string content) => new(content);
}
