using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Tools.Advanced;

// GenerateMapping writes a new mapper file and records an Added effect for the mapper class. The write path behind
// InMemoryWorkspace commits it to the manager's EditEffects index.
[TestFixture]
public sealed class GenerateMappingEditEffectTests
{
    private const string MappingSource = "namespace TestProj;\r\n\r\npublic class Order\r\n{\r\n    public int OrderId { get; set; }\r\n}\r\n\r\npublic class OrderDto\r\n{\r\n    public int OrderId { get; set; }\r\n}\r\n";

    [TearDown]
    public void ResetContext()
    {
        OperationContext.Set(null);
    }

    private static OperationContext StartCall()
    {
        var context = new OperationContext("agent-1", "coder", "GenerateMapping", "emit an effect", 0) { SessionId = "session-1" };
        context.AssignOperationId("a76e9f1c");
        OperationContext.Set(context);
        return context;
    }

    [Test]
    [Category("GenerationTools")]
    public async Task GenerateMapping_Apply_RecordsAnAddedEffectForTheMapperClassInTheNewFile()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", MappingSource));
        // NOTE: GenerateMapping has no service method, so this call stays on GenerationTools (plan_tool_tests_codemod_retarget).
        var tools = BatteryToolFactory.CreateGenerationTools(workspace.Manager);
        var context = StartCall();

        var result = await tools.GenerateMapping(workspace.PathOf("Order.cs"), "Order", "OrderDto");

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        var index = workspace.Manager.EditAttribution.EditEffects;
        Assert.That(index.Count, Is.EqualTo(1));
        var effects = index.Find("OrderToOrderDtoMapper");
        Assert.That(effects, Has.Count.EqualTo(1));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(effects[0].Kind, Is.EqualTo(EditEffectKind.Added));
            Assert.That(effects[0].SimpleName, Is.EqualTo("OrderToOrderDtoMapper"));
            Assert.That(effects[0].NewContainer, Is.EqualTo("TestProj"));
            Assert.That(effects[0].NewFilePath, Does.EndWith("OrderToOrderDtoMapper.cs"));
        }
    }

    [Test]
    [Category("GenerationTools")]
    public async Task GenerateMapping_DryRun_RecordsNothing()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", MappingSource));
        var tools = BatteryToolFactory.CreateGenerationTools(workspace.Manager);
        var context = StartCall();

        var result = await tools.GenerateMapping(workspace.PathOf("Order.cs"), "Order", "OrderDto", dryRun: true);

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        Assert.That(context.TakePendingEffects(), Is.Empty, "a dry run writes nothing, so it records nothing");
        Assert.That(workspace.Manager.EditAttribution.EditEffects.Count, Is.EqualTo(0));
    }
}
