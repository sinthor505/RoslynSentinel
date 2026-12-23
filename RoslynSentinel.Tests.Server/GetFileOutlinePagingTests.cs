using System.IO.Pipelines;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[NonParallelizable] // flips the process-wide ROSLYNSENTINEL_RESULT_MARSHALLER env var in SetUp/TearDown
public class GetFileOutlinePagingTests
{
    // The marshaller is registered only when the mode is not off at host build, so this fixture always runs mode on.
    // OversizeMembers makes one type larger than a page; MidSizeMembers makes a type that fits a page while two do not.
    private const int OversizeMembers = 400;
    private const int MidSizeMembers = 170;
    private const int PageCap = 100;
    private const string SeedRelativePath = "ContosoOrders.Core/OutlineBigClasses.cs";

    private string? _previousMarshallerMode;
    private string _solutionDirectory = null!;

    private IHost? _host;
    private McpClient? _client;

    private static readonly HashSet<string> ActiveModes = new(StringComparer.OrdinalIgnoreCase) { "Workspace" };

    [SetUp]
    public void SetUp()
    {
        _previousMarshallerMode = Environment.GetEnvironmentVariable(RoslynSentinel.Server.Advanced.Delivery.ResultMarshallerOptions.EnvVarName);
        Environment.SetEnvironmentVariable(RoslynSentinel.Server.Advanced.Delivery.ResultMarshallerOptions.EnvVarName, "on");
        // Per-test temp directory standing in for the solution directory; no MSBuild load, no sample copy.
        _solutionDirectory = Path.Combine(Path.GetTempPath(), "GetFileOutlinePagingTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_solutionDirectory, "ContosoOrders.Core"));
    }

    [TearDown]
    public async Task TearDown()
    {
        if (_client is not null)
        {
            await _client.DisposeAsync();
            _client = null;
        }
        if (_host is not null)
        {
            await _host.StopAsync();
            _host.Dispose();
            _host = null;
        }
        try
        {
            Directory.Delete(_solutionDirectory, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort temp cleanup; a lingering handle must not fail the test.
        }
        Environment.SetEnvironmentVariable(RoslynSentinel.Server.Advanced.Delivery.ResultMarshallerOptions.EnvVarName, _previousMarshallerMode);
    }

    // Seeds one file with the given classes of one-line methods and starts an in-process server and client over it.
    private async Task StartAsync(params (string ClassName, int Members)[] classes)
    {
        var projectDirectory = Path.Combine(_solutionDirectory, "ContosoOrders.Core");
        var source = "namespace ContosoOrders.Core;" + Environment.NewLine +
                     string.Concat(classes.Select(c =>
                         "public class " + c.ClassName + Environment.NewLine +
                         "{" + Environment.NewLine +
                         string.Join(Environment.NewLine, MethodNames(c.ClassName, c.Members).Select(n => $"    public void {n}() {{ }}")) + Environment.NewLine +
                         "}" + Environment.NewLine));

        var seededPath = Path.Combine(_solutionDirectory, SeedRelativePath);
        File.WriteAllText(seededPath, source);

        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();

        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
        mcpBuilder.AddRoslynSentinelToolsBasic(services, LegacyModeToolset.ForModes(ActiveModes));
        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        _host = hostBuilder.Build();
        var workspaceManager = _host.Services.GetRequiredService<IWorkspaceManager>();
        workspaceManager.SolutionPath = Path.Combine(_solutionDirectory, "ContosoOrders.sln");
        workspaceManager.SetTestSolution(RoslynSentinel.Tests.TestSolutionBuilder.CreateSolutionWithProject(
            "ContosoOrders.Core", Path.Combine(projectDirectory, "ContosoOrders.Core.csproj"),
            new[] { ("OutlineBigClasses.cs", source, seededPath) }));
        _ = _host.RunAsync();

        var clientTransport = new StreamClientTransport(
            serverInput: clientToServer.Writer.AsStream(),
            serverOutput: serverToClient.Reader.AsStream(),
            loggerFactory: NullLoggerFactory.Instance);

        _client = await McpClient.CreateAsync(clientTransport, cancellationToken: TestContext.CurrentContext.CancellationToken);
    }

    private static IEnumerable<string> MethodNames(string className, int count) =>
        Enumerable.Range(0, count).Select(i => $"{className}M{i}");

    private async Task<JsonElement> CallJsonAsync(string toolName, Dictionary<string, object?> arguments)
    {
        var result = await _client!.CallToolAsync(toolName, arguments!, cancellationToken: TestContext.CurrentContext.CancellationToken);
        Assert.That(result.IsError, Is.Not.True);

        var blocks = result.Content.OfType<TextContentBlock>().ToList();
        Assert.That(blocks, Has.Count.EqualTo(1), "A paged result must arrive as a single JSON text block.");

        using var document = JsonDocument.Parse(blocks[0].Text);
        return document.RootElement.Clone();
    }

    // Page 1 of the outline plus every later GetLargeResult page payload, following nextOffset until it is absent.
    private async Task<(JsonElement FirstPage, List<JsonElement> LaterPages)> ReadOutlinePagesAsync()
    {
        var firstPage = await CallJsonAsync(
            "GetFileOutline",
            new Dictionary<string, object?> { ["reason"] = "test message", ["filePath"] = Path.Combine(_solutionDirectory, SeedRelativePath) });
        var pointer = firstPage.GetProperty("largeResult");
        var resultId = pointer.GetProperty("resultId").GetString();
        int? nextOffset = NextOffsetOf(pointer);

        var laterPages = new List<JsonElement>();
        while (nextOffset is not null)
        {
            var page = await CallJsonAsync(
                "GetLargeResult",
                new Dictionary<string, object?> { ["reason"] = "test message", ["resultId"] = resultId, ["offset"] = nextOffset.Value });
            var data = page.GetProperty("successData");
            laterPages.Add(data);
            nextOffset = NextOffsetOf(data);
            Assert.That(laterPages, Has.Count.LessThan(PageCap), "Paging should terminate.");
        }

        return (firstPage, laterPages);
    }

    private static int? NextOffsetOf(JsonElement element) =>
        element.TryGetProperty("nextOffset", out var next) && next.ValueKind != JsonValueKind.Null ? next.GetInt32() : null;

    private static JsonElement TypesOfLaterPage(JsonElement pageData) =>
        pageData.GetProperty("envelope").GetProperty("successData").GetProperty("types");

    private static List<string> MemberNamesOf(JsonElement types) =>
        types.EnumerateArray()
            .SelectMany(type => type.TryGetProperty("members", out var members) && members.ValueKind == JsonValueKind.Array
                ? members.EnumerateArray().Select(member => member.GetProperty("name").GetString()!).ToList()
                : [])
            .ToList();

    [Test]
    public async Task SingleOversizeType_PagesMembers()
    {
        await StartAsync(("BigOne", OversizeMembers));

        var (firstPage, laterPages) = await ReadOutlinePagesAsync();

        var pointer = firstPage.GetProperty("largeResult");
        var firstNames = MemberNamesOf(firstPage.GetProperty("successData").GetProperty("types"));
        Assert.That(pointer.GetProperty("returned").GetInt32(), Is.EqualTo(firstNames.Count));
        Assert.That(laterPages, Is.Not.Empty);

        var memberNames = new List<string>(firstNames);
        foreach (var page in laterPages)
        {
            Assert.That(page.GetProperty("path").GetString(), Is.EqualTo("successData.types[0].members"));
            Assert.That(page.GetProperty("total").GetInt32(), Is.EqualTo(OversizeMembers));
            Assert.That(page.GetProperty("offset").GetInt32(), Is.EqualTo(memberNames.Count));
            var pageNames = MemberNamesOf(TypesOfLaterPage(page));
            Assert.That(page.GetProperty("returned").GetInt32(), Is.EqualTo(pageNames.Count));
            memberNames.AddRange(pageNames);
        }

        Assert.That(memberNames, Is.EqualTo(MethodNames("BigOne", OversizeMembers).ToList()));
    }

    [Test]
    public async Task TwoMidSizeTypes_PageByType()
    {
        await StartAsync(("BigOne", MidSizeMembers), ("BigTwo", MidSizeMembers));

        var (firstPage, laterPages) = await ReadOutlinePagesAsync();

        var pointer = firstPage.GetProperty("largeResult");
        Assert.That(pointer.GetProperty("returned").GetInt32(), Is.EqualTo(1));
        var firstTypes = firstPage.GetProperty("successData").GetProperty("types");
        Assert.That(firstTypes.GetArrayLength(), Is.EqualTo(1));
        Assert.That(MemberNamesOf(firstTypes), Is.EqualTo(MethodNames("BigOne", MidSizeMembers).ToList()));

        Assert.That(laterPages, Has.Count.EqualTo(1));
        var page = laterPages[0];
        Assert.That(page.GetProperty("path").GetString(), Is.EqualTo("successData.types"));
        Assert.That(page.GetProperty("total").GetInt32(), Is.EqualTo(2));
        Assert.That(page.GetProperty("offset").GetInt32(), Is.EqualTo(1));
        Assert.That(page.GetProperty("returned").GetInt32(), Is.EqualTo(1));
        var laterTypes = TypesOfLaterPage(page);
        Assert.That(laterTypes.GetArrayLength(), Is.EqualTo(1));
        Assert.That(MemberNamesOf(laterTypes), Is.EqualTo(MethodNames("BigTwo", MidSizeMembers).ToList()));
    }
}
