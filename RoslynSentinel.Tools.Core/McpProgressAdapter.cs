using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using RoslynSentinel.Common.Data;

namespace RoslynSentinel.Tools.Core;

/// <summary>
/// Forwards engine progress reports to the MCP progress sink synchronously. Deliberately not
/// Progress&lt;T&gt;, which posts reports asynchronously and can reorder them or deliver them
/// after the tool call has returned.
/// </summary>
public sealed class McpProgressAdapter(IProgress<ProgressNotificationValue> inner) : IProgress<EngineProgress>
{
    public void Report(EngineProgress value) =>
        inner.Report(new ProgressNotificationValue { Progress = value.Progress, Total = value.Total, Message = value.Message });
}

public static class McpProgressExtensions
{
    public static IProgress<EngineProgress>? ToEngineProgress(this IProgress<ProgressNotificationValue>? progress) =>
        progress is null ? null : new McpProgressAdapter(progress);

    /// <summary>
    /// Builds the engine progress for a tool call from the SDK request context: reports go to the request's
    /// progress token (a fresh token when the caller sent none). Never null, so a service always gets a sink.
    /// </summary>
    public static IProgress<EngineProgress> ToEngineProgress(this RequestContext<CallToolRequestParams>? requestParams, CancellationToken cancellationToken)
    {
        ProgressToken progressToken = requestParams?.Params?.ProgressToken ?? new ProgressToken();
        IProgress<ProgressNotificationValue> progress = new Progress<ProgressNotificationValue>(msg => requestParams?.Server?.NotifyProgressAsync(progressToken, new ProgressNotificationValue() { Progress = msg.Progress, Total = msg.Total, Message = msg.Message }, null, cancellationToken));
        return new McpProgressAdapter(progress);
    }
}
