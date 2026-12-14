using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace RoslynSentinel.Server.Advanced.Response;

/// <summary>Turns the ordered stage list into the one call-tool filter the host registers.</summary>
public static class ResponsePipeline
{
    /// <summary>
    /// Folds <paramref name="stages"/> from last to first around <c>next</c>, as the SDK folds its own filter list, so
    /// <c>stages[0]</c> is the outermost stage: its code before <c>next</c> runs first and its code after runs last.
    /// </summary>
    public static McpRequestFilter<CallToolRequestParams, CallToolResult> Compose(IReadOnlyList<ResponseStage> stages)
    {
        ArgumentNullException.ThrowIfNull(stages);

        return next =>
        {
            var handler = next;
            for (var i = stages.Count - 1; i >= 0; i--)
            {
                handler = stages[i].Filter(handler);
            }

            return handler;
        };
    }
}
