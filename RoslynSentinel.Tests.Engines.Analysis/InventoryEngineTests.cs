#pragma warning disable CS8618
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Analysis;

using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Analysis;

/// <summary>
/// Battery #8 -> Tests for five engines at 5-6 mention coverage:
///   A. InventoryEngine              (2 tests) -> GetCodeInventory
///   B. ModernizationUpgradeEngine   (3 tests) -> UseSpan stub, UpgradePatternMatching, UseThrowExpressions stub
///   C. DependencyEngine             (3 tests) -> GetProjectDependencies, unknown project throws, FindUnusedRefs
///   D. ModernLoggingEngine          (3 tests) -> ConvertToSourceGeneratedLogging (real, no calls, unknown class)
///   E. IDEStyleEngine               (3 tests) -> SimplifyMemberAccess, UseObjectInitializers, UseNullPropagation stub
///
/// Total: 14 tests.
/// </summary>
[TestFixture]
[Category("InventoryEngine")] // sentinel:auto-category
public class InventoryEngineTests
{
    private IWorkspaceManager _workspaceManager;
    private InventoryEngine _engine;
    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Basic.TestEngines.InventoryEngine(_workspaceManager);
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

    [Test]
    public async Task GetCodeInventory_ValidFile_ReportsAllMemberTypes()
    {
        SetSource(@"
namespace ExpressRecipe.Services
{
    public interface IProductService { }
    
    public class ProductService : IProductService
    {
        public string Name { get; set; }
        public int Count { get; set; }
        
        public void Create() { }
        public async Task<string> GetAsync() { return """"; }
    }
}");
        var report = await _engine.GetCodeInventoryAsync("Test.cs");
        Assert.That(report.FilePath.Absolute, Is.EqualTo("Test.cs"));
        Assert.That(report.Namespaces, Contains.Item("ExpressRecipe.Services"));
        Assert.That(report.Classes, Contains.Item("ProductService"));
        Assert.That(report.Interfaces, Contains.Item("IProductService"));
        Assert.That(report.Methods, Contains.Item("Create"));
        Assert.That(report.Methods, Contains.Item("GetAsync"));
        Assert.That(report.Properties, Contains.Item("Name"));
        Assert.That(report.Properties, Contains.Item("Count"));
    }

    [Test]
    public async Task GetCodeInventory_UnknownFile_ThrowsFileNotFound()
    {
        SetSource("public class Foo { }");
        await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.GetCodeInventoryAsync("NonExistent.cs"));
    }
}
