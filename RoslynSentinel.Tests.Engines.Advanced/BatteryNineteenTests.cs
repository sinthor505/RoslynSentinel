// Battery #19 engine tests (split from the GenerationTools battery in Tests.Tools.Advanced).
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tests.Support;

#pragma warning disable CS8618
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
public class BatteryNineteenTests
{
    private IWorkspaceManager _workspaceManager;
    private CodeGenerationEngine _codeGenerationEngine;
    private ApiGenerationEngine _apiGenerationEngine;
    private AsyncOptimizationEngine _asyncOptimizationEngine;
    private const string ControllerSource = @"
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;

namespace TestProj;

[ApiController]
[Route(""api/[controller]"")]
public class OrdersController : ControllerBase
{
    [HttpGet(""{id}"")]
    public async Task<IActionResult> GetById(int id) => Ok(id);

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] OrderDto dto) => Created("""", dto);

    [HttpPut(""{id}"")]
    public async Task<IActionResult> Update(int id, [FromBody] OrderDto dto) => Ok(dto);

    [HttpDelete(""{id}"")]
    public async Task<IActionResult> Delete(int id) => NoContent();
}

public record OrderDto(int Id, string Name);
";
    private const string PocoSource = @"
namespace TestProj;

public class Order
{
    public int OrderId { get; set; }
    public string CustomerName { get; set; }
    public decimal Total { get; set; }
}

public interface IOrderRepository
{
    Task<Order> GetByIdAsync(int id);
    Task SaveAsync(Order order);
}
";
    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _codeGenerationEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.CodeGenerationEngine(_workspaceManager);
        _apiGenerationEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.ApiGenerationEngine(_workspaceManager);
        _asyncOptimizationEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AsyncOptimizationEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }
    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    // --- GenerateConstructor ---
    [Test]
    [Category("CodeGenerationEngine")] // sentinel:auto-category
    public async Task GenerateConstructor_ValidClass_ReturnsCode()
    {
        // GenerateConstructorAsync takes only private or readonly FIELDS (CodeGenerationEngine.cs).
        // PocoSource's Order has auto-properties only and yields NoCandidatesFound, so this Order declares a field.
        // DEFERRED (accepted 2026-10-22, finding #20): GenerateConstructor uses fields only and ignores auto-properties (CodeGenerationEngine filter).
        // Left as-is on purpose until scheduled; do not re-raise in reviews.
        const string source = "public class Order { private readonly string _sku; public int OrderId { get; set; } }";
        SetSource(source, "Order.cs");
        var result = await _codeGenerationEngine.GenerateConstructorAsync("Order.cs", "Order");
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("public Order("));
    }

    [Test]
    [Category("CodeGenerationEngine")] // sentinel:auto-category
    public async Task GenerateConstructor_MissingFile_ThrowsNotFound()
    {
        SetSource("public class C {}", "Test.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _codeGenerationEngine.GenerateConstructorAsync("NonExistent.cs", "Order"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    // --- GenerateToString ---
    [Test]
    [Category("CodeGenerationEngine")] // sentinel:auto-category
    public async Task GenerateToString_ValidClass_ReturnsResult()
    {
        SetSource(PocoSource, "Order.cs");
        var result = await _codeGenerationEngine.GenerateToStringAsync("Order.cs", "Order");
        Assert.That(result.UpdatedContent, Does.Contain("public override string ToString()"));
        Assert.That(result.UpdatedContent, Does.Contain("OrderId = {OrderId}"));
    }

    // --- GenerateRepositoryInterface ---
    [Test]
    [Category("CodeGenerationEngine")] // sentinel:auto-category
    public async Task GenerateRepositoryInterface_ValidClass_ReturnsResult()
    {
        SetSource(PocoSource, "Order.cs");
        var result = await _codeGenerationEngine.GenerateRepositoryInterfaceAsync("Order.cs", "Order");
        Assert.That(result.InterfaceName, Is.EqualTo("IOrder"));
        Assert.That(result.InterfaceCode, Does.Contain("public interface IOrder"));
    }

    // --- GenerateFluentBuilder ---
    [Test]
    [Category("CodeGenerationEngine")] // sentinel:auto-category
    public async Task GenerateFluentBuilder_ValidClass_ReturnsResult()
    {
        SetSource(PocoSource, "Order.cs");
        var result = await _codeGenerationEngine.GenerateFluentBuilderAsync("Order.cs", "Order");
        Assert.That(result.Error, Is.Null.Or.Empty);
        Assert.That(result.BuilderClassName, Is.EqualTo("OrderBuilder"));
        Assert.That(result.BuilderCode, Does.Contain("public class OrderBuilder"));
    }

    // --- GenerateDecoratorClass ---
    [Test]
    [Category("CodeGenerationEngine")] // sentinel:auto-category
    public async Task GenerateDecoratorClass_ValidInterface_ReturnsResult()
    {
        SetSource(PocoSource, "Order.cs");
        var result = await _codeGenerationEngine.GenerateDecoratorClassAsync("IOrderRepository", "Logging", null);
        Assert.That(result, Is.Not.Null);
    }

    [Test]
    [Category("CodeGenerationEngine")] // sentinel:auto-category
    public async Task GenerateDecoratorClass_NonExistentInterface_ThrowsNotFound()
    {
        SetSource("public class C {}", "Test.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _codeGenerationEngine.GenerateDecoratorClassAsync("INoSuchInterface", "Logging", null);
        });
        Assert.That(ex.MissingTargetName, Is.EqualTo("INoSuchInterface"));
    }

    // --- GenerateAsyncOverload ---
    [Test]
    [Category("AsyncOptimizationEngine")] // sentinel:auto-category
    public async Task GenerateAsyncOverload_SyncMethod_ReturnsCode()
    {
        const string src = "namespace TestProj; public class Service { public string GetData() { return \"data\"; } }";
        SetSource(src, "Service.cs");
        var result = await _asyncOptimizationEngine.GenerateAsyncOverloadAsync("Service.cs", "GetData");
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("GetDataAsync"));
    }

    [Test]
    [Category("AsyncOptimizationEngine")] // sentinel:auto-category
    public async Task GenerateAsyncOverload_NonExistentFile_Throws()
    {
        SetSource("public class C {}", "Test.cs");
        await Assert.ThrowsAsync<NotFoundException>(() => _asyncOptimizationEngine.GenerateAsyncOverloadAsync("NonExistent.cs", "GetData"));
    }

    // --- AddValidationToPoco ---
    [Test]
    [Category("ApiGenerationEngine")] // sentinel:auto-category
    public async Task AddValidationToPoco_ValidClass_ReturnsCode()
    {
        SetSource(PocoSource, "Order.cs");
        var result = await _apiGenerationEngine.AddValidationToPocoAsync("Order.cs", "Order");
        Assert.That(result.UpdatedText, Is.Not.Empty);
    }

    [Test]
    [Category("ApiGenerationEngine")] // sentinel:auto-category
    public async Task AddValidationToPoco_MissingFile_ThrowsNotFound()
    {
        SetSource("public class C {}", "Test.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _apiGenerationEngine.AddValidationToPocoAsync("NonExistent.cs", "Order"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    // --- ImplementInterfaceSafe ---
    [Test]
    [Category("CodeGenerationEngine")] // sentinel:auto-category
    public async Task ImplementInterfaceSafe_ValidClassAndInterface_ReturnsCode()
    {
        // Note: PocoSource's Order class does not declare ": IOrderRepository", so
        // ImplementInterfaceAsync would correctly report the interface as not found on
        // the class. Use a variant where Order declares but does not implement it.
        const string source = @"
namespace TestProj;

public class Order : IOrderRepository
{
    public int OrderId { get; set; }
    public string CustomerName { get; set; }
    public decimal Total { get; set; }
}

public interface IOrderRepository
{
    Task<Order> GetByIdAsync(int id);
    Task SaveAsync(Order order);
}
";
        SetSource(source, "Order.cs");
        var result = await _codeGenerationEngine.ImplementInterfaceAsync("Order.cs", "Order", "IOrderRepository");
        Assert.That(result.UpdatedText, Is.Not.Empty);
    }

    [Test]
    [Category("CodeGenerationEngine")] // sentinel:auto-category
    public async Task ImplementInterfaceSafe_MissingFile_ThrowsNotFound()
    {
        SetSource("public class C {}", "Test.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _codeGenerationEngine.ImplementInterfaceAsync("NonExistent.cs", "Order", "IOrderRepository"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    [Category("CodeGenerationEngine")] // sentinel:auto-category
    public async Task ConvertPropertySafe_AutoPropertyToFull_ReturnsCode()
    {
        SetSource(PocoSource, "Order.cs");
        var result = await _codeGenerationEngine.ConvertPropertySafeAsync("Order.cs", "OrderId", "ToFullProperty");
        Assert.That(result.UpdatedText, Is.Not.Empty);
    }

    [Test]
    [Category("CodeGenerationEngine")] // sentinel:auto-category
    public async Task ConvertPropertySafe_MissingFile_ThrowsNotFound()
    {
        SetSource("public class C {}", "Test.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _codeGenerationEngine.ConvertPropertySafeAsync("NonExistent.cs", "OrderId", "ToFullProperty"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

}