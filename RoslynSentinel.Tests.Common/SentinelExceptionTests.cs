using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Snippets;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Common;

/// <summary>
/// The exception family in RoslynSentinel.Common.ErrorVocabulary (plan_exception_taxonomy, T1): each kind's code,
/// each subtype's kind and code, the refused and blocked kinds, the inner exception and the structured detail.
/// Asserts types, codes, inner exception identity and detail identity only; never message text.
/// </summary>
[TestFixture]
public class SentinelExceptionTests
{
    private static IEnumerable<TestCaseData> KindCases()
    {
        yield return new TestCaseData((Func<SentinelException>)(() => new NotFoundException("m")), FailureCode.NotFound).SetName("NotFoundException");
        yield return new TestCaseData((Func<SentinelException>)(() => new InvalidArgumentException("m")), FailureCode.InvalidArgument).SetName("InvalidArgumentException");
        yield return new TestCaseData((Func<SentinelException>)(() => new AmbiguousTargetException("m")), FailureCode.Ambiguous).SetName("AmbiguousTargetException");
        yield return new TestCaseData((Func<SentinelException>)(() => new TargetIneligibleException("m")), FailureCode.TargetIneligible).SetName("TargetIneligibleException");
        yield return new TestCaseData((Func<SentinelException>)(() => new PreconditionNotMetException("m")), FailureCode.PreconditionNotMet).SetName("PreconditionNotMetException");
        yield return new TestCaseData((Func<SentinelException>)(() => new TimedOutException("m")), FailureCode.TimedOut).SetName("TimedOutException");
        yield return new TestCaseData((Func<SentinelException>)(() => new OperationNotImplementedException("m")), FailureCode.NotImplemented).SetName("OperationNotImplementedException");
    }

    [TestCaseSource(nameof(KindCases))]
    public void Kind_HasItsCode(Func<SentinelException> make, string code)
    {
        var ex = make();

        Assert.That(ex, Is.InstanceOf<SentinelException>());
        Assert.That(ex.ErrorCode, Is.EqualTo(code));
    }

    private static IEnumerable<TestCaseData> SubtypeCases()
    {
        yield return new TestCaseData((Func<SentinelException>)(() => new GlobSyntaxException("m")), typeof(InvalidArgumentException), FailureCode.InvalidArgument)
            .SetName("GlobSyntaxException");
        yield return new TestCaseData((Func<SentinelException>)(() => new SolutionNotLoadedException("m")), typeof(PreconditionNotMetException), FailureCode.SolutionNotLoaded)
            .SetName("SolutionNotLoadedException");
        yield return new TestCaseData((Func<SentinelException>)(() => new NoProjectsException("m")), typeof(PreconditionNotMetException), FailureCode.NoProjects)
            .SetName("NoProjectsException");
        yield return new TestCaseData((Func<SentinelException>)(() => new SolutionLoadTimeoutException("m")), typeof(TimedOutException), FailureCode.SolutionLoadTimeout)
            .SetName("SolutionLoadTimeoutException");
        yield return new TestCaseData((Func<SentinelException>)(() => new DiffApplyException("m")), typeof(EditRefusedException), FailureCode.DiffApplyFailed)
            .SetName("DiffApplyException");
        yield return new TestCaseData(
                (Func<SentinelException>)(() => new BatchEditException("m", new[]
                {
                    new BatchEditFailure(0, "a.cs", FailureCode.NotFound, "m"),
                    new BatchEditFailure(1, "b.cs", FailureCode.NotFound, "m"),
                })),
                typeof(EditRefusedException),
                FailureCode.NotFound)
            .SetName("BatchEditException_SharedCode");
        yield return new TestCaseData(
                (Func<SentinelException>)(() => new BatchEditException("m", new[]
                {
                    new BatchEditFailure(0, "a.cs", FailureCode.NotFound, "m"),
                    new BatchEditFailure(1, "b.cs", FailureCode.Ambiguous, "m"),
                })),
                typeof(EditRefusedException),
                FailureCode.InvalidArgument)
            .SetName("BatchEditException_MixedCodes");
        yield return new TestCaseData((Func<SentinelException>)(() => new SessionHaltedException("m")), typeof(OperationBlockedException), FailureCode.SessionHalted)
            .SetName("SessionHaltedException");
        yield return new TestCaseData((Func<SentinelException>)(() => new MutationBreakerOpenException("m")), typeof(OperationBlockedException), FailureCode.MutationBreakerOpen)
            .SetName("MutationBreakerOpenException");
    }

