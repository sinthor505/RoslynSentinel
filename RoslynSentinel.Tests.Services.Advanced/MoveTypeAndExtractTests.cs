using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Services.Advanced;

// In-memory (FakeWorkspaceManager) tests split out of BatteryTwentyFourTests so they cannot leak files into the bin dir.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class MoveTypeAndExtractTests
{
    private static readonly string SimpleSource = Sources.Order;

    private static readonly string RefactorSource = Sources.AnimalHierarchy;

    // The original fixture was CRLF (verbatim literals inside a CRLF file); the EOL guard compares against the document's endings.
    private static readonly string CrlfSimpleSource = SimpleSource.ReplaceLineEndings("\r\n");
    private static readonly string CrlfRefactorSource = RefactorSource.ReplaceLineEndings("\r\n");

    // Concatenates every document's text so a test can assert a type exists somewhere in the solution.
    private static string AllText(InMemoryWorkspace workspace)
    {
        var solution = workspace.Manager.CurrentSolution!;
        return string.Join("\n", solution.Projects
            .SelectMany(p => p.Documents)
            .Select(d => d.GetTextAsync().GetAwaiter().GetResult().ToString()));
    }

    // --- ExtractSuperclass ---
    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    public async Task ExtractSuperclass_DogWithAnimalBase_RefusesAsNotImplemented()
    {
        using var workspace = InMemoryWorkspace.Create(("Dog.cs", CrlfRefactorSource));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ExtractMembersTool(reason: "test message", filePath: workspace.PathOf("Dog.cs"), className: "Dog", newType: ExtractAsType.superclass, newTypeName: "AnimalBase"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotImplemented));
        Assert.That(result.ErrorData?.Facts, Does.Contain(new ExtractMembersAlternativeHint(ExtractMembersAlternativeKey.Superclass)));
        Assert.That(AllText(workspace), Does.Not.Contain("AnimalBase"));
    }

    // --- ExtractInterface ---
    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    public async Task ExtractInterface_OrderClass_CreatesIOrderInterface()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ExtractMembersTool(reason: "test message", filePath: workspace.PathOf("Order.cs"), className: "Order", newType: ExtractAsType.@interface, newTypeName: "IOrder"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(AllText(workspace), Does.Contain("interface IOrder"));
    }

    // --- MoveTypeToFile ---
    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    public async Task MoveTypeToFile_StatusEnum_MovesEnumToOwnFile()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveTypeTool(reason: "test message", filePath: workspace.PathOf("Order.cs"), typeName: "Status", destination: "ownFile"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Status.cs"), Does.Contain("enum Status"));
        Assert.That(workspace.ReadText("Order.cs"), Does.Not.Contain("enum Status"));
    }

    // --- ExtractMembersToPartial ---
    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    public async Task ExtractMembersToPartial_GetLabel_MovesMemberAndMakesOriginalPartial()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ExtractMembersTool(reason: "test message", filePath: workspace.PathOf("Order.cs"), className: "Order", newType: ExtractAsType.partialClass, memberNames: ["GetLabel"]));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Order.Partial.cs"), Does.Contain("GetLabel"));
        Assert.That(workspace.ReadText("Order.Partial.cs"), Does.Contain("partial class Order"));
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("partial class Order"));
        // IService in the same file also declares GetLabel, so assert on the moved method's declaration and body.
        Assert.That(workspace.ReadText("Order.cs"), Does.Not.Contain("public string GetLabel()"));
        Assert.That(workspace.ReadText("Order.cs"), Does.Not.Contain("string.Format"));
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("GetStatus"));
    }

    // --- MoveTypeToOuterScope ---
    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    public async Task MoveTypeToOuterScope_NestedInner_MovesInnerOutOfOuter()
    {
        using var workspace = InMemoryWorkspace.Create(("Outer.cs", "namespace TestProj; public class Outer { public class Inner {} }".ReplaceLineEndings("\r\n")));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveTypeTool(reason: "test message", filePath: workspace.PathOf("Outer.cs"), typeName: "Inner", destination: "outerScope"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(AllText(workspace), Does.Contain("class Inner"));
        Assert.That(AllText(workspace), Does.Not.Match(@"class Outer\s*\{\s*public class Inner"));
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    public async Task MoveType_OuterScope_AlreadyAtNamespaceScope_ChangesNothing()
    {
        var source = "namespace TestProj; public class Outer { }".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Outer.cs", source));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveTypeTool(reason: "test message", filePath: workspace.PathOf("Outer.cs"), typeName: "Outer", destination: "outerScope"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var summary = (AppliedChangeSummary)result.SuccessData!;
        Assert.That(summary.AffectedFiles, Is.Empty);
        Assert.That(workspace.ReadText("Outer.cs"), Is.EqualTo(source));
    }
}
