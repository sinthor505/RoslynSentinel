using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Common;

// Pure unit tests for WriteRefusal.TryMap: the write-chokepoint refusal to structured ResultError mapping.
// No workspace and no manager; ApplyChangesResult is built directly. Dictionary enumeration order is insertion
// order (no removals), which the "first 10 listed" assertions rely on, matching the production Take(10).
[TestFixture]
public class WriteRefusalTests
{
    private const string ToolName = "WriteFile";
    private const string Dir = @"C:\repo\src\";

    private static ApplyChangesResult Refused(string? refusalCode, bool isError, params string[] files)
    {
        var failed = new Dictionary<FilePathWrapper, string>();
        foreach (var file in files)
        {
            failed.Add(new FilePathWrapper(file), "changed on disk since your last read");
        }

        return new ApplyChangesResult(
            IsError: isError,
            SucceededFiles: new List<string>(),
            FailedFiles: failed,
            Summary: "refused",
            RefusalCode: refusalCode);
    }

    private static string FileNamed(int index) => $@"{Dir}F{index:D2}.cs";

    [Test]
    public void StaleReadSingleFile_MapsToStaleReadErrorNamingFileToolAndReread()
    {
        var file = FileNamed(1);
        var result = Refused(FailureCode.StaleRead, true, file);

        var mapped = WriteRefusal.TryMap(ToolName, result, out var error);

        Assert.That(mapped, Is.True);
        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.StaleRead));
        Assert.That(error.Message, Does.Contain(file));
        Assert.That(error.Message, Does.Contain(ToolName));
        Assert.That(error.Message, Does.Contain("wait a moment"));
        Assert.That(error.StructuredDetail, Is.Null);
    }

    [TestCase(FailureCode.StaleRead)]
    [TestCase(FailureCode.ConcurrentEditRefused)]
    public void RefusalWithReadTargetFact_CarriesItOnTheError(string code)
    {
        var file = FileNamed(1);
        var result = Refused(code, true, file) with { Facts = [new ReadTargetHint(file)] };

        var mapped = WriteRefusal.TryMap(ToolName, result, out var error);

        Assert.That(mapped, Is.True);
        Assert.That(error.ErrorCode, Is.EqualTo(code));
        Assert.That(error.Facts, Is.EqualTo(new IEngineHint[] { new ReadTargetHint(file) }));
    }

    [Test]
    public void StaleReadManyFiles_ListsFirstTenAndCountsRestWithStructuredDetailForAll()
    {
        var files = Enumerable.Range(1, 25).Select(FileNamed).ToArray();
        var result = Refused(FailureCode.StaleRead, true, files);

        var mapped = WriteRefusal.TryMap(ToolName, result, out var error);

        Assert.That(mapped, Is.True);
        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.StaleRead));
        for (var i = 0; i < 10; i++)
        {
            Assert.That(error.Message, Does.Contain(files[i]), $"first ten should be listed: {files[i]}");
        }

        for (var i = 10; i < 25; i++)
        {
            Assert.That(error.Message, Does.Not.Contain(files[i]), $"file beyond the first ten should not be listed: {files[i]}");
        }

        Assert.That(error.Message, Does.Contain("and 15 more"));
        Assert.That(error.Message, Does.Contain("25 target file(s)"));

        Assert.That(error.StructuredDetail, Is.Not.Null);
        var details = error.StructuredDetail!.Select(d => d.ToString()).ToList();
        Assert.That(details, Has.Count.EqualTo(25));
        for (var i = 0; i < files.Length; i++)
        {
            Assert.That(details[i], Does.Contain(files[i]));
        }
    }

    [Test]
    public void StaleReadWithNoFailedFiles_ReturnsTrueWithoutThrowing()
    {
        var result = Refused(FailureCode.StaleRead, true);

        var mapped = WriteRefusal.TryMap(ToolName, result, out var error);

        Assert.That(mapped, Is.True);
        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.StaleRead));
        Assert.That(error.Facts, Is.Empty, "no file was named, so there is no ready read call");
        Assert.That(error.StructuredDetail, Is.Null);
    }

    [Test]
    public void StaleRead_LedgerHoldsWriter_NamesAgentToolAndReason()
    {
        var file = FileNamed(1);
        var ledger = new EditAttributionLedger();
        ledger.Append(file, new OperationContext("agent-a", "implementer", "ReplaceSnippet", "rename the widget factory", 0), EditAttributionOp.Write, "hash");

        var mapped = WriteRefusal.TryMap(ToolName, Refused(FailureCode.StaleRead, true, file), out var error, ledger);

        Assert.That(mapped, Is.True);
        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.StaleRead));
        Assert.That(error.Message, Does.Contain("last changed by agent 'agent-a'"));
        Assert.That(error.Message, Does.Contain("via ReplaceSnippet"));
        Assert.That(error.Message, Does.Contain("rename the widget factory"));
    }

    [Test]
    public void StaleRead_NoLedgerEntry_KeepsTheTextWithoutALedger()
    {
        var file = FileNamed(1);
        var result = Refused(FailureCode.StaleRead, true, file);

        WriteRefusal.TryMap(ToolName, result, out var withoutLedger);
        WriteRefusal.TryMap(ToolName, result, out var withEmptyLedger, new EditAttributionLedger());

        Assert.That(withEmptyLedger.Message, Is.EqualTo(withoutLedger.Message));
        Assert.That(withEmptyLedger.Message, Does.Not.Contain("last changed by"));
    }

    [Test]
    public void StaleRead_LedgerKeyUsesOtherSlashForm_StillNamesWriter()
    {
        var file = FileNamed(1);
        var ledger = new EditAttributionLedger();
        ledger.Append(file.Replace('\\', '/'), new OperationContext("agent-a", "implementer", "WriteFile", "slash form write", 0), EditAttributionOp.Write, "hash");

        WriteRefusal.TryMap(ToolName, Refused(FailureCode.StaleRead, true, file), out var error, ledger);

        Assert.That(error.Message, Does.Contain("last changed by agent 'agent-a'"));
        Assert.That(error.Message, Does.Contain("slash form write"));
    }

    [Test]
    public void StaleRead_ManyFiles_NamesWriterInStructuredDetailForUnlistedFiles()
    {
        var files = Enumerable.Range(1, 12).Select(FileNamed).ToArray();
        var ledger = new EditAttributionLedger();
        ledger.Append(files[11], new OperationContext("agent-a", "implementer", "WriteFile", "late file write", 0), EditAttributionOp.Write, "hash");

        WriteRefusal.TryMap(ToolName, Refused(FailureCode.StaleRead, true, files), out var error, ledger);

        Assert.That(error.StructuredDetail, Is.Not.Null);
        Assert.That(error.StructuredDetail!.Last().ToString(), Does.Contain("last changed by agent 'agent-a'"));
    }

    [Test]
    public void OtherRefusalCode_KeepsItsCode()
    {
        var result = Refused(FailureCode.EolChangeRefused, true, FileNamed(1));

        var mapped = WriteRefusal.TryMap(ToolName, result, out var error);

        Assert.That(mapped, Is.True);
        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.EolChangeRefused));
    }

    [Test]
    public void NotAnError_ReturnsFalseEvenWithStaleReadCode()
    {
        var result = Refused(FailureCode.StaleRead, false, FileNamed(1));

        var mapped = WriteRefusal.TryMap(ToolName, result, out var error);

        Assert.That(mapped, Is.False);
        Assert.That(error, Is.Null);
    }

    [Test]
    public void FailedWrite_IsWriteFailedWithTypedFiles()
    {
        const string reason = "access denied";
        var file = FileNamed(1);
        var result = new ApplyChangesResult(
            IsError: true,
            SucceededFiles: new List<string>(),
            FailedFiles: new Dictionary<FilePathWrapper, string> { [new FilePathWrapper(file)] = reason },
            Summary: "write failed");

        var mapped = WriteRefusal.TryMap(ToolName, result, out var error);

        Assert.That(mapped, Is.True);
        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.WriteFailed));
        Assert.That(error.StructuredDetail, Is.Not.Null);
        var entry = error.StructuredDetail!.Cast<WriteFailureFile>().Single();
        Assert.That(entry.FilePath, Is.EqualTo(new FilePathWrapper(file).ToString()));
        Assert.That(entry.State, Is.EqualTo(WriteFailureFileState.NotWritten));
        Assert.That(entry.Detail, Is.EqualTo(reason));
    }

    [Test]
    public void FailedWrite_FilesLeftChanged_AreTyped()
    {
        var rollbackFailed = FileNamed(1);
        var written = FileNamed(2);
        var noOp = FileNamed(3);
        var result = new ApplyChangesResult(
            IsError: true,
            SucceededFiles: new List<string> { written, noOp },
            FailedFiles: new Dictionary<FilePathWrapper, string>(),
            Summary: "write failed",
            NoOpFiles: new List<string> { noOp },
            RollbackFailedFiles: new List<string> { rollbackFailed });

        var mapped = WriteRefusal.TryMap(ToolName, result, out var error);

        Assert.That(mapped, Is.True);
        var entries = error.StructuredDetail!.Cast<WriteFailureFile>().ToList();
        Assert.That(entries, Has.Count.EqualTo(2));
        Assert.That(entries.Single(e => e.FilePath == rollbackFailed).State, Is.EqualTo(WriteFailureFileState.NotRestored));
        Assert.That(entries.Single(e => e.FilePath == written).State, Is.EqualTo(WriteFailureFileState.Written));
        Assert.That(entries.Any(e => e.FilePath == noOp), Is.False);
    }

    [Test]
    [Category("MessageTextSubject")]
    public void FailedWrite_MessageNamesFileAndReason()
    {
        var file = FileNamed(1);
        var result = new ApplyChangesResult(
            IsError: true,
            SucceededFiles: new List<string>(),
            FailedFiles: new Dictionary<FilePathWrapper, string> { [new FilePathWrapper(file)] = "disk is full" },
            Summary: "write failed");

        WriteRefusal.TryMap(ToolName, result, out var error);

        Assert.That(error.Message, Does.Contain(file));
        Assert.That(error.Message, Does.Contain("disk is full"));
    }

    [Test]
    public void CompileRejection_ReturnsFalse()
    {
        var validation = new DiagnosticReport(true, [new DiagnosticInfo("CS0103", "Error", "m", "C.cs", 1, 1, 1, 2)]);
        var result = new ApplyChangesResult(true, [], [], "compile gate rejected", ValidationResult: validation);

        var mapped = WriteRefusal.TryMap(ToolName, result, out var error);

        Assert.That(mapped, Is.False);
        Assert.That(error, Is.Null);
    }
}
