using NUnit.Framework;

using RoslynSentinel.Common;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Common;

[TestFixture]
public class ToolErrorDetailEditRefusedTests
{
    private const string CallerDetail = "caller-facing detail";

    [Test]
    public void ToResultError_EditRefused_CarriesDetailOtherDataStructuredDetailAndFacts()
    {
        var structured = new List<object> { "candidate-1", "candidate-2" };
        var otherData = new List<OtherDataItem> { new(OtherDataItem.Sources.Search, "observation") };
        var facts = new IEngineHint[] { new StubFact() };
        var exception = new EditRefusedException(FailureCode.InvalidArgument, "refused")
        {
            Detail = CallerDetail,
            OtherData = otherData,
            StructuredDetail = structured,
            Facts = facts,
        };

        var error = ToolErrorDetail.ToResultError(exception, "Op");

        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(error.Detail, Is.EqualTo(CallerDetail));
        Assert.That(error.OtherData, Is.EqualTo(otherData));
        Assert.That(error.StructuredDetail, Is.EqualTo(structured));
        Assert.That(error.Facts, Is.EqualTo(facts));
    }

    [Test]
    public void WriteRefusal_ToException_KeepsCodeStructuredDetailFactsDetailAndOtherData()
    {
        var structured = new List<object> { "candidate-1" };
        var otherData = new List<OtherDataItem> { new(OtherDataItem.Sources.Search, "observation") };
        var facts = new IEngineHint[] { new StubFact() };
        var error = new ResultError(FailureCode.InvalidArgument, "refused", CallerDetail, structured)
        {
            OtherData = otherData,
            Facts = facts,
        };

        var exception = WriteRefusal.ToException(error);

        Assert.That(exception.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(exception.StructuredDetail, Is.EqualTo(structured));
        Assert.That(exception.Facts, Is.EqualTo(facts));
        Assert.That(exception.Detail, Is.EqualTo(CallerDetail));
        Assert.That(exception.OtherData, Is.EqualTo(otherData));
    }

    [Test]
    public void ToResultError_PartialWrite_KeepsOtherDataAndFileStateStructuredDetail()
    {
        var failure = new WriteFailure("partial write", new Dictionary<RoslynSentinel.Common.Paths.FilePathWrapper, string>(), SucceededFiles: ["A.cs"]);
        var fileStates = new List<object> { new WriteFailureFile("A.cs", WriteFailureFileState.Written, null) };
        var otherData = new List<OtherDataItem> { new OtherDataItem(OtherDataItem.Sources.Search, "observation") };
        var error = new ResultError(FailureCode.WriteFailed, "partial write", null, fileStates) { OtherData = otherData };
        var exception = new PartialWriteException(error, failure);

        var translated = ToolErrorDetail.ToResultError(exception, "Op");

        Assert.That(translated.ErrorCode, Is.EqualTo(FailureCode.WriteFailed));
        Assert.That(translated.OtherData, Is.EqualTo(otherData));
        Assert.That(translated.StructuredDetail, Is.EqualTo(fileStates));
    }

    private sealed record StubFact : IEngineHint;
}
