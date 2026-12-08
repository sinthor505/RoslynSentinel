using System.Text.Json;

using RoslynSentinel.Common;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.ErrorPolicy;
using RoslynSentinel.Common.Llm;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Core;

namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
public class ResultStatusTests
{
    [Test]
    public void Envelope_Success_IsNotError_AndStatusIsSuccess()
    {
        IOperationResult result = new SentinelCallToolResult<string> { IsError = false, SuccessData = "x" };

        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.Success));
    }

    [TestCase(ToolErrorCode.NotFound, ResultStatus.NotFound)]
    [TestCase(ToolErrorCode.NoMatches, ResultStatus.NotFound)]
    [TestCase(ToolErrorCode.Ambiguous, ResultStatus.Ambiguous)]
    [TestCase(ToolErrorCode.InvalidArgument, ResultStatus.InvalidInput)]
    [TestCase(ToolErrorCode.TargetIneligible, ResultStatus.NotApplicable)]
    [TestCase(ToolErrorCode.PreconditionNotMet, ResultStatus.NotApplicable)]
    [TestCase(ToolErrorCode.Cancelled, ResultStatus.Cancelled)]
    [TestCase(ToolErrorCode.TimedOut, ResultStatus.TimedOut)]
    [TestCase(ToolErrorCode.SolutionLoadTimeout, ResultStatus.TimedOut)]
    [TestCase(ToolErrorCode.Exception, ResultStatus.Failed)]
    [TestCase("SomeUnknownCode", ResultStatus.Failed)]
    public void Envelope_Failure_MapsErrorCodeToStatus_AndIsError(string code, ResultStatus expected)
    {
        IOperationResult result = new SentinelCallToolResult<string>
        {
            IsError = true,
            ErrorData = new ResultError(code, "boom")
        };

        Assert.That(result.IsError, Is.True);
        Assert.That(result.Status, Is.EqualTo(expected));
    }

    [Test]
    public void Envelope_FailureWithoutErrorData_IsFailed()
    {
        IOperationResult result = new SentinelCallToolResult<string> { IsError = true };

        Assert.That(result.IsError, Is.True);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.Failed));
    }

    [Test]
    public void IsErrorStatus_OnlySuccessAlreadyInStateAndPartialSuccessAreNotErrors()
    {
        var notErrors = Enum.GetValues<ResultStatus>().Where(s => !s.IsErrorStatus()).ToArray();

        Assert.That(notErrors, Is.EquivalentTo(new[] { ResultStatus.Success, ResultStatus.AlreadyInState, ResultStatus.PartialSuccess }));
    }

    [TestCase(true, true)]
    [TestCase(false, false)]
    public void Envelope_Serialization_EmitsIsErrorAndNoIsSuccess(bool isError, bool expectedOnWire)
    {
        var json = JsonSerializer.Serialize(
            // A success envelope needs a payload: neither payload nor error now reads as an error.
            new SentinelCallToolResult<string> { IsError = isError, SuccessData = isError ? null : "ok" },
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        using var doc = JsonDocument.Parse(json);

        Assert.That(doc.RootElement.GetProperty("isError").GetBoolean(), Is.EqualTo(expectedOnWire));
        Assert.That(doc.RootElement.TryGetProperty("isSuccess", out _), Is.False);
        Assert.That(doc.RootElement.TryGetProperty("status", out _), Is.False);
        Assert.That(doc.RootElement.TryGetProperty("code", out _), Is.False);
        Assert.That(doc.RootElement.TryGetProperty("message", out _), Is.False);
    }

    [Test]
    public void Envelope_DefaultsToError_SoAForgottenFlagFailsClosed()
    {
        var result = new SentinelCallToolResult<string>();

        Assert.That(result.IsError, Is.True);
        Assert.That(!result.IsError, Is.False);
    }

    [Test]
    public void Envelope_RoundTripsThroughJson()
    {
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        var json = JsonSerializer.Serialize(new SentinelCallToolResult<string> { IsError = false, SuccessData = "x" }, options);

        var back = JsonSerializer.Deserialize<SentinelCallToolResult<string>>(json, options);

        Assert.That(back!.IsError, Is.False);
        Assert.That(back.SuccessData, Is.EqualTo("x"));
    }

    [TestCase(EditOutcome.Modified, ResultStatus.Success, null)]
    [TestCase(EditOutcome.AlreadyInTargetState, ResultStatus.AlreadyInState, null)]
    [TestCase(EditOutcome.NoCandidatesFound, ResultStatus.NotFound, ToolErrorCode.NotFound)]
    [TestCase((EditOutcome)0, ResultStatus.Failed, ToolErrorCode.Exception)]
    public void EditOutcome_MapsToStatusAndCode_AndResultAgrees(EditOutcome outcome, ResultStatus expectedStatus, string? expectedCode)
    {
        Assert.That(outcome.ToResultStatus(), Is.EqualTo(expectedStatus));
        Assert.That(outcome.ToErrorCode(), Is.EqualTo(expectedCode));

        IOperationResult result = new DocumentEditResult(outcome, default);
        Assert.That(result.Status, Is.EqualTo(expectedStatus));
        Assert.That(result.IsError, Is.EqualTo(expectedStatus.IsErrorStatus()));
    }

    [Test]
    public void EditOutcome_EveryMember_ErrorStatusAgreesWithCode_AndUndefinedValueIsError()
    {
        foreach (var outcome in Enum.GetValues<EditOutcome>())
        {
            var status = outcome.ToResultStatus();
            Assert.That(outcome.ToErrorCode() is null, Is.EqualTo(!status.IsErrorStatus()), $"{outcome}: code presence must match IsError");
        }

        IOperationResult undefined = new DocumentEditResult((EditOutcome)0, default);
        Assert.That(undefined.IsError, Is.True);

        var json = JsonSerializer.Serialize(new DocumentEditResult(EditOutcome.Modified, default));
        Assert.That(json, Does.Not.Contain("\"IsError\"").And.Not.Contain("\"Status\"").And.Not.Contain("\"Code\""));
    }

    [Test]
    public void ToResultError_OperationCanceled_MapsToCancelled()
    {
        ResultError error = ToolErrorMapper.ToResultError(new OperationCanceledException("c"), null!, "Op");

        Assert.That(error.ErrorCode, Is.EqualTo(ToolErrorCode.Cancelled));
        Assert.That(ResultStatusExtensions.FromErrorCode(error.ErrorCode), Is.EqualTo(ResultStatus.Cancelled));

        ResultError taskCanceled = ToolErrorMapper.ToResultError(new System.Threading.Tasks.TaskCanceledException("t"), null!, "Op");

        Assert.That(taskCanceled.ErrorCode, Is.EqualTo(ToolErrorCode.Cancelled));
        Assert.That(ResultStatusExtensions.FromErrorCode(taskCanceled.ErrorCode), Is.EqualTo(ResultStatus.Cancelled));
    }

    [Test]
    public void ToResultError_TimeoutException_MapsToTimedOut()
    {
        ResultError error = ToolErrorMapper.ToResultError(new TimeoutException("t"), null!, "Op");

        Assert.That(error.ErrorCode, Is.EqualTo(ToolErrorCode.TimedOut));
        Assert.That(ResultStatusExtensions.FromErrorCode(error.ErrorCode), Is.EqualTo(ResultStatus.TimedOut));
    }

    [Test]
    public void ToResultError_ToolPrecondition_MapsToPreconditionNotMetWithoutMissingTargetKind()
    {
        ResultError error = ToolErrorMapper.ToResultError(new ToolPreconditionException("no solution path"), null!, "Op");

        Assert.That(error.ErrorCode, Is.EqualTo(ToolErrorCode.PreconditionNotMet));
        Assert.That(ResultStatusExtensions.FromErrorCode(error.ErrorCode), Is.EqualTo(ResultStatus.NotApplicable));
        Assert.That(ErrorPolicyClassifier.MapKind(error.ErrorCode, null), Is.Null);
    }

    [Test]
    public void ToResultError_ToolNotFoundAndPlainException_KeepTheirExistingCodes()
    {
        ResultError notFound = ToolErrorMapper.ToResultError(new ToolNotFoundException("missing"), null!, "Op");
        ResultError plain = ToolErrorMapper.ToResultError(new InvalidOperationException("boom"), null!, "Op");

        Assert.That(notFound.ErrorCode, Is.EqualTo(ToolErrorCode.NotFound));
        Assert.That(plain.ErrorCode, Is.EqualTo(ToolErrorCode.Exception));
    }

    [Test]
    public void ToResultError_AmbiguousWithCandidates_CarriesCandidatesAsStructuredDetail()
    {
        var candidates = new[]
        {
            new AmbiguousCandidate("A.cs", 3, "Method", "void Run()", "A", "public void Run()", null, true),
            new AmbiguousCandidate("B.cs", 7, "Method", "void Run()", "B", "public void Run()", "// b", true),
        };

        ResultError error = ToolErrorMapper.ToResultError(new ToolAmbiguousMatchException("two matches", candidates), null!, "Op");

        Assert.That(error.ErrorCode, Is.EqualTo(ToolErrorCode.Ambiguous));
        Assert.That(error.Message, Is.EqualTo("Op failed: two matches"));
        Assert.That(error.Detail, Is.Null, "Detail must not repeat the text Message already carries.");
        Assert.That(error.StructuredDetail, Is.Not.Null);
        Assert.That(error.StructuredDetail!, Has.Count.EqualTo(2));
        Assert.That(error.StructuredDetail![0], Is.InstanceOf<AmbiguousCandidate>());
        Assert.That(error.StructuredDetail![1], Is.InstanceOf<AmbiguousCandidate>());
        Assert.That(((AmbiguousCandidate)error.StructuredDetail![0]).FilePath, Is.EqualTo("A.cs"));
        Assert.That(((AmbiguousCandidate)error.StructuredDetail![0]).ContextSnippet, Is.EqualTo("public void Run()"));
        Assert.That(((AmbiguousCandidate)error.StructuredDetail![1]).FilePath, Is.EqualTo("B.cs"));
        Assert.That(((AmbiguousCandidate)error.StructuredDetail![1]).ContextSnippet, Is.EqualTo("public void Run()"));
    }

    [Test]
    public void ToResultError_AmbiguousWithoutCandidates_LeavesStructuredDetailNull()
    {
        ResultError noList = ToolErrorMapper.ToResultError(new ToolAmbiguousMatchException("no list"), null!, "Op");
        ResultError emptyList = ToolErrorMapper.ToResultError(new ToolAmbiguousMatchException("empty", Array.Empty<AmbiguousCandidate>()), null!, "Op");

        Assert.That(noList.ErrorCode, Is.EqualTo(ToolErrorCode.Ambiguous));
        Assert.That(noList.StructuredDetail, Is.Null);
        Assert.That(emptyList.ErrorCode, Is.EqualTo(ToolErrorCode.Ambiguous));
        Assert.That(emptyList.StructuredDetail, Is.Null);
    }

    [Test]
    public void FromFlag_NotError_IsSuccess_AndErrorWithoutOrNonErrorCode_IsFailed()
    {
        Assert.That(ResultStatusExtensions.FromFlag(false, ToolErrorCode.NotFound), Is.EqualTo(ResultStatus.Success));
        Assert.That(ResultStatusExtensions.FromFlag(true, null), Is.EqualTo(ResultStatus.Failed));
        Assert.That(ResultStatusExtensions.FromFlag(true, ToolErrorCode.NotFound), Is.EqualTo(ResultStatus.NotFound));
    }

    [Test]
    public void ApplyChangesResult_StatusAgreesWithIsError_AndRefusalCodeWins()
    {
        IOperationResult ok = new ApplyChangesResult(false, [], [], "wrote 1 file");
        IOperationResult failed = new ApplyChangesResult(true, [], [], "write failed");
        IOperationResult refused = new ApplyChangesResult(true, [], [], "eol refused", RefusalCode: ToolErrorCode.EolChangeRefused);

        Assert.That(ok.IsError, Is.False);
        Assert.That(ok.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(failed.Status, Is.EqualTo(ResultStatus.Failed));
        Assert.That(refused.IsError, Is.True);
        Assert.That(refused.Status.IsErrorStatus(), Is.True);

        string json = JsonSerializer.Serialize((ApplyChangesResult)failed);
        Assert.That(json, Does.Not.Contain("\"Status\"").And.Not.Contain("\"Code\"").And.Not.Contain("\"Message\"").And.Not.Contain("\"IsError\""));
    }

    [Test]
    public void ApplyChangesResult_ValidationRejected_CodeIsValidationFailed_AndStatusMatchesCodeMap()
    {
        var validation = new DiagnosticReport(true, [new DiagnosticInfo("CS0103", "Error", "m", "C.cs", 1, 1, 1, 2)]);
        var result = new ApplyChangesResult(true, [], [], "compile gate rejected", ValidationResult: validation);

        Assert.That(result.Code, Is.EqualTo(ToolErrorCode.ValidationFailed));
        Assert.That(result.Status, Is.EqualTo(ResultStatusExtensions.FromErrorCode(ToolErrorCode.ValidationFailed)));
        Assert.That(result.Status.IsErrorStatus(), Is.True);
    }

    [Test]
    public void ApplyChangesResult_ErrorWithoutRefusalOrValidation_CodeIsWriteFailed()
    {
        var result = new ApplyChangesResult(true, [], [], "write failed");

        Assert.That(result.Code, Is.EqualTo(ToolErrorCode.WriteFailed));
        Assert.That(result.Status.IsErrorStatus(), Is.True);
    }

    [Test]
    public void ApplyChangesResult_FailedWriteWithPassingReport_IsNotACompileRejection()
    {
        var passing = new DiagnosticReport(false, []);
        var result = new ApplyChangesResult(true, [], [], "write failed", ValidationResult: passing);

        Assert.That(result.IsCompileRejection, Is.False);
        Assert.That(result.Code, Is.EqualTo(ToolErrorCode.WriteFailed));
    }

    [Test]
    public void ApplyChangesResult_RefusedWorkspaceStale_CodeIsWorkspaceStale_AndStatusIsError()
    {
        var result = new ApplyChangesResult(true, [], [], "refused: workspace stale", RefusalCode: ToolErrorCode.WorkspaceStale);

        Assert.That(result.Code, Is.EqualTo(ToolErrorCode.WorkspaceStale));
        Assert.That(result.Status.IsErrorStatus(), Is.True);
    }

    [Test]
    public void ApplyChangesResult_NotError_CodeIsNull()
    {
        var result = new ApplyChangesResult(false, [], [], "wrote 1 file");

        Assert.That(result.Code, Is.Null);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.Success));
    }

    [Test]
    public void DiagnosticReport_StatusAgreesWithIsError_AndSerializationHasNoStatusFields()
    {
        IOperationResult ok = new DiagnosticReport(false, []);
        IOperationResult bad = new DiagnosticReport(true, [new DiagnosticInfo("CS0103", "Error", "m", "C.cs", 1, 1, 1, 2)]);

        Assert.That(ok.IsError, Is.False);
        Assert.That(ok.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(bad.IsError, Is.True);
        Assert.That(bad.Status.IsErrorStatus(), Is.True);

        using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize((DiagnosticReport)bad));
        string[] rootProperties = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.That(rootProperties, Is.EquivalentTo(new[] { "Diagnostics" }));
    }

    [Test]
    public void MsAugmentResult_StatusAgreesWithIsError_AndExplicitErrorCodeWins()
    {
        IOperationResult ok = MsAugmentResult.Ok("text");
        IOperationResult plain = MsAugmentResult.Fail("boom", ToolErrorCode.Exception);
        IOperationResult coded = MsAugmentResult.Fail("nope", ToolErrorCode.TargetIneligible);

        Assert.That(ok.IsError, Is.False);
        Assert.That(ok.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(plain.Status, Is.EqualTo(ResultStatus.Failed));
        Assert.That(((MsAugmentResult)plain).ErrorCode, Is.EqualTo(ToolErrorCode.Exception));
        Assert.That(coded.Status, Is.EqualTo(ResultStatus.NotApplicable));
    }

    [Test]
    public void MsAugmentResult_SerializationHasNoStatusFields_AndKeepsWireFields()
    {
        MsAugmentResult ok = MsAugmentResult.Ok("text");
        MsAugmentResult bad = MsAugmentResult.Fail("nope", ToolErrorCode.TargetIneligible);

        foreach (MsAugmentResult result in new[] { ok, bad })
        {
            using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize(result));
            JsonElement root = doc.RootElement;

            Assert.That(root.TryGetProperty("Status", out _), Is.False);
            Assert.That(root.TryGetProperty("Code", out _), Is.False);
            Assert.That(root.TryGetProperty("Message", out _), Is.False);
            Assert.That(root.TryGetProperty("IsError", out _), Is.True);
            Assert.That(root.TryGetProperty("Error", out _), Is.True);
            Assert.That(root.TryGetProperty("UpdatedContent", out _), Is.True);
            Assert.That(root.TryGetProperty("ErrorCode", out _), Is.True);
        }

        using JsonDocument badDoc = JsonDocument.Parse(JsonSerializer.Serialize(bad));
        Assert.That(badDoc.RootElement.GetProperty("ErrorCode").GetString(), Is.EqualTo(ToolErrorCode.TargetIneligible));
    }

    [Test]
    public void EngineError_ToToolResponse_EmitsIsErrorAndNoSuccessField()
    {
        using var doc = JsonDocument.Parse(new EngineError("boom").ToToolResponse());

        Assert.That(doc.RootElement.GetProperty("isError").GetBoolean(), Is.True);
        Assert.That(doc.RootElement.TryGetProperty("success", out _), Is.False);
    }

    [Test]
    public void ImpactReport_StatusAgreesWithIsError_AndSerializationHasNoStatusFields()
    {
        IOperationResult ok = new ImpactReport("s", "k", new List<ReferenceInfo>(), 0, 0, null);
        IOperationResult bad = new ImpactReport("", "", new List<ReferenceInfo>(), 0, 0, "boom");

        Assert.That(ok.IsError, Is.False);
        Assert.That(ok.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(bad.IsError, Is.True);
        Assert.That(bad.Status, Is.EqualTo(ResultStatus.Failed));

        using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize((ImpactReport)bad));
        string[] rootProperties = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.That(rootProperties, Does.Not.Contain("IsError"));
        Assert.That(rootProperties, Does.Not.Contain("Status"));
        Assert.That(rootProperties, Does.Not.Contain("Code"));
        Assert.That(rootProperties, Does.Not.Contain("Message"));
    }

    [Test]
    public void TypeHierarchyReport_StatusAgreesWithIsError_AndSerializationHasNoStatusFields()
    {
        IOperationResult ok = new TypeHierarchyReport { TypeName = "T" };
        IOperationResult bad = new TypeHierarchyReport { Error = "boom" };

        Assert.That(ok.IsError, Is.False);
        Assert.That(ok.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(bad.IsError, Is.True);
        Assert.That(bad.Status, Is.EqualTo(ResultStatus.Failed));

        using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize((TypeHierarchyReport)bad));
        string[] rootProperties = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.That(rootProperties, Does.Not.Contain("IsError"));
        Assert.That(rootProperties, Does.Not.Contain("Status"));
        Assert.That(rootProperties, Does.Not.Contain("Code"));
        Assert.That(rootProperties, Does.Not.Contain("Message"));
    }

    [Test]
    public void VariableLifetimeReport_StatusAgreesWithIsError_AndSerializationHasNoStatusFields()
    {
        IOperationResult ok = new VariableLifetimeReport { VariableName = "v" };
        IOperationResult bad = new VariableLifetimeReport { Error = "boom" };

        Assert.That(ok.IsError, Is.False);
        Assert.That(ok.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(bad.IsError, Is.True);
        Assert.That(bad.Status, Is.EqualTo(ResultStatus.Failed));

        using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize((VariableLifetimeReport)bad));
        string[] rootProperties = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.That(rootProperties, Does.Not.Contain("IsError"));
        Assert.That(rootProperties, Does.Not.Contain("Status"));
        Assert.That(rootProperties, Does.Not.Contain("Code"));
        Assert.That(rootProperties, Does.Not.Contain("Message"));

        Assert.That(((VariableLifetimeReport)bad).Code, Is.EqualTo(ToolErrorCode.Exception));

        var notFound = new VariableLifetimeReport { Error = "x", ErrorCode = ToolErrorCode.NotFound };
        var invalid = new VariableLifetimeReport { Error = "x", ErrorCode = ToolErrorCode.InvalidArgument };
        Assert.That(notFound.Code, Is.EqualTo(ToolErrorCode.NotFound));
        Assert.That(notFound.Status, Is.EqualTo(ResultStatusExtensions.FromErrorCode(ToolErrorCode.NotFound)));
        Assert.That(invalid.Code, Is.EqualTo(ToolErrorCode.InvalidArgument));
        Assert.That(invalid.Status, Is.EqualTo(ResultStatusExtensions.FromErrorCode(ToolErrorCode.InvalidArgument)));

        using JsonDocument codedDoc = JsonDocument.Parse(JsonSerializer.Serialize(notFound));
        string[] codedRootProperties = codedDoc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.That(codedRootProperties, Does.Not.Contain("ErrorCode"));
    }

    [Test]
    public void ToolsetChange_ChangedMapsToSuccessOrAlreadyInState_AndSerializationHasNoStatusFields()
    {
        IOperationResult changed = new ToolsetChange(default, true, true, [], [], [], [], []);
        IOperationResult noop = new ToolsetChange(default, false, false, [], [], [], [], []);

        Assert.That(changed.IsError, Is.False);
        Assert.That(changed.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(noop.IsError, Is.False);
        Assert.That(noop.Status, Is.EqualTo(ResultStatus.AlreadyInState));

        using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize((ToolsetChange)noop));
        string[] rootProperties = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.That(rootProperties, Does.Not.Contain("IsError"));
        Assert.That(rootProperties, Does.Not.Contain("Status"));
        Assert.That(rootProperties, Does.Not.Contain("Code"));
        Assert.That(rootProperties, Does.Not.Contain("Message"));

        IOperationResult surfaceChanged = new ToolSurfaceChange(["ReadFile"], true, true, [], [], [], []);
        IOperationResult surfaceNoop = new ToolSurfaceChange(["ReadFile"], true, false, [], [], [], []);

        Assert.That(surfaceChanged.IsError, Is.False);
        Assert.That(surfaceChanged.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(surfaceNoop.IsError, Is.False);
        Assert.That(surfaceNoop.Status, Is.EqualTo(ResultStatus.AlreadyInState));

        using JsonDocument surfaceDoc = JsonDocument.Parse(JsonSerializer.Serialize((ToolSurfaceChange)surfaceNoop));
        string[] surfaceProperties = surfaceDoc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.That(surfaceProperties, Does.Not.Contain("IsError"));
        Assert.That(surfaceProperties, Does.Not.Contain("Status"));
        Assert.That(surfaceProperties, Does.Not.Contain("Code"));
        Assert.That(surfaceProperties, Does.Not.Contain("Message"));
    }

    [Test]
    public void ChangeSignatureResult_StatusAgreesWithIsError_AndSerializationHasNoStatusFields()
    {
        IOperationResult ok = new ChangeSignatureResult(new DocumentChangeSet(), [], null);
        IOperationResult bad = new ChangeSignatureResult(new DocumentChangeSet(), [], "boom");

        Assert.That(ok.IsError, Is.False);
        Assert.That(ok.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(bad.IsError, Is.True);
        // Every ChangeSignatureResult error is a refusal, so the code is TargetIneligible and the status NotApplicable.
        Assert.That(bad.Status, Is.EqualTo(ResultStatus.NotApplicable));
        Assert.That(((ChangeSignatureResult)bad).Code, Is.EqualTo(ToolErrorCode.TargetIneligible));

        using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize((ChangeSignatureResult)bad));
        string[] rootProperties = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.That(rootProperties, Does.Not.Contain("IsError"));
        Assert.That(rootProperties, Does.Not.Contain("Status"));
        Assert.That(rootProperties, Does.Not.Contain("Code"));
        Assert.That(rootProperties, Does.Not.Contain("Message"));
    }

    [Test]
    public void RenameSymbolResult_StatusAgreesWithIsError_AndSerializationHasNoStatusFields()
    {
        IOperationResult ok = new RenameSymbolResult("a", "b", new DocumentChangeSet());
        IOperationResult bad = new RenameSymbolResult("a", "b", new DocumentChangeSet(), "boom");

        Assert.That(ok.IsError, Is.False);
        Assert.That(ok.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(bad.IsError, Is.True);
        Assert.That(bad.Status, Is.EqualTo(ResultStatus.Failed));

        using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize((RenameSymbolResult)bad));
        string[] rootProperties = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.That(rootProperties, Does.Not.Contain("IsError"));
        Assert.That(rootProperties, Does.Not.Contain("Status"));
        Assert.That(rootProperties, Does.Not.Contain("Code"));
        Assert.That(rootProperties, Does.Not.Contain("Message"));
    }

    [TestCase(true, ResultStatus.Success)]
    [TestCase(false, ResultStatus.AlreadyInState)]
    public void FormatPreviewResult_ChangedMapsToSuccessOrAlreadyInState_AndSerializationHasNoStatusFields(bool changed, ResultStatus expected)
    {
        IOperationResult result = new FormatPreviewResult(changed, 0, []);

        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(expected));

        using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize((FormatPreviewResult)result));
        string[] rootProperties = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.That(rootProperties, Does.Not.Contain("IsError"));
        Assert.That(rootProperties, Does.Not.Contain("Status"));
        Assert.That(rootProperties, Does.Not.Contain("Code"));
        Assert.That(rootProperties, Does.Not.Contain("Message"));
    }

    [Test]
    public void SymbolHoverInfo_StatusAgreesWithIsError_AndSerializationHasNoStatusFields()
    {
        IOperationResult ok = new SymbolHoverInfo("n", "k", "sig", null, null, null, "public", null, null, [], null);
        IOperationResult bad = new SymbolHoverInfo("n", "k", "sig", null, null, null, "public", null, null, [], "boom");

        Assert.That(ok.IsError, Is.False);
        Assert.That(ok.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(bad.IsError, Is.True);
        Assert.That(bad.Status, Is.EqualTo(ResultStatus.Failed));

        using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize((SymbolHoverInfo)bad));
        string[] rootProperties = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.That(rootProperties, Does.Not.Contain("IsError"));
        Assert.That(rootProperties, Does.Not.Contain("Status"));
        Assert.That(rootProperties, Does.Not.Contain("Code"));
        Assert.That(rootProperties, Does.Not.Contain("Message"));
    }

    [Test]
    public void NamedArgumentsOutcome_StatusAgreesWithIsError_AndSerializationHasNoStatusFields()
    {
        IOperationResult ok = new NamedArgumentsOutcome(new DocumentChangeSet(), [], null);
        IOperationResult bad = new NamedArgumentsOutcome(new DocumentChangeSet(), [], new ResultError(ToolErrorCode.NotFound, "gone"));

        Assert.That(ok.IsError, Is.False);
        Assert.That(ok.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(bad.IsError, Is.True);
        Assert.That(bad.Status, Is.EqualTo(ResultStatus.NotFound));

        using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize((NamedArgumentsOutcome)bad));
        string[] rootProperties = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.That(rootProperties, Does.Not.Contain("IsError"));
        Assert.That(rootProperties, Does.Not.Contain("Status"));
        Assert.That(rootProperties, Does.Not.Contain("Code"));
        Assert.That(rootProperties, Does.Not.Contain("Message"));
    }

    [Test]
    public void SemanticReplaceOutcome_StatusAgreesWithIsError_AndSerializationHasNoStatusFields()
    {
        IOperationResult ok = new SemanticReplaceOutcome([], new DocumentChangeSet(), null);
        IOperationResult bad = new SemanticReplaceOutcome([], new DocumentChangeSet(), new ResultError(ToolErrorCode.NotFound, "gone"));

        Assert.That(ok.IsError, Is.False);
        Assert.That(ok.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(bad.IsError, Is.True);
        Assert.That(bad.Status, Is.EqualTo(ResultStatus.NotFound));

        using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize((SemanticReplaceOutcome)bad));
        string[] rootProperties = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.That(rootProperties, Does.Not.Contain("IsError"));
        Assert.That(rootProperties, Does.Not.Contain("Status"));
        Assert.That(rootProperties, Does.Not.Contain("Code"));
        Assert.That(rootProperties, Does.Not.Contain("Message"));
    }

    [Test]
    public void DocumentLookupResult_StatusAgreesWithIsError_AndSerializationHasNoStatusFields()
    {
        var notFound = new DocumentLookupResult(DocumentLookupStatus.NotFound, "a.cs", null, Array.Empty<string>(), 2);
        var ambiguous = new DocumentLookupResult(DocumentLookupStatus.Ambiguous, "a.cs", null, new[] { "x/a.cs", "y/a.cs" }, 2);
        var foundWithoutDocument = new DocumentLookupResult(DocumentLookupStatus.Found, "a.cs", null, Array.Empty<string>(), 2);

        IOperationResult nf = notFound;
        Assert.That(nf.IsError, Is.True);
        Assert.That(nf.Status, Is.EqualTo(ResultStatus.NotFound));

        IOperationResult amb = ambiguous;
        Assert.That(amb.IsError, Is.True);
        Assert.That(amb.Status, Is.EqualTo(ResultStatusExtensions.FromFlag(true, ToolErrorCode.Ambiguous)));

        // Found with no Document is not a usable result, so it reads as an error (IsFound is false).
        IOperationResult found = foundWithoutDocument;
        Assert.That(found.IsError, Is.True);

        // Status is explicit (the positional Status is DocumentLookupStatus), so check the declared type.
        Assert.That(typeof(DocumentLookupResult).GetProperty("Status")!.PropertyType, Is.EqualTo(typeof(DocumentLookupStatus)));
        foreach (string name in new[] { "IsError", "Code", "Message" })
        {
            Assert.That(typeof(DocumentLookupResult).GetProperty(name)!.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), false), Is.Not.Empty);
        }
    }

    private static BuildResult MakeBuildResult(BuildOutcome outcome, string? detail = null) => new(
        outcome, default(BuildVerifyLevel), new List<string>(), true, 0, 0,
        new List<DiagnosticInfo>(), new List<DiagnosticInfo>(),
        new List<DiagnosticGroupSummary>(), new List<DiagnosticGroupSummary>(),
        null, null, TimeSpan.Zero, Detail: detail);

    [Test]
    public void BuildResult_OutcomeDrivesStatus_AndSerializationHasNoStatusFields()
    {
        BuildResult ok = MakeBuildResult(BuildOutcome.Succeeded);
        BuildResult failed = MakeBuildResult(BuildOutcome.Failed, "compile broke");

        Assert.That(ok.IsError, Is.False);
        Assert.That(ok.Status, Is.EqualTo(ResultStatusExtensions.FromFlag(false, null)));
        Assert.That(ok.Code, Is.Null);
        Assert.That(ok.Message, Is.Null);

        Assert.That(failed.IsError, Is.True);
        Assert.That(failed.Status, Is.EqualTo(ResultStatusExtensions.FromFlag(true, ToolErrorCode.BuildFailed)));
        Assert.That(failed.Code, Is.EqualTo(ToolErrorCode.BuildFailed));
        Assert.That(failed.Message, Is.EqualTo("compile broke"));

        using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize(failed));
        string[] rootProperties = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.That(rootProperties, Does.Contain("Outcome"));
        Assert.That(rootProperties, Does.Not.Contain("IsError"));
        Assert.That(rootProperties, Does.Not.Contain("Status"));
        Assert.That(rootProperties, Does.Not.Contain("Code"));
        Assert.That(rootProperties, Does.Not.Contain("Message"));
    }

    [Test]
    public void FailureCountHelpers_ZeroFailed_IsSuccessWithNoMessage()
    {
        Assert.That(ResultStatusExtensions.FromFailureCount(0, 3), Is.EqualTo(ResultStatus.Success));
        Assert.That(ResultStatusExtensions.FailureCountMessage(3, 0), Is.Null);
    }

    [Test]
    public void FailureCountHelpers_SomeFailedSomeSucceeded_IsPartialFailureWithCountMessage()
    {
        Assert.That(ResultStatusExtensions.FromFailureCount(2, 3), Is.EqualTo(ResultStatus.PartialSuccess));
        Assert.That(ResultStatusExtensions.FailureCountMessage(3, 2), Is.EqualTo("2 of 5 failed"));
    }

    [Test]
    public void FailureCountHelpers_AllFailed_IsFailed()
    {
        Assert.That(ResultStatusExtensions.FromFailureCount(2, 0), Is.EqualTo(ResultStatus.Failed));
    }

    [Test]
    public void PartialSuccess_IsNotAnErrorStatus()
    {
        Assert.That(ResultStatus.PartialSuccess.IsErrorStatus(), Is.False);
    }

    private static OperationSummary SummarizeCounts(int succeeded, int alreadySatisfied, int failed, int blocked) =>
        OperationSummary.FromCounts("blob", "change", succeeded, alreadySatisfied, 0, failed, blocked,
            succeeded + alreadySatisfied + failed + blocked, Array.Empty<ItemFailure>(), false, "directive", false);

    [Test]
    public void OperationSummary_CompletedFully_IsSuccess()
    {
        OperationSummary summary = SummarizeCounts(3, 0, 0, 0);

        Assert.That(summary, Is.InstanceOf<IOperationResult>());
        Assert.That(summary.Outcome, Is.EqualTo(OperationOutcome.CompletedFully));
        Assert.That(summary.IsError, Is.False);
        Assert.That(summary.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(summary.Code, Is.Null);
        Assert.That(summary.Message, Is.Null);
    }

    [Test]
    public void OperationSummary_PartialFailure_IsPartialSuccessAndNotAnError()
    {
        OperationSummary summary = SummarizeCounts(3, 0, 2, 0);

        Assert.That(summary.Outcome, Is.EqualTo(OperationOutcome.PartialProgress));
        Assert.That(summary.IsError, Is.False);
        Assert.That(summary.Status, Is.EqualTo(ResultStatus.PartialSuccess));
        Assert.That(summary.Code, Is.Null);
        Assert.That(summary.Message, Is.EqualTo("2 of 5 failed"));
    }

    [Test]
    public void OperationSummary_BlockedOnly_IsNoProgressFailed()
    {
        OperationSummary summary = SummarizeCounts(0, 0, 0, 2);

        Assert.That(summary.Outcome, Is.EqualTo(OperationOutcome.NoProgress));
        Assert.That(summary.IsError, Is.True);
        Assert.That(summary.Status, Is.EqualTo(ResultStatus.Failed));
        Assert.That(summary.Code, Is.EqualTo(ToolErrorCode.AllItemsFailed));
        Assert.That(summary.Message, Is.EqualTo("2 of 2 failed"));
    }

    [Test]
    public void OperationSummary_NoProgressWithoutFailureCount_UsesFallbackMessage()
    {
        var summary = new OperationSummary { Outcome = OperationOutcome.NoProgress };

        Assert.That(summary.IsError, Is.True);
        Assert.That(summary.Status, Is.EqualTo(ResultStatus.Failed));
        Assert.That(summary.Message, Is.EqualTo("No progress was made"));
    }

    [Test]
    public void OperationSummary_NothingAttempted_IsSuccessNotError()
    {
        OperationSummary summary = SummarizeCounts(0, 0, 0, 0);

        Assert.That(summary.Outcome, Is.EqualTo(OperationOutcome.NothingToDo));
        Assert.That(summary.IsError, Is.False);
        Assert.That(summary.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(summary.Code, Is.Null);
        Assert.That(summary.Message, Is.Null);
    }

    [Test]
    public void OperationSummary_ComputedStatusMembers_AreJsonIgnored()
    {
        foreach (string name in new[] { "IsError", "Status", "Code", "Message" })
        {
            Assert.That(typeof(OperationSummary).GetProperty(name)!.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), false), Is.Not.Empty);
        }
    }

    [Test]
    public void AsyncifyLoopResult_Success_IsSuccessWithNoMessage()
    {
        var result = new AsyncifyLoopResult { TotalSucceeded = 4, TotalFailed = 0 };

        Assert.That(result, Is.InstanceOf<IOperationResult>());
        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(result.Code, Is.Null);
        Assert.That(result.Message, Is.Null);
    }

    [Test]
    public void AsyncifyLoopResult_PartialFailure_IsPartialSuccessAndNotAnError()
    {
        var result = new AsyncifyLoopResult { TotalSucceeded = 3, TotalFailed = 2 };

        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.PartialSuccess));
        Assert.That(result.Code, Is.Null);
        Assert.That(result.Message, Is.EqualTo("2 of 5 failed"));
    }

    [Test]
    public void AsyncifyLoopResult_AllFailed_IsAllItemsFailed()
    {
        var result = new AsyncifyLoopResult { TotalSucceeded = 0, TotalFailed = 2 };

        Assert.That(result.IsError, Is.True);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.Failed));
        Assert.That(result.Code, Is.EqualTo(ToolErrorCode.AllItemsFailed));
    }

    [TestCase(0, 0, ResultStatus.Success, false, null)]
    [TestCase(4, 0, ResultStatus.Success, false, null)]
    [TestCase(3, 2, ResultStatus.PartialSuccess, false, null)]
    [TestCase(0, 2, ResultStatus.Failed, true, ToolErrorCode.AllItemsFailed)]
    public void BatchResultSummary_Counts_MapToStatusAndCode(int succeeded, int failed, ResultStatus status, bool isError, string? code)
    {
        var summary = new BatchResultSummary { Succeeded = succeeded, Failed = failed };

        Assert.That(summary, Is.InstanceOf<IOperationResult>());
        Assert.That(summary.Status, Is.EqualTo(status));
        Assert.That(summary.IsError, Is.EqualTo(isError));
        Assert.That(summary.Code, Is.EqualTo(code));
    }

    [TestCase(null, ResultStatus.Success, false)]
    [TestCase(ToolErrorCode.AllItemsFailed, ResultStatus.Failed, true)]
    [TestCase(ToolErrorCode.ValidationFailed, ResultStatus.Failed, true)]
    public void CommentingResult_FailureCode_DrivesStatusAndCode(string? failureCode, ResultStatus status, bool isError)
    {
        var result = new CommentingResult { FailureCode = failureCode };

        Assert.That(result, Is.InstanceOf<IOperationResult>());
        Assert.That(result.Status, Is.EqualTo(status));
        Assert.That(result.IsError, Is.EqualTo(isError));
        Assert.That(result.Code, Is.EqualTo(failureCode));
    }

    [Test]
    public void BatchSummaryAndCommentingResult_ComputedStatusMembers_AreJsonIgnored()
    {
        foreach (var (type, names) in new[]
        {
            (typeof(BatchResultSummary), new[] { "IsError", "Status", "Code", "Message" }),
            (typeof(CommentingResult), new[] { "IsError", "Status", "Code", "FailureCode" }),
        })
        {
            foreach (string name in names)
            {
                Assert.That(type.GetProperty(name)!.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), false), Is.Not.Empty, $"{type.Name}.{name}");
            }
        }
    }

    [Test]
    public void BridgeAsyncMethodsResult_Success_IsSuccessWithNoMessage()
    {
        var result = new BridgeAsyncMethodsResult { Summary = new BatchResultSummary { Succeeded = 4, Failed = 0 } };

        Assert.That(result, Is.InstanceOf<IOperationResult>());
        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(result.Code, Is.Null);
        Assert.That(result.Message, Is.Null);
    }

    [Test]
    public void BridgeAsyncMethodsResult_PartialFailure_IsPartialSuccessAndNotAnError()
    {
        var result = new BridgeAsyncMethodsResult { Summary = new BatchResultSummary { Succeeded = 3, Failed = 2 } };

        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.PartialSuccess));
        Assert.That(result.Code, Is.Null);
        Assert.That(result.Message, Is.EqualTo("2 of 5 failed"));
    }

    [Test]
    public void BridgeAsyncMethodsResult_AllFailed_IsAllItemsFailed()
    {
        var result = new BridgeAsyncMethodsResult { Summary = new BatchResultSummary { Succeeded = 0, Failed = 2 } };

        Assert.That(result.IsError, Is.True);
        Assert.That(result.Code, Is.EqualTo(ToolErrorCode.AllItemsFailed));
    }

    [Test]
    public void UpliftCallersResult_Success_IsSuccessWithNoMessage()
    {
        var result = new UpliftCallersResult { Summary = new BatchResultSummary { Succeeded = 4, Failed = 0 } };

        Assert.That(result, Is.InstanceOf<IOperationResult>());
        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(result.Code, Is.Null);
        Assert.That(result.Message, Is.Null);
    }

    [Test]
    public void UpliftCallersResult_PartialFailure_IsPartialSuccessAndNotAnError()
    {
        var result = new UpliftCallersResult { Summary = new BatchResultSummary { Succeeded = 3, Failed = 2 } };

        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.PartialSuccess));
        Assert.That(result.Code, Is.Null);
        Assert.That(result.Message, Is.EqualTo("2 of 5 failed"));
    }

    [Test]
    public void UpliftCallersResult_AllFailed_IsAllItemsFailed()
    {
        var result = new UpliftCallersResult { Summary = new BatchResultSummary { Succeeded = 0, Failed = 2 } };

        Assert.That(result.IsError, Is.True);
        Assert.That(result.Code, Is.EqualTo(ToolErrorCode.AllItemsFailed));
    }

    [Test]
    public void BatchAggregates_ComputedStatusMembers_AreJsonIgnored()
    {
        foreach (Type type in new[] { typeof(AsyncifyLoopResult), typeof(BridgeAsyncMethodsResult), typeof(UpliftCallersResult) })
        {
            foreach (string name in new[] { "IsError", "Status", "Code", "Message" })
            {
                Assert.That(type.GetProperty(name)!.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), false), Is.Not.Empty, $"{type.Name}.{name}");
            }
        }
    }

    [Test]
    public void ProjectTestSummary_Passed_IsSuccess()
    {
        var summary = new ProjectTestSummary("P", TestRunOutcome.Passed, 3, 3, 0, 0, null);

        Assert.That(summary.IsError, Is.False);
        Assert.That(summary.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(summary.Code, Is.Null);
        Assert.That(summary.Message, Is.Null);
    }

    [Test]
    public void ProjectTestSummary_RunFailed_IsFailedWithDetail()
    {
        var summary = new ProjectTestSummary("P", TestRunOutcome.TestsFailed, 3, 2, 1, 0, "boom");

        Assert.That(summary.IsError, Is.True);
        Assert.That(summary.Status, Is.EqualTo(ResultStatus.Failed));
        Assert.That(summary.Code, Is.EqualTo(ToolErrorCode.TestRunFailed));
        Assert.That(summary.Message, Is.EqualTo("boom"));
    }

    // One row per TestRunOutcome value (Passed, TestsFailed, NoTestsMatched, TimedOut, RunError).
    [TestCase(TestRunOutcome.Passed, false, null, ResultStatus.Success)]
    [TestCase(TestRunOutcome.TestsFailed, true, ToolErrorCode.TestRunFailed, ResultStatus.Failed)]
    [TestCase(TestRunOutcome.NoTestsMatched, false, null, ResultStatus.Success)]
    [TestCase(TestRunOutcome.TimedOut, true, ToolErrorCode.TestRunIncomplete, ResultStatus.Failed)]
    [TestCase(TestRunOutcome.RunError, true, ToolErrorCode.TestRunIncomplete, ResultStatus.Failed)]
    public void ProjectTestSummary_EveryOutcome_MapsToIsErrorCodeAndStatus(TestRunOutcome outcome, bool isError, string? code, ResultStatus status)
    {
        var summary = new ProjectTestSummary("P", outcome, 3, 3, 0, 0, null);

        Assert.That(summary.IsError, Is.EqualTo(isError));
        Assert.That(summary.Code, Is.EqualTo(code));
        Assert.That(summary.Status, Is.EqualTo(status));
    }

    [Test]
    public void TestRunOutcome_AllValues_AreCoveredByTheStatusRows()
    {
        Assert.That(Enum.GetValues<TestRunOutcome>(), Is.EquivalentTo(new[]
        {
            TestRunOutcome.Passed, TestRunOutcome.TestsFailed, TestRunOutcome.NoTestsMatched, TestRunOutcome.TimedOut, TestRunOutcome.RunError,
        }), "a new TestRunOutcome value needs a row in the TestRunResult/ProjectTestSummary status tests");
    }

    private static TestRunResult MakeRun(TestRunOutcome outcome, int failed) => new(
        outcome, 0, 5, 5 - failed, failed, 0,
        new List<GroupedCountSummary>(), new List<TestCaseResult>(), null, null, TimeSpan.Zero);

    // One row per TestRunOutcome value; RanToCompletion is false only for TimedOut and RunError.
    [TestCase(TestRunOutcome.Passed, false, null, ResultStatus.Success, true)]
    [TestCase(TestRunOutcome.TestsFailed, true, ToolErrorCode.TestRunFailed, ResultStatus.Failed, true)]
    [TestCase(TestRunOutcome.NoTestsMatched, false, null, ResultStatus.Success, true)]
    [TestCase(TestRunOutcome.TimedOut, true, ToolErrorCode.TestRunIncomplete, ResultStatus.Failed, false)]
    [TestCase(TestRunOutcome.RunError, true, ToolErrorCode.TestRunIncomplete, ResultStatus.Failed, false)]
    public void TestRunResult_EveryOutcome_MapsToIsErrorCodeStatusAndCompletion(TestRunOutcome outcome, bool isError, string? code, ResultStatus status, bool ranToCompletion)
    {
        TestRunResult run = MakeRun(outcome, 0);

        Assert.That(run.IsError, Is.EqualTo(isError));
        Assert.That(run.Code, Is.EqualTo(code));
        Assert.That(run.Status, Is.EqualTo(status));
        Assert.That(run.RanToCompletion, Is.EqualTo(ranToCompletion));
    }

    [Test]
    public void TestRunResult_Success_IsSuccess()
    {
        TestRunResult run = MakeRun(TestRunOutcome.Passed, 0);

        Assert.That(run.IsError, Is.False);
        Assert.That(run.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(run.Code, Is.Null);
        Assert.That(run.Message, Is.Null);
    }

    [Test]
    public void TestRunResult_TestFailures_IsFailedWithCountMessage()
    {
        TestRunResult run = MakeRun(TestRunOutcome.TestsFailed, 2);

        Assert.That(run.IsError, Is.True);
        Assert.That(run.Status, Is.EqualTo(ResultStatus.Failed));
        Assert.That(run.Code, Is.EqualTo(ToolErrorCode.TestRunFailed));
        Assert.That(run.Message, Is.EqualTo("2 of 5 tests failed"));
    }

    [Test]
    public void TestRunResult_IncompleteRun_IsFailedWithIncompleteMessage()
    {
        TestRunResult run = MakeRun(TestRunOutcome.RunError, 0);

        Assert.That(run.IsError, Is.True);
        Assert.That(run.Status, Is.EqualTo(ResultStatus.Failed));
        Assert.That(run.Code, Is.EqualTo(ToolErrorCode.TestRunIncomplete));
        Assert.That(run.Message, Is.EqualTo("Test run did not complete"));
    }

    [Test]
    public void TestRunResult_IncompleteRunWithFailedTests_IsStillIncomplete()
    {
        TestRunResult run = MakeRun(TestRunOutcome.TimedOut, 2);

        Assert.That(run.Code, Is.EqualTo(ToolErrorCode.TestRunIncomplete));
        Assert.That(run.Status, Is.EqualTo(ResultStatus.Failed));
    }

    [Test]
    public void TestRunTypes_ComputedStatusMembers_AreJsonIgnored()
    {
        foreach (Type type in new[] { typeof(ProjectTestSummary), typeof(TestRunResult) })
        {
            foreach (string name in new[] { "IsError", "Status", "Code", "Message" })
            {
                Assert.That(type.GetProperty(name)!.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), false), Is.Not.Empty, $"{type.Name}.{name}");
            }
        }
    }

    private static TestCategoryProjectApplyResult MakeProjectApply(ResultError? error) => new(
        "P", 0, 0, 0, 0, 0, Array.Empty<string>(), null, error, Array.Empty<TestCategoryEditSkip>());

    [Test]
    public void TestCategoryProjectApplyResult_Success_IsSuccess()
    {
        TestCategoryProjectApplyResult result = MakeProjectApply(null);

        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(result.Code, Is.Null);
        Assert.That(result.Message, Is.Null);
    }

    [Test]
    public void TestCategoryProjectApplyResult_Rejected_CarriesErrorCodeAndMessage()
    {
        TestCategoryProjectApplyResult result = MakeProjectApply(new ResultError(ToolErrorCode.Exception, "compile errors"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.Failed));
        Assert.That(result.Code, Is.EqualTo(ToolErrorCode.Exception));
        Assert.That(result.Message, Is.EqualTo("compile errors"));
    }

    [Test]
    public void TestCategoryApplyResult_AllProjectsApplied_IsSuccess()
    {
        var result = new TestCategoryApplyResult(new[] { MakeProjectApply(null), MakeProjectApply(null) });

        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(result.Code, Is.Null);
        Assert.That(result.Message, Is.Null);
    }

    [Test]
    public void TestCategoryApplyResult_OneProjectRejected_IsPartialSuccessAndNotAnError()
    {
        var result = new TestCategoryApplyResult(new[]
        {
            MakeProjectApply(null),
            MakeProjectApply(new ResultError(ToolErrorCode.Exception, "boom")),
        });

        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.PartialSuccess));
        Assert.That(result.Code, Is.Null);
        Assert.That(result.Message, Is.EqualTo("1 of 2 failed"));
    }

    [Test]
    public void TestCategoryApplyResult_AllProjectsRejected_IsAllItemsFailed()
    {
        var result = new TestCategoryApplyResult(new[] { MakeProjectApply(new ResultError(ToolErrorCode.Exception, "boom")) });

        Assert.That(result.IsError, Is.True);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.Failed));
        Assert.That(result.Code, Is.EqualTo(ToolErrorCode.AllItemsFailed));
    }

    [Test]
    public void TestCategoryApplyResult_NoProjects_IsSuccess()
    {
        var result = new TestCategoryApplyResult(Array.Empty<TestCategoryProjectApplyResult>());

        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.Success));
    }

    [Test]
    public void TestCategoryTypes_ComputedStatusMembers_AreJsonIgnored()
    {
        foreach (Type type in new[] { typeof(TestCategoryProjectApplyResult), typeof(TestCategoryApplyResult) })
        {
            foreach (string name in new[] { "IsError", "Status", "Code", "Message" })
            {
                Assert.That(type.GetProperty(name)!.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), false), Is.Not.Empty, $"{type.Name}.{name}");
            }
        }
    }

    [Test]
    public void AddConstructorParameterCascadeResult_FullChangeSet_IsSuccess()
    {
        var classEdit = new DocumentEditResult { Outcome = EditOutcome.Modified, UpdatedText = string.Empty };
        var result = new AddConstructorParameterCascadeResult(classEdit, new DocumentChangeSet(), 2, 0);

        Assert.That(result.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(((IOperationResult)result).IsError, Is.False);
    }

    [Test]
    public void AddConstructorParameterCascadeResult_ComputedStatusMembers_AreJsonIgnored()
    {
        Assert.That(typeof(AddConstructorParameterCascadeResult).GetProperty("Status")!.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), false), Is.Not.Empty, "Status");
    }

    [Test]
    public void SubAgentResult_Converged_IsSuccess()
    {
        var result = new SubAgentResult { Output = "done", Converged = true, StopReason = "end_turn", TurnCount = 2, TranscriptPath = "t.json" };

        Assert.That(result.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(result.IsError, Is.False);
        Assert.That(result.Code, Is.Null);
        Assert.That(result.Message, Is.Null);
    }

    [Test]
    public void SubAgentResult_NotConverged_IsFailedWithNotConvergedCode()
    {
        var result = new SubAgentResult { Output = "partial", Converged = false, StopReason = "max_turns", TurnCount = 9, TranscriptPath = "t.json" };

        Assert.That(result.Status, Is.EqualTo(ResultStatus.Failed));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.Code, Is.EqualTo(ToolErrorCode.NotConverged));
        Assert.That(result.Message, Is.EqualTo("Sub-agent stopped without converging: max_turns"));
    }

    private static AppliedChangeSummary AppliedSummary(string? changeId, bool hasFile, bool dryRun = false, bool proposeOnly = false) =>
        new(
            changeId,
            hasFile ? new List<FilePathWrapper> { new FilePathWrapper("C:/x/f0.cs") } : new List<FilePathWrapper>(),
            "desc",
            dryRun,
            ChangedContent: proposeOnly ? new DocumentChangeSet() : null);

    private static void AssertAppliedSummaryNotError(AppliedChangeSummary summary, ResultStatus expected)
    {
        var result = (IOperationResult)summary;
        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(expected));
    }

    [Test]
    public void AppliedChangeSummary_DryRunOk_IsSuccess()
    {
        var summary = AppliedSummary(null, hasFile: true, dryRun: true);

        Assert.That(summary.Status, Is.EqualTo("dry_run_ok"));
        AssertAppliedSummaryNotError(summary, ResultStatus.Success);
    }

    [Test]
    public void AppliedChangeSummary_NotWritten_IsSuccess()
    {
        var summary = AppliedSummary(null, hasFile: true, proposeOnly: true);

        Assert.That(summary.Status, Is.EqualTo("not_written"));
        AssertAppliedSummaryNotError(summary, ResultStatus.Success);
    }

    [Test]
    public void AppliedChangeSummary_NoChanges_IsAlreadyInState()
    {
        var summary = AppliedSummary(null, hasFile: false);

        Assert.That(summary.Status, Is.EqualTo("no_changes"));
        AssertAppliedSummaryNotError(summary, ResultStatus.AlreadyInState);
    }

    [Test]
    public void AppliedChangeSummary_Applied_IsSuccess()
    {
        var summary = AppliedSummary("c1", hasFile: true);

        Assert.That(summary.Status, Is.EqualTo("applied"));
        AssertAppliedSummaryNotError(summary, ResultStatus.Success);
    }

    [Test]
    public void AppliedChangeSummary_ComputedStatusMembers_AreJsonIgnored()
    {
        foreach (string name in new[] { "IsError", "Code", "Message" })
        {
            Assert.That(typeof(AppliedChangeSummary).GetProperty(name)!.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), false), Is.Not.Empty, name);
        }

        var explicitStatus = typeof(AppliedChangeSummary).GetProperty("RoslynSentinel.Common.IOperationResult.Status", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.That(explicitStatus, Is.Not.Null);
        Assert.That(explicitStatus!.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), false), Is.Not.Empty, "IOperationResult.Status");
    }

    [Test]
    public void BuildNotRunException_MapsToBuildNotRunCode_AndFailedCategory()
    {
        const string message = "no projects to build";
        var ex = new BuildNotRunException(message);

        Assert.That(ex.ErrorCode, Is.EqualTo(ToolErrorCode.BuildNotRun));
        Assert.That(ex.Category, Is.EqualTo(ResultStatus.Failed));
        Assert.That(ex.Message, Is.EqualTo(message));
    }

    [Test]
    public void TestRunNotRunException_MapsToTestRunNotRunCode_AndFailedCategory()
    {
        const string message = "test gate busy";
        var ex = new TestRunNotRunException(message);

        Assert.That(ex.ErrorCode, Is.EqualTo(ToolErrorCode.TestRunNotRun));
        Assert.That(ex.Category, Is.EqualTo(ResultStatus.Failed));
        Assert.That(ex.Message, Is.EqualTo(message));
    }

    [Test]
    public void ToolTimedOutException_MapsToTimedOutCode_AndTimedOutCategory()
    {
        const string message = "operation exceeded its time limit";
        var ex = new ToolTimedOutException(message);

        Assert.That(ex.ErrorCode, Is.EqualTo(ToolErrorCode.TimedOut));
        Assert.That(ex.Category, Is.EqualTo(ResultStatus.TimedOut));
        Assert.That(ex.Message, Is.EqualTo(message));
    }

    [Test]
    public void NoProjectsException_MapsToNoProjectsCode_AndFailedCategory()
    {
        const string message = "scope holds no project";
        var ex = new NoProjectsException(message);

        Assert.That(ex.ErrorCode, Is.EqualTo(ToolErrorCode.NoProjects));
        Assert.That(ex.Category, Is.EqualTo(ResultStatus.Failed));
        Assert.That(ex.Message, Is.EqualTo(message));
    }

    [Test]
    public void DiagnosticSummary_StatusIsSuccess_AndSerializationHasNoStatusOrIsErrorFields()
    {
        var summary = new DiagnosticSummary(0, 0, []);
        IOperationResult result = summary;

        Assert.That(result.Status, Is.EqualTo(ResultStatus.Success));

        using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize(summary));
        Assert.That(doc.RootElement.TryGetProperty("Status", out _), Is.False);
        Assert.That(doc.RootElement.TryGetProperty("IsError", out _), Is.False);
    }

    [Test]
    public void MultiDocumentEditResult_SerializesAsBareArray_IdenticalToPlainList()
    {
        var items = new List<DocumentEditResult>
        {
            new DocumentEditResult(EditOutcome.Modified, default(FilePathWrapper), "change-1", true),
            new DocumentEditResult(EditOutcome.AlreadyInTargetState, default(FilePathWrapper), "change-2"),
        };
        var multi = new MultiDocumentEditResult(items);

        string multiJson = JsonSerializer.Serialize(multi);
        string listJson = JsonSerializer.Serialize(items);

        using JsonDocument doc = JsonDocument.Parse(multiJson);
        Assert.That(doc.RootElement.ValueKind, Is.EqualTo(JsonValueKind.Array));
        Assert.That(doc.RootElement.GetArrayLength(), Is.EqualTo(2));
        foreach (JsonElement element in doc.RootElement.EnumerateArray())
        {
            Assert.That(element.ValueKind, Is.EqualTo(JsonValueKind.Object));
        }
        Assert.That(multiJson, Is.EqualTo(listJson));
    }
}
