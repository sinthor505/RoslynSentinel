using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Tools.Basic;

// In-memory (FakeWorkspaceManager) tests split out of BatteryTwentyFourTests so they cannot leak files into the bin dir.
// Covers declaration-level edits: member remove/replace, signature, accessibility, modifiers and enum members.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class DeclarationModifierTests
{
    private static readonly string SimpleSource = Sources.Order;

    private static readonly string CrlfSimpleSource = SimpleSource.ReplaceLineEndings("\r\n");

    private static RefactoringStructuralTools BuildStructuralTools(IWorkspaceManager workspaceManager)
    {
        return Support.Basic.TestTools.RefactoringStructuralTools(workspaceManager);
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task SafeDeleteSymbol_RemovesOrderGetLabelBody()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = BuildStructuralTools(workspace.Manager);
        var result = await tools.MemberTool(reason: "test message", workspace.PathOf("Order.cs"), MemberAction.remove, memberName: "GetLabel");
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Order.cs"), Does.Not.Contain("return string.Format"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task ModifyEnum_AddsCancelledMember()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = BuildStructuralTools(workspace.Manager);
        var result = await tools.ModifyEnumTool(reason: "test message", workspace.PathOf("Order.cs"), "Status", "Active,Pending,Cancelled");
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("Cancelled"));
    }

    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task ChangeAccessibility_OrderIdBecomesInternal()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = Support.Basic.TestTools.RefactoringSignatureTools(workspace.Manager);
        var result = await tools.ChangeAccessibilityTool(reason: "test message", workspace.PathOf("Order.cs"), "OrderId", AccessibilityLevel.@internal);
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
        var result = await tools.ModifyModifierTool(reason: "test message", workspace.PathOf("Widget.cs"), "Count", NonAccessibilityModifier.@readonly, AddRemoveAction.add);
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
        var result = await tools.ModifyModifierTool(reason: "test message", workspace.PathOf("Widget.cs"), "Count", NonAccessibilityModifier.@readonly, AddRemoveAction.remove);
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
        var result = await tools.MemberTool(reason: "test message", workspace.PathOf("Order.cs"), MemberAction.replace, memberName: "GetLabel", newMemberSource: "public string GetLabel() => $\"{OrderId}: {CustomerName}\";");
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
        var result = await tools.MemberTool(reason: "test message", workspace.PathOf("Order.cs"), MemberAction.replace, memberName: "GetStatus", newMemberSource: "public string GetStatus() => \"Active\";", contextSnippet: "THIS_SNIPPET_DOES_NOT_EXIST_IN_FILE", dryRun: true);
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var summary = (AppliedChangeSummary)result.SuccessData!;
        Assert.That(summary.OtherData?.Any(item => item.Source == OtherDataItem.Sources.Member) ?? false, Is.True);
        // dryRun must not write anything.
        Assert.That(workspace.ReadText("Order.cs"), Is.EqualTo(CrlfSimpleSource));

        var matching = await tools.MemberTool(reason: "test message", workspace.PathOf("Order.cs"), MemberAction.replace, memberName: "GetStatus", newMemberSource: "public string GetStatus() => \"Active\";", contextSnippet: "if (OrderId == 1)", dryRun: true);
        Assert.That(matching.IsError, Is.False, $"error: {matching.ErrorData?.Message}");
        var matchingSummary = (AppliedChangeSummary)matching.SuccessData!;
        Assert.That(matchingSummary.OtherData?.Any(item => item.Source == OtherDataItem.Sources.Member) ?? false, Is.False);
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task ChokepointAndOwnItems_BothKept()
    {
        // A mixed-EOL file on disk: the EOL pre-pass records a WriteChokepoint item and EolMode.Crlf converts the write,
        // while the Member replace with a mismatched contextSnippet adds its own Member item in the same result.
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        workspaceManager.EolModeOverride = EolMode.Crlf;
        await workspaceManager.LoadSolutionAsync(fixture.SolutionPath);

        var targetFile = Directory.EnumerateFiles(fixture.SolutionDirectory, "*.cs", SearchOption.AllDirectories).First();
        File.WriteAllText(targetFile, "namespace TestProj;\r\npublic class Order\n{\r\n    public string GetStatus() => \"Pending\";\r\n}\r\n", new UTF8Encoding(false));
        await workspaceManager.LoadSolutionAsync(fixture.SolutionPath);

        var tools = BuildStructuralTools(workspaceManager);
        var result = await tools.MemberTool(reason: "test message", targetFile, MemberAction.replace, memberName: "GetStatus", newMemberSource: "public string GetStatus() => \"Active\";", contextSnippet: "THIS_SNIPPET_DOES_NOT_EXIST_IN_FILE");
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var sources = ((AppliedChangeSummary)result.SuccessData!).OtherData?.Select(item => item.Source).ToList() ?? [];
        Assert.That(sources, Does.Contain("WriteChokepoint"));
        Assert.That(sources, Does.Contain(OtherDataItem.Sources.Member));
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
        var result = await tools.MemberTool(reason: "test message", workspace.PathOf("IGreeter.cs"), MemberAction.replace, memberName: "Greet", newMemberSource: "string Greet(string name);");
        // Member(replace) must be able to target a method declared directly on an interface.
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("IGreeter.cs"), Does.Contain("string Greet(string name);"));
    }
}
