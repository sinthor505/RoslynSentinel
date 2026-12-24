using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Common;

// Pure unit tests for WriteRefusal.Map: the failed write to structured ResultError mapping.
// No workspace and no manager; WriteFailure is built directly. Dictionary enumeration order is insertion
// order (no removals), which the "first 10 listed" assertions rely on, matching the production Take(10).
[TestFixture]
public class WriteRefusalTests
{
    private const string ToolName = "WriteFile";
    private const string Dir = @"C:\repo\src\";

    private static WriteFailure Refused(string? refusalCode, params string[] files)
    {
        var failed = new Dictionary<FilePathWrapper, string>();
        foreach (var file in files)
        {
            failed.Add(new FilePathWrapper(file), "changed on disk since your last read");
        }

        return new WriteFailure("refused", failed, RefusalCode: refusalCode);
    }

    private static string FileNamed(int index) => $@"{Dir}F{index:D2}.cs";

    [Test]
    public void StaleReadSingleFile_MapsToStaleReadErrorNamingFileToolAndReread()
    {
        var file = FileNamed(1);

        var error = WriteRefusal.Map(ToolName, Refused(FailureCode.StaleRead, file), null);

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
        var failure = Refused(code, file) with { Facts = [new ReadTargetHint(file)] };

        var error = WriteRefusal.Map(ToolName, failure, null);

        Assert.That(error.ErrorCode, Is.EqualTo(code));
        Assert.That(error.Facts, Is.EqualTo(new IEngineHint[] { new ReadTargetHint(file) }));
    }

    [Test]
    public void StaleReadManyFiles_ListsFirstTenAndCountsRestWithStructuredDetailForAll()
    {
        var files = Enumerable.Range(1, 25).Select(FileNamed).ToArray();

        var error = WriteRefusal.Map(ToolName, Refused(FailureCode.StaleRead, files), null);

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
    public void StaleReadWithNoFailedFiles_MapsWithoutFactsOrDetail()
    {
        var error = WriteRefusal.Map(ToolName, Refused(FailureCode.StaleRead), null);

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

        var error = WriteRefusal.Map(ToolName, Refused(FailureCode.StaleRead, file), ledger);

        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.StaleRead));
        Assert.That(error.Message, Does.Contain("last changed by agent 'agent-a'"));
        Assert.That(error.Message, Does.Contain("via ReplaceSnippet"));
        Assert.That(error.Message, Does.Contain("rename the widget factory"));
    }

    [Test]
    public void StaleRead_NoLedgerEntry_KeepsTheTextWithoutALedger()
    {
        var failure = Refused(FailureCode.StaleRead, FileNamed(1));

        var withoutLedger = WriteRefusal.Map(ToolName, failure, null);
        var withEmptyLedger = WriteRefusal.Map(ToolName, failure, new EditAttributionLedger());

        Assert.That(withEmptyLedger.Message, Is.EqualTo(withoutLedger.Message));
        Assert.That(withEmptyLedger.Message, Does.Not.Contain("last changed by"));
    }

    [Test]
    public void StaleRead_LedgerKeyUsesOtherSlashForm_StillNamesWriter()
    {
        var file = FileNamed(1);
        var ledger = new EditAttributionLedger();
        ledger.Append(file.Replace('\\', '/'), new OperationContext("agent-a", "implementer", "WriteFile", "slash form write", 0), EditAttributionOp.Write, "hash");

        var error = WriteRefusal.Map(ToolName, Refused(FailureCode.StaleRead, file), ledger);

        Assert.That(error.Message, Does.Contain("last changed by agent 'agent-a'"));
        Assert.That(error.Message, Does.Contain("slash form write"));
    }

    [Test]
    public void StaleRead_ManyFiles_NamesWriterInStructuredDetailForUnlistedFiles()
    {
        var files = Enumerable.Range(1, 12).Select(FileNamed).ToArray();
        var ledger = new EditAttributionLedger();
        ledger.Append(files[11], new OperationContext("agent-a", "implementer", "WriteFile", "late file write", 0), EditAttributionOp.Write, "hash");

        var error = WriteRefusal.Map(ToolName, Refused(FailureCode.StaleRead, files), ledger);

        Assert.That(error.StructuredDetail, Is.Not.Null);
        Assert.That(error.StructuredDetail!.Last().ToString(), Does.Contain("last changed by agent 'agent-a'"));
    }

    [Test]
    public void OtherRefusalCode_KeepsItsCode()
    {
        var error = WriteRefusal.Map(ToolName, Refused(FailureCode.EolChangeRefused, FileNamed(1)), null);

        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.EolChangeRefused));
    }

    [Test]
    public void FailedWrite_IsWriteFailedWithTypedFiles()
    {
        const string reason = "access denied";
        var file = FileNamed(1);
        var failure = new WriteFailure("write failed", new Dictionary<FilePathWrapper, string> { [new FilePathWrapper(file)] = reason });

        var error = WriteRefusal.Map(ToolName, failure, null);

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
        var failure = new WriteFailure(
            "write failed",
            new Dictionary<FilePathWrapper, string>(),
            SucceededFiles: new List<string> { written, noOp },
            NoOpFiles: new List<string> { noOp },
            RollbackFailedFiles: new List<string> { rollbackFailed });

        var error = WriteRefusal.Map(ToolName, failure, null);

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
        var failure = new WriteFailure("write failed", new Dictionary<FilePathWrapper, string> { [new FilePathWrapper(file)] = "disk is full" });

        var error = WriteRefusal.Map(ToolName, failure, null);

        Assert.That(error.Message, Does.Contain(file));
        Assert.That(error.Message, Does.Contain("disk is full"));
    }
}
