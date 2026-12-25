using System.Text.Json;

using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Git;
using RoslynSentinel.Services.Basic.Docs;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Category("ResultStatus")]
public class ToolsBasicResultStatusTests
{
    [Test]
    public void GitResult_Success_IsSuccessWithNoCode()
    {
        IOperationResult ok = new GitResult { IsError = false };

        Assert.That(ok.IsError, Is.False);
        Assert.That(ok.Status, Is.EqualTo(ResultStatus.Success));
    }

    [TestCase(GitErrorCodes.PathNotFound, ResultStatus.NotFound)]
    [TestCase(GitErrorCodes.TargetNotFound, ResultStatus.NotFound)]
    [TestCase(GitErrorCodes.RefRequired, ResultStatus.InvalidInput)]
    [TestCase(GitErrorCodes.ActionRequired, ResultStatus.InvalidInput)]
    [TestCase(GitErrorCodes.InvalidName, ResultStatus.InvalidInput)]
    [TestCase(GitErrorCodes.HunkSelection, ResultStatus.InvalidInput)]
    [TestCase(GitErrorCodes.HunkStale, ResultStatus.InvalidInput)]
    [TestCase(GitErrorCodes.IgnoredPath, ResultStatus.NotApplicable)]
    [TestCase(GitErrorCodes.NothingToCommit, ResultStatus.NotApplicable)]
    [TestCase(GitErrorCodes.NoChanges, ResultStatus.NotApplicable)]
    [TestCase(GitErrorCodes.OperationInProgress, ResultStatus.NotApplicable)]
    [TestCase(GitErrorCodes.AlreadyExists, ResultStatus.NotApplicable)]
    [TestCase(GitErrorCodes.WorkingTreeDirty, ResultStatus.NotApplicable)]
    [TestCase(GitErrorCodes.StashConflict, ResultStatus.NotApplicable)]
    [TestCase(GitErrorCodes.Refused, ResultStatus.NotApplicable)]
    [TestCase(GitErrorCodes.HunkUnsupported, ResultStatus.NotApplicable)]
    [TestCase(GitErrorCodes.HookRejected, ResultStatus.NotApplicable)]
    [TestCase(GitErrorCodes.Fallback, ResultStatus.Failed)]
    public void GitResult_ClassifiedFailure_MapsCodeToStatus_AndStaysAnError(string kind, ResultStatus expected)
    {
        IOperationResult bad = new GitResult { IsError = true, Error = "refused", ErrorKind = kind };

        Assert.That(bad.IsError, Is.True);
        Assert.That(bad.Status, Is.EqualTo(expected));
        Assert.That(bad.Status.IsErrorStatus(), Is.True);
    }

    [Test]
    public void GitResult_UnclassifiedFailure_UsesFallbackCode_AndFailed()
    {
        IOperationResult bad = new GitResult { IsError = true, Error = "boom" };

        Assert.That(bad.Status, Is.EqualTo(ResultStatus.Failed));
    }

    [Test]
    public void GitResult_Serialization_DoesNotGainStatusFields()
    {
        string json = JsonSerializer.Serialize(new GitResult { IsError = true, Error = "x", ErrorKind = GitErrorCodes.Refused });

        Assert.That(json, Does.Not.Contain("\"Status\"").And.Not.Contain("\"Code\"").And.Not.Contain("\"Message\""));
    }

    [Test]
    public void GitCommitResult_Serialization_MessagePayloadIsKept()
    {
        string json = JsonSerializer.Serialize(new GitCommitResult { Message = "hello" });

        using JsonDocument doc = JsonDocument.Parse(json);
        Assert.That(doc.RootElement.GetProperty("Message").GetString(), Is.EqualTo("hello"));
    }

    [Test]
    public void GitStashResult_Status_PayloadIsObjectAndCanonicalStatusIsSuccess()
    {
        var stash = new GitStashResult { Status = new GitStatusResult() };
        string json = JsonSerializer.Serialize(stash);

        using JsonDocument doc = JsonDocument.Parse(json);
        Assert.That(doc.RootElement.GetProperty("Status").ValueKind, Is.EqualTo(JsonValueKind.Object));

        IOperationResult asResult = stash;
        Assert.That(asResult.Status, Is.EqualTo(ResultStatus.Success));
    }

