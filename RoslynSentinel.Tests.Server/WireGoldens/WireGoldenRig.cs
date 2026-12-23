using System.IO.Pipelines;
using System.Reflection;
using System.Text.RegularExpressions;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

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
    /// A fresh, unique solution directory under the temp folder, padded so its JSON-escaped length (each backslash
    /// counts twice) is the same on every machine. A stored envelope carries the absolute solution directory, so its
    /// length sets sizeBytes/sizeChars and where the first page is cut; a machine-specific temp path would otherwise
    /// change the goldens. The pad sits in the folder name, so the temp prefix and the guid stay as they are.
    /// </summary>
    private static string FreshSolutionDir()
    {
        const int solutionDirJsonLength = 160;
        const string prefix = "roslynsentinel-wire-golden-";
        string temp = Path.GetTempPath();
        string guid = Guid.NewGuid().ToString("N");
        int tempJsonLength = temp.Length + temp.Count(c => c == '\\');
        int pad = solutionDirJsonLength - tempJsonLength - prefix.Length - guid.Length;
        Assert.That(pad, Is.GreaterThanOrEqualTo(0), "temp path '" + temp + "' is too long to pad the wire golden solution directory to " + solutionDirJsonLength + " JSON characters; point TMP/TEMP at a shorter folder");

        string solutionDir = Path.Combine(temp, prefix + new string('x', pad) + guid);
        // The largeresults file path adds 96 characters to the solution directory; keep it under the 260 limit.
        Assert.That(solutionDir.Length + 96, Is.LessThan(260), "the largeresults file path for '" + solutionDir + "' would exceed 260 characters; point TMP/TEMP at a shorter folder");
        return solutionDir;
    }

    /// <summary>
    /// Starts a rig: a fresh temp solution holding <paramref name="files"/>, the fake workspace (after
    /// <paramref name="configure"/> has set its failure state), and a client connected through the real pipeline.
    /// </summary>
    public static async Task<WireGoldenRig> StartAsync(string name, (string FileName, string Content)[] files, Action<FakeWorkspaceManager>? configure = null, bool echoOn = false, int? orientationThreshold = null, WireShapeKind? wireShape = null)
    {
        string solutionDir = FreshSolutionDir();
        Directory.CreateDirectory(Path.Combine(solutionDir, ProjectName));

        var fake = new FakeWorkspaceManager(WorkspaceAccess.ReadWrite, orientationThreshold);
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
        mcp.AddRoslynSentinelToolsBasic(services, LegacyModeToolset.ForModes(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Workspace" }));
        services.AddWorkspaceRoles(fake);
        services.AddSingleton(new ToolCallEchoSettings(echoOn));
        if (wireShape is not null)
        {
            services.AddSingleton(new WireShapeSettings(wireShape.Value));
        }

        // Test-only tools, registered through the same factory as production tools.
        foreach (Type toolType in new[] { typeof(WireGoldenThrowTool), typeof(WireGoldenHintTool), typeof(WireGoldenOversizeTool), typeof(RenderFactProbeTool) })
        {
            foreach (MethodInfo method in toolType.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (method.GetCustomAttribute<McpServerToolAttribute>() is null)
                {
                    continue;
                }

                MethodInfo captured = method;
                Type declaring = toolType;
                services.AddSingleton<McpServerTool>(sp => McpToolSchemaPatcher.CreateSentinelTool(captured, declaring, sp, null, useReplicatedFactory: true));
            }
        }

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
        // The golden format holds text blocks only; a structured or non-text response must be ported deliberately.
        Assert.That(result.StructuredContent, Is.Null, $"{Name}.{caseName}: structured content has no golden format");
        Assert.That(result.Content.All(block => block is TextContentBlock), Is.True, $"{Name}.{caseName}: a non-text content block has no golden format");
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
        // A rendered call inside a string escapes its path argument once more than JSON does; longest form first.
        s = Apply(s, Regex.Escape(dirJson.Replace("\\", "\\\\")), "<SOLUTIONDIR>");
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

/// <summary>Test-only tool that throws, so the exception path of the envelope is captured.</summary>
public static class WireGoldenThrowTool
{
    [McpServerTool(Name = "GoldenThrow")]
    public static Task<SentinelCallToolResult<object>> Throw(string reason) => throw new InvalidOperationException("probe failure: it's broken");
}

/// <summary>Test-only tool that succeeds and returns one response hint, so the hints field is captured.</summary>
public static class WireGoldenHintTool
{
    [McpServerTool(Name = "GoldenHint")]
    public static Task<SentinelCallToolResult<object>> Hint(string reason) => Task.FromResult(new SentinelCallToolResult<object>
    {
        IsError = false,
        SuccessData = "ok",
        Hints = [new ResponseHint(ResponseHintKind.Caveat, "golden hint")],
    });
}

/// <summary>Test-only tool whose dictionary of strings is oversize, so the marshaller cuts it on the fit path (omitted[]).</summary>
public static class WireGoldenOversizeTool
{
    [McpServerTool(Name = "GoldenOversize")]
    public static Task<SentinelCallToolResult<object>> Oversize(string reason)
    {
        var files = Enumerable.Range(1, 30).ToDictionary(i => $"File{i}", i => new string((char)('g' + (i % 20)), 1_000));
        return Task.FromResult(new SentinelCallToolResult<object> { IsError = false, SuccessData = new { contents = files } });
    }
}
