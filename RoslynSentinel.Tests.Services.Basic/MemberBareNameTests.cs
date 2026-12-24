using RoslynSentinel.Common;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Services.Basic.BatchItems;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Services.Basic;

// A write tool given a bare file name edits the one loaded file with that name and reports a FileResolved finding;
// before, it wrote a new file at the solution root and left the real one untouched.
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("RefactoringStructuralTools")] // sentinel:auto-category
public sealed class MemberBareNameTests
{
    private const string TargetSource = """
        namespace N;

        public class Foo
        {
            public int Y() => 1;
        }
        """;

    private static string Crlf(string text) => text.ReplaceLineEndings("\r\n");

    private static InMemoryWorkspace CreateWorkspace(params (string RelativePath, string Source)[] files)
    {
        var workspace = InMemoryWorkspace.Create([.. files.Select(f => (f.RelativePath, Crlf(f.Source)))]);
        workspace.Manager.SolutionPath = workspace.PathOf("Test.sln");
        return workspace;
    }

    [Test]
    public async Task MemberReplace_BareFileName_EditsTheRealFileAndReportsFileResolvedAsync()
    {
        using var workspace = CreateWorkspace(("Sub/Target.cs", TargetSource));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(reason: "bare name test", filePath: "Target.cs", operation: MemberAction.replace, memberName: "Y", newMemberSource: "public int Y() => 2;", autoStage: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var summary = (AppliedChangeSummary)result.SuccessData!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(workspace.ReadText("Sub/Target.cs"), Does.Contain("=> 2;"));
            Assert.That(workspace.Manager.CurrentSolution!.GetDocumentIdsWithFilePath(workspace.PathOf("Target.cs")), Is.Empty);
            Assert.That(summary.AffectedFiles!.Select(f => Path.GetFullPath(f.Absolute)), Has.Some.EqualTo(Path.GetFullPath(workspace.PathOf("Sub/Target.cs"))));
            Assert.That(summary.OtherData, Has.Some.Matches<OtherDataItem>(item => item.Source == OtherDataItem.Sources.FileResolved));
        }
    }

    [Test]
    public async Task MemberReplace_FullPath_HasNoFileResolvedFindingAsync()
    {
        using var workspace = CreateWorkspace(("Sub/Target.cs", TargetSource));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(reason: "full path test", filePath: workspace.PathOf("Sub/Target.cs"), operation: MemberAction.replace, memberName: "Y", newMemberSource: "public int Y() => 2;", autoStage: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var summary = (AppliedChangeSummary)result.SuccessData!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(workspace.ReadText("Sub/Target.cs"), Does.Contain("=> 2;"));
            Assert.That(summary.OtherData ?? [], Has.None.Matches<OtherDataItem>(item => item.Source == OtherDataItem.Sources.FileResolved));
        }
    }

    [Test]
    public async Task ModifyAttributeBatch_BareFileNames_EditTheRealFilesAsync()
    {
        const string sourceA = """
            namespace N;

            [Obsolete]
            public class A
            {
            }
            """;
        const string sourceB = """
            namespace N;

            [Obsolete]
            public class B
            {
            }
            """;
        using var workspace = CreateWorkspace(("Sub/A.cs", sourceA), ("Sub/B.cs", sourceB));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.ModifyAttribute(
            reason: "bare name batch test",
            batchEdits:
            [
                new AttributeEdit { FilePath = "A.cs", TargetName = "A", ExistingAttribute = "Obsolete", Action = AttributeModifyAction.remove },
                new AttributeEdit { FilePath = "B.cs", TargetName = "B", ExistingAttribute = "Obsolete", Action = AttributeModifyAction.remove },
            ],
            dryRun: false, returnDiff: false, cancellationToken: default, autoStage: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var summary = result.SuccessData!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(workspace.ReadText("Sub/A.cs"), Does.Not.Contain("[Obsolete]"));
            Assert.That(workspace.ReadText("Sub/B.cs"), Does.Not.Contain("[Obsolete]"));
            Assert.That(workspace.Manager.CurrentSolution!.GetDocumentIdsWithFilePath(workspace.PathOf("A.cs")), Is.Empty);
            Assert.That(workspace.Manager.CurrentSolution!.GetDocumentIdsWithFilePath(workspace.PathOf("B.cs")), Is.Empty);
            Assert.That(summary.OtherData!.Count(item => item.Source == OtherDataItem.Sources.FileResolved), Is.EqualTo(2));
        }
    }
}
