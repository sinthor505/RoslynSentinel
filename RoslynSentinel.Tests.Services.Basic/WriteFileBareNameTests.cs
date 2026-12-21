using RoslynSentinel.Common;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Services.Basic.FileEdits;

namespace RoslynSentinel.Tests.Services.Basic;

// plan_resolver_writing_tools Step 16: WriteFile(ReplaceFile) given a bare name of a loaded file replaces that file and
// reports a FileResolved finding; WriteFile(CreateFile) keeps its path-only behaviour and creates the file at the solution
// root. Real directory under the scratch root (out-of-process I/O, justified): WriteFile checks File.Exists on disk and an
// in-memory workspace's paths are virtual, so only a real file proves the existence check. The workspace manager is the
// in-memory test double; it never writes committed text back to disk, so the tests read committed text.
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("WholeFileWriteTools")] // sentinel:auto-category
public sealed class WriteFileBareNameTests
{
    private const string TargetSource = "namespace N; public class Target { }";

    private sealed class DiskSolution : IDisposable
    {
        public DiskSolution()
        {
            Root = Path.Combine(ScratchRoot.Resolve(), "WriteFileBareNameTests", Guid.NewGuid().ToString("n"));
            Directory.CreateDirectory(Path.Combine(Root, "Sub"));
            File.WriteAllText(RealTarget, TargetSource);
            Manager = FakeWorkspaceManager.ReadWrite();
            Manager.SolutionPath = Path.Combine(Root, "Test.sln");
            Manager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(
                "TestProj",
                Path.Combine(Root, "TestProj.csproj"),
                [(name: "Target.cs", content: TargetSource, filePath: RealTarget)]));
        }

        public string Root { get; }

        public FakeWorkspaceManager Manager { get; }

        public string RealTarget => Path.Combine(Root, "Sub", "Target.cs");

        public string RootTarget => Path.Combine(Root, "Target.cs");

        public void Dispose()
        {
            Manager.Dispose();
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
                // Best-effort cleanup; a handle may still be held briefly.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static WholeFileWriteService BuildTools(FakeWorkspaceManager workspaceManager) =>
        RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>(workspaceManager);

    [Test]
    public async Task WriteFile_ReplaceFile_BareNameOfExistingFile_ReplacesTheRealFileAsync()
    {
        using var solution = new DiskSolution();
        var tools = BuildTools(solution.Manager);
        const string replacement = "namespace N; public class Replaced { }";

        var result = await TestCall.Run(() => tools.WriteFileTool(reason: "bare name replace test", operation: WriteFileOperation.ReplaceFile, filePath: "Target.cs", content: replacement, validateOnApply: false));

        Assert.That(result.IsError, Is.False, result.ErrorData?.ErrorCode.ToString());
        var otherData = ((ApplyChangesResult)result.SuccessData!).OtherData;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await solution.Manager.ReadCommittedTextAsync(solution.RealTarget), Is.EqualTo(replacement));
            Assert.That(solution.Manager.CurrentSolution!.GetDocumentIdsWithFilePath(solution.RootTarget), Is.Empty);
            Assert.That(File.Exists(solution.RootTarget), Is.False);
            Assert.That(otherData, Has.Some.Matches<OtherDataItem>(item => item.Source == OtherDataItem.Sources.FileResolved));
        }
    }

    [Test]
    public async Task WriteFile_Create_BareName_StillCreatesAtRootAsync()
    {
        using var solution = new DiskSolution();
        var tools = BuildTools(solution.Manager);
        const string content = "namespace N; public class Created { }";

        var result = await TestCall.Run(() => tools.WriteFileTool(reason: "bare name create test", operation: WriteFileOperation.CreateFile, filePath: "Target.cs", content: content, validateOnApply: false));

        Assert.That(result.IsError, Is.False, result.ErrorData?.ErrorCode.ToString());
        var otherData = ((ApplyChangesResult)result.SuccessData!).OtherData ?? [];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await solution.Manager.ReadCommittedTextAsync(solution.RootTarget), Is.EqualTo(content));
            Assert.That(await solution.Manager.ReadCommittedTextAsync(solution.RealTarget), Is.EqualTo(TargetSource));
            Assert.That(otherData, Has.None.Matches<OtherDataItem>(item => item.Source == OtherDataItem.Sources.FileResolved));
        }
    }
}
