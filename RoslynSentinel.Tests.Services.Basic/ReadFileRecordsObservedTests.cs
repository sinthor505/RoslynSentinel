using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ContentHash;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Services.Basic;

// ReadFile records the WHOLE-file raw text hash in the observed-content ledger on every successful
// content-returning branch, never the slice. Read-back uses TryGetObservedHash on the fake, which keys
// entries per agent exactly like PersistentWorkspaceManager. Failure branches must record nothing.
[TestFixture]
public class ReadFileRecordsObservedTests
{
    private const string AgentId = "agent-reader";
    private const string Lines = "line1\nline2\nline3\nline4\nline5\n";

    private FakeWorkspaceManager _fake;
    private WorkspaceServiceSet _tools;
    private string _dir;

    [SetUp]
    public void Setup()
    {
        OperationContext.Set(new OperationContext(AgentId, null, "ReadFile", null, 0));
        _dir = Path.Combine(Path.GetTempPath(), "ReadFileRecordsObserved_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _fake = FakeWorkspaceManager.ReadOnly();
        _tools =RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(_fake);
    }

    [TearDown]
    public void TearDown()
    {
        OperationContext.Set(null);
        _fake.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private void UseSolutionWithDocument(string docPath, string text) =>
        _fake.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(_dir, "TestProj.csproj"),
            new[] { (Path.GetFileName(docPath), text, docPath) }));

    private bool TryObserved(string path, out string hash) =>
        _fake.TryGetObservedHash(new FilePathWrapper(path), out hash);

    private string ObservedHashOf(string path)
    {
        Assert.That(TryObserved(path, out var hash), Is.True, $"No observed entry was recorded for '{path}'.");
        return hash;
    }

    [Test]
    public async Task WholeFileRead_SolutionDocument_RecordsHashOfFullText()
    {
        var path = Path.Combine(_dir, "Foo.cs");
        UseSolutionWithDocument(path, Lines);

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test observed whole file", filePath: path));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(ObservedHashOf(path), Is.EqualTo(ContentFingerprint.Compute(Lines)));
    }

    [Test]
    public async Task RangeRead_SolutionDocument_RecordsHashOfWholeFile_NotTheSlice()
    {
        var path = Path.Combine(_dir, "Foo.cs");
        UseSolutionWithDocument(path, Lines);
        const string slice = "line2\nline3\n";

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test observed range read", filePath: path, startLine: 2, endLine: 3));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var hash = ObservedHashOf(path);
        Assert.That(hash, Is.EqualTo(ContentFingerprint.Compute(Lines)), "The whole-file hash must be recorded.");
        Assert.That(hash, Is.Not.EqualTo(ContentFingerprint.Compute(slice)), "The slice hash must never be recorded.");
    }

    [Test]
    public async Task MemberRead_SolutionDocument_RecordsHashOfWholeFile()
    {
        const string source = "namespace Sample;\npublic class Widget\n{\n    public int Run() => 1;\n    public int Other() => 2;\n}\n";
        var path = Path.Combine(_dir, "Widget.cs");
        UseSolutionWithDocument(path, source);

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test observed member read", filePath: path, memberName: "Run"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(ObservedHashOf(path), Is.EqualTo(ContentFingerprint.Compute(source)));
    }

    [Test]
    public async Task DiskFallback_FileNotInSolution_RecordsHashOfWholeDiskText()
    {
        var tracked = Path.Combine(_dir, "Tracked.cs");
        var loose = Path.Combine(_dir, "Loose.cs");
        UseSolutionWithDocument(tracked, Lines);
        const string diskText = "disk-only line1\ndisk-only line2\n";
        File.WriteAllText(loose, diskText);

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test observed disk fallback", filePath: loose));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(ObservedHashOf(loose), Is.EqualTo(ContentFingerprint.Compute(diskText)));
    }

    [Test]
    public async Task NoSolutionWholeRead_RecordsHashOfDiskText_KeyedByAbsolutePath()
    {
        var path = Path.Combine(_dir, "Standalone.cs");
        File.WriteAllText(path, Lines);

        // No SetTestSolution: ResolveFromWire reports NoSolutionLoaded and ReadFile takes the disk path.
        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test observed no-solution whole read", filePath: path));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(ObservedHashOf(path), Is.EqualTo(ContentFingerprint.Compute(Lines)));
    }

