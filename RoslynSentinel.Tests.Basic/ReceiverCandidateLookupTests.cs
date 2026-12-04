using Microsoft.CodeAnalysis;
using RoslynSentinel.Engines.Basic;
using System.Threading;

namespace RoslynSentinel.Tests.Engines.Basic;

// Pins ReceiverCandidateLookup.FindCandidates directly on a semantic model, without a workspace manager or disk fixture.
[TestFixture]
public class ReceiverCandidateLookupTests
{
    [Test]
    public async Task CrossCompilationSiblingField_IsReturnedAsCandidateAsync()
    {
        // Mirrors CrossProjectSiblingField_ClassifiesAsValidNotNoCandidateIntroducibleAsync: the destination type is
        // resolved in the upstream compilation, while the call site and its sibling field live in the downstream one.
        const string upstreamSource = """
            namespace UpstreamLib;

            public class UpstreamServiceA
            {
                public void Foo()
                {
                }
            }

            public class UpstreamServiceB
            {
            }
            """;

        const string downstreamSource = """
            using UpstreamLib;

            namespace DownstreamApp;

            public class Caller
            {
                private readonly UpstreamServiceB _serviceB = new UpstreamServiceB();

                public void Do()
                {
                    var a = new UpstreamServiceA();
                    a.Foo();
                }
            }
            """;

        var solution = TestSolutionBuilder.CreateTwoProjectSolution(
            "UpstreamLib",
            [("UpstreamServiceA.cs", upstreamSource)],
            "DownstreamApp",
            [("Caller.cs", downstreamSource)]);

        var upstreamCompilation = await solution.Projects.Single(p => p.Name == "UpstreamLib").GetCompilationAsync();
        var destinationType = upstreamCompilation!.GetTypeByMetadataName("UpstreamLib.UpstreamServiceB");
        Assert.That(destinationType, Is.Not.Null, "Destination type must resolve in the upstream compilation.");

        var callerDocument = solution.Projects.Single(p => p.Name == "DownstreamApp").Documents.Single();
        var semanticModel = await callerDocument.GetSemanticModelAsync();

        // Position is the receiver expression 'a' in 'a.Foo()', matching how PreviewInstanceMoveCallSitesAsync looks up candidates.
        var position = downstreamSource.IndexOf("a.Foo()", StringComparison.Ordinal);

        var candidates = ReceiverCandidateLookup.FindCandidates(semanticModel!, position, destinationType!, CancellationToken.None);

        var names = candidates.Select(s => s.Name).ToList();
        Assert.That(names, Does.Contain("_serviceB"));
    }

    [Test]
    public async Task OuterClassFieldOfDestinationType_IsNotReturnedAsCandidateForNestedCallSiteAsync()
    {
        // Mirrors OuterClassFieldOfDestinationType_NotTreatedAsUnqualifiedCandidateForNestedCallSiteAsync: an outer
        // instance field of the destination type is not reachable unqualified from a nested class, so it must not be a candidate.
        const string downstreamSource = """
            namespace DownstreamApp;

            public class PreviewMoveClassA
            {
                public void Foo()
                {
                }
            }

            public class PreviewMoveClassB
            {
            }

            public class PreviewMoveOuterFixture
            {
                private PreviewMoveClassB _outerFieldOfDestinationType;

                public class PreviewMoveNestedFixture
                {
                    private PreviewMoveClassA _innerFieldOfSourceType;

                    public void Do()
                    {
                        _innerFieldOfSourceType = new PreviewMoveClassA();
                        _innerFieldOfSourceType.Foo();
                    }
                }
            }
            """;

        var solution = TestSolutionBuilder.CreateTwoProjectSolution(
            "UpstreamLib",
            [("Unrelated.cs", "namespace UpstreamLib;\n\npublic class Unrelated\n{\n}\n")],
            "DownstreamApp",
            [("Fixture.cs", downstreamSource)]);

        var callerDocument = solution.Projects.Single(p => p.Name == "DownstreamApp").Documents.Single();
        var semanticModel = await callerDocument.GetSemanticModelAsync();
        var destinationType = semanticModel!.Compilation.GetTypeByMetadataName("DownstreamApp.PreviewMoveClassB");
        Assert.That(destinationType, Is.Not.Null, "Destination type must resolve in the call site compilation.");

        // Position is the receiver expression '_innerFieldOfSourceType' in its nested-class call site.
        var position = downstreamSource.IndexOf("_innerFieldOfSourceType.Foo()", StringComparison.Ordinal);

        var candidates = ReceiverCandidateLookup.FindCandidates(semanticModel, position, destinationType!, CancellationToken.None);

        var names = candidates.Select(s => s.Name).ToList();
        Assert.That(names, Does.Not.Contain("_outerFieldOfDestinationType"));
    }
}
