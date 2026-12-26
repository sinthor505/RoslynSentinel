using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Tools.Advanced;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public class GenerateMappingToolTests
{
    private const string MappingSource = @"
namespace TestProj;

public class Order
{
    public int OrderId { get; set; }
    public string CustomerName { get; set; }
}

public class OrderDto
{
    public int OrderId { get; set; }
    public string CustomerName { get; set; }
}
";

    // --- GenerateMapping ---
    [Test]
    [Category("GenerationTools")] // sentinel:auto-category
    public async Task GenerateMapping_OrderToOrderDto_WritesMapperClassToNewFileAndLeavesSourceUnchanged()
    {
        var crlfMappingSource = MappingSource.ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Order.cs", crlfMappingSource));
        // NOTE: GenerateMapping has no service method, so these calls stay on GenerationTools (plan_tool_tests_codemod_retarget).
        var tools = BatteryToolFactory.CreateGenerationTools(workspace.Manager);
        var result = await tools.GenerateMapping(workspace.PathOf("Order.cs"), "Order", "OrderDto");
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Order.cs"), Is.EqualTo(crlfMappingSource), "the source file must never be rewritten");
        var mapper = workspace.ReadText("OrderToOrderDtoMapper.cs");
        Assert.That(mapper, Does.Contain("namespace TestProj;"));
        Assert.That(mapper, Does.Contain("static class OrderToOrderDtoMapper"));
        Assert.That(mapper, Does.Contain("MapOrderToOrderDto"));
        Assert.That(mapper, Does.Contain("dest.OrderId = source.OrderId;"));
        Assert.That(mapper, Does.Contain("dest.CustomerName = source.CustomerName;"));
    }

    [Test]
    [Category("GenerationTools")] // sentinel:auto-category
    public async Task GenerateMapping_MapperFileAlreadyExists_RefusedWithoutOverwriting()
    {
        const string existingMapper = "namespace TestProj;\r\n\r\npublic static class Existing\r\n{\r\n}\r\n";
        using var workspace = InMemoryWorkspace.Create(("Order.cs", MappingSource.ReplaceLineEndings("\r\n")), ("OrderToOrderDtoMapper.cs", existingMapper));
        var tools = BatteryToolFactory.CreateGenerationTools(workspace.Manager);
        var result = await tools.GenerateMapping(workspace.PathOf("Order.cs"), "Order", "OrderDto");
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData!.Message, Does.Contain("already exists"));
        Assert.That(workspace.ReadText("OrderToOrderDtoMapper.cs"), Is.EqualTo(existingMapper));
    }
}
