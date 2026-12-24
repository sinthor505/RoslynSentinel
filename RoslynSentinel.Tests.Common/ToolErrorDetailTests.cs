using NUnit.Framework;

using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Common;

[TestFixture]
public class ToolErrorDetailTests
{
    [Test]
    public void ToStructuredDetail_NullOrEmpty_ReturnsNull()
    {
        Assert.That(ToolErrorDetail.ToStructuredDetail(null), Is.Null);
        Assert.That(ToolErrorDetail.ToStructuredDetail(new List<AmbiguousCandidate>()), Is.Null);
    }

    private static IEnumerable<TestCaseData> NonToolExceptions()
    {
        const string message = "Could not open C:\\secret\\folder\\Widget.cs\r\nsecond line of detail";
        yield return new TestCaseData(new InvalidOperationException(message), FailureCode.Exception);
        yield return new TestCaseData(new OperationCanceledException(message), FailureCode.Cancelled);
        yield return new TestCaseData(new TimeoutException(message), FailureCode.TimedOut);
    }

    [Category("MessageTextSubject")] // what the message carries and leaves out is the behaviour under test
    [TestCaseSource(nameof(NonToolExceptions))]
    public void ToResultError_NonToolException_SendsOnlyFirstLineWithFileName(Exception exception, string expectedCode)
    {
        var error = ToolErrorDetail.ToResultError(exception, "Op");

        Assert.That(error.ErrorCode, Is.EqualTo(expectedCode));
        Assert.That(error.Message, Does.EndWith("Data: Could not open Widget.cs"));
        Assert.That(error.Message, Does.Not.Contain("secret").And.Not.Contain("second line"));
        Assert.That(error.Detail, Is.Null);
        Assert.That(ToolErrorDetail.ToErrorMessage(exception, "Op"), Is.EqualTo(error.Message));
    }

    [Test]
    public void ToStructuredDetail_NonEmpty_ReturnsCandidatesInOrder()
    {
        var first = new AmbiguousCandidate("A/Service.cs", 10, "Method", "void Run()", "A.Service", "public void Run()", null, true);
        var second = new AmbiguousCandidate("B/Service.cs", 22, "Method", "void Stop()", "B.Service", "public void Stop()", "// stop", true);
        var third = new AmbiguousCandidate("C/Service.cs", 31, "Property", "int Count", "C.Service", "public int Count", null, false);
        var candidates = new List<AmbiguousCandidate> { first, second, third };

        var result = ToolErrorDetail.ToStructuredDetail(candidates);

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Count, Is.EqualTo(candidates.Count));
        for (var i = 0; i < candidates.Count; i++)
        {
            Assert.That(result[i], Is.SameAs(candidates[i]));
        }
    }

    [Test]
    public void CarriedError_ReturnsSameInstance()
    {
        var error = new ResultError(FailureCode.NotFound, "carried error message");
        var exception = new ResultErrorException(error);

        Assert.That(ToolErrorDetail.ToResultError(exception, "ctx"), Is.SameAs(error));
        Assert.That(ToolErrorDetail.ToErrorMessage(exception, "ctx"), Is.EqualTo(error.Message));
    }

    [Test]
    public void AttachedDetail_FollowsTheExceptionsOwnRows_InBothMappers()
    {
        var exception = new TargetIneligibleException("refused") { StructuredDetail = new object[] { "own-1", "own-2" } };
        exception.AttachDetail("attached-1");
        exception.AttachDetail("attached-2");

        var expected = new object[] { "own-1", "own-2", "attached-1", "attached-2" };
        Assert.That(ToolErrorDetail.ToResultError(exception, "ctx").StructuredDetail, Is.EqualTo(expected));
        Assert.That(RoslynSentinel.Services.Core.ToolErrorMapper.ToResultError(exception, "ctx").StructuredDetail, Is.EqualTo(expected));
    }

    [Test]
    public void AttachedDetail_OnACarriedError_IsKeptAfterItsOwnRows_InBothMappers()
    {
        var error = new ResultError(FailureCode.NotFound, "carried", StructuredDetail: new object[] { "own" });
        var exception = new ResultErrorException(error);
        exception.AttachDetail("attached");

        var expected = new object[] { "own", "attached" };
        Assert.That(ToolErrorDetail.ToResultError(exception, "ctx").StructuredDetail, Is.EqualTo(expected));
        Assert.That(RoslynSentinel.Services.Core.ToolErrorMapper.ToResultError(exception, "ctx").StructuredDetail, Is.EqualTo(expected));
        Assert.That(error.StructuredDetail, Is.EqualTo(new object[] { "own" }), "The carried error itself is not modified");
    }
}
