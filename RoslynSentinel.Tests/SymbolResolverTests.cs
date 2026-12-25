using Microsoft.CodeAnalysis;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests;

/// <summary>
/// SymbolResolver.ResolveFromWireAsync over a committed solution: a known doc-comment id resolves to its symbol, an
/// unknown id raises NotFound for a symbol whose facts name the retry target.
/// </summary>
[TestFixture]
[Category("WorkspaceTools")] // Not parallel: shares ToolCallHint's process-wide catalog with the other hint tests.
public class SymbolResolverTests
{
    private const string ProjectName = "TestProj";
    private const string KnownId = "T:Fixture.OrderPricingCalculator";
    private const string MissingId = "M:Missing.Nope.DoThing";

    private static Solution BuildSolution() =>
        TestSolutionBuilder.CreateSolutionWithProject(ProjectName, new[] { (OrderPricingFixture.FileName, OrderPricingFixture.Source) });

    [Test]
    public async Task ResolveFromWireAsync_KnownId_ReturnsSymbol()
    {
        var solution = BuildSolution();
        var resolver = new SymbolResolver(ct => Task.FromResult(solution));

        var resolution = await resolver.ResolveFromWireAsync(ProjectName, KnownId, CancellationToken.None);

        Assert.That(resolution.Symbol, Is.Not.Null);
    }

    [Test]
    public async Task ResolveFromWireAsync_UnknownId_ThrowsNotFound()
    {
        var solution = BuildSolution();
        var resolver = new SymbolResolver(ct => Task.FromResult(solution));

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await resolver.ResolveFromWireAsync(ProjectName, MissingId, CancellationToken.None));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Symbol));
    }

    [Test]
    public async Task UnknownId_ReportsRetryTargetWithFailedId()
    {
        const string typoId = "T:Fixture.OrderPricingCalculatr";
        var solution = BuildSolution();
        var resolver = new SymbolResolver(ct => Task.FromResult(solution));

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await resolver.ResolveFromWireAsync(ProjectName, typoId, CancellationToken.None));

        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Symbol));
        var retry = ex.Facts.OfType<RetryTargetHint>().Single(h => h.CorrectedValue == KnownId);
        Assert.That(retry.FailedValue, Is.EqualTo(typoId));
    }
}
