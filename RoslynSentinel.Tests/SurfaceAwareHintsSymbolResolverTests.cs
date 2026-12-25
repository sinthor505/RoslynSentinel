using Microsoft.CodeAnalysis;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Engines.Core.Lookup;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests;

/// <summary>
/// The not-found facts from <see cref="SymbolWireResolver.ResolveAsync"/>: a miss with no similar name carries the list fact
/// and no retry target. Rendering of the facts is covered by the renderer tests.
/// </summary>
[TestFixture]
[Category("WorkspaceTools")] // Not parallel: shares ToolCallHint's process-wide catalog with the other hint tests.
public class SurfaceAwareHintsSymbolResolverTests
{
    private const string ProjectName = "TestProj";
    private const string MissingId = "M:Missing.Nope.DoThing";

    private static Solution BuildSolution() =>
        TestSolutionBuilder.CreateSolutionWithProject(ProjectName, new[] { (OrderPricingFixture.FileName, OrderPricingFixture.Source) });

    private static async Task<NotFoundException> MissAsync()
    {
        var solution = BuildSolution();
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await SymbolWireResolver.ResolveAsync(
            (handle, ct) => Task.FromResult<ISymbol?>(null),
            ct => Task.FromResult(solution),
            ProjectName,
            MissingId,
            CancellationToken.None));
        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Symbol));
        return ex;
    }

    [Test]
    public async Task ResolveAsync_NoSimilarName_ReportsListFactAndNoRetryTarget()
    {
        var ex = await MissAsync();

        Assert.That(ex.Facts, Has.Some.InstanceOf<SymbolListHint>());
        Assert.That(ex.Facts, Has.None.InstanceOf<RetryTargetHint>());
    }
}
