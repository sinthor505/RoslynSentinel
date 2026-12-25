// Resolves every Tools.Advanced and Tools.SubAgent [McpServerToolType] class from a container built ONLY from Common / Engines.* /
// Tools.* registration (no Server project). Advanced counterpart of ToolClassRegistrationTests in Tests.Tools.Basic;
// see proposal_registration_move_down.md. A class missing from its assembly's AddRoslynSentinelToolClasses* method fails here.

using System.Reflection;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Server;

using RoslynSentinel.Common.Llm;
using RoslynSentinel.Tools.Advanced;

namespace RoslynSentinel.Tests.Tools.Advanced;

[TestFixture]
[Category("ToolClassRegistration")]
public class ToolClassRegistrationAdvancedTests
{
    private ServiceCollection _services = null!;
    private ServiceProvider _provider = null!;

    [SetUp]
    public void Setup()
    {
        _services = new ServiceCollection();
        _services.AddLogging();
        _services.AddRoslynSentinelEnginesBasic();
        _services.AddRoslynSentinelEnginesAdvanced();
        _services.AddRoslynSentinelToolServicesBasic();
        _services.AddRoslynSentinelToolServicesAdvanced();
        _services.AddRoslynSentinelToolClassesAdvanced();
        _services.AddRoslynSentinelToolClassesSubAgent();

        // CommentingEngine depends on ILlmClient, whose real registration needs Microsoft.Extensions.Http (Server project).
        _services.AddSingleton<ILlmClient, RoslynSentinel.Tests.Engines.Advanced.FakeLlmClient>();

        _provider = _services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    [TearDown]
    public void TearDown() => _provider?.Dispose();

    private static IReadOnlyList<Type> ToolClasses() =>
        typeof(AsyncifyTools).Assembly.GetTypes()
            .Concat(typeof(RoslynSentinel.Tools.SubAgent.SubAgentTools).Assembly.GetTypes())
            .Where(t => t.IsClass && !t.IsAbstract && t.GetCustomAttribute<McpServerToolTypeAttribute>() != null)
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ToArray();

    [Test]
    public void ToolClassDiscovery_FindsTheKnownClasses()
    {
        var names = ToolClasses().Select(t => t.Name).ToList();
        Assert.That(names, Does.Contain(nameof(AsyncifyTools)));
        Assert.That(names, Has.Count.GreaterThan(5));
    }

    [Test]
    public void EveryToolClass_IsRegisteredByAddRoslynSentinelToolClassesAdvancedOrSubAgent()
    {
        var missing = ToolClasses()
            .Where(t => !_services.Any(d => d.ServiceType == t))
            .Select(t => t.Name)
            .ToList();

        Assert.That(missing, Is.Empty,
            "Tool class(es) not registered by AddRoslynSentinelToolClassesAdvanced / AddRoslynSentinelToolClassesSubAgent: " + string.Join(", ", missing));
    }

    [Test]
    public void EveryToolClass_Resolves()
    {
        // Includes the multi-constructor classes (AdvancedRefactoringTools, GenerationTools): DI must pick a constructor.
        foreach (var type in ToolClasses())
        {
            object? instance = null;
            Assert.DoesNotThrow(() => instance = _provider.GetService(type),
                $"Resolving {type.Name} threw; check its constructor dependencies against the flat registration methods.");
            Assert.That(instance, Is.Not.Null, $"{type.Name} did not resolve.");
        }
    }
}
