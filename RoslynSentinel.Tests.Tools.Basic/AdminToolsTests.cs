// AdminTools -> tests for the "Admin"-mode-gated reconciliation tools.
// See docs/current/ideas/closed/idea_external_drift_hard_blocker.md.

using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Tools.Basic;

[TestFixture]
[Category("AdminTools")] // sentinel:auto-category
public class AdminToolsTests
{
    // NOTE: tests the tool surface by reflection, so plan_tool_tests_codemod_retarget leaves these tests on AdminTools.
    private IWorkspaceManager _workspaceManager = null!;
    private AdminTools _tools = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _tools = new AdminTools(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    [Test]
    public void ExternalFileDrift_Status_ReportsZeroTrackedChangesOnFreshManager()
    {
        var result = TestCall.Run(() => _tools.ExternalFileDriftTool(reason: "test message", operation: ExternalFileDriftOperation.Status));
        Assert.That(result.IsError, Is.False);
        Assert.That(result.SuccessData!.Operation, Is.EqualTo(ExternalFileDriftOperation.Status));
        Assert.That(result.SuccessData.TrackedFiles, Is.Empty);
    }

    [Test]
    public void ExternalFileDrift_List_OnFreshManager_SaysNoChanges()
    {
        var result = TestCall.Run(() => _tools.ExternalFileDriftTool(reason: "test message", operation: ExternalFileDriftOperation.List));
        Assert.That(result.IsError, Is.False);
        Assert.That(result.SuccessData!.Operation, Is.EqualTo(ExternalFileDriftOperation.List));
        Assert.That(result.SuccessData.TrackedFiles, Is.Empty);
    }

    [Test]
    public void ExternalFileDrift_FilesWithStatus_IsRefused()
    {
        var result = TestCall.Run(() => _tools.ExternalFileDriftTool(reason: "test message", operation: ExternalFileDriftOperation.Status, files: "a.cs"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData!.Message, Does.Contain("only used with operation: Acknowledge"));
        Assert.That(result.ErrorData!.Message, Does.Contain("nothing changed"));
    }

    [Test]
    public void Acknowledge_UnknownFile_ReturnsNothingClearedNamingFile()
    {
        var result = TestCall.Run(() => _tools.ExternalFileDriftTool(reason: "test message", operation: ExternalFileDriftOperation.Acknowledge, files: "nope.cs"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.ErrorData!.Message, Does.Contain("Nothing cleared"));
        Assert.That(result.ErrorData!.Message, Does.Contain("nope.cs"));
    }

    [Test]
    public void Acknowledge_MalformedJsonArray_ReportsParseError()
    {
        var result = TestCall.Run(() => _tools.ExternalFileDriftTool(reason: "test message", operation: ExternalFileDriftOperation.Acknowledge, files: "[\"a.cs\""));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData!.Message, Does.Contain("looks like a JSON array"));
        Assert.That(result.ErrorData!.Message, Does.Not.StartWith("Cleared"));
    }

    [Test]
    public void ExternalFileDriftTool_Description_SaysDriftDoesNotHaltAndAcknowledgeOnlyEditsVisibilityList()
    {
        var method = typeof(AdminTools).GetMethod(nameof(AdminTools.ExternalFileDriftTool))!;
        var description = System.Reflection.CustomAttributeExtensions
            .GetCustomAttribute<System.ComponentModel.DescriptionAttribute>(method)!.Description;

        Assert.That(description, Does.Contain("StaleRead"));
        Assert.That(description, Does.Contain("Acknowledge = remove files from the visibility list"));
        Assert.That(description, Does.Contain("does not change whether a write is allowed"));
        Assert.That(description, Does.Not.Contain("halts the session"));
        Assert.That(description, Does.Not.Contain("session is halted"));
    }
}
