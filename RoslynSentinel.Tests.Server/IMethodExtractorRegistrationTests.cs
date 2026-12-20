using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Server;

using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Services.Advanced.Asyncify;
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
        services.AddRoslynSentinelEnginesAdvanced();

        var allModes = new HashSet<string>(ToolClassRegistry.ModeToToolClasses.Keys, StringComparer.OrdinalIgnoreCase);
        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.AddRoslynSentinelToolsAdvanced(services, allModes);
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
}