    [Test]
    public void DocWriteResult_StatusAgreesWithIsError_AndSerializationHasNoStatusFields()
    {
        IOperationResult ok = new DocWriteResult { IsError = false, Filename = "a.md" };
        IOperationResult bad = new DocWriteResult { IsError = true, Error = "disk full" };

        Assert.That(ok.IsError, Is.False);
        Assert.That(ok.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(bad.IsError, Is.True);
        Assert.That(bad.Status, Is.EqualTo(ResultStatus.Failed));

        string json = JsonSerializer.Serialize((DocWriteResult)bad);
        Assert.That(json, Does.Not.Contain("\"Status\"").And.Not.Contain("\"Code\"").And.Not.Contain("\"Message\""));
    }

    [Test]
    public void DocReadResult_FoundNotFoundAndError_StatusAgreesWithFlagAndKeepsDeclaredProperties()
    {
        IOperationResult found = new DocReadResult { Found = true, Filename = "a.md", Content = "x", Warning = "fallback used" };
        IOperationResult notFound = new DocReadResult { Found = false, Filename = "a.md" };
        IOperationResult bad = new DocReadResult { Found = true, Error = "boom" };

        // A Warning alone does not make the result an error.
        Assert.That(found.IsError, Is.False);
        Assert.That(found.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(notFound.IsError, Is.True);
        Assert.That(notFound.Status, Is.EqualTo(ResultStatus.NotFound));
        Assert.That(bad.IsError, Is.True);
        Assert.That(bad.Status, Is.EqualTo(ResultStatus.Failed));

        using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize((DocReadResult)bad));
        string[] rootProperties = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.That(rootProperties, Is.EquivalentTo(new[] { "Found", "Filename", "Content", "Error", "Warning" }));
    }

    [Test]
    public void DocListResult_SuccessAndError_StatusAgreesWithError_AndKeepsDeclaredProperties()
    {
        IOperationResult ok = new DocListResult { Files = ["a.md"], Count = 1 };
        IOperationResult bad = new DocListResult { Error = "boom" };

        Assert.That(ok.IsError, Is.False);
        Assert.That(ok.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(bad.IsError, Is.True);
        Assert.That(bad.Status, Is.EqualTo(ResultStatus.Failed));

        using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize((DocListResult)bad));
        string[] rootProperties = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.That(rootProperties, Is.EquivalentTo(new[] { "Files", "Count", "Error" }));
    }

    private static TestCategoryProjectOutcome MakeOutcome(string status, string? errorCode = null, string? error = null) => new(
        "P", status, 0, 0, 0, 0, 0, null, new List<string>(), errorCode, error, null, new List<TestCategorySkippedEdit>());

    [Test]
    public void TestCategoryProjectOutcome_Applied_IsSuccess()
    {
        TestCategoryProjectOutcome outcome = MakeOutcome("applied");
        IOperationResult view = outcome;

        Assert.That(outcome.IsError, Is.False);
        Assert.That(view.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(outcome.Code, Is.Null);
        Assert.That(outcome.Message, Is.Null);
    }

    [Test]
    public void TestCategoryProjectOutcome_NoChanges_IsAlreadyInState()
    {
        TestCategoryProjectOutcome outcome = MakeOutcome("no_changes");
        IOperationResult view = outcome;

        Assert.That(outcome.IsError, Is.False);
        Assert.That(view.Status, Is.EqualTo(ResultStatus.AlreadyInState));
        Assert.That(outcome.Code, Is.Null);
        Assert.That(outcome.Message, Is.Null);
    }

    [Test]
    public void TestCategoryProjectOutcome_Failed_IsFailedWithErrorCodeAndMessage()
    {
        TestCategoryProjectOutcome outcome = MakeOutcome("failed", FailureCode.Exception, "boom");
        IOperationResult view = outcome;

        Assert.That(outcome.IsError, Is.True);
        Assert.That(view.Status, Is.EqualTo(ResultStatus.Failed));
        Assert.That(outcome.Code, Is.EqualTo(FailureCode.Exception));
        Assert.That(outcome.Message, Is.EqualTo("boom"));
        Assert.That(outcome.Status, Is.EqualTo("failed"));
    }

    private static TestCategoryAppliedSummary MakeSummary(int failed, bool wroteFiles, params TestCategoryProjectOutcome[] projects) => new(
        null, new List<string>(), wroteFiles ? new List<FilePathWrapper> { null! } : new List<FilePathWrapper>(),
        "desc", false, true, null, 0, 0, 0, 0, failed, projects.ToList(), new List<string>());

    [Test]
    public void TestCategoryAppliedSummary_Applied_IsSuccess()
    {
        TestCategoryAppliedSummary summary = MakeSummary(0, true, MakeOutcome("applied"));
        IOperationResult view = summary;

        Assert.That(summary.Status, Is.EqualTo("applied"));
        Assert.That(view.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(summary.IsError, Is.False);
        Assert.That(summary.Code, Is.Null);
        Assert.That(summary.Message, Is.Null);
    }

    [Test]
    public void TestCategoryAppliedSummary_PartiallyApplied_IsPartialSuccessAndNotAnError()
    {
        TestCategoryAppliedSummary summary = MakeSummary(1, true, MakeOutcome("applied"), MakeOutcome("failed", null, "boom"));
        IOperationResult view = summary;

        Assert.That(summary.Status, Is.EqualTo("partially_applied"));
        Assert.That(view.Status, Is.EqualTo(ResultStatus.PartialSuccess));
        Assert.That(summary.IsError, Is.False);
        Assert.That(summary.Code, Is.Null);
        Assert.That(summary.Message, Is.EqualTo("1 of 2 failed"));
    }

    [Test]
    public void TestCategoryAppliedSummary_AllProjectsFailed_IsAllItemsFailed()
    {
        TestCategoryAppliedSummary summary = MakeSummary(1, false, MakeOutcome("failed", null, "boom"));
        IOperationResult view = summary;

        Assert.That(view.Status, Is.EqualTo(ResultStatus.Failed));
        Assert.That(summary.IsError, Is.True);
        Assert.That(summary.Code, Is.EqualTo(FailureCode.AllItemsFailed));
    }

    [Test]
    public void TestCategoryAppliedSummary_OneFailedOneNoChanges_IsPartialSuccess()
    {
        TestCategoryAppliedSummary summary = MakeSummary(1, false, MakeOutcome("no_changes"), MakeOutcome("failed", null, "boom"));
        IOperationResult view = summary;

        Assert.That(summary.Status, Is.EqualTo("partially_applied"));

        Assert.That(view.Status, Is.EqualTo(ResultStatus.PartialSuccess));
        Assert.That(summary.IsError, Is.False);
        Assert.That(summary.Code, Is.Null);
    }

    [Test]
    public void TestCategoryAppliedSummary_NoChanges_IsAlreadyInState()
    {
        TestCategoryAppliedSummary summary = MakeSummary(0, false, MakeOutcome("no_changes"));
        IOperationResult view = summary;

        Assert.That(summary.Status, Is.EqualTo("no_changes"));
        Assert.That(view.Status, Is.EqualTo(ResultStatus.AlreadyInState));
        Assert.That(summary.IsError, Is.False);
        Assert.That(summary.Code, Is.Null);
        Assert.That(summary.Message, Is.Null);
    }

    [Test]
    public void TestCategoryAppliedSummary_NothingWrittenWithAFailedProject_FieldsDifferFromTheNoEditsResult()
    {
        TestCategoryAppliedSummary clean = MakeSummary(0, false, MakeOutcome("no_changes"));
        TestCategoryAppliedSummary failed = MakeSummary(1, false, MakeOutcome("no_changes"), MakeOutcome("failed", null, "boom"));

        Assert.That(clean.ChangeIds, Is.Empty);
        Assert.That(failed.ChangeIds, Is.Empty);
        Assert.That(clean.Failed, Is.EqualTo(0));
        Assert.That(failed.Failed, Is.EqualTo(1));
        Assert.That(clean.Status, Is.EqualTo("no_changes"));
        Assert.That(failed.Status, Is.EqualTo("partially_applied"));
    }

    [Test]
    public void TestCategoryTypes_PublicPropertiesUnchanged_AndNewMembersJsonIgnored()
    {
        string[] outcomeNonComputed = typeof(TestCategoryProjectOutcome)
            .GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Select(p => p.Name)
            .Where(n => n is not ("IsError" or "Code" or "Message"))
            .ToArray();
        Assert.That(outcomeNonComputed, Is.EquivalentTo(new[]
        {
            "Project", "Status", "ClassLevelAdded", "MethodLevelAdded", "RemovedStale", "SkippedExisting", "Failed",
            "ChangeId", "AffectedFiles", "ErrorCode", "Error", "ErrorDetail", "SkippedEdits",
        }));

        string[] summaryNonComputed = typeof(TestCategoryAppliedSummary)
            .GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Select(p => p.Name)
            .Where(n => n is not ("IsError" or "Code" or "Message"))
            .ToArray();
        // OtherData and Facts were added on purpose: Facts carries the per-batch UndoChangeHint and is not serialized.
        Assert.That(summaryNonComputed, Is.EquivalentTo(new[]
        {
            "ChangeId", "ChangeIds", "AffectedFiles", "Description", "DryRun", "Validated", "WorkspaceVersion",
            "ClassLevelAdded", "MethodLevelAdded", "RemovedStale", "SkippedExisting", "Failed", "Projects", "Warnings",
            "OtherData",
            "Facts",
            "Status",
        }));
        Assert.That(typeof(TestCategoryAppliedSummary).GetProperty("Facts")!.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), false), Is.Not.Empty);

        foreach (Type type in new[] { typeof(TestCategoryProjectOutcome), typeof(TestCategoryAppliedSummary) })
        {
            foreach (string name in new[] { "IsError", "Code", "Message" })
            {
                Assert.That(type.GetProperty(name)!.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), false), Is.Not.Empty, $"{type.Name}.{name}");
            }

            // Explicit IOperationResult.Status is a non-public property named after the interface.
            System.Reflection.PropertyInfo explicitStatus = type.GetProperty("RoslynSentinel.Common.IOperationResult.Status", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            Assert.That(explicitStatus, Is.Not.Null, type.Name);
            Assert.That(explicitStatus.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), false), Is.Not.Empty, $"{type.Name}.IOperationResult.Status");
        }
    }
}
