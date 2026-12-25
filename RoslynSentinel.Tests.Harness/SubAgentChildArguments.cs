using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using RoslynSentinel.Common.Llm;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Services.Advanced.SubAgent;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Harness;

public static class SubAgentChildArguments
{
    internal static IReadOnlyList<string> ChildServerArguments() =>
        SubAgentChildServerLauncher.BuildServerArguments(@"C:\wt", "some-model", @"C:\logs", "run-1");

}
