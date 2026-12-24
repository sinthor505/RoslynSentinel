using System.Collections.Generic;
using System.Text.Json.Serialization;
using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.Core.EditApplication;

/// <summary>One edit of a batch that failed (rejected batch) or had no effect (reported on a successful batch): its position in the batch, the target it named, and the failure.</summary>
public sealed record BatchEditFailure(int Index, string Target, string ErrorCode, string Message)
{
    /// <summary>Typed facts of the failure for a layer above to render; not serialized.</summary>
    [JsonIgnore] public IReadOnlyList<IEngineHint> Facts { get; init; } = [];
}
