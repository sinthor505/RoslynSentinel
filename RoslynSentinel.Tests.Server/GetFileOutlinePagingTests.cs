using System.IO.Pipelines;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[NonParallelizable] // flips the process-wide ROSLYNSENTINEL_RESULT_MARSHALLER env var in SetUp/TearDown
public class GetFileOutlinePagingTests
{
    // The marshaller is registered only when the mode is not off at host build, so this fixture always runs mode on: the outline
    // of a file with two large classes must page by member through the largeResult pointer.
    private const int MembersPerType = 200;
    private const int PageCap = 100;
    private const string SeedRelativePath = "ContosoOrders.Core/OutlineBigClasses.cs";

    private string? _previousMarshallerMode;

    private IHost _host = null!;
    private McpClient _client = null!;

    private static readonly HashSet<string> ActiveModes = new(StringComparer.OrdinalIgnoreCase) { "Workspace" };

    [SetUp]
    public async Task SetUp()
    {
        _previousMarshallerMode = Environment.GetEnvironmentVariable(RoslynSentinel.Common.ResultMarshallerOptions.EnvVarName);
        Environment.SetEnvironmentVariable(RoslynSentinel.Common.ResultMarshallerOptions.EnvVarName, "on");
        // Per-test temp directory standing in for the solution directory; no MSBuild load, no sample copy.
        _solutionDirectory = Path.Combine(Path.GetTempPath(), "GetFileOutlinePagingTests_" + Guid.NewGuid().ToString("N"));
        var projectDirectory = Path.Combine(_solutionDirectory, "ContosoOrders.Core");
        Directory.CreateDirectory(projectDirectory);

        // Two classes of MembersPerType one-line methods each: the GetFileOutline response is well over the Default inline budget.
        var bigOne = Enumerable.Range(0, MembersPerType).Select(i => $"    public void BigOneM{i}() {{ }}");
        var bigTwo = Enumerable.Range(0, MembersPerType).Select(i => $"    public void BigTwoM{i}() {{ }}");
        var source = "namespace ContosoOrders.Core;" + Environment.NewLine +
                     "public class BigOne" + Environment.NewLine +
                     "{" + Environment.NewLine +
                     string.Join(Environment.NewLine, bigOne) + Environment.NewLine +
                     "}" + Environment.NewLine +
                     "public class BigTwo" + Environment.NewLine +
                     "{" + Environment.NewLine +
                     string.Join(Environment.NewLine, bigTwo) + Environment.NewLine +
                     "}" + Environment.NewLine;

        var seededPath = Path.Combine(_solutionDirectory, SeedRelativePath);
        File.WriteAllText(seededPath, source);

        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();

        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
        mcpBuilder.AddRoslynSentinelToolsBasic(services, ActiveModes);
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

    private string _solutionDirectory = null!;

    [TearDown]
    public async Task TearDown()
    {
        await _client.DisposeAsync();
        await _host.StopAsync();
        _host.Dispose();
        try
        {
            Directory.Delete(_solutionDirectory, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort temp cleanup; a lingering handle must not fail the test.
        }
        Environment.SetEnvironmentVariable(RoslynSentinel.Common.ResultMarshallerOptions.EnvVarName, _previousMarshallerMode);
    }

    // Collects the member names of every type row in a types array (page 1 under successData, later pages under envelope.successData).
    private static void CollectMemberNames(JsonElement types, List<string> names)
    {
        foreach (var type in types.EnumerateArray())
        {
            if (type.TryGetProperty("members", out var members) && members.ValueKind == JsonValueKind.Array)
            {
                foreach (var member in members.EnumerateArray())
                {
                    names.Add(member.GetProperty("name").GetString()!);
                }
            }
        }
    }

    [Test]
    public async Task TwoLargeClassesOutline_PagesByMember_AndGetLargeResultReturnsTheRest_ModeOn()
    {
        var cancellationToken = TestContext.CurrentContext.CancellationToken;
        var seededPath = Path.Combine(_solutionDirectory, SeedRelativePath);

        var outlineResult = await _client.CallToolAsync(
            "GetFileOutline",
            new Dictionary<string, object?> { ["reason"] = "test message", ["filePath"] = seededPath }!,
            cancellationToken: cancellationToken);
        Assert.That(outlineResult.IsError, Is.Not.True, "GetFileOutline on the seeded two-class file must succeed.");

        var blocks = outlineResult.Content.OfType<TextContentBlock>().ToList();
        Assert.That(blocks, Has.Count.EqualTo(1), "A paged outline must arrive as a single JSON text block.");

        using var firstDoc = JsonDocument.Parse(blocks[0].Text);
        var firstPage = firstDoc.RootElement;
        Assert.That(firstPage.TryGetProperty("largeResult", out var pointer), Is.True,
            $"The outline exceeds the inline budget, so page 1 must carry a largeResult pointer. Got: {blocks[0].Text}");
        var resultId = pointer.GetProperty("resultId").GetString();
        Assert.That(resultId, Is.Not.Null.And.Not.Empty);
        Assert.That(pointer.GetProperty("nextOffset").ValueKind, Is.Not.EqualTo(JsonValueKind.Null),
            $"Page 1 must name the next offset to fetch. Got: {blocks[0].Text}");
        int? nextOffset = pointer.GetProperty("nextOffset").GetInt32();

        var pageTypes = firstPage.GetProperty("successData").GetProperty("types");
        var typeRows = pageTypes.EnumerateArray()
            .ToDictionary(t => t.GetProperty("name").GetString()!, t => t.GetProperty("memberCount").GetInt32());
        Assert.That(typeRows, Does.ContainKey("BigOne"), $"Page 1 must list the BigOne type row. Got: {blocks[0].Text}");
        Assert.That(typeRows, Does.ContainKey("BigTwo"), $"Page 1 must list the BigTwo type row. Got: {blocks[0].Text}");
        Assert.That(typeRows["BigOne"], Is.EqualTo(MembersPerType));
        Assert.That(typeRows["BigTwo"], Is.EqualTo(MembersPerType));

        var memberNames = new List<string>();
        CollectMemberNames(pageTypes, memberNames);

        // Page to the end through GetLargeResult, following nextOffset until it is absent.
        var paths = new List<string>();
        var pageCount = 1;
        while (nextOffset is not null)
        {
            var page = await _client.CallToolAsync(
                "GetLargeResult",
                new Dictionary<string, object?> { ["reason"] = "test message", ["resultId"] = resultId, ["offset"] = nextOffset.Value }!,
                cancellationToken: cancellationToken);
            Assert.That(page.IsError, Is.Not.True);

            var pageBlocks = page.Content.OfType<TextContentBlock>().ToList();
            Assert.That(pageBlocks, Has.Count.EqualTo(1));
            using var pageDoc = JsonDocument.Parse(pageBlocks[0].Text);
            var data = pageDoc.RootElement.GetProperty("successData");

            paths.Add(data.GetProperty("path").GetString()!);
            var envelopeTypes = data.GetProperty("envelope").GetProperty("successData").GetProperty("types");
            CollectMemberNames(envelopeTypes, memberNames);

            nextOffset = data.TryGetProperty("nextOffset", out var next) && next.ValueKind != JsonValueKind.Null
                ? next.GetInt32()
                : null;
            pageCount++;
            Assert.That(pageCount, Is.LessThan(PageCap), "Paging should terminate; too many pages indicates a broken offset/hasMore computation.");
        }

        Assert.That(pageCount, Is.GreaterThan(1), "Two 200-member classes must need more than one page.");
        Assert.That(paths, Does.Contain(string.Format(OutlineGrouper.TypesMembersPathTemplate, "*")),
            "A later page must page the members across all type rows, not a literal type index.");

        var expected = Enumerable.Range(0, MembersPerType).Select(i => $"BigOneM{i}")
            .Concat(Enumerable.Range(0, MembersPerType).Select(i => $"BigTwoM{i}"))
            .ToList();
        Assert.That(memberNames, Is.EquivalentTo(expected),
            "Every member of both classes must appear exactly once across page 1 and the GetLargeResult pages.");
    }
}
