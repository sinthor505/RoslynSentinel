using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Server.Advanced.ServerControl;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// The AppliedChangeSummaryTests cases whose Note carries a GetLargeResult call: only a process with the server assembly
/// renders it.
/// </summary>
[TestFixture]
public class AppliedChangeSummaryLargeResultNoteTests
{
    // The hint catalog force-loads only Tools.*; GetLargeResult is declared by the server assembly.
    [OneTimeSetUp]
    public void LoadServerToolAssembly() => _ = typeof(LargeResultTools).Assembly;

    [SetUp]
    [TearDown]
    public void ResetContext() => OperationContext.Set(null);

    // A real apply's ValidateAndApplyHelper detaches its written files on the call's context; the Note reads that to point at largeResult.
    private static void DetachChangedFilesOnTheCall()
    {
        var context = new OperationContext("agent-1", "implementer", "Member", "note test", 0);
        OperationContext.Set(context);
        context.Detach("changedFiles", new List<ChangedFile> { new("test.cs", "content") });
    }

    private static AppliedChangeSummary AppliedWith(params FileLineChange[] lineChanges) => new(
        ChangeId: "abc12345",
        AffectedFiles: new List<FilePathWrapper> { new("test.cs") },
        Description: "test",
        DryRun: false,
        ChangedContent: null,
        Validated: true,
        LineChanges: lineChanges.ToList());

    [Test]
    public void RealApply_WithDetachedChangedFiles_NotePointsAtLargeResultAndTheChangedFilesPath()
    {
        DetachChangedFilesOnTheCall();
        var filePath = new FilePathWrapper("test.cs");
        var summary = new AppliedChangeSummary(
            ChangeId: "abc12345",
            AffectedFiles: new List<FilePathWrapper> { filePath },
            Description: "test",
            DryRun: false,
            ChangedContent: null,
            Validated: true);

        Assert.That(summary.Note, Does.Contain("GetLargeResult"));
        Assert.That(summary.Note, Does.Contain("largeResult.resultId"));
        Assert.That(summary.Note, Does.Contain("successData.changedFiles"));
    }

    [Test]
    [Category("MessageTextSubject")]
    public void RealApply_DetachedChangedFilesAndRanges_NoteAlsoNamesTheChangedRanges()
    {
        DetachChangedFilesOnTheCall();
        var summary = AppliedWith(new FileLineChange("test.cs", 1, 1, false, new[] { "12-14" }));

        Assert.That(summary.Note, Does.Contain("GetLargeResult"));
        Assert.That(summary.Note, Does.Contain("lineChanges[].changedRanges"));
    }

    [Test]
    public void NonValidatedSiteWithDetachedChangedFiles_NoteNamesGetLargeResult()
    {
        DetachChangedFilesOnTheCall();
        var filePath = new FilePathWrapper("test.cs");
        var summary = new AppliedChangeSummary(
            ChangeId: "abc",
            AffectedFiles: new List<FilePathWrapper> { filePath },
            Description: "test",
            DryRun: false,
            ChangedContent: null,
            Validated: false);

        Assert.That(summary.Note, Does.Contain("GetLargeResult"));
        Assert.That(summary.Note, Does.Contain("successData.changedFiles"));
    }
}
