using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.Core.Support;

/// <summary>The rewritten content of an augmented tool operation. A failure throws, so a returned result is a success.</summary>
public record MsAugmentResult(string UpdatedContent) : IOperationSuccess
{
    public static MsAugmentResult Ok(string content) => new(content);
}
