using Microsoft.Extensions.Logging;
using RoslynSentinel.Common.ToolSurface;

namespace RoslynSentinel.Rendering;

/// <summary>Collects hint gaps recorded during calls and the gaps predicted at startup; thread-safe once implemented.</summary>
/// <param name="logger">Receives a log line the first time each gap is recorded; optional.</param>
public sealed class HintGapRecorder(ILogger<HintGapRecorder>? logger = null) : IHintGapRecorder
{
    /// <inheritdoc />
    public void Record(string factType, string key, HintGapKind kind, IReadOnlyList<string> tools, string? reason)
    {
        throw new NotImplementedException(); // TODO: implement (Step 4a)
    }

    /// <inheritdoc />
    public void SetPredicted(IReadOnlyList<HintGap> predicted)
    {
        throw new NotImplementedException(); // TODO: implement (Step 4a)
    }

    /// <inheritdoc />
    public IReadOnlyList<HintGap> Snapshot()
    {
        throw new NotImplementedException(); // TODO: implement (Step 4a)
    }
}
