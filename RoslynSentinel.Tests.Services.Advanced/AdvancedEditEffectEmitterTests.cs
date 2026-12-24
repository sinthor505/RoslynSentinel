using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Services.Advanced;

// Moves and removals made through the Advanced wrappers record an EditEffect. The FakeWorkspaceManager behind InMemoryWorkspace has no
// real write chokepoint, so the effects stay pending on the context and TakePendingEffects shows exactly what the emitter recorded.
[TestFixture]
public sealed class AdvancedEditEffectEmitterTests
{
    private const string NestedSource = "namespace Emit;\r\n\r\npublic class Outer\r\n{\r\n    public class Inner\r\n    {\r\n    }\r\n}\r\n";

    private const string TwoTypesSource = "namespace Emit;\r\n\r\npublic class Keep\r\n{\r\n}\r\n\r\npublic class Mover\r\n{\r\n}\r\n";

    private const string MembersSource = "namespace Emit;\r\n\r\npublic class Order\r\n{\r\n    public int Get() => 1;\r\n\r\n    public int Other() => 2;\r\n}\r\n";

    private const string FieldSource = "namespace Emit;\r\n\r\npublic class Calc\r\n{\r\n    private const int Size = 3;\r\n\r\n    public int Get() => Size;\r\n}\r\n";

    [TearDown]
    public void ResetContext()
    {
        OperationContext.Set(null);
    }

    private static OperationContext StartCall(string toolName)
    {
        var context = new OperationContext("agent-1", "coder", toolName, "emit an effect", 0) { SessionId = "session-1" };
        context.AssignOperationId("a76e9f1c");
        OperationContext.Set(context);
        return context;
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveType_OwnFile_RecordsAMovedEffectNamingTheNewFile()
    {
        using var workspace = InMemoryWorkspace.Create(("Keep.cs", TwoTypesSource));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var context = StartCall("MoveType");

        var result = await TestCall.Run(() => tools.MoveTypeTool(reason: "move a type out", filePath: workspace.PathOf("Keep.cs"), typeName: "Mover", destination: "ownFile"));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        var effects = context.TakePendingEffects();
        Assert.That(effects, Has.Count.EqualTo(1));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(effects[0].Kind, Is.EqualTo(EditEffectKind.Moved));
            Assert.That(effects[0].SimpleName, Is.EqualTo("Mover"));
            Assert.That(effects[0].NewContainer, Is.Null);
            Assert.That(effects[0].NewFilePath, Does.EndWith("Mover.cs"));
        }
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveType_OuterScope_RecordsAMovedEffectWithTheNamespaceAsNewContainer()
    {
        using var workspace = InMemoryWorkspace.Create(("Outer.cs", NestedSource));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var context = StartCall("MoveType");

        var result = await TestCall.Run(() => tools.MoveTypeTool(reason: "unnest a type", filePath: workspace.PathOf("Outer.cs"), typeName: "Inner", destination: "outerScope"));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        var effects = context.TakePendingEffects();
        Assert.That(effects, Has.Count.EqualTo(1));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(effects[0].Kind, Is.EqualTo(EditEffectKind.Moved));
            Assert.That(effects[0].SimpleName, Is.EqualTo("Inner"));
            Assert.That(effects[0].SymbolDisplay, Does.EndWith("Outer.Inner"));
            Assert.That(effects[0].NewContainer, Is.EqualTo("Emit"));
            Assert.That(effects[0].NewFilePath, Does.EndWith("Outer.cs"));
        }
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ExtractMembers_Partial_RecordsAMovedEffectPerMember()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", MembersSource));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var context = StartCall("ExtractMembers");

        var result = await TestCall.Run(() => tools.ExtractMembersTool(reason: "split the class", filePath: workspace.PathOf("Order.cs"), className: "Order", newType: ExtractAsType.partialClass, memberNames: ["Get"]));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        var effects = context.TakePendingEffects();
        Assert.That(effects, Has.Count.EqualTo(1));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(effects[0].Kind, Is.EqualTo(EditEffectKind.Moved));
            Assert.That(effects[0].SimpleName, Is.EqualTo("Get"));
            Assert.That(effects[0].NewContainer, Is.EqualTo("Order"));
            Assert.That(effects[0].NewFilePath, Does.EndWith("Order.Partial.cs"));
        }
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveType_DryRun_RecordsNothing()
    {
        using var workspace = InMemoryWorkspace.Create(("Keep.cs", TwoTypesSource));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var context = StartCall("MoveType");

        var result = await TestCall.Run(() => tools.MoveTypeTool(reason: "dry run move", filePath: workspace.PathOf("Keep.cs"), typeName: "Mover", destination: "ownFile", dryRun: true));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        Assert.That(context.TakePendingEffects(), Is.Empty, "a dry run writes nothing, so it records nothing");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task InlineField_Apply_ReportsValidatedAndRecordsARemovedEffect()
    {
        using var workspace = InMemoryWorkspace.Create(("Calc.cs", FieldSource));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var context = StartCall("Inline");

        var result = await TestCall.Run(() => tools.InlineSymbolTool(reason: "inline a constant", filePath: workspace.PathOf("Calc.cs"), targetName: "Size", kind: InlineKind.field));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        Assert.That(((AppliedChangeSummary)result.SuccessData!).Validated, Is.True, "a real apply ran the compile gate");
        var effects = context.TakePendingEffects();
        Assert.That(effects, Has.Count.EqualTo(1));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(effects[0].Kind, Is.EqualTo(EditEffectKind.Removed));
            Assert.That(effects[0].SimpleName, Is.EqualTo("Size"));
        }
    }