    [Test]
    public async Task NoSolutionRangeRead_RecordsHashOfWholeDiskText_NotTheSlice()
    {
        var path = Path.Combine(_dir, "Standalone.cs");
        File.WriteAllText(path, Lines);
        const string slice = "line2\nline3\n";

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test observed no-solution range read", filePath: path, startLine: 2, endLine: 3));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var hash = ObservedHashOf(path);
        Assert.That(hash, Is.EqualTo(ContentFingerprint.Compute(Lines)), "The whole-file hash must be recorded.");
        Assert.That(hash, Is.Not.EqualTo(ContentFingerprint.Compute(slice)), "The slice hash must never be recorded.");
    }

    [Test]
    public async Task LargeFileRead_StillReturnsInlineFirstPart_AndRecordsHashOfWholeFile()
    {
        var text = string.Concat(Enumerable.Range(1, 2000).Select(i => $"// line {i:D5}\n"));
        Assert.That(text.Length, Is.GreaterThan(LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default)), "Fixture must exceed the offload threshold.");
        var path = Path.Combine(_dir, "Big.cs");
        UseSolutionWithDocument(path, text);

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test observed large file read", filePath: path));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var data = (FileSourceResult)result.SuccessData!;
        Assert.That(data.Source, Does.StartWith("// line 00001"));
        Assert.That(data.OtherData, Is.Null);
        Assert.That(ObservedHashOf(path), Is.EqualTo(ContentFingerprint.Compute(text)));
    }

    [Test]
    public async Task OutOfBoundsRange_RecordsNothing()
    {
        var path = Path.Combine(_dir, "Foo.cs");
        UseSolutionWithDocument(path, Lines);

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test observed out of bounds", filePath: path, startLine: 50, endLine: 60));

        Assert.That(result.IsError, Is.True);
        Assert.That(TryObserved(path, out _), Is.False, "A refused range must not record an observed hash.");
    }

    [Test]
    public async Task InvertedRange_ReturnsSwappedCallHint_RecordsNothing()
    {
        var path = Path.Combine(_dir, "Foo.cs");
        UseSolutionWithDocument(path, new string('\n', 60));

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test observed inverted range", filePath: path, startLine: 40, endLine: 10));

        Assert.That(result.IsError, Is.True);
        var error = result.ErrorData as ResultError;
        Assert.That(error?.Message, Does.Contain("the range is inverted").And.Contain("startLine 10, endLine 40 reads lines 10-40"));
        Assert.That(TryObserved(path, out _), Is.False, "A refused range must not record an observed hash.");
    }

    [Test]
    public async Task StartLinePastEof_KeepsOutOfBoundsText()
    {
        var path = Path.Combine(_dir, "Foo.cs");
        UseSolutionWithDocument(path, Lines);

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test observed start line past eof", filePath: path, startLine: 500, endLine: 510));

        Assert.That(result.IsError, Is.True);
        var error = result.ErrorData as ResultError;
        Assert.That(error?.Message, Does.Contain("out of bounds"));
    }

    [Test]
    public async Task FileNotFound_InSolution_RecordsNothing()
    {
        var present = Path.Combine(_dir, "Foo.cs");
        var missing = Path.Combine(_dir, "Missing.cs");
        UseSolutionWithDocument(present, Lines);

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test observed file not found", filePath: missing));

        Assert.That(result.IsError, Is.True);
        Assert.That(TryObserved(missing, out _), Is.False, "A not-found read must not record an observed hash.");
    }

    [Test]
    public async Task FileNotFound_NoSolution_RecordsNothing()
    {
        var missing = Path.Combine(_dir, "Missing.cs");

        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test observed no-solution not found", filePath: missing));

        Assert.That(result.IsError, Is.True);
        Assert.That(TryObserved(missing, out _), Is.False, "A not-found read must not record an observed hash.");
    }
}
