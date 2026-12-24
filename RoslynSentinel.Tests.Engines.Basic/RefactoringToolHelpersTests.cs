using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Tools.Core;

#pragma warning disable CS8618

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// Tests for RefactoringToolHelpers: ErrorCodeFor overloads, the CheckUpdatedText and CheckEngineResult guards.
/// </summary>
[TestFixture]
[Category("RefactoringToolHelpers")] // sentinel:auto-category
public class RefactoringToolHelpersTests
{
    [Test]
    public void CheckUpdatedText_OutcomeNoCandidatesFound_IsSuccessWithNoWrite()
    {
        var summary = RefactoringToolHelpers.CheckUpdatedText(
            new DocumentEditResult(EditOutcome.NoCandidatesFound, "X.cs") { Message = "m" },
            "test",
            "X.cs");

        Assert.That(summary, Is.Not.Null);
        Assert.That(summary!.AffectedFiles, Is.Empty);
    }

    [Test]
    public void CheckUpdatedText_OutcomeAlreadyInTargetState_IsSuccessWithNoWrite()
    {
        var summary = RefactoringToolHelpers.CheckUpdatedText(
            new DocumentEditResult(EditOutcome.AlreadyInTargetState, "X.cs") { Message = "m" },
            "test",
            "X.cs");

        Assert.That(summary, Is.Not.Null);
        Assert.That(summary!.AffectedFiles, Is.Empty, "an already-in-state result must not name a file to write");
        Assert.That(summary.Description, Does.Contain("already in the requested state"));
    }

    [Test]
    public void CheckUpdatedText_AlreadyInTargetStateWithUnchangedText_IsStillSuccessWithNoWrite()
    {
        // Some engines (GenerateConstructor) return AlreadyInTargetState together with the unchanged text.
        // The old guard saw non-empty text and let the caller write it; the outcome must win.
        var summary = RefactoringToolHelpers.CheckUpdatedText(
            new DocumentEditResult(EditOutcome.AlreadyInTargetState, "X.cs", string.Empty, false, "class C { }"),
            "test",
            "X.cs");

        Assert.That(summary, Is.Not.Null);
        Assert.That(summary!.AffectedFiles, Is.Empty);
    }

    [Test]
    public void CheckUpdatedText_UndefinedOutcome_ThrowsWithExceptionCode()
    {
        var thrown = Assert.Throws<EditRefusedException>(() => RefactoringToolHelpers.CheckUpdatedText(
            new DocumentEditResult((EditOutcome)0, "X.cs") { Message = "m" },
            "test",
            "X.cs"))!;

        Assert.That(thrown.ErrorCode, Is.EqualTo(FailureCode.Exception));
    }

    [Test]
    public void CheckUpdatedText_FactPassed_PutsItOnTheThrownExceptionFacts()
    {
        var fact = new FieldSplitHint("X.cs", "old", "new", 3);

        var thrown = Assert.Throws<EditRefusedException>(() => RefactoringToolHelpers.CheckUpdatedText(
            new DocumentEditResult(EditOutcome.Modified, "X.cs"),
            "test",
            "X.cs",
            fact: fact))!;

        Assert.That(thrown.ErrorCode, Is.EqualTo(FailureCode.Exception));
        Assert.That(thrown.Facts, Is.EqualTo(new IEngineHint[] { fact }));
    }

    [Test]
    public void CheckUpdatedText_NoFactPassed_ThrowsWithNoFacts()
    {
        var thrown = Assert.Throws<EditRefusedException>(() => RefactoringToolHelpers.CheckUpdatedText(
            new DocumentEditResult(EditOutcome.Modified, "X.cs"),
            "test",
            "X.cs"))!;

        Assert.That(thrown.ErrorCode, Is.EqualTo(FailureCode.Exception));
        Assert.That(thrown.Facts, Is.Empty);
    }

    // ---- CheckEngineResult: engines report facts, the tool passes every word of guidance -------------------

    private const string Hint = "Use GetFileOutline to verify the method exists.";
    private const string SuccessText = "No lock statements found in 'M'.";
    private const string ErrorLead = "op: method 'M' not found or not eligible.";

    private static DocumentEditResult Edit(EditOutcome outcome, string? updatedText = null, string message = "") =>
        new(outcome, "X.cs", string.Empty, false, updatedText) { Message = message };

    private static string? Guard(DocumentEditResult result, NoOpHandling noOp) =>
        RefactoringToolHelpers.CheckEngineResult(result, "op", "method 'M'", Hint, noOp);

    private static EditRefusedException GuardError(DocumentEditResult result, NoOpHandling noOp) =>
        Assert.Throws<EditRefusedException>(() => Guard(result, noOp))!;

