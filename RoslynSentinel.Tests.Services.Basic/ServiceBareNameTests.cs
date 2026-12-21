using RoslynSentinel.Common;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Services.Basic;

// A write tool given a bare file name edits the one loaded file with that name and reports a FileResolved finding;
// before, the wire path became a solution-root path that is no document. Covers the Step 15 sweep of the services
// other than RefactoringStructuralService (see MemberBareNameTests for that one).
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("RefactoringExtractionDocsTools")] // sentinel:auto-category
public sealed class ServiceBareNameTests
{
    private const string FooSource = """
        namespace N;

        public class Foo
        {
            public int Add(int a, string b) => a + b.Length;

            private string Unused() => "x";
        }
        """;

    private const string StaticSource = """
        public class Src
        {
            public static int Foo(int x) { return x + 1; }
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
    public async Task UsingDirective_BareFileName_EditsTheRealFileAsync()
    {
        using var workspace = CreateWorkspace(("Sub/Target.cs", FooSource));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringExtractionDocsService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.UsingDirective(reason: "bare name test", filePath: "Target.cs", operation: AddRemoveViewAction.add, namespaceName: "System.Text", autoStage: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var summary = (AppliedChangeSummary)result.SuccessData!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(workspace.ReadText("Sub/Target.cs"), Does.Contain("using System.Text;"));
            Assert.That(workspace.Manager.CurrentSolution!.GetDocumentIdsWithFilePath(workspace.PathOf("Target.cs")), Is.Empty);
            Assert.That(summary.AffectedFiles!.Select(f => Path.GetFullPath(f.Absolute)), Has.Some.EqualTo(Path.GetFullPath(workspace.PathOf("Sub/Target.cs"))));
            Assert.That(summary.OtherData, Has.Some.Matches<OtherDataItem>(item => item.Source == OtherDataItem.Sources.FileResolved));
        }
    }

    [Test]
    public async Task UsingDirective_FullPath_HasNoFileResolvedFindingAsync()
    {
        using var workspace = CreateWorkspace(("Sub/Target.cs", FooSource));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringExtractionDocsService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.UsingDirective(reason: "full path test", filePath: workspace.PathOf("Sub/Target.cs"), operation: AddRemoveViewAction.add, namespaceName: "System.Text", autoStage: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var summary = (AppliedChangeSummary)result.SuccessData!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(workspace.ReadText("Sub/Target.cs"), Does.Contain("using System.Text;"));
            Assert.That(summary.OtherData ?? [], Has.None.Matches<OtherDataItem>(item => item.Source == OtherDataItem.Sources.FileResolved));
        }
    }

    [Test]
    public async Task DeleteUnusedSymbol_BareFileName_DeletesInTheRealFileAsync()
    {
        using var workspace = CreateWorkspace(("Sub/Target.cs", FooSource));
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceProjectManagement.DeleteUnusedSymbol(reason: "bare name test", filePath: "Target.cs", symbolName: "Unused"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var summary = (AppliedChangeSummary)result.SuccessData!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(workspace.ReadText("Sub/Target.cs"), Does.Not.Contain("Unused"));
            Assert.That(workspace.Manager.CurrentSolution!.GetDocumentIdsWithFilePath(workspace.PathOf("Target.cs")), Is.Empty);
            Assert.That(summary.AffectedFiles!.Select(f => Path.GetFullPath(f.Absolute)), Has.Some.EqualTo(Path.GetFullPath(workspace.PathOf("Sub/Target.cs"))));
            Assert.That(summary.OtherData, Has.Some.Matches<OtherDataItem>(item => item.Source == OtherDataItem.Sources.FileResolved));
        }
    }

    [Test]
    public async Task ChangeSignature_BareFileName_EditsTheRealFileAsync()
    {
        using var workspace = CreateWorkspace(("Sub/Target.cs", FooSource));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.ChangeSignatureTool(
            reason: "bare name test",
            filePath: "Target.cs",
            methodName: "Add",
            parameters: [new ChangeSignatureParameterInput(OriginalIndex: 1), new ChangeSignatureParameterInput(OriginalIndex: 0)]));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var summary = result.SuccessData!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(workspace.ReadText("Sub/Target.cs"), Does.Contain("Add(string b, int a)"));
            Assert.That(workspace.Manager.CurrentSolution!.GetDocumentIdsWithFilePath(workspace.PathOf("Target.cs")), Is.Empty);
            Assert.That(summary.AffectedFiles!.Select(f => Path.GetFullPath(f.Absolute)), Has.Some.EqualTo(Path.GetFullPath(workspace.PathOf("Sub/Target.cs"))));
            Assert.That(summary.OtherData, Has.Some.Matches<OtherDataItem>(item => item.Source == OtherDataItem.Sources.FileResolved));
        }
    }

    [Test]
    public async Task MoveMember_BareFileName_MovesInTheRealFileAndCreatesTheNewClassBesideItAsync()
    {
        using var workspace = CreateWorkspace(("Sub/Refactor.cs", StaticSource));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "bare name test", sourceFilePath: "Refactor.cs", sourceClassName: "Src", memberNames: ["Foo"], targetClassName: "NewTarget"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var summary = result.SuccessData!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(workspace.ReadText("Sub/Refactor.cs"), Does.Not.Contain("Foo"));
            Assert.That(workspace.ReadText("Sub/NewTarget.cs"), Does.Contain("class NewTarget"));
            Assert.That(workspace.Manager.CurrentSolution!.GetDocumentIdsWithFilePath(workspace.PathOf("Refactor.cs")), Is.Empty);
            Assert.That(workspace.Manager.CurrentSolution!.GetDocumentIdsWithFilePath(workspace.PathOf("NewTarget.cs")), Is.Empty);
            Assert.That(summary.OtherData, Has.Some.Matches<OtherDataItem>(item => item.Source == OtherDataItem.Sources.FileResolved));
        }
    }

    [Test]
    public async Task MoveMember_SameBareNameForSourceAndTarget_ReportsOneFileResolvedFindingAsync()
    {
        using var workspace = CreateWorkspace(("Sub/Refactor.cs", StaticSource + "\n\npublic class NewTarget\n{\n}\n"));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "bare name test", sourceFilePath: "Refactor.cs", sourceClassName: "Src", memberNames: ["Foo"], targetClassName: "NewTarget", targetFilePath: "Refactor.cs"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(result.SuccessData!.OtherData!.Count(item => item.Source == OtherDataItem.Sources.FileResolved), Is.EqualTo(1));
    }
}
