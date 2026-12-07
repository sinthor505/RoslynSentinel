using System.IO.Pipelines;
using System.Text.RegularExpressions;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using RoslynSentinel.Common;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Server;

/// <summary>One tool call as the client received it: the protocol flag and the text content blocks.</summary>
internal sealed record WireCapture(string Rig, string Case, bool? IsError, IReadOnlyList<string> Blocks)
{
    /// <summary>The golden file stem: rig and case joined by a dot.</summary>
    public string GoldenName => $"{Rig}.{Case}";
}

/// <summary>
/// An in-process server on paired pipes, with the real call filters and marshaller, over a
/// <see cref="FakeWorkspaceManager"/> whose solution lives in a fresh temp directory. Each call's response is
/// captured and rendered in the golden format by <see cref="Render"/>.
/// </summary>
internal sealed class WireGoldenRig : IAsyncDisposable
{
    private const string ProjectName = "Contoso.Core";

    private readonly List<WireCapture> captures = new();
    private readonly IHost host;
    private readonly McpClient client;

    private WireGoldenRig(string name, string solutionDir, FakeWorkspaceManager fake, IHost host, McpClient client)
    {
        Name = name;
        SolutionDir = solutionDir;
        Fake = fake;
        this.host = host;
        this.client = client;
    }

    public string Name { get; }

    public string SolutionDir { get; }

    public FakeWorkspaceManager Fake { get; }

    public IReadOnlyList<WireCapture> Captures => captures;

    /// <summary>Absolute path of a document of the test solution.</summary>
    public string DocumentPath(string fileName) => Path.Combine(SolutionDir, ProjectName, fileName);

    /// <summary>
    /// Starts a rig: a fresh temp solution holding <paramref name="files"/>, the fake workspace (after
    /// <paramref name="configure"/> has set its failure state), and a client connected through the real pipeline.
    /// </summary>
    public static async Task<WireGoldenRig> StartAsync(string name, (string FileName, string Content)[] files, Action<FakeWorkspaceManager>? configure = null)
    {
        string solutionDir = Path.Combine(Path.GetTempPath(), "roslynsentinel-wire-golden-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(solutionDir, ProjectName));

        var fake = new FakeWorkspaceManager(WorkspaceAccess.ReadWrite);
        fake.SolutionPath = Path.Combine(solutionDir, "Golden.sln");
        var documents = files
            .Select(f => (f.FileName, f.Content, Path.Combine(solutionDir, ProjectName, f.FileName)))
            .ToArray();
        fake.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(
            ProjectName, Path.Combine(solutionDir, ProjectName, ProjectName + ".csproj"), documents));
        configure?.Invoke(fake);

        var clientToServer = new Pipe();
        var serverToClient = new Pipe();
        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();
        var mcp = services.AddMcpServer();
        mcp.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
        // The obsolete mode overload, as the neighbouring Tests.Server fixtures call it (CS0618 is expected).
        mcp.AddRoslynSentinelToolsBasic(services, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Workspace" });
        services.AddWorkspaceRoles(fake);
        services.AddSingleton(new ToolCallEchoSettings(false));

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        var host = hostBuilder.Build();
        _ = host.RunAsync();

        var transport = new StreamClientTransport(clientToServer.Writer.AsStream(), serverToClient.Reader.AsStream(), loggerFactory: NullLoggerFactory.Instance);
        var client = await McpClient.CreateAsync(transport, cancellationToken: TestContext.CurrentContext.CancellationToken);
        return new WireGoldenRig(name, solutionDir, fake, host, client);
    }

    /// <summary>Calls a tool and records its response under <c>{rig}.{caseName}</c>.</summary>
    public async Task<WireCapture> CallAsync(string caseName, string tool, Dictionary<string, object?> arguments)
    {
        arguments["reason"] = "wire golden capture";
        var result = await client.CallToolAsync(tool, arguments, cancellationToken: TestContext.CurrentContext.CancellationToken);
        var blocks = result.Content.OfType<TextContentBlock>().Select(block => block.Text).ToList();
        var capture = new WireCapture(Name, caseName, result.IsError, blocks);
        captures.Add(capture);
        return capture;
    }

    public async ValueTask DisposeAsync()
    {
        await client.DisposeAsync();
        await host.StopAsync();
        host.Dispose();
        Directory.Delete(SolutionDir, recursive: true);
    }

    /// <summary>
    /// The golden text of a capture: the protocol flag (<c>null</c> when the protocol omitted it), then the
    /// normalized text blocks separated by a line <c>&lt;&lt;BLOCK&gt;&gt;</c>, then a final newline.
    /// </summary>
    public static string Render(WireCapture capture, string solutionDir)
    {
        string flag = capture.IsError is null ? "null" : capture.IsError.Value ? "true" : "false";
        string body = string.Join("\n<<BLOCK>>\n", capture.Blocks.Select(block => Normalize(block, solutionDir)));
        return $"isError={flag}\n{body}\n";
    }

    /// <summary>
    /// Replaces the values that differ per run or per machine: the solution directory (raw, JSON-escaped and
    /// forward-slash forms), tool call ids, file guids, timestamps, change ids and the JSON path separator.
    /// </summary>
    public static string Normalize(string text, string solutionDir)
    {
        string dirJson = solutionDir.Replace("\\", "\\\\");
        string dirFwd = solutionDir.Replace('\\', '/');
        string s = text;
        s = Apply(s, Regex.Escape(dirJson), "<SOLUTIONDIR>");
        s = Apply(s, Regex.Escape(solutionDir), "<SOLUTIONDIR>");
        s = Apply(s, Regex.Escape(dirFwd), "<SOLUTIONDIR>");
        s = Apply(s, "\"toolCallId\":\"[0-9a-f]{12}\"", "\"toolCallId\":\"<ID>\"");
        s = Apply(s, "[0-9a-f]{32}", "<GUID32>");
        s = Apply(s, "\\d{8}T\\d{6}Z", "<TS8>");
        s = Apply(s, "20\\d\\d-\\d\\d-\\d\\dT[0-9:.]+Z?", "<TS>");
        s = Apply(s, "(changeId\":\")[0-9a-f]{8}", "$1<CHG>");
        s = Apply(s, "(changeId: \\\\\")[0-9a-f]{8}", "$1<CHG>");
        s = Apply(s, "(?<=[A-Za-z0-9_.>])\\\\\\\\(?=[A-Za-z0-9_.])", "/");
        return s;
    }

    private static string Apply(string text, string pattern, string replacement) =>
        Regex.Replace(text, pattern, replacement, RegexOptions.CultureInvariant);
}
