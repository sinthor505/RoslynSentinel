using System.Text.Json;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Tests.Common;

[TestFixture]
[NonParallelizable] // writes the process-wide static ToolCallHint.Current
public class AppliedChangeSummaryTests
{
    private const string ReadFileSchema = """{"type":"object","properties":{"reason":{"type":"string"},"filePath":{"type":"string"},"startLine":{"type":"integer"},"endLine":{"type":"integer"}},"required":["reason","filePath"]}""";

    [SetUp]
    [TearDown]
    public void ResetContext() => OperationContext.Set(null);

    // Tests.Common never installs the server's tool-surface hooks, so the hint fallback catalog is empty and a rendered
    // call degrades to the bare tool name. Install a small fixture catalog so the Note's ReadFile(...) call renders.
    [SetUp]
    public void InstallFixtureHintCatalog()
    {
        using var readFile = JsonDocument.Parse(ReadFileSchema);
        ToolCallHint.Current = ToolSignatureCatalog.FromSchemas(new[]
        {
            KeyValuePair.Create("ReadFile", readFile.RootElement.Clone()),
        });
    }

    [TearDown]
    public void RestoreHintCatalog() => ToolCallHint.Current = null!;

    // A real apply's ValidateAndApplyHelper detaches its written files on the call's context; the Note reads that to point at largeResult.
    private static void DetachChangedFilesOnTheCall()
    {
        var context = new OperationContext("agent-1", "implementer", "Member", "note test", 0);
        OperationContext.Set(context);
        context.RecordChangedFiles([new ChangedFile("test.cs", "content")]);
    }

    [Test]
    public void RealApply_DropsChangedContent()
    {
        var filePath = new FilePathWrapper("test.cs");
        var summary = new AppliedChangeSummary(
            ChangeId: "abc12345",
            AffectedFiles: new List<FilePathWrapper> { filePath },
            Description: "test",
            DryRun: false,
            ChangedContent: new DocumentChangeSet { { filePath, "content" } },
            Validated: true);

        Assert.That(summary.ChangedContent, Is.Null);
    }

    [Test]
    public void DryRun_DropsChangedContent_KeepsLineChanges()
    {
        var filePath = new FilePathWrapper("test.cs");
        var content = new DocumentChangeSet { { filePath, "content" } };
        var lineChanges = new List<FileLineChange> { FileLineChange.Compute(filePath, "old", "content") };
        var summary = new AppliedChangeSummary(
            ChangeId: null,
            AffectedFiles: new List<FilePathWrapper> { filePath },
            Description: "test",
            DryRun: true,
            ChangedContent: content,
            Validated: true,
            LineChanges: lineChanges);

        Assert.That(summary.ChangedContent, Is.Null, "a dry run is compact by default: no whole-file content");
        Assert.That(summary.LineChanges, Is.EqualTo(lineChanges));
        Assert.That(summary.Status, Is.EqualTo("dry_run_ok"));
    }

    [Test]
    public void NoStage_KeepsChangedContent()
    {
        var filePath = new FilePathWrapper("test.cs");
        var content = new DocumentChangeSet { { filePath, "content" } };
        var summary = new AppliedChangeSummary(
            ChangeId: null,
            AffectedFiles: new List<FilePathWrapper> { filePath },
            Description: "test",
            DryRun: false,
            ChangedContent: content,
            Validated: false);

        Assert.That(summary.ChangedContent, Is.EqualTo(content));
    }

