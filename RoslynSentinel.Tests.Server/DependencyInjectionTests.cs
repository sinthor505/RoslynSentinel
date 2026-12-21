using System.Reflection;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Server;

using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[Category("RefactoringStructuralTools")] // sentinel:auto-category
[Category("WorkspaceTools")] // sentinel:auto-category
public class DependencyInjectionTests
{
    private IServiceProvider _serviceProvider = null!;

    [SetUp]
    public void Setup()
    {
        var services = new ServiceCollection();

        // 1. Mock Logger
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));

        // The plain-ILogger registration in AddRoslynSentinelToolsBasic resolves ILoggerFactory. This test used to get
        // it as a side effect of AddHttpClient (which AddRoslynSentinelEnginesAdvanced called until the LLM client
        // registration moved to AddRoslynSentinelLlmClient in the Server project); a real host always has logging.
        services.AddLogging();

        // 2. Register all engines via the real production registration path, not a hand-copied
        // list -> a hand-copied list is exactly what silently drifted out of sync with the actual
        // engine set three times (see docs/TODO.md's "Registration duplication" entry / the
        // project_dependency_direction memory). This now exercises the same code path
        // Program.cs/the HTTP hosts actually run.
        services.AddRoslynSentinelEnginesBasic();
        services.AddRoslynSentinelEnginesAdvanced();

        // 3. Register all tool classes the same way -> every class carrying [McpServerToolType],
        // via the real mode-conditional registration path, all modes enabled, so
        // DynamicDiscovery_AllClassesWithToolAttribute_ShouldBeResolvable exercises the full set
        // rather than whatever subset happened to be hand-copied here. Derived from
        // ToolClassRegistry itself (its single mode map) rather than a hand-copied string
        // list -> a hand-copied list silently drifted out of sync when SentinelWholeFileWriteTools'
        // "WholeFileWrite" mode was added, since AddRoslynSentinelToolsAdvanced also registers
        // Basic's modes via AddRoslynSentinelToolsBasic.
        var allModes = new HashSet<string>(ToolClassRegistry.ModeToToolClasses.Keys, StringComparer.OrdinalIgnoreCase);
        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.AddRoslynSentinelToolsAdvanced(services, LegacyModeToolset.ForModes(allModes));

        _serviceProvider = services.BuildServiceProvider();
    }

    [TearDown]
    public void TearDown()
    {
        if (_serviceProvider is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }

    [Test]
    public void AllMcpTools_ShouldBeResolvable()
    {
        // Act & Assert
        var workspaceTools = _serviceProvider.GetService<WorkspaceTools>();
        Assert.That(workspaceTools, Is.Not.Null);

        var refactoringStructuralTools = _serviceProvider.GetService<RefactoringStructuralTools>();
        Assert.That(refactoringStructuralTools, Is.Not.Null, "Failed to resolve RefactoringStructuralTools. Check constructor dependencies.");
    }

    [Test]
    public void DynamicDiscovery_AllClassesWithToolAttribute_ShouldBeResolvable()
    {
        var toolTypes = DeclaredToolCatalog.Instance.BasicTypes;
        Assert.That(toolTypes, Does.Contain(typeof(WorkspaceTools)));

        foreach (var type in toolTypes)
        {
            var instance = _serviceProvider.GetService(type);
            Assert.That(instance, Is.Not.Null, $"Dynamically discovered tool {type.Name} is not registered in the DI container.");
        }
    }
}