    [TestCaseSource(nameof(SubtypeCases))]
    public void Subtype_IsCaughtByItsKind_AndKeepsItsCode(Func<SentinelException> make, Type kind, string code)
    {
        var thrown = make();

        Assert.That(thrown, Is.InstanceOf(kind));
        Assert.That(thrown.ErrorCode, Is.EqualTo(code));

        var caught = Assert.Catch(kind, () => throw thrown);
        Assert.That(caught, Is.SameAs(thrown));
        Assert.That(((SentinelException)caught).ErrorCode, Is.EqualTo(code));
    }

    [Test]
    public void RefusedAndBlocked_TakeTheirCode()
    {
        var refused = new EditRefusedException(FailureCode.ConfirmationRequired, "m");
        var blocked = new OperationBlockedException(FailureCode.BuildGateBusy, "m");

        Assert.That(refused, Is.InstanceOf<SentinelException>());
        Assert.That(refused.ErrorCode, Is.EqualTo(FailureCode.ConfirmationRequired));
        Assert.That(blocked, Is.InstanceOf<SentinelException>());
        Assert.That(blocked.ErrorCode, Is.EqualTo(FailureCode.BuildGateBusy));
    }

    private static IEnumerable<TestCaseData> InnerCases()
    {
        yield return new TestCaseData((Func<Exception?, SentinelException>)(inner => new NotFoundException("m", innerException: inner))).SetName("NotFoundException");
        yield return new TestCaseData((Func<Exception?, SentinelException>)(inner => new InvalidArgumentException("m", inner))).SetName("InvalidArgumentException");
        yield return new TestCaseData((Func<Exception?, SentinelException>)(inner => new AmbiguousTargetException("m", innerException: inner))).SetName("AmbiguousTargetException");
        yield return new TestCaseData((Func<Exception?, SentinelException>)(inner => new TargetIneligibleException("m", inner))).SetName("TargetIneligibleException");
        yield return new TestCaseData((Func<Exception?, SentinelException>)(inner => new PreconditionNotMetException("m", inner))).SetName("PreconditionNotMetException");
        yield return new TestCaseData((Func<Exception?, SentinelException>)(inner => new TimedOutException("m", inner))).SetName("TimedOutException");
        yield return new TestCaseData((Func<Exception?, SentinelException>)(inner => new OperationNotImplementedException("m", inner))).SetName("OperationNotImplementedException");
        yield return new TestCaseData((Func<Exception?, SentinelException>)(inner => new EditRefusedException(FailureCode.ConfirmationRequired, "m", inner))).SetName("EditRefusedException");
        yield return new TestCaseData((Func<Exception?, SentinelException>)(inner => new OperationBlockedException(FailureCode.BuildGateBusy, "m", inner))).SetName("OperationBlockedException");
    }

    [TestCaseSource(nameof(InnerCases))]
    public void InnerException_IsKept(Func<Exception?, SentinelException> make)
    {
        var inner = new InvalidOperationException("inner");

        Assert.That(make(inner).InnerException, Is.SameAs(inner));
        Assert.That(make(null).InnerException, Is.Null);
    }

    [Test]
    public void StructuredDetail_SetAtConstruction_IsReturned()
    {
        var detail = new object[] { new object() };

        Assert.That(new InvalidArgumentException("m") { StructuredDetail = detail }.StructuredDetail, Is.SameAs(detail));
        Assert.That(new TargetIneligibleException("m") { StructuredDetail = detail }.StructuredDetail, Is.SameAs(detail));
        Assert.That(new NotFoundException("m") { StructuredDetail = detail }.StructuredDetail, Is.SameAs(detail));
        Assert.That(new AmbiguousTargetException("m") { StructuredDetail = detail }.StructuredDetail, Is.SameAs(detail));

        // With candidates the computed list (the candidates) wins over the value set at construction.
        var candidate = new AmbiguousCandidate("A.cs", 3, "method", "void M()", "C", "void M()", null, true);
        var withCandidates = new NotFoundException("m", candidates: new[] { candidate }) { StructuredDetail = detail };

        Assert.That(withCandidates.StructuredDetail!.Count, Is.EqualTo(1));
        Assert.That(withCandidates.StructuredDetail![0], Is.SameAs(candidate));
    }
}