    [Test]
    public void CheckEngineResult_ModifiedWithText_ReturnsNull()
    {
        Assert.That(Guard(Edit(EditOutcome.Modified, "class C { }"), NoOpHandling.Success(SuccessText)), Is.Null);
    }

    [Test]
    public void CheckEngineResult_ModifiedWithoutText_FollowsTheToolsNoOpHandling()
    {
        // Pre-guard behaviour: an empty UpdatedText reached the tool's own empty-text branch whatever the outcome.
        var asSuccess = Guard(Edit(EditOutcome.Modified), NoOpHandling.Success(SuccessText));
        Assert.That(asSuccess, Is.EqualTo(SuccessText));

        var asError = GuardError(Edit(EditOutcome.Modified), NoOpHandling.Error(ErrorLead));
        Assert.That(asError.ErrorCode, Is.EqualTo(FailureCode.Exception), "the old generic code, there is no engine code on a Modified result");
    }

    [Test]
    public void CheckEngineResult_AlreadyInTargetState_IsSuccessWithMessage()
    {
        var result = Guard(Edit(EditOutcome.AlreadyInTargetState, "class C { }"), NoOpHandling.Error(ErrorLead));

        Assert.That(result, Does.Contain("already in the requested state"));
    }

    [TestCase(EditOutcome.NoCandidatesFound)]
    public void CheckEngineResult_NothingToDo_SuccessHandling_ReturnsExactlyTheToolsMessage(EditOutcome outcome)
    {
        // A whole source file in the engine's Message must never reach the agent on the success path either.
        var result = Guard(Edit(outcome, message: "// ERROR: boom\nclass Secret { }"), NoOpHandling.Success(SuccessText));

        Assert.That(result, Is.EqualTo(SuccessText), "a nothing-to-do result stays a success");
    }

    [Test]
    public void CheckEngineResult_NothingToDo_SuccessHandling_NonEmptyTextProceeds()
    {
        // Pre-guard behaviour for the success-style tools: any non-empty UpdatedText was used by the tool.
        Assert.That(Guard(Edit(EditOutcome.NoCandidatesFound, "class C { }"), NoOpHandling.Success(SuccessText)), Is.Null);
    }

    [TestCase(EditOutcome.NoCandidatesFound, FailureCode.NotFound)]
    public void CheckEngineResult_NothingToDo_ErrorHandling_UsesEngineCodeAndToolWording(EditOutcome outcome, string expectedCode)
    {
        var error = GuardError(Edit(outcome, message: "// ERROR: Method 'M' not found in X.cs.\nclass Secret { }"), NoOpHandling.Error(ErrorLead));

        Assert.That(error.ErrorCode, Is.EqualTo(expectedCode));
        Assert.That(error.Message, Does.StartWith(ErrorLead + " " + Hint));
        Assert.That(error.Message, Does.Contain("Engine detail: Method 'M' not found in X.cs."));
        Assert.That(error.Message, Does.Not.Contain("Secret"), "the source after the first line must never be forwarded");
    }

    [Test]
    public void CheckEngineResult_NothingToDo_ErrorHandling_PlainFileInUpdatedTextIsNotQuotedAsAReason()
    {
        // ConvertStaticToExtension: NoCandidatesFound with the unchanged file as UpdatedText.
        var error = GuardError(Edit(EditOutcome.NoCandidatesFound, "// Copyright header\nclass Secret { }"), NoOpHandling.Error(ErrorLead));

        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(error.Message, Is.EqualTo(ErrorLead + " " + Hint));
    }

    [Test]
    public void CheckEngineResult_NothingToDo_ErrorUnlessText_ProceedsWithTextAndErrorsWithout()
    {
        Assert.That(Guard(Edit(EditOutcome.NoCandidatesFound, "class C { }", "// Info: No fields."), NoOpHandling.ErrorUnlessText(ErrorLead)), Is.Null);

        var error = GuardError(Edit(EditOutcome.NoCandidatesFound, message: "// ErrorDetails: Class 'C' not found."), NoOpHandling.ErrorUnlessText(ErrorLead));
        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(error.Message, Does.Contain("Engine detail: Class 'C' not found."));
    }

    [TestCase((EditOutcome)0, FailureCode.Exception)]
    [Category("MessageTextSubject")]
    public void CheckEngineResult_GenuineFailure_UsesEngineCodeOneLineReasonAndToolHint(EditOutcome outcome, string expectedCode)
    {
        // A genuine failure is an error even when the tool's no-op handling is a success, and even when text came back.
        // TODO SIGNAL-GAP: no typed field carries the engine reason or the tool hint; EditRefusedException.Detail is null here. Production: RefactoringToolHelpers.cs EngineFailure.
        var error = GuardError(Edit(outcome, "class Secret { }", "// ErrorDetails: File not found.\nclass Secret { }"), NoOpHandling.Success(SuccessText));

        Assert.That(error.ErrorCode, Is.EqualTo(expectedCode));
        Assert.That(error.Message, Is.EqualTo($"Failed for method 'M' ({outcome}): File not found. {Hint}"));
    }

