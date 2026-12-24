using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
[Category("MsToolAugmentEngine")]
public class TransformOutputTests
{
    private FakeWorkspaceManager _mgr = null!;

    [SetUp]
    public void SetUp() => _mgr = FakeWorkspaceManager.ReadWrite();

    [TearDown]
    public void TearDown() => _mgr?.Dispose();

    private void SetSource(string source) =>
        _mgr.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Test.cs", source)]));

    [Test]
    public async Task PreviewRenameImpact_TextResolvesToALongerName_ThrowsNotFound()
    {
        SetSource("class C { void M() { int CounterTotal = 0; } }");
        var engine = Support.Basic.TestEngines.DiscoveryEngine(_mgr);

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await engine.PreviewRenameImpactAsync("Test.cs", "Counter"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }
}
