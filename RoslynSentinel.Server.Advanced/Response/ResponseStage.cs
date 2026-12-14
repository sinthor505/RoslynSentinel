using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace RoslynSentinel.Server.Advanced.Response;

/// <summary>One stage of the response pipeline: the name the order tests pin and the SDK call-tool filter it runs.</summary>
public sealed record ResponseStage(string Name, McpRequestFilter<CallToolRequestParams, CallToolResult> Filter);