    private const string AnonymousSource = "namespace Emit;\r\n\r\npublic class Holder\r\n{\r\n    public void Run()\r\n    {\r\n        var item = new { Id = 1, Name = \"x\" };\r\n    }\r\n}\r\n";

    private const string InterfaceOnlySource = "namespace Emit;\r\n\r\npublic interface IProcessor\r\n{\r\n    void Process(string name, int age);\r\n}\r\n";

    private const string CounterSource = "namespace Emit;\r\n\r\npublic class Counter\r\n{\r\n    public string Label() => \"Unknown\";\r\n}\r\n";

    private const string ImplementSource = "namespace Emit;\r\n\r\npublic interface IWorker\r\n{\r\n    void Work();\r\n}\r\n\r\npublic class Worker : IWorker\r\n{\r\n}\r\n";

    private const string SyncSource = "namespace Emit;\r\n\r\npublic interface IWorker\r\n{\r\n    void Work();\r\n}\r\n\r\npublic class Worker : IWorker\r\n{\r\n    public void Work() { }\r\n    public void Extra() { }\r\n}\r\n";

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ConvertAnonymousToNamed_Apply_RecordsAnAddedEffectForTheNewClass()
    {
        using var workspace = InMemoryWorkspace.Create(("Holder.cs", AnonymousSource));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var context = StartCall("ConvertAnonymousToNamed");

        var result = await TestCall.Run(() => tools.ConvertAnonymousToNamedTool(reason: "name the anonymous type", filePath: workspace.PathOf("Holder.cs"), newClassName: "ItemData"));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        var effects = context.TakePendingEffects();
        Assert.That(effects, Has.Count.EqualTo(1));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(effects[0].Kind, Is.EqualTo(EditEffectKind.Added));
            Assert.That(effects[0].SimpleName, Is.EqualTo("ItemData"));
            Assert.That(effects[0].NewContainer, Is.EqualTo("Emit"));
            Assert.That(effects[0].NewFilePath, Does.EndWith("ItemData.cs"));
        }
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ConvertAnonymousToNamed_DryRun_RecordsNothing()
    {
        using var workspace = InMemoryWorkspace.Create(("Holder.cs", AnonymousSource));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var context = StartCall("ConvertAnonymousToNamed");

        var result = await TestCall.Run(() => tools.ConvertAnonymousToNamedTool(reason: "dry run naming", filePath: workspace.PathOf("Holder.cs"), newClassName: "ItemData", dryRun: true));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        Assert.That(context.TakePendingEffects(), Is.Empty, "a dry run writes nothing, so it records nothing");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task IntroduceParameterObject_Apply_RecordsAnAddedEffectForTheParameterObjectType()
    {
        using var workspace = InMemoryWorkspace.Create(("Processor.cs", InterfaceOnlySource));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var context = StartCall("IntroduceParameterObject");

        var result = await TestCall.Run(() => tools.IntroduceParameterObjectTool(reason: "group the parameters", filePath: workspace.PathOf("Processor.cs"), methodName: "Process"));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        var effects = context.TakePendingEffects();
        Assert.That(effects, Has.Count.EqualTo(1));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(effects[0].Kind, Is.EqualTo(EditEffectKind.Added));
            Assert.That(effects[0].SimpleName, Is.EqualTo("ProcessParameters"));
            Assert.That(effects[0].NewContainer, Is.EqualTo("Emit"));
            Assert.That(effects[0].NewFilePath, Does.EndWith("Processor.cs"));
        }
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task IntroduceSymbol_Field_RecordsAnAddedEffectForTheField()
    {
        using var workspace = InMemoryWorkspace.Create(("Counter.cs", CounterSource));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var context = StartCall("IntroduceSymbol");

        var result = await TestCall.Run(() => tools.IntroduceSymbolTool(reason: "extract a field", filePath: workspace.PathOf("Counter.cs"), contextSnippet: "\"Unknown\"", newName: "unknownLabel", newType: IntroduceAsType.field));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        var effects = context.TakePendingEffects();
        Assert.That(effects, Has.Count.EqualTo(1));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(effects[0].Kind, Is.EqualTo(EditEffectKind.Added));
            Assert.That(effects[0].SimpleName, Is.EqualTo("unknownLabel"));
            Assert.That(effects[0].NewContainer, Is.EqualTo("Counter"));
            Assert.That(effects[0].NewFilePath, Does.EndWith("Counter.cs"));
        }
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task SyncInterface_Implement_RecordsAnAddedEffectForTheImplementedMember()
    {
        using var workspace = InMemoryWorkspace.Create(("Worker.cs", ImplementSource));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var context = StartCall("SyncInterface");

        var result = await TestCall.Run(() => tools.SyncInterfaceTool(reason: "implement the interface", filePath: workspace.PathOf("Worker.cs"), interfaceName: "IWorker", action: SyncInterfaceAction.implement, className: "Worker"));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        var effects = context.TakePendingEffects();
        Assert.That(effects, Has.Count.EqualTo(1));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(effects[0].Kind, Is.EqualTo(EditEffectKind.Added));
            Assert.That(effects[0].SimpleName, Is.EqualTo("Work"));
            Assert.That(effects[0].NewContainer, Is.EqualTo("Worker"));
            Assert.That(effects[0].NewFilePath, Does.EndWith("Worker.cs"));
        }
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task SyncInterface_Sync_RecordsAnAddedEffectForTheMemberAddedToTheInterface()
    {
        using var workspace = InMemoryWorkspace.Create(("Worker.cs", SyncSource));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var context = StartCall("SyncInterface");

        var result = await TestCall.Run(() => tools.SyncInterfaceTool(reason: "sync the interface", filePath: workspace.PathOf("Worker.cs"), interfaceName: "IWorker", action: SyncInterfaceAction.sync, className: "Worker"));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        var effects = context.TakePendingEffects();
        Assert.That(effects, Has.Count.EqualTo(1));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(effects[0].Kind, Is.EqualTo(EditEffectKind.Added));
            Assert.That(effects[0].SimpleName, Is.EqualTo("Extra"));
            Assert.That(effects[0].NewContainer, Is.EqualTo("IWorker"));
            Assert.That(effects[0].NewFilePath, Does.EndWith("Worker.cs"));
        }
    }
}
