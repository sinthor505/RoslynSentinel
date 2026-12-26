using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// Tool-level regression tests for plan_error_codes_follow_cause slice A: the tool result follows the engine's
/// real outcome. A failure is IsError with the outcome-derived code and writes nothing; AlreadyInTargetState is
/// a success. Runs on an InMemoryWorkspace, so the file on disk is the workspace text.
/// All cases call the services directly; some pass autoStage:false.
/// </summary>
[TestFixture]
[Category("RefactoringStructuralTools")] // sentinel:auto-category
public class MemberOutcomeFollowsCauseTests
{
    private const string FixtureRelativePath = "ContosoOrders.Core/MemberOutcomeFollowsCauseFixture.cs";

    private const string FixtureSource =
        "namespace ContosoOrders.Core;\n\npublic enum OrderState\n{\n    Pending,\n    Shipped\n}\n\npublic class OrderTarget\n{\n    public int Existing() => 1;\n}\n";

    private static RefactoringStructuralService BuildStructuralService(IWorkspaceManager workspaceManager)
    {
        return TestTools.RefactoringStructuralService(workspaceManager);
    }

    private static RefactoringExtractionDocsService BuildExtractionDocsService(IWorkspaceManager workspaceManager)
    {
        return TestTools.RefactoringExtractionDocsService(workspaceManager);
    }

    [Test]
    public async Task Member_AddTopLevelType_NonTypeSourceWithoutAutoStage_ReturnsInvalidArgumentAndWritesNothingAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var impl = BuildStructuralService(workspace.Manager);
        var before = workspace.ReadText(FixtureRelativePath);

        var result = await ServiceError.ExpectAsync(() => impl.Member(
            reason: "test addTopLevelType non-type source outcome",
            filePath: workspace.PathOf(FixtureRelativePath),
            operation: MemberAction.addTopLevelType,
            newMemberSource: "public int Value => 7;",
            autoStage: false));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        }
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(before), "a failed add must not write");
    }

    [Test]
    public async Task Member_Replace_EnumMemberIdenticalSource_IsSuccessAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildStructuralService(workspace.Manager);
        var before = workspace.ReadText(FixtureRelativePath);

        var result = await tools.Member(
            reason: "test enum replace identical source outcome",
            filePath: workspace.PathOf(FixtureRelativePath),
            operation: MemberAction.replace,
            memberName: "Pending",
            newMemberSource: "Pending", autoStage: true);

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(before), "an already-in-state replace must not write");
    }

    [Test]
    public async Task Member_Replace_EnumMemberInvalidValue_ReturnsInvalidArgumentAndWritesNothingAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildStructuralService(workspace.Manager);
        var before = workspace.ReadText(FixtureRelativePath);

        var result = await ServiceError.ExpectAsync(() => tools.Member(
            reason: "test enum replace invalid value outcome",
            filePath: workspace.PathOf(FixtureRelativePath),
            operation: MemberAction.replace,
            memberName: "Pending",
            newMemberSource: "Pending = notanint", autoStage: true));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        }
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(before), "a failed replace must not write");
    }

    [Test]
    public async Task UsingDirective_AddUnknownFileWithoutAutoStage_ReturnsNotFoundAndWritesNothingAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var impl = BuildExtractionDocsService(workspace.Manager);
        var before = workspace.ReadText(FixtureRelativePath);

        var result = await ServiceError.ExpectAsync(() => impl.UsingDirective(
            reason: "test using add unknown file outcome",
            filePath: workspace.PathOf("ContosoOrders.Core/MissingFile.cs"),
            operation: AddRemoveViewAction.add,
            namespaceName: "System.Text",
            autoStage: false));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        }
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(before), "the existing fixture must be untouched");
    }

    [Test]
    public async Task Member_Replace_EnumMemberInvalidValue_ErrorPointsAtModifyEnumAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildStructuralService(workspace.Manager);

        var result = await ServiceError.ExpectAsync(() => tools.Member(
            reason: "test enum replace invalid value recovery hint",
            filePath: workspace.PathOf(FixtureRelativePath),
            operation: MemberAction.replace,
            memberName: "Pending",
            newMemberSource: "Pending = notanint", autoStage: true));

        using (Assert.EnterMultipleScope())
        {
            var fact = result?.Facts.OfType<RoslynSentinel.Engines.Basic.MemberEdit.EnumEditHint>().ToList();
            Assert.That(fact?.Select(f => f.EnumName), Is.EqualTo(new[] { "OrderState" }), "the recovery fact must name the enum once");
        }
    }

    [Test]
    public async Task Member_Replace_MethodIdenticalSource_IsSuccessAndWritesNothingAsync()
    {
        const string methodFixture = "namespace ContosoOrders.Core;\n\npublic class OrderTarget\n{\n    public int Existing() => 1;\n}\n";
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, methodFixture));
        var tools = BuildStructuralService(workspace.Manager);
        var before = workspace.ReadText(FixtureRelativePath);

        var result = await tools.Member(
            reason: "test method replace identical source outcome",
            filePath: workspace.PathOf(FixtureRelativePath),
            operation: MemberAction.replace,
            memberName: "Existing",
            newMemberSource: "public int Existing() => 1;", autoStage: true);

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(before), "an already-in-state replace must not write");
    }

    [Test]
    public async Task Member_AddMemberAfterUnparsableSource_ReturnsInvalidArgumentAndWritesNothingAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildStructuralService(workspace.Manager);
        var before = workspace.ReadText(FixtureRelativePath);

        var result = await ServiceError.ExpectAsync(() => tools.Member(
            reason: "test addMember unparsable source outcome",
            filePath: workspace.PathOf(FixtureRelativePath),
            operation: MemberAction.addMember,
            containerName: "OrderTarget",
            newMemberSource: "public int Broken( =>",
            insertAfterMemberName: "Existing", autoStage: true));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        }
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(before), "a failed add must not write");
    }
}
