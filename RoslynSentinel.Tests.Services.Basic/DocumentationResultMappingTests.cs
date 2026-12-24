using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.Docs;
using RoslynSentinel.Services.Basic.Docs;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Services.Basic;

// Maps each ProjectDoc result type through DocumentationService.Fold (D26: an error is decided by Error or Code, never by
// Outcome). Asserts are structured fields only (IsError, error code, SuccessData identity), never message text (item 11).
[TestFixture]
[Category("DocumentationTools")]
public sealed class DocumentationResultMappingTests
{
    [Test]
    public void Fold_DocReadResult_Success()
    {
        var result = new DocReadResult { Found = true, Filename = "a.md", Content = "x" };

        Assert.That(DocumentationService.Fold(result), Is.Null);
    }

    [Test]
    public void Fold_DocReadResult_Error()
    {
        var result = new DocReadResult { Found = true, Error = "boom", ErrorCode = FailureCode.InvalidArgument };

        var error = DocumentationService.Fold(result);

        Assert.That(error, Is.Not.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public void Fold_DocReadResult_MissWithoutError_MapsThroughCodeToNotFound()
    {
        // Found is false and Error is null: IsError is true and Code resolves to NotFound (the D19 read-miss branch is gone;
        // this is the Code/Message mapping, not a hint-text branch). It is an error, not a success.
        var result = new DocReadResult { Found = false, Error = null };

        var error = DocumentationService.Fold(result);

        Assert.That(error, Is.Not.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public void Fold_DocWriteResult_Success()
    {
        var result = new DocWriteResult { IsError = false, Filename = "a.md", FullPath = "docs/a.md", BytesWritten = 3 };

        Assert.That(DocumentationService.Fold(result), Is.Null);
    }

    [Test]
    public void Fold_DocWriteResult_Error()
    {
        var result = new DocWriteResult { IsError = true, ErrorCode = FailureCode.InvalidArgument, Error = "boom" };

        var error = DocumentationService.Fold(result);

        Assert.That(error, Is.Not.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public void WriteNotLoaded_KeepsFact()
    {
        var service = new DocumentationService(
            new RoslynSentinel.Tests.Fakes.FakeWorkspaceManager(RoslynSentinel.Tests.Fakes.WorkspaceAccess.ReadOnly),
            new RoslynSentinel.Common.Configuration.SentinelHostOptions { OperatingMode = RoslynSentinel.Common.Configuration.OperatingMode.Production },
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

        var core = service.ProjectDocCore("write refusal keeps its fact", DocAction.write, DocType.documentation, name: "a.md", content: "x");

        var error = DocumentationService.Fold(core);

        Assert.That(core, Is.InstanceOf<DocWriteResult>());
        Assert.That(error, Is.Not.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.SolutionNotLoaded));
        Assert.That(error.Facts.OfType<RoslynSentinel.Common.NotFound.SolutionNotLoadedHint>(), Is.Not.Empty);
    }

    [Test]
    public void Fold_DocListResult_Success()
    {
        var result = new DocListResult { Files = ["a.md"], Count = 1 };

        Assert.That(DocumentationService.Fold(result), Is.Null);
    }

    [Test]
    public void Fold_DocListResult_Error()
    {
        var result = new DocListResult { Error = "boom", ErrorCode = FailureCode.InvalidArgument };

        var error = DocumentationService.Fold(result);

        Assert.That(error, Is.Not.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public void Fold_DocTrailerScanResult_Success()
    {
        var result = new DocTrailerScanResult { DocsScanned = 2, Outcome = DocumentationOutcome.Scanned };

        Assert.That(DocumentationService.Fold(result), Is.Null);
    }

    [Test]
    public void Fold_DocTrailerScanResult_Error()
    {
        var result = new DocTrailerScanResult { Error = "boom", Outcome = DocumentationOutcome.GitHistoryUnreadable };

        var error = DocumentationService.Fold(result);

        Assert.That(error, Is.Not.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public void Fold_DocTrailerIdResult_Success()
    {
        var result = new DocTrailerIdResult { Id = "a", Outcome = DocumentationOutcome.IdFound };

        Assert.That(DocumentationService.Fold(result), Is.Null);
    }

    [Test]
    public void Fold_DocTrailerIdResult_Error()
    {
        var result = new DocTrailerIdResult { Id = "a", Error = "boom", Outcome = DocumentationOutcome.InvalidDocId };

        var error = DocumentationService.Fold(result);

        Assert.That(error, Is.Not.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public void Fold_ErrorWithUnspecifiedOutcome_IsError()
    {
        // A hand-built result keeps Outcome == Unspecified; the error rule keys on Error, so this still maps to an error (D26).
        var result = new DocTrailerIdResult { Error = "x" };
        Assert.That(result.Outcome, Is.EqualTo(DocumentationOutcome.Unspecified));

        var error = DocumentationService.Fold(result);

        Assert.That(error, Is.Not.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public void Fold_DocCloseResult_Success()
    {
        var result = new DocCloseResult { Id = "a", Outcome = DocumentationOutcome.Closed };

        Assert.That(DocumentationService.Fold(result), Is.Null);
    }

    [Test]
    public void Fold_DocCloseResult_Error()
    {
        var result = new DocCloseResult { Id = "a", Error = "boom", Outcome = DocumentationOutcome.AlreadyClosed };

        var error = DocumentationService.Fold(result);

        Assert.That(error, Is.Not.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public void Fold_UnrecognizedObject_IsException()
    {
        var error = DocumentationService.Fold(new object());

        Assert.That(error, Is.Not.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.Exception));
    }

    [Test]
    public void Build_NonHintTypes_SuccessDataIsTheSameInstance()
    {
        // A success result is not copied, so the DTO itself is the SuccessData.
        var read = new DocReadResult { Found = true, Filename = "a.md" };
        var write = new DocWriteResult { IsError = false, Filename = "a.md" };
        var list = new DocListResult { Count = 0 };
        var scan = new DocTrailerScanResult { DocsScanned = 1 };
        var id = new DocTrailerIdResult { Id = "a" };
        var close = new DocCloseResult { Id = "a" };

        var builtRead = Build(read);
        var builtWrite = Build(write);
        var builtList = Build(list);
        var builtScan = Build(scan);
        var builtId = Build(id);
        var builtClose = Build(close);

        Assert.That(builtRead.IsError, Is.False);
        Assert.That(builtRead.SuccessData, Is.SameAs(read));
        Assert.That(builtWrite.IsError, Is.False);
        Assert.That(builtWrite.SuccessData, Is.SameAs(write));
        Assert.That(builtList.IsError, Is.False);
        Assert.That(builtList.SuccessData, Is.SameAs(list));
        Assert.That(builtScan.IsError, Is.False);
        Assert.That(builtScan.SuccessData, Is.SameAs(scan));
        Assert.That(builtId.IsError, Is.False);
        Assert.That(builtId.SuccessData, Is.SameAs(id));
        Assert.That(builtClose.IsError, Is.False);
        Assert.That(builtClose.SuccessData, Is.SameAs(close));
    }

    private static SentinelCallToolResult<object> Build(object core)
    {
        var error = DocumentationService.Fold(core);
        return error is null
            ? new SentinelCallToolResult<object> { IsError = false, SuccessData = core }
            : new SentinelCallToolResult<object> { IsError = true, ErrorData = error };
    }
}
