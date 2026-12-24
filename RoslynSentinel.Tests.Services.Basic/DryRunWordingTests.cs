using RoslynSentinel.Common;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Services.Basic;

// A dry run writes nothing, so its description must not claim a change; a summary comment's description must name the
// declaration it landed on, because a class and its constructor share a name.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class DryRunWordingTests
{
    private static readonly string Source = "namespace N;\npublic class Foo\n{\n    public Foo(int x) { }\n}\n".ReplaceLineEndings("\r\n");

    [Test]
    public async Task MemberAdd_DryRun_SaysWouldAddAsync()
    {
        using var workspace = InMemoryWorkspace.Create(("Foo.cs", Source));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Foo.cs"), operation: MemberAction.addMember, containerName: "Foo", newMemberSource: "public int Y() => 1;", dryRun: true, autoStage: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var summary = (AppliedChangeSummary)result.SuccessData!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(summary.Description, Does.StartWith("Would add "));
            Assert.That(workspace.ReadText("Foo.cs"), Is.EqualTo(Source));
        }
    }

    [TestCase(PreferredTarget.constructor, "constructor 'Foo' in 'Foo'")]
    [TestCase(PreferredTarget.@class, "class 'Foo'")]
    public async Task SummaryCommentAdd_DryRun_SaysWouldAddAndNamesTheTargetAsync(PreferredTarget preferredTarget, string expectedTarget)
    {
        using var workspace = InMemoryWorkspace.Create(("Foo.cs", Source));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringExtractionDocsService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.SummaryComment(reason: "test message", filePath: workspace.PathOf("Foo.cs"), operation: AddRemoveViewAction.add, targetName: "Foo", summaryText: "Foo summary text.", preferredTarget: preferredTarget, dryRun: true, autoStage: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var summary = (AppliedChangeSummary)result.SuccessData!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(summary.Description, Is.EqualTo($"Would add XML summary comment to {expectedTarget} in Foo.cs."));
            Assert.That(workspace.ReadText("Foo.cs"), Is.EqualTo(Source));
        }
    }
}
