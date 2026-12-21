using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Server.Advanced.ServerControl;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// The ConvertedToolHintTests cases whose hint is a GetLargeResult call: only a process with the server assembly renders it.
/// </summary>
[TestFixture]
public class ConvertedLargeResultHintTests
{
    // The hint catalog force-loads only Tools.*; GetLargeResult is declared by the server assembly.
    [OneTimeSetUp]
    public void LoadServerToolAssembly() => _ = typeof(LargeResultTools).Assembly;

    [Test]
    public void AppliedChangeSummary_Note_WithDetachedChangedFiles_NamesCompleteGetLargeResultCallForTheChangedFilesPath()
    {
        var context = new OperationContext("agent-1", "implementer", "Member", "hint test", 0);
        OperationContext.Set(context);
        try
        {
            context.Detach("changedFiles", new List<ChangedFile> { new("test.cs", "content") });
            var filePath = new FilePathWrapper("test.cs");
            var summary = new AppliedChangeSummary(
                ChangeId: "abc12345",
                AffectedFiles: new List<FilePathWrapper> { filePath },
                Description: "test",
                DryRun: false,
                ChangedContent: null,
                Validated: true);

            Assert.That(summary.Note, Does.Contain("GetLargeResult("));
            Assert.That(summary.Note, Does.Contain("resultId: \"<largeResult.resultId>\""));
            Assert.That(summary.Note, Does.Contain("path: \"successData.changedFiles\""));
            Assert.That(summary.Note, Does.Contain("reason:"));
        }
        finally
        {
            OperationContext.Set(null);
        }
    }
}
