using NUnit.Framework;

using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Tests.Common;

[TestFixture]
public class WriteFailureTests
{
    [Test]
    public void Create_RefusedWriteWithNothingWritten_ThrowsWriteRejectedWithRefusalCode()
    {
        var failure = new WriteFailure("refused", new Dictionary<FilePathWrapper, string> { ["A.cs"] = "stale" }, RefusalCode: FailureCode.StaleRead);

        var exception = WriteFailureExceptions.Create(failure, "Op", null);

        Assert.That(exception, Is.InstanceOf<WriteRejectedException>());
        Assert.That(exception.ErrorCode, Is.EqualTo(FailureCode.StaleRead));
        Assert.That(((WriteRejectedException)exception).Failure, Is.SameAs(failure));
    }

    [Test]
    public void Create_CompileRejectedWrite_ThrowsWriteRejectedWithValidationFailedAndKeepsDiagnostics()
    {
        var diagnostics = new DiagnosticReport(true, []);
        var failure = new WriteFailure("compile rejected", new Dictionary<FilePathWrapper, string> { ["A.cs"] = "compile" }, Diagnostics: diagnostics);

        var exception = WriteFailureExceptions.Create(failure, "Op", null);

        Assert.That(exception, Is.InstanceOf<WriteRejectedException>());
        Assert.That(exception.ErrorCode, Is.EqualTo(FailureCode.ValidationFailed));
        Assert.That(((WriteRejectedException)exception).Failure.Diagnostics, Is.SameAs(diagnostics));
    }

    [Test]
    public void Create_DiskFailureWithNothingKept_ThrowsWriteRejectedWithWriteFailedAndNoDiagnostics()
    {
        var failure = new WriteFailure("disk failure", new Dictionary<FilePathWrapper, string> { ["A.cs"] = "io" });

        var exception = WriteFailureExceptions.Create(failure, "Op", null);

        Assert.That(exception, Is.InstanceOf<WriteRejectedException>());
        Assert.That(exception.ErrorCode, Is.EqualTo(FailureCode.WriteFailed));
        Assert.That(((WriteRejectedException)exception).Failure.Diagnostics, Is.Null);
    }

    [Test]
    public void Create_SucceededFileKeptAfterFailure_ThrowsPartialWriteAndKeepsFailureAndFiles()
    {
        var failure = new WriteFailure("partial", new Dictionary<FilePathWrapper, string> { ["B.cs"] = "io" }, SucceededFiles: ["A.cs"]);

        var exception = WriteFailureExceptions.Create(failure, "Op", null);

        Assert.That(exception, Is.InstanceOf<PartialWriteException>());
        var partial = (PartialWriteException)exception;
        Assert.That(partial.Failure, Is.SameAs(failure));
        Assert.That(partial.Files.Any(file => file.State == WriteFailureFileState.Written), Is.True);
    }

    [Test]
    public void Create_RollbackFailedFile_ThrowsPartialWriteAndKeepsFailureAndFiles()
    {
        var failure = new WriteFailure("rollback failed", new Dictionary<FilePathWrapper, string> { ["B.cs"] = "io" }, RollbackFailedFiles: ["A.cs"]);

        var exception = WriteFailureExceptions.Create(failure, "Op", null);

        Assert.That(exception, Is.InstanceOf<PartialWriteException>());
        var partial = (PartialWriteException)exception;
        Assert.That(partial.Failure, Is.SameAs(failure));
        Assert.That(partial.Files.Any(file => file.State == WriteFailureFileState.NotRestored), Is.True);
    }

    [Test]
    public void ThrowIfFailed_SuccessfulResult_DoesNotThrow()
    {
        var result = new ApplyChangesResult(IsError: false, SucceededFiles: ["A.cs"], FailedFiles: new Dictionary<FilePathWrapper, string>(), Summary: "ok");

        Assert.DoesNotThrow(() => WriteFailureExceptions.ThrowIfFailed(result, "Op", null));
    }

    [Test]
    public void Create_SucceededFilesAllNoOp_IsNotPartialAndThrowsWriteRejected()
    {
        var result = new ApplyChangesResult(
            IsError: true,
            SucceededFiles: ["A.cs"],
            FailedFiles: new Dictionary<FilePathWrapper, string> { ["B.cs"] = "io" },
            Summary: "failed",
            NoOpFiles: ["A.cs"]);

        var exception = WriteFailureExceptions.Create(WriteFailure.From(result), "Op", null);

        Assert.That(exception, Is.InstanceOf<WriteRejectedException>());
    }

    [Test]
    [Category("MessageTextSubject")]
    public void With_ReturnsSameTypeSameFailureAndAppendsOtherData()
    {
        var failure = new WriteFailure("refused", new Dictionary<FilePathWrapper, string> { ["A.cs"] = "stale" }, RefusalCode: FailureCode.StaleRead);
        var original = (WriteRejectedException)WriteFailureExceptions.Create(failure, "Op", null);
        var extra = new OtherDataItem(OtherDataItem.Sources.Search, "observation");

        var wrapped = original.With("prefix: ", [extra]);

        Assert.That(wrapped, Is.TypeOf<WriteRejectedException>());
        var typed = (WriteRejectedException)wrapped;
        Assert.That(typed.ErrorCode, Is.EqualTo(original.ErrorCode));
        Assert.That(typed.Failure, Is.SameAs(failure));
        Assert.That(typed.OtherData, Has.Count.EqualTo(1));
        Assert.That(typed.OtherData![0], Is.SameAs(extra));
        Assert.That(typed.Message, Does.StartWith("prefix: "));
    }
}