    [Test]
    public void RealApply_NothingDetached_NoteNamesReadFile()
    {
        var filePath = new FilePathWrapper("test.cs");
        var summary = new AppliedChangeSummary(
            ChangeId: "abc12345",
            AffectedFiles: new List<FilePathWrapper> { filePath },
            Description: "test",
            DryRun: false,
            ChangedContent: null,
            Validated: true);

        Assert.That(summary.Note, Does.Contain("ReadFile"));
        Assert.That(summary.Note, Does.Not.Contain("GetLargeResult"));
        Assert.That(summary.Facts, Is.EqualTo(new IEngineHint[] { new UndoChangeHint("abc12345") }), "a written change offers only its undo");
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
    [Category("MessageTextSubject")]
    public void RealApply_LineChangesCarryRanges_NoteNamesTheChangedRangesAndAReadFileCall()
    {
        var summary = AppliedWith(new FileLineChange("test.cs", 1, 1, false, new[] { "12" }));

        Assert.That(summary.Note, Does.Contain("lineChanges[].changedRanges"));
        Assert.That(summary.Note, Does.Contain("ReadFile("));
    }

    [Test]
    [Category("MessageTextSubject")]
    public void RealApply_LineChangesWithoutRanges_NoteHasNoChangedRangesSentence()
    {
        var summary = AppliedWith(new FileLineChange("test.cs", 0, 1));

        Assert.That(summary.Note, Does.Not.Contain("changedRanges"));
    }

    [Test]
    [Category("MessageTextSubject")]
    public void RealApply_OnlyCreatedRows_NoteHasNoChangedRangesSentence()
    {
        var summary = AppliedWith(new FileLineChange("new.cs", 5, 0, true));

        Assert.That(summary.Note, Does.Not.Contain("changedRanges"));
    }

    [Test]
    public void RealApply_SerializedJsonOmitsChangedContent()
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

        var json = JsonSerializer.Serialize(summary, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
        using var doc = JsonDocument.Parse(json);

        Assert.That(doc.RootElement.TryGetProperty("changedContent", out _), Is.False);
        Assert.That(doc.RootElement.TryGetProperty("ChangedContent", out _), Is.False);
    }

    [Test]
    [NonParallelizable]
    public void RealApply_InlineOptionOn_KeepsChangedContent()
    {
        var originalValue = ChangedContentOptions.InlineOnApply;
        try
        {
            ChangedContentOptions.InlineOnApply = true;

            var filePath = new FilePathWrapper("test.cs");
            var content = new DocumentChangeSet { { filePath, "content" } };
            var summary = new AppliedChangeSummary(
                ChangeId: "abc12345",
                AffectedFiles: new List<FilePathWrapper> { filePath },
                Description: "test",
                DryRun: false,
                ChangedContent: content,
                Validated: true);

            Assert.That(summary.ChangedContent, Is.EqualTo(content));
        }
        finally
        {
            ChangedContentOptions.InlineOnApply = originalValue;
        }
    }

    [Test]
    public void DryRun_SerializedJsonOmitsChangedContent_KeepsLineChanges()
    {
        var filePath = new FilePathWrapper("test.cs");
        var content = new DocumentChangeSet { { filePath, "content" } };
        var summary = new AppliedChangeSummary(
            ChangeId: null,
            AffectedFiles: new List<FilePathWrapper> { filePath },
            Description: "test",
            DryRun: true,
            ChangedContent: content,
            Validated: true,
            LineChanges: new List<FileLineChange> { FileLineChange.Compute(filePath, "old", "content") });

        var json = JsonSerializer.Serialize(summary, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        using var doc = JsonDocument.Parse(json);

        Assert.That(doc.RootElement.TryGetProperty("changedContent", out _), Is.False);
        Assert.That(doc.RootElement.TryGetProperty("lineChanges", out _), Is.True);
    }

    [Test]
    public void DryRun_WithDiff_SerializedJsonCarriesDiffNotChangedContent()
    {
        var filePath = new FilePathWrapper("test.cs");
        var summary = new AppliedChangeSummary(
            ChangeId: null,
            AffectedFiles: new List<FilePathWrapper> { filePath },
            Description: "test",
            DryRun: true,
            Diff: "--- test.cs\n-old\n+content",
            ChangedContent: new DocumentChangeSet { { filePath, "content" } },
            Validated: true);

        var json = JsonSerializer.Serialize(summary, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        using var doc = JsonDocument.Parse(json);

        Assert.That(doc.RootElement.TryGetProperty("diff", out var diff) && diff.GetString()!.Contains("+content"), Is.True, "the diff is the preview");
        Assert.That(doc.RootElement.TryGetProperty("changedContent", out _), Is.False, "never both the diff and the whole file");
    }

    [Test]
    [NonParallelizable]
    public void DryRun_InlineOptionOn_KeepsChangedContent()
    {
        var originalValue = ChangedContentOptions.InlineOnApply;
        try
        {
            ChangedContentOptions.InlineOnApply = true;

            var filePath = new FilePathWrapper("test.cs");
            var content = new DocumentChangeSet { { filePath, "content" } };
            var summary = new AppliedChangeSummary(
                ChangeId: null,
                AffectedFiles: new List<FilePathWrapper> { filePath },
                Description: "test",
                DryRun: true,
                ChangedContent: content,
                Validated: true);

            Assert.That(summary.ChangedContent, Is.EqualTo(content));
            Assert.That(summary.Note, Does.Contain("changedContent"));
        }
        finally
        {
            ChangedContentOptions.InlineOnApply = originalValue;
        }
    }

    [Test]
    public void DryRun_WithoutDiff_FactsOfferReturnDiffAndApply()
    {
        var filePath = new FilePathWrapper("test.cs");
        var summary = new AppliedChangeSummary(
            ChangeId: null,
            AffectedFiles: new List<FilePathWrapper> { filePath },
            Description: "test",
            DryRun: true,
            ChangedContent: new DocumentChangeSet { { filePath, "content" } },
            Validated: true);

        Assert.That(summary.Note, Does.Contain("lineChanges"));
        Assert.That(RetryInputs(summary), Is.EqualTo(new[] { "dryRun=false", "returnDiff=true" }));
    }

    [Test]
    public void DryRun_WithDiff_NoteSaysDiffIsThePreview()
    {
        var filePath = new FilePathWrapper("test.cs");
        var summary = new AppliedChangeSummary(
            ChangeId: null,
            AffectedFiles: new List<FilePathWrapper> { filePath },
            Description: "test",
            DryRun: true,
            Diff: "--- test.cs\n-old\n+content",
            Validated: true);

        Assert.That(summary.Note, Does.Contain("The diff is the preview."));
        Assert.That(RetryInputs(summary), Is.EqualTo(new[] { "dryRun=false" }));
    }

    [Test]
    public void DryRun_NothingToApply_FactsOfferNoRetry()
    {
        var summary = new AppliedChangeSummary(
            ChangeId: null,
            AffectedFiles: new List<FilePathWrapper>(),
            Description: "test",
            DryRun: true,
            Validated: true);

        Assert.That(RetryInputs(summary), Is.Empty);
    }

    private static string[] RetryInputs(AppliedChangeSummary summary) =>
        summary.Facts.OfType<RetryInputsHint>().SelectMany(hint => hint.Set).Select(input => $"{input.Key}={input.Value}").ToArray();

    [Test]
    public void NoStage_SerializedJsonKeepsChangedContent()
    {
        var filePath = new FilePathWrapper("test.cs");
        var content = new DocumentChangeSet { { filePath, "content" } };
        var summary = new AppliedChangeSummary(
            ChangeId: null,
            AffectedFiles: new List<FilePathWrapper> { filePath },
            Description: "test",
            DryRun: false,
            ChangedContent: content,
            Validated: false);

        var json = JsonSerializer.Serialize(summary, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

        Assert.That(json, Does.Contain("changedContent"));
    }

    [Test]
    public void NoStage_StatusIsNotWrittenAndNoteNamesChangedContent()
    {
        var filePath = new FilePathWrapper("test.cs");
        var summary = new AppliedChangeSummary(
            ChangeId: null,
            AffectedFiles: new List<FilePathWrapper> { filePath },
            Description: "test",
            DryRun: false,
            ChangedContent: new DocumentChangeSet { { filePath, "content" } },
            Validated: false);

        Assert.That(summary.Status, Is.EqualTo("not_written"));
        Assert.That(summary.Note, Does.Contain("changedContent"));
        Assert.That(RetryInputs(summary), Is.EqualTo(new[] { "autoStage=true" }));
        Assert.That(summary.Facts.OfType<UndoChangeHint>(), Is.Empty, "nothing was written, so there is nothing to revert");
    }

    [Test]
    public void RealApply_ValidatedFalse_ChangedContentNull_StaysApplied()
    {
        var filePath = new FilePathWrapper("test.cs");
        var summary = new AppliedChangeSummary(
            ChangeId: "abc",
            AffectedFiles: new List<FilePathWrapper> { filePath },
            Description: "test",
            DryRun: false,
            ChangedContent: null,
            Validated: false);

        Assert.That(summary.Status, Is.EqualTo("applied"));
    }

    [Test]
    public void RealApply_StatusStaysApplied()
    {
        var filePath = new FilePathWrapper("test.cs");
        var summary = new AppliedChangeSummary(
            ChangeId: "abc",
            AffectedFiles: new List<FilePathWrapper> { filePath },
            Description: "test",
            DryRun: false,
            ChangedContent: new DocumentChangeSet { { filePath, "content" } },
            Validated: true);

        Assert.That(summary.Status, Is.EqualTo("applied"));
    }
}