    [Test]
    [Category("MessageTextSubject")]
    public void CheckEngineResult_GenuineFailure_WithoutAReasonStillExplainsAndHints()
    {
        var error = GuardError(Edit((EditOutcome)0), NoOpHandling.Success(SuccessText));

        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.Exception));
        Assert.That(error.Message, Is.EqualTo($"Failed for method 'M' (0). {Hint}"));
    }

    [Test]
    [Category("MessageTextSubject")]
    public void CheckEngineResult_GenuineFailure_CapsAnEnormousReasonAndNeverLeaksTheSource()
    {
        var error = GuardError(Edit((EditOutcome)0, message: new string('x', 5000) + "\nclass Secret { }"), NoOpHandling.Success(SuccessText));

        Assert.That(error.Message.Length, Is.LessThan(400));
        Assert.That(error.Message, Does.Contain("..."));
        Assert.That(error.Message, Does.Not.Contain("Secret"));
    }

    // ---- SummarizeEngineMessage --------------------------------------------------------------------------

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   \r\n  \n")]
    public void SummarizeEngineMessage_NullEmptyOrBlank_IsEmpty(string? message)
    {
        Assert.That(RefactoringToolHelpers.SummarizeEngineMessage(message), Is.Empty);
    }

    [Test]
    public void SummarizeEngineMessage_ErrorMarkerFollowedByWholeSourceFile_KeepsOnlyTheReason()
    {
        var message = "// ERROR: Method 'Foo' not found in X.cs.\nusing System;\n\nnamespace N\n{\n    public class C { }\n}\n";

        Assert.That(RefactoringToolHelpers.SummarizeEngineMessage(message), Is.EqualTo("Method 'Foo' not found in X.cs."));
    }

    [TestCase("// ErrorDetails: File 'x.cs' not found.", "File 'x.cs' not found.")]
    [TestCase("// Info: Constructor already exists.", "Constructor already exists.")]
    [TestCase("// WARNING: This method implements interface(s): IFoo.\nclass C { }", "This method implements interface(s): IFoo.")]
    [TestCase("// Document not found.", "Document not found.")]
    [TestCase("Target not found in file: C:\\x\\X.cs", "Target not found in file: C:\\x\\X.cs")]
    public void SummarizeEngineMessage_StripsLeadingCommentMarkers(string message, string expected)
    {
        Assert.That(RefactoringToolHelpers.SummarizeEngineMessage(message), Is.EqualTo(expected));
    }

    [Test]
    public void SummarizeEngineMessage_MarkerAloneThenCode_IsEmptyRatherThanTheFirstLineOfCode()
    {
        Assert.That(RefactoringToolHelpers.SummarizeEngineMessage("// ERROR\nclass Secret { }"), Is.Empty);
    }

    [Test]
    public void SummarizeEngineMessage_SkipsLeadingBlankLinesAndHandlesCrLf()
    {
        Assert.That(RefactoringToolHelpers.SummarizeEngineMessage("\r\n\r\n  the reason  \r\nclass Secret { }"), Is.EqualTo("the reason"));
    }

    [Test]
    public void SummarizeEngineMessage_LongSingleLine_IsCappedWithAnEllipsis()
    {
        var summary = RefactoringToolHelpers.SummarizeEngineMessage(new string('a', 1000));

        Assert.That(summary.Length, Is.EqualTo(200));
        Assert.That(summary, Does.EndWith("..."));
    }

    [Test]
    public void SummarizeEngineMessage_HonoursACustomCap()
    {
        Assert.That(RefactoringToolHelpers.SummarizeEngineMessage("abcdefghij", 8), Is.EqualTo("abcde..."));
        Assert.That(RefactoringToolHelpers.SummarizeEngineMessage("abcdefghij", 10), Is.EqualTo("abcdefghij"));
    }

    [Test]
    public void CheckUpdatedText_ModifiedWithEmptyText_IsAnError()
    {
        var thrown = Assert.Throws<EditRefusedException>(() => RefactoringToolHelpers.CheckUpdatedText(
            new DocumentEditResult(EditOutcome.Modified, "X.cs"),
            "test",
            "X.cs"))!;

        Assert.That(thrown.ErrorCode, Is.EqualTo(RefactoringToolHelpers.ErrorCodeFor(EditOutcome.Modified)));
    }
}
