using Microsoft.CodeAnalysis;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Lookup;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Common;

/// <summary>
/// T9 (plan_exception_taxonomy Step 12): <see cref="SymbolWireResolver.ResolveAsync"/> throws family exceptions, so the pipeline
/// records the missing-target kind from the exception type.
/// </summary>
public class ErrorPolicySymbolWireResolverRouteTests
{
    private const string ProjectName = "TestProj";

    private const string Source = "namespace Demo { public class Target { public void Run(int a) { } public void Run(string b) { } } }";

    private static Solution BuildSolution() =>
        TestSolutionBuilder.CreateSolutionWithProject(ProjectName, new[] { ("Target.cs", Source) });

    private static Task<SymbolResolution> ResolveAsync(string docCommentId)
    {
        var solution = BuildSolution();
        return SymbolWireResolver.ResolveAsync(
            (handle, ct) => Task.FromResult<ISymbol?>(null),
            ct => Task.FromResult(solution),
            ProjectName,
            docCommentId,
            CancellationToken.None);
    }

    [Test]
    public async Task ResolveAsync_UnknownId_ThrowsNotFoundWithSymbolKind()
    {
        const string id = "M:Missing.Nope.DoThing";

        var ex = await Assert.ThrowsAsync<NotFoundException>(() => ResolveAsync(id));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Symbol));
        Assert.That(ex.MissingTargetName, Is.EqualTo(id));
    }

    [Test]
    public async Task ResolveAsync_IdWithoutKindPrefix_ThrowsNotFoundWithSymbolKind()
    {
        var ex = await Assert.ThrowsAsync<NotFoundException>(() => ResolveAsync("0cbca485@2026"));

        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Symbol));
    }

    [Test]
    public async Task ResolveAsync_SeveralOverloads_ThrowsInvalidArgument()
    {
        var ex = await Assert.ThrowsAsync<InvalidArgumentException>(() => ResolveAsync("M:Demo.Target.Run"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(ex, Is.Not.InstanceOf<NotFoundException>());
    }
}
