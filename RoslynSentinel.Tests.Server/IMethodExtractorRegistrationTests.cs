using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Server;

using RoslynSentinel.Common.Llm;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Services.Advanced.Asyncify;
using RoslynSentinel.Tests.Engines.Advanced;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class IMethodExtractorRegistrationTests
{
    private IServiceProvider _serviceProvider = null!;

    [SetUp]
    public void Setup()
    {
        var services = new ServiceCollection();

        // Same composition as DependencyInjectionTests.Setup: the production registration paths, all modes enabled.
        // The workspace manager is replaced by a fake below, so the fixture never touches a real workspace.
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddLogging();
        services.AddRoslynSentinelEnginesBasic();
        services.AddRoslynSentinelEnginesAdvanced();
        // CommentingEngine needs an ILlmClient, so CommentingTools resolves only with one. A fake stands in:
        // the real LmStudioClient needs an LLM model name at construction.
        services.AddSingleton<ILlmClient>(new FakeLlmClient());

        var allModes = new HashSet<string>(ToolClassRegistry.ModeToToolClasses.Keys, StringComparer.OrdinalIgnoreCase);
        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.AddRoslynSentinelToolsAdvanced(services, LegacyModeToolset.ForModes(allModes));
        // Registered after the tool surface: the last registration wins.
        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());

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
    public void IMethodExtractor_AndAsyncifyService_ShouldBeResolvable()
    {
        Assert.Multiple(() =>
        {
            Assert.That(_serviceProvider.GetService<IMethodExtractor>(), Is.Not.Null);
            Assert.That(_serviceProvider.GetService<AsyncifyService>(), Is.Not.Null);
        });
    }

    [Test]
    public void EveryAdvancedToolClass_ShouldBeResolvable()
    {
        var toolClasses = typeof(RoslynSentinel.Tools.Advanced.AsyncifyTools).Assembly.GetTypes()
            .Concat(typeof(RoslynSentinel.Tools.SubAgent.SubAgentTools).Assembly.GetTypes())
            .Where(t => t.IsClass && !t.IsAbstract && t.IsDefined(typeof(McpServerToolTypeAttribute), inherit: false))
            .ToArray();

        Assert.That(toolClasses, Does.Contain(typeof(RoslynSentinel.Tools.Advanced.AsyncifyTools)));
        Assert.Multiple(() =>
        {
            foreach (var type in toolClasses)
            {
                object? instance = null;
                Assert.DoesNotThrow(() => instance = _serviceProvider.GetService(type), $"Resolving {type.Name} threw.");
                Assert.That(instance, Is.Not.Null, $"{type.Name} did not resolve.");
            }
        });
    }
}
