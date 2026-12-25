using System.ComponentModel;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Metadata;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.CallGuards;
using RoslynSentinel.Tools.Core.Envelope;
using RoslynSentinel.Tools.Core.Metadata;

namespace RoslynSentinel.Server.Advanced.ServerControl;

/// <summary>
/// MCP surface for GetLargeResult; reading and paging is <see cref="LargeResultReader"/>.
/// </summary>
[McpServerToolType]
public class LargeResultTools
{
    private readonly LargeResultReader _largeResultReader;

    public LargeResultTools(LargeResultReader largeResultReader)
    {
        _largeResultReader = largeResultReader;
    }

    // Allowed while halted: the other allowed tools can return a resultId that only this tool can page.
    [UnrecoverableBreaker(UnrecoverableBreakerAccess.Allowed)]
    [McpServerTool(Name = "GetLargeResult", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Description("Pages a stored large result (the largeResult pointer). offset counts units of its sequence (list records interleaved, or lines); follow nextOffset until hasMoreData is false. path is only for results whose largeResult lists omitted.")]
    public Task<SentinelCallToolResult<object>> GetLargeResultTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("The resultId from the original truncated result.")]
        [Consumes(DataTag.ResultId)] string resultId,
        [Description("Max units (records or lines) per page; omit to fill the size budget.")]
        [ToolOption(ToolOptionTag.ResultLimit)] int? limit = null,
        [Description("Units (records or lines) to skip: the previous nextOffset.")]
        [ToolOption(ToolOptionTag.Offset)] int offset = 0,
        [Description("Only for results whose largeResult lists omitted: the omitted[].path to page (default first); ignored otherwise.")]
        string? path = null,
        CancellationToken cancellationToken = default)
        => _largeResultReader.GetLargeResult(reason, resultId, limit, offset, path: path, cancellationToken: cancellationToken);
}
