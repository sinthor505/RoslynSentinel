using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>InspectSymbol keeps the structured rows of an engine refusal, for both aspects.</summary>
[TestFixture]
public sealed class InspectSymbolRowsTests
{
    private const string FileName = "Probe.cs";

    private const string Calc = """
        public class Calc
        {
            public int Add(int left, int right)
            {
                return left + right;
            }
        }
        """;

    private static async Task<SentinelCallToolResult<object>> InspectAsync(string snippet, InspectSymbolAspect aspect)
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Calc));
        using var provider = Support.Basic.TestTools.ToolContainer(workspace.Manager);
        var service = new SymbolNavigationService(
            provider.GetRequiredService<SymbolNavigationEngine>(),
            provider.GetRequiredService<ImpactAnalyzer>(),
            workspace.Manager,
            NullLogger<SymbolNavigationService>.Instance);

        return await TestCall.Run(() => service.InspectSymbol(reason: "test inspect rows", workspace.PathOf(FileName), snippet, aspect));
    }

    [TestCase(InspectSymbolAspect.info)]
    [TestCase(InspectSymbolAspect.blastRadius)]
    public async Task SeveralNames_IsAmbiguousWithOneRowPerName(InspectSymbolAspect aspect)
    {
        var result = await InspectAsync("return left + right;", aspect);

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(result.ErrorData.StructuredDetail!.OfType<AmbiguousCandidate>().Count(), Is.EqualTo(2));
    }

    [TestCase(InspectSymbolAspect.info)]
    [TestCase(InspectSymbolAspect.blastRadius)]
    public async Task SnippetNotInFile_NotFoundKeepsTheSnippetDetail(InspectSymbolAspect aspect)
    {
        var result = await InspectAsync("return left * right;", aspect);

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.ErrorData.StructuredDetail!.OfType<SnippetFailureDetail>(), Is.Not.Empty);
    }
}
