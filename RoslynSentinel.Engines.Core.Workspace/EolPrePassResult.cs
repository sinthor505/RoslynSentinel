using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.Core.Workspace;

/// <summary>
/// Output of <see cref="EolPrePass.ComputeEolPrePass"/>: the bytes to write per file, the attribution findings,
/// and a refusal (non-null only when a converted file is not a single line-ending style).
/// </summary>
internal sealed record EolPrePassResult(Dictionary<string, string> ContentsToWrite, List<OtherDataItem> Findings, string? Refusal, string? RefusalFile);
