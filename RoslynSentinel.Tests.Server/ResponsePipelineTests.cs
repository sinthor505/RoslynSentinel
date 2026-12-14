using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using RoslynSentinel.Server.Advanced.Response;

namespace RoslynSentinel.Tests.Server;

/// <summary>How <see cref="ResponsePipeline.Compose"/> nests the stage list.</summary>
[TestFixture]
public class ResponsePipelineTests
{
    [Test]
    public async Task Compose_RunsStagesInListOrder()
    {
        var calls = new List<string>();
        ResponseStage Stage(string name) => new(name, next => async (context, cancellationToken) =>
        {
            calls.Add(name + ":before");
            var result = await next(context, cancellationToken);
            calls.Add(name + ":after");
            return result;
        });
        McpRequestHandler<CallToolRequestParams, CallToolResult> tool = (_, _) =>
        {
            calls.Add("tool");
            return ValueTask.FromResult(new CallToolResult());
        };

        var handler = ResponsePipeline.Compose([Stage("first"), Stage("second")])(tool);

        // The synthetic stages never read the context.
        await handler(null!, CancellationToken.None);

        Assert.That(calls, Is.EqualTo(new[] { "first:before", "second:before", "tool", "second:after", "first:after" }));
    }
}
