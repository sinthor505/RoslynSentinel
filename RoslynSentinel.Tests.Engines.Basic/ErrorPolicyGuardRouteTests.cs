using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// Error-policy route tests for RefactoringToolHelpers.CheckEngineResult: the nothing-to-do and engine-failure
/// guards record no missing-target kind on the ambient ToolCallContext, and the error text is unchanged.
/// </summary>
[TestFixture]
[Category("RefactoringToolHelpers")]
public class ErrorPolicyGuardRouteTests
{
    private const string Hint = "Use GetFileOutline to verify the method exists.";
    private const string NothingMessage = "nothing";

    [TearDown]
    public void TearDown() => OperationContext.Set(null);

    private static DocumentEditResult Edit(EditOutcome outcome, string? updatedText = null, string message = "") =>
        new(outcome, "X.cs", string.Empty, false, updatedText) { Message = message };

    [Test]
    public void CheckEngineResult_NoCandidatesFoundWithErrorNoOp_RecordsNoMissingTargetKind()
    {
        var ctx = new OperationContext(null, null, "Member", null, 0);
        OperationContext.Set(ctx);

        var thrown = Assert.Throws<EditRefusedException>(() => RefactoringToolHelpers.CheckEngineResult(
            Edit(EditOutcome.NoCandidatesFound),
            "op",
            "method 'M'",
            Hint,
            NoOpHandling.Error(NothingMessage)));

        Assert.That(thrown.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ctx.MissingTargetKind, Is.Null, "the guard route must not record a missing-target kind");
    }

    [Test]
    public void CheckEngineResult_UndefinedOutcome_RecordsNoMissingTargetKind()
    {
        var ctx = new OperationContext(null, null, "Member", null, 0);
        OperationContext.Set(ctx);

        Assert.Throws<EditRefusedException>(() => RefactoringToolHelpers.CheckEngineResult(
            Edit((EditOutcome)99),
            "op",
            "method 'M'",
            Hint,
            NoOpHandling.Error(NothingMessage)));

        Assert.That(ctx.MissingTargetKind, Is.Null, "an engine-failure outcome must not record a missing-target kind");
    }

    [Test]
    [Category("MessageTextSubject")]
    public void CheckEngineResult_NoCandidatesFound_ErrorTextIsUnchanged()
    {
        var ctx = new OperationContext(null, null, "Member", null, 0);
        OperationContext.Set(ctx);

        var thrown = Assert.Throws<EditRefusedException>(() => RefactoringToolHelpers.CheckEngineResult(
            Edit(EditOutcome.NoCandidatesFound),
            "op",
            "method 'M'",
            Hint,
            NoOpHandling.Error(NothingMessage)));

        Assert.That(thrown.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(thrown.Message, Is.EqualTo(NothingMessage + " " + Hint));
    }
}
