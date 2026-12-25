using System.Text.Json.Nodes;

using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.ServerControl;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// The AppliedChangeSummaryTests cases whose written files are stored: the marshaller's largeResult pointer names the
/// GetLargeResult call, which only a process with the server assembly renders.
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
        context.RecordChangedFiles([new ChangedFile("test.cs", "content")]);
    }

    private static AppliedChangeSummary AppliedWith(params FileLineChange[] lineChanges) => new(
        ChangeId: "abc12345",
        AffectedFiles: new List<FilePathWrapper> { new("test.cs") },
        Description: "test",
        DryRun: false,
        ChangedContent: null,
        Validated: true,
        LineChanges: lineChanges.ToList());

    // Marshals the summary as the server would, with the call's recorded files, and returns the largeResult pointer.
    internal static async Task<(string ResultId, string Message)> StorePointerAsync(AppliedChangeSummary summary)
    {
        var root = Directory.CreateTempSubdirectory("rs-summary-").FullName;
        try
        {
            var marshaller = new ToolResultMarshaller(NullLogger<ToolResultMarshaller>.Instance, () => root, () => ResultMarshallerMode.On);
            var result = new SentinelCallToolResult<object> { IsError = false, SuccessData = summary };
            var method = typeof(AppliedChangeSummaryLargeResultNoteTests).GetMethod(nameof(StorePointerAsync), System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
            var text = (string)(await marshaller.MarshalAsync("Probe", method, result, typeof(object), McpJsonUtilities.DefaultOptions, TestContext.CurrentContext.CancellationToken))!;
            var pointer = JsonNode.Parse(text)!["largeResult"]!;
            return (pointer["resultId"]!.GetValue<string>(), pointer["message"]!.GetValue<string>());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static IEngineHint[] UndoAndRead(AppliedChangeSummary summary) =>
        [new UndoChangeHint(summary.ChangeId!), new ReadTargetHint(summary.AffectedFiles.Single().ToString())];

    [Test]
    public async Task RealApply_WithDetachedChangedFiles_PointerNamesTheChangedFilesPathAndFactsNameTheFile()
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

        Assert.That(summary.Facts, Is.EqualTo(UndoAndRead(summary)));
        var pointer = await StorePointerAsync(summary);
        Assert.That(pointer.ResultId, Is.Not.Empty);
        Assert.That(pointer.Message, Does.Contain("successData.changedFiles"));
    }

    [Test]
    [Category("MessageTextSubject")]
    public void RealApply_DetachedChangedFilesAndRanges_NoteAlsoNamesTheChangedRanges()
    {
        DetachChangedFilesOnTheCall();
        var summary = AppliedWith(new FileLineChange("test.cs", 1, 1, false, new[] { "12-14" }));

        Assert.That(summary.Note, Does.Contain("largeResult"));
        Assert.That(summary.Note, Does.Contain("changedRanges"));
    }

    [Test]
    public async Task NonValidatedSiteWithDetachedChangedFiles_PointerNamesTheChangedFilesPathAndFactsNameTheFile()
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

        Assert.That(summary.Facts, Is.EqualTo(UndoAndRead(summary)));
        var pointer = await StorePointerAsync(summary);
        Assert.That(pointer.ResultId, Is.Not.Empty);
        Assert.That(pointer.Message, Does.Contain("successData.changedFiles"));
    }
}
