using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.Refactoring;

namespace RoslynSentinel.Tests.Services.Basic;

// In-memory (FakeWorkspaceManager) tests split out of BatteryTwentyFourTests so they cannot leak files into the bin dir.
// Covers declaration-level edits: member remove/replace, signature, accessibility, modifiers and enum members.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class DeclarationModifierTests
{
    private static readonly string SimpleSource = Sources.Order;

    private static readonly string CrlfSimpleSource = SimpleSource.ReplaceLineEndings("\r\n");

    private static RefactoringStructuralService BuildStructuralTools(IWorkspaceManager workspaceManager)
    {
        return RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspaceManager);
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task SafeDeleteSymbol_RemovesOrderGetLabelBody()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = BuildStructuralTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: MemberAction.remove, memberName: "GetLabel", contextSnippet: "public string GetLabel()", autoStage: true));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Order.cs"), Does.Not.Contain("return string.Format"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task ModifyEnum_AddsCancelledMember()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = BuildStructuralTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.ModifyEnum(reason: "test message", filePath: workspace.PathOf("Order.cs"), enumName: "Status", values: "Active,Pending,Cancelled", autoStage: true));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("Cancelled"));
    }

    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task ChangeAccessibility_OrderIdBecomesInternal()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ChangeAccessibility(reason: "test message", filePath: workspace.PathOf("Order.cs"), targetName: "OrderId", accessibility: AccessibilityLevel.@internal, autoStage: true));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var text = workspace.ReadText("Order.cs");
        Assert.That(text, Does.Contain("internal int OrderId"));
        Assert.That(text, Does.Not.Contain("public int OrderId"));
    }

    // ModifyModifier with targetName "Order" resolves to the class's constructor (same name), so a class-level
    // modifier cannot be targeted by class name; a uniquely named field is used instead.
    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task AddModifier_AddsReadonlyToCount()
    {
        var fieldSource = "namespace TestProj;\n\npublic class Widget\n{\n    public int Count;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Widget.cs", fieldSource));
        var tools = BuildStructuralTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.ModifyModifier(reason: "test message", filePath: workspace.PathOf("Widget.cs"), targetName: "Count", modifier: NonAccessibilityModifier.@readonly, action: AddRemoveAction.add, autoStage: true));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Widget.cs"), Does.Contain("public readonly int Count;"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task RemoveModifier_RemovesReadonlyFromCount()
    {
        var fieldSource = "namespace TestProj;\n\npublic class Widget\n{\n    public readonly int Count;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Widget.cs", fieldSource));
        var tools = BuildStructuralTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.ModifyModifier(reason: "test message", filePath: workspace.PathOf("Widget.cs"), targetName: "Count", modifier: NonAccessibilityModifier.@readonly, action: AddRemoveAction.remove, autoStage: true));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var text = workspace.ReadText("Widget.cs");
        Assert.That(text, Does.Contain("public int Count;"));
        Assert.That(text, Does.Not.Contain("readonly"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task ReplaceMember_ValidMember_ReplacesGetLabelBody()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = BuildStructuralTools(workspace.Manager);
        // containerName selects the class member; without it the interface declaration is an equal candidate.
        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: MemberAction.replace, memberName: "GetLabel", newMemberSource: "public string GetLabel() => $\"{OrderId}: {CustomerName}\";", containerName: "Order", autoStage: true));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var text = workspace.ReadText("Order.cs");
        Assert.That(text, Does.Contain("public string GetLabel() => $\"{OrderId}: {CustomerName}\";"));
        Assert.That(text, Does.Not.Contain("return string.Format"));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task ReplaceMember_SingleCandidateWithMismatchedContextSnippet_SurfacesMemberOtherDataItem()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = BuildStructuralTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: MemberAction.replace, memberName: "GetStatus", newMemberSource: "public string GetStatus() => \"Active\";", contextSnippet: "THIS_SNIPPET_DOES_NOT_EXIST_IN_FILE", dryRun: true, autoStage: true));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        // A mismatching snippet is an error now (D11), so there is no Member warning item; nothing is written.
        Assert.That(workspace.ReadText("Order.cs"), Is.EqualTo(CrlfSimpleSource));

        var matching = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: MemberAction.replace, memberName: "GetStatus", newMemberSource: "public string GetStatus() => \"Active\";", contextSnippet: "if (OrderId == 1)", dryRun: true, autoStage: true));
        Assert.That(matching.IsError, Is.False, $"error: {matching.ErrorData?.Message}");
        var matchingSummary = (AppliedChangeSummary)matching.SuccessData!;
        Assert.That(matchingSummary.OtherData?.Any(item => item.Source == OtherDataItem.Sources.Member) ?? false, Is.False);
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task ChokepointAndOwnItems_BothKept()
    {
        // ApplyOtherData stands in for the write chokepoint item; Member replace no longer adds its own warning item (D11), so only the chokepoint item remains.
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        workspace.Manager.ApplyOtherData = [new OtherDataItem("WriteChokepoint", "chokepoint item")];
        var tools = BuildStructuralTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: MemberAction.replace, memberName: "GetStatus", newMemberSource: "public string GetStatus() => \"Active\";", contextSnippet: "if (OrderId == 1)", autoStage: true));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var sources = ((AppliedChangeSummary)result.SuccessData!).OtherData?.Select(item => item.Source).ToList() ?? [];
        Assert.That(sources, Does.Contain("WriteChokepoint"));
        Assert.That(sources, Does.Not.Contain(OtherDataItem.Sources.Member));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task ReplaceMember_InterfaceMethod_ReplacesGreetSignature()
    {
        var greeterSource = @"
namespace TestProj;

public interface IGreeter
{
    string Greet();
}
".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("IGreeter.cs", greeterSource));
        var tools = BuildStructuralTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("IGreeter.cs"), operation: MemberAction.replace, memberName: "Greet", newMemberSource: "string Greet(string name);", autoStage: true));
        // Member(replace) must be able to target a method declared directly on an interface.
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("IGreeter.cs"), Does.Contain("string Greet(string name);"));
    }
}
