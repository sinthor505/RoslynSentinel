using ModelContextProtocol.Client;

using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tests.Harness;
using RoslynSentinel.Tools.SubAgent;

namespace RoslynSentinel.Tests.ModelEval;

/// <summary>
/// Checks the tool list each <see cref="ModelEvalToolSurfaces"/> option produces through a world built by
/// <see cref="ModelEvalMcpEnvironment.CreateAsync"/>. Not a live-model test: CreateAsync needs no LM Studio and no
/// ROSLYNSENTINEL_LLM_MODEL (the agent client is only registered, never called).
/// </summary>
[TestFixture]
public class ModelEvalToolSurfacesTests
{
    [Test]
    public async Task Basic_OffersExactlyEvalLean_NotWholeFileWriteOrAdvancedOnly()
    {
        var sampleDirectory = Path.Combine(
            TestContext.CurrentContext.WorkDirectory,
            "model-eval",
            TestContext.CurrentContext.Test.Name,
            DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));

        await using var environment = await ModelEvalMcpEnvironment.CreateAsync(
            sampleDirectory,
            restorePackages: false,
            beforeLoad: null,
            afterLoad: null,
            TestContext.CurrentContext.CancellationToken,
            configureToolSurface: ModelEvalToolSurfaces.Basic,
            loadSolution: false);

        var tools = await environment.Client.ListToolsAsync(cancellationToken: TestContext.CurrentContext.CancellationToken);
        var names = tools.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Tools.Advanced and Tools.SubAgent classes are registered only by AddRoslynSentinelToolsAdvanced, so none of their tools may appear.
        var advancedOnly = McpToolSchemaPatcher.DiscoverToolMethods([typeof(RoslynSentinel.Tools.Advanced.AsyncifyTools).Assembly, typeof(SubAgentTools).Assembly])
            .Select(t => t.ToolName)
            .Where(names.Contains)
            .ToList();

        TestContext.Out.WriteLine($"Basic surface offers {names.Count} tools: {string.Join(", ", names.Order(StringComparer.OrdinalIgnoreCase))}");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(names, Is.EquivalentTo(ModelEvalSurface.Resolve(ToolSurfaceNames.EvalLean).EnabledToolNames));
            Assert.That(names, Does.Not.Contain("WriteFile"));
            Assert.That(names, Does.Not.Contain("ApplyDiff"));
            Assert.That(advancedOnly, Is.Empty, "Tools.Advanced or Tools.SubAgent tools offered by the Basic surface");
        }
    }

    [Test]
    public async Task BasicWith_OffersEvalLeanPlusTheDeclaredAdditions()
    {
        var sampleDirectory = Path.Combine(
            TestContext.CurrentContext.WorkDirectory,
            "model-eval",
            TestContext.CurrentContext.Test.Name,
            DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));

        await using var environment = await ModelEvalMcpEnvironment.CreateAsync(
            sampleDirectory,
            restorePackages: false,
            beforeLoad: null,
            afterLoad: null,
            TestContext.CurrentContext.CancellationToken,
            configureToolSurface: ModelEvalToolSurfaces.BasicWith("ListAll"),
            loadSolution: false);

        var tools = await environment.Client.ListToolsAsync(cancellationToken: TestContext.CurrentContext.CancellationToken);

        Assert.That(
            tools.Select(t => t.Name),
            Is.EquivalentTo(ModelEvalSurface.Resolve(ToolSurfaceNames.EvalLean).EnabledToolNames.Append("ListAll")));
    }

    [Test]
    public async Task BorrowedFixture_IsUsedByTheEnvironmentAndNotDisposedWithIt()
    {
        var sampleDirectory = Path.Combine(
            TestContext.CurrentContext.WorkDirectory,
            "model-eval",
            TestContext.CurrentContext.Test.Name,
            DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));

        var fixture = new RoslynSentinel.Tests.TestSolutionFixture();
        try
        {
            var environment = await ModelEvalMcpEnvironment.CreateAsync(
                sampleDirectory,
                restorePackages: false,
                beforeLoad: null,
                afterLoad: null,
                TestContext.CurrentContext.CancellationToken,
                configureToolSurface: ModelEvalToolSurfaces.Basic,
                borrowedFixture: fixture,
                loadSolution: false);

            try
            {
                var tools = await environment.Client.ListToolsAsync(cancellationToken: TestContext.CurrentContext.CancellationToken);
                using (Assert.EnterMultipleScope())
                {
                    Assert.That(environment.Fixture, Is.SameAs(fixture));
                    Assert.That(tools.Select(t => t.Name), Does.Contain("ReadFile"));
                }
            }
            finally
            {
                await environment.DisposeAsync();
            }

            Assert.That(Directory.Exists(fixture.SolutionDirectory), Is.True, "a borrowed fixture must not be disposed with the environment");
        }
        finally
        {
            fixture.Dispose();
        }
    }
}
