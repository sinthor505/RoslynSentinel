// TagTestCategoriesTool' `framework` parameter is the closed TestCategoryFramework enum. These tests run the real MCP
// dispatch pipeline (McpClient over an in-process pipe transport, same host shape as SchemaDataTagOptionTests) and check
// (1) the EMITTED input schema lists the enum as string names (never integers) with default "Auto", and
// (2) how a wrong-case value is treated by the argument-validation filter. No solution load is needed; the one test that
// pins a success outcome seeds an in-memory solution.
using System.IO.Pipelines;
using System.Text.Json;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Server.Advanced;

using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class TestCategoryToolSchemaTests
{
    private static readonly HashSet<string> ActiveModes = new(StringComparer.OrdinalIgnoreCase) { "TestCategories" };

    private static async Task<T> WithClientAsync<T>(Func<McpClient, Task<T>> body, Solution? solution = null)
    {
        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();

        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
        services.AddSingleton(new ParameterSurface(ToolParameterSurfaceOptions.From(SchemaProfile.Full, [])));
        mcpBuilder.AddRoslynSentinelToolsBasic(services, LegacyModeToolset.ForModes(ActiveModes));

        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        using var host = hostBuilder.Build();
        if (solution is not null)
        {
            host.Services.GetRequiredService<IWorkspaceManager>().SetTestSolution(solution);
        }

        var hostRun = host.RunAsync();

        var clientTransport = new StreamClientTransport(
            serverInput: clientToServer.Writer.AsStream(),
            serverOutput: serverToClient.Reader.AsStream(),
            loggerFactory: NullLoggerFactory.Instance);

        await using var client = await McpClient.CreateAsync(clientTransport, cancellationToken: TestContext.CurrentContext.CancellationToken);
        var result = await body(client);

        await host.StopAsync();
        await hostRun;
        return result;
    }

    [Test]
    [Description("The emitted schema lists framework as the string names Auto, NUnit, XUnit, MSTest (not integers), default Auto")]
    public async Task EmittedSchema_FrameworkIsStringEnumOfNames()
    {
        var framework = await WithClientAsync(async client =>
        {
            var tools = await client.ListToolsAsync(cancellationToken: TestContext.CurrentContext.CancellationToken);
            var tool = tools.Single(t => t.Name == "TagTestCategories");
            return tool.ProtocolTool.InputSchema.GetProperty("properties").GetProperty("framework").Clone();
        });

        Assert.That(framework.GetProperty("type").ValueKind, Is.EqualTo(JsonValueKind.String).Or.EqualTo(JsonValueKind.Array));
        var names = framework.GetProperty("enum").EnumerateArray().ToList();
        Assert.That(names.All(n => n.ValueKind == JsonValueKind.String), Is.True, $"enum values must be strings: {framework.GetRawText()}");
        Assert.That(names.Select(n => n.GetString()), Is.EqualTo(new[] { "Auto", "NUnit", "XUnit", "MSTest" }));
        Assert.That(framework.GetRawText(), Does.Not.Contain("\"integer\""));
    }

    [Test]
    [Description("framework is optional in the schema (defaults to Auto), while targets stays required")]
    public async Task EmittedSchema_FrameworkIsNotRequired()
    {
        var required = await WithClientAsync(async client =>
        {
            var tools = await client.ListToolsAsync(cancellationToken: TestContext.CurrentContext.CancellationToken);
            var tool = tools.Single(t => t.Name == "TagTestCategories");
            return tool.ProtocolTool.InputSchema.GetProperty("required").EnumerateArray().Select(e => e.GetString()).ToList();
        });

        Assert.That(required, Does.Contain("targets"));
        Assert.That(required, Does.Not.Contain("framework"));
        Assert.That(required, Does.Not.Contain("applyProjects"));
    }

    [Test]
    [Description("applyProjects is emitted as an optional parameter so subset edits do not need testScope")]
    public async Task EmittedSchema_ApplyProjectsIsAnOptionalParameter()
    {
        var (names, required) = await WithClientAsync(async client =>
        {
            var tools = await client.ListToolsAsync(cancellationToken: TestContext.CurrentContext.CancellationToken);
            var schema = tools.Single(t => t.Name == "TagTestCategories").ProtocolTool.InputSchema;
            return (
                schema.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToList(),
                schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()).ToList());
        });

        Assert.That(names, Does.Contain("applyProjects"));
        Assert.That(names, Does.Contain("testScope"));
        Assert.That(required, Does.Not.Contain("applyProjects"));
    }

    private static async Task<(bool IsError, string Text)> CallWithFrameworkAsync(string framework, Solution? solution = null)
    {
        return await WithClientAsync(async client =>
        {
            var result = await client.CallToolAsync(
                "TagTestCategories",
                new Dictionary<string, object?>
                {
                    ["reason"] = "checking how the framework enum value binds",
                    ["targets"] = "Targets",
                    ["framework"] = framework,
                },
                cancellationToken: TestContext.CurrentContext.CancellationToken);
            var text = string.Join("\n", result.Content.OfType<TextContentBlock>().Select(c => c.Text));
            return (result.IsError == true, text);
        }, solution);
    }

    // A "Targets" project without NUnit references (so it is not classified as a test project) and a test project that uses it.
    private static Solution BuildSolution()
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var targets = new AdhocWorkspace().CurrentSolution
            .AddProject("Targets", "Targets", LanguageNames.CSharp)
            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .AddMetadataReferences(references
                .Where(p => !Path.GetFileName(p).StartsWith("nunit.", StringComparison.OrdinalIgnoreCase))
                .Select(p => MetadataReference.CreateFromFile(p)))
            .AddDocument("Targets.cs", SourceText.From("namespace Targets { public class Alpha { public void Run() { } } }"), filePath: @"C:\fake\Targets\Targets.cs")
            .Project;

        return targets.Solution
            .AddProject("Fixtures", "Fixtures", LanguageNames.CSharp)
            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .AddMetadataReferences(references.Select(p => MetadataReference.CreateFromFile(p)))
            .AddProjectReference(new ProjectReference(targets.Id))
            .AddDocument("Tests.cs", SourceText.From("using NUnit.Framework; [TestFixture] public class Drawer { [Test] public void T1() { new Targets.Alpha().Run(); } }"), filePath: @"C:\fake\Fixtures\Tests.cs")
            .Project.Solution;
    }

    [Test]
    [Description("An exact enum name reaches the tool body (no binding or validation error about framework)")]
    public async Task Call_WithExactEnumName_PassesValidation()
    {
        var (isError, text) = await CallWithFrameworkAsync("NUnit", BuildSolution());

        Assert.That(text, Does.Not.Contain("not a valid value for parameter 'framework'"));
        Assert.That(isError, Is.False, text);
    }

    [Test]
    [Description("A wrong-case enum value with exactly one case-insensitive match is repaired and the repair is reported")]
    public async Task Call_WithWrongCaseName_IsRepairedAndReported()
    {
        var (isError, text) = await CallWithFrameworkAsync("nunit");

        Assert.That(text, Does.Contain("'nunit' -> 'NUnit'"));
        Assert.That(text, Does.Contain("it was treated as 'NUnit'"));
    }

    [Test]
    [Description("A name outside the enum is rejected before the tool runs, listing the valid values")]
    public async Task Call_WithUnknownName_IsRejectedListingValidValues()
    {
        var (isError, text) = await CallWithFrameworkAsync("junit");

        Assert.That(isError, Is.True, text);
        Assert.That(text, Does.Contain("not a valid value for parameter 'framework'"));
        Assert.That(text, Does.Contain("Auto, NUnit, XUnit, MSTest"));
    }
}
