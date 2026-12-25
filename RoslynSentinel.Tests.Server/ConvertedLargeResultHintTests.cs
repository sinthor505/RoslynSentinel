using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Server.Advanced.ServerControl;
using RoslynSentinel.Tools.Core.Hints;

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
    public async Task AppliedChangeSummary_Note_WithDetachedChangedFiles_NamesCompleteGetLargeResultCallForTheChangedFilesPath()
    {
        var context = new OperationContext("agent-1", "implementer", "Member", "hint test", 0);
        OperationContext.Set(context);
        try
        {
            context.RecordChangedFiles([new ChangedFile("test.cs", "content")]);
            var filePath = new FilePathWrapper("test.cs");
            var summary = new AppliedChangeSummary(
                ChangeId: "abc12345",
                AffectedFiles: new List<FilePathWrapper> { filePath },
                Description: "test",
                DryRun: false,
                ChangedContent: null,
                Validated: true);

            Assert.That(summary.Facts, Is.EqualTo(new IEngineHint[] { new UndoChangeHint("abc12345"), new ReadTargetHint(filePath.ToString()) }));
            var pointer = await AppliedChangeSummaryLargeResultNoteTests.StorePointerAsync(summary);
            Assert.That(pointer.Message, Does.Contain(LargeResultHints.FetchCall(pointer.ResultId, path: "successData.changedFiles")));
        }
        finally
        {
            OperationContext.Set(null);
        }
    }
}
