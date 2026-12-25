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
    // NOTE: only the description test reflects on the tool class; the others call the service.
    private IWorkspaceManager _workspaceManager = null!;
    private ExternalFileDriftService _service = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _service = new ExternalFileDriftService(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private ExternalFileDriftResult Drift(ExternalFileDriftOperation operation, string? files = null) =>
        _service.ExternalFileDrift(operation, files, ExternalFileDriftAcknowledgeScope.ConfirmWithListedFiles, null);

    [Test]
    public void ExternalFileDrift_Status_ReportsZeroTrackedChangesOnFreshManager()
    {
        var result = Drift(ExternalFileDriftOperation.Status);
        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(result.Operation, Is.EqualTo(ExternalFileDriftOperation.Status));
        Assert.That(result.TrackedFiles, Is.Empty);
    }

    [Test]
    public void ExternalFileDrift_List_OnFreshManager_SaysNoChanges()
    {
        var result = Drift(ExternalFileDriftOperation.List);
        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(result.Operation, Is.EqualTo(ExternalFileDriftOperation.List));
        Assert.That(result.TrackedFiles, Is.Empty);
    }

    [Test]
    public void ExternalFileDrift_FilesWithStatus_IsRefused()
    {
        var result = ServiceError.Expect(() => Drift(ExternalFileDriftOperation.Status, files: "a.cs"));
        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.Message, Does.Contain("only used with operation: Acknowledge"));
        Assert.That(result.Message, Does.Contain("nothing changed"));
    }

    [Test]
    public void Acknowledge_UnknownFile_ReturnsNothingClearedNamingFile()
    {
        var result = ServiceError.Expect(() => Drift(ExternalFileDriftOperation.Acknowledge, files: "nope.cs"));
        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.Message, Does.Contain("Nothing cleared"));
        Assert.That(result.Message, Does.Contain("nope.cs"));
    }

    [Test]
    public void Acknowledge_MalformedJsonArray_ReportsParseError()
    {
        var result = ServiceError.Expect(() => Drift(ExternalFileDriftOperation.Acknowledge, files: "[\"a.cs\""));
        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.Message, Does.Contain("looks like a JSON array"));
        Assert.That(result.Message, Does.Not.StartWith("Cleared"));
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
