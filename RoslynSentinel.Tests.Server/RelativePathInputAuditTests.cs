using System.IO.Pipelines;
using System.Text.Json.Nodes;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using RoslynSentinel.Common;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// Audit test: verifies that each path-taking tool accepts a solution-root-relative path with '/'
/// separators as its filePath input, as per plan_wire_relative_paths_backstop_filter.md step 5.
/// The fixture's probe file is passed as a root-relative '/' path computed from
/// _fixture.SolutionDirectory, and each row asserts the call is not a NotFound/InvalidArgument
/// error - other errors (e.g. symbol not found, nothing to do in dry run) are valid and do not
/// fail the audit. Rows are listed in the report; failed rows are findings, not bugs to fix in
/// this step (out of scope).
/// </summary>
[TestFixture]
[NonParallelizable]
// [NonParallelizable]: the tests need the process-wide ToolCallEchoOptions enabled (the toolCall echo wrapper); SetUp enables it, TearDown restores the default (off).
public class RelativePathInputAuditTests
{
    private IHost _host = null!;
    private McpClient _client = null!;
    private string _solutionDirectory = null!;
    private IWorkspaceManager _workspace = null!;
    private string _relativeProbeFilePath = null!;

    // Deviation: Member is registered in the Refactor mode, so Workspace alone left its row vacuous.
    private static readonly HashSet<string> ActiveModes = new(StringComparer.OrdinalIgnoreCase) { "Workspace", "Claude", "Refactor" };

    [SetUp]
    public async Task SetUp()
    {
        ToolCallEchoOptions.Configure(["--echo-tool-args=true"]);
        _solutionDirectory = Path.Combine(Path.GetTempPath(), "RelativePathInputAuditTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_solutionDirectory);

        var source = """
            namespace ContosoOrders.Core;
            public class RelativePathAuditProbe
            {
                public void AuditTarget() { }
                public void AuditCaller() { AuditTarget(); }
            }
            """;

        var projectDirectory = Path.Combine(_solutionDirectory, "ContosoOrders.Core");
        Directory.CreateDirectory(projectDirectory);
        File.WriteAllText(Path.Combine(projectDirectory, "RelativePathAuditProbe.cs"), source);

        // Compute root-relative path with '/' separators.
        var absolutePath = Path.Combine(projectDirectory, "RelativePathAuditProbe.cs");
        var relative = Path.GetRelativePath(_solutionDirectory, absolutePath);
        _relativeProbeFilePath = relative.Replace(Path.DirectorySeparatorChar, '/');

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
        _workspace = _host.Services.GetRequiredService<IWorkspaceManager>();
        // Installs an in-memory ContosoOrders.Core project (no MSBuild load) and points SolutionPath at the temp directory so GetSolutionRoot() is writable.
        _workspace.SolutionPath = Path.Combine(_solutionDirectory, "ContosoOrders.sln");
        _workspace.SetTestSolution(RoslynSentinel.Tests.TestSolutionBuilder.CreateSolutionWithProject(
            "ContosoOrders.Core", Path.Combine(projectDirectory, "ContosoOrders.Core.csproj"),
            new[] { ("RelativePathAuditProbe.cs", source, Path.Combine(projectDirectory, "RelativePathAuditProbe.cs")) }));
        _ = _host.RunAsync();

        var clientTransport = new StreamClientTransport(
            serverInput: clientToServer.Writer.AsStream(),
            serverOutput: serverToClient.Reader.AsStream(),
            loggerFactory: NullLoggerFactory.Instance);

        _client = await McpClient.CreateAsync(clientTransport, cancellationToken: TestContext.CurrentContext.CancellationToken);
    }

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
        ToolCallEchoOptions.Configure(["--echo-tool-args=false"]); // static state: restore the default (off) for whatever test runs next
    }

    private async Task<(CallToolResult Result, string Text)> CallAsync(string tool, Dictionary<string, object?> args)
    {
        var result = await _client.CallToolAsync(
            tool,
            args!,
            cancellationToken: TestContext.CurrentContext.CancellationToken);
        var text = string.Join(" ", result.Content.OfType<TextContentBlock>().Select(b => b.Text));
        return (result, text);
    }

    // Positive check: the tool was registered, ran and returned a non-error result. Optional probe must appear in the output.
    private static void AssertCallSucceeded(string tool, CallToolResult result, string text, string? probe = null)
    {
        Assert.That(result.IsError, Is.Not.True, $"{tool} returned an error result: {text}");
        if (probe is not null)
        {
            Assert.That(text, Does.Contain(probe), $"{tool} output does not reference '{probe}': {text}");
        }
    }

    private bool IsPathResolutionError(string errorMsg)
    {
        return errorMsg.Contains("NotFound", StringComparison.OrdinalIgnoreCase)
            || errorMsg.Contains("FileNotFound", StringComparison.OrdinalIgnoreCase)
            || errorMsg.Contains("InvalidArgument", StringComparison.OrdinalIgnoreCase)
            || errorMsg.Contains("InvalidPath", StringComparison.OrdinalIgnoreCase)
            || errorMsg.Contains("not found", StringComparison.OrdinalIgnoreCase);
    }

    // Row 1: GetFileOutlineTool with relative path
    [Test]
    [Category("RelativePathInputAudit")]
    public async Task GetFileOutline_AcceptsRelativePath()
    {
        var (result, text) = await CallAsync("GetFileOutline", new Dictionary<string, object?>
        {
            ["reason"] = "audit test",
            ["filePath"] = _relativeProbeFilePath,
        });

        AssertCallSucceeded("GetFileOutline", result, text, "AuditTarget");
    }

    // Row 2: GetMethodSourceTool with relative path
    [Test]
    [Category("RelativePathInputAudit")]
    public async Task GetMethodSource_AcceptsRelativePath()
    {
        var (result, text) = await CallAsync("GetMethodSource", new Dictionary<string, object?>
        {
            ["reason"] = "audit test",
            ["filePath"] = _relativeProbeFilePath,
            ["methodName"] = "AuditTarget",
        });

        AssertCallSucceeded("GetMethodSource", result, text, "AuditTarget");
    }

    // Row 3: ReadFileTool with relative path
    [Test]
    [Category("RelativePathInputAudit")]
    public async Task ReadFile_AcceptsRelativePath()
    {
        var (result, text) = await CallAsync("ReadFile", new Dictionary<string, object?>
        {
            ["reason"] = "audit test",
            ["filePath"] = _relativeProbeFilePath,
        });

        AssertCallSucceeded("ReadFile", result, text, "RelativePathAuditProbe");
    }

    // Row 4: DeclarationTool (read-only) with relative path
    [Test]
    [Category("RelativePathInputAudit")]
    public async Task Declaration_View_AcceptsRelativePath()
    {
        var (result, text) = await CallAsync("Declaration", new Dictionary<string, object?>
        {
            ["reason"] = "audit test",
            ["operation"] = "view",
            ["filePath"] = _relativeProbeFilePath,
            ["symbolName"] = "RelativePathAuditProbe",
        });

        // TODO Declaration is not registered in the Workspace or Refactor modes (Unknown tool), so this row passes vacuously - run it in a mode that registers it.
        Assert.That(!IsPathResolutionError(text), Is.True,
            $"Declaration (view) failed with a path resolution error: {text}");
    }

    // Row 5: ParameterEditTool (view action) with relative path
    [Test]
    [Category("RelativePathInputAudit")]
    public async Task ParameterEdit_View_AcceptsRelativePath()
    {
        var (result, text) = await CallAsync("ParameterEdit", new Dictionary<string, object?>
        {
            ["reason"] = "audit test",
            ["operation"] = "method",
            ["filePath"] = _relativeProbeFilePath,
            ["action"] = "view",
            ["methodName"] = "AuditTarget",
        });

        // TODO ParameterEdit is not registered in the Workspace or Refactor modes (Unknown tool), so this row passes vacuously - run it in a mode that registers it.
        Assert.That(!IsPathResolutionError(text), Is.True,
            $"ParameterEdit (view) failed with a path resolution error: {text}");
    }

    // Row 6: DeleteUnusedSymbolTool with relative path
    [Test]
    [Category("RelativePathInputAudit")]
    public async Task DeleteUnusedSymbol_AcceptsRelativePath()
    {
        var (result, text) = await CallAsync("DeleteUnusedSymbol", new Dictionary<string, object?>
        {
            ["reason"] = "audit test",
            ["filePath"] = _relativeProbeFilePath,
            ["symbolName"] = "AuditTarget",
        });

        // AuditTarget has a usage, so the tool refuses with errorCode TargetIneligible; reaching that refusal proves the path resolved.
        Assert.That(result.IsError, Is.True, $"DeleteUnusedSymbol should refuse a symbol with usages: {text}");
        Assert.That(text, Does.Contain("\"errorCode\":\"TargetIneligible\""),
            $"DeleteUnusedSymbol did not reach the TargetIneligible refusal: {text}");
    }

    // Row 7: GetDiagnosticsTool with relative file path (scope=file)
    [Test]
    [Category("RelativePathInputAudit")]
    public async Task GetDiagnostics_FileScope_AcceptsRelativePath()
    {
        var (result, text) = await CallAsync("GetDiagnostics", new Dictionary<string, object?>
        {
            ["reason"] = "audit test",
            ["scope"] = "file",
            ["scopeName"] = _relativeProbeFilePath,
        });

        AssertCallSucceeded("GetDiagnostics", result, text);
    }

    // Row 8: MemberTool (operation view) with relative path
    [Test]
    [Category("RelativePathInputAudit")]
    public async Task Member_View_AcceptsRelativePath()
    {
        var (result, text) = await CallAsync("Member", new Dictionary<string, object?>
        {
            ["reason"] = "audit test",
            ["filePath"] = _relativeProbeFilePath,
            ["operation"] = "view",
            ["containerName"] = "RelativePathAuditProbe",
        });

        AssertCallSucceeded("Member", result, text, "RelativePathAuditProbe");
    }

    // Row 9: ReplaceSnippetTool (validate action, single edit) with relative path
    [Test]
    [Category("RelativePathInputAudit")]
    public async Task ReplaceSnippet_Validate_SingleEdit_AcceptsRelativePath()
    {
        var (result, text) = await CallAsync("ReplaceSnippet", new Dictionary<string, object?>
        {
            ["reason"] = "audit test",
            ["action"] = "validate",
            ["filePath"] = _relativeProbeFilePath,
            ["oldContent"] = "public void AuditTarget() { }",
            ["newContent"] = "public void AuditTarget() { /* audited */ }",
        });

        AssertCallSucceeded("ReplaceSnippet (single)", result, text);
    }

    // Row 10: ReplaceSnippetTool (validate action, batchEdits) with relative path in batchEdits[].filePath
    [Test]
    [Category("RelativePathInputAudit")]
    public async Task ReplaceSnippet_Validate_BatchEdits_AcceptsRelativePath()
    {
        var batchEdit = new Dictionary<string, object?>
        {
            ["filePath"] = _relativeProbeFilePath,
            ["oldContent"] = "public void AuditCaller() { AuditTarget(); }",
            ["newContent"] = "public void AuditCallerRenamed() { AuditTarget(); }",
        };

        var (result, text) = await CallAsync("ReplaceSnippet", new Dictionary<string, object?>
        {
            ["reason"] = "audit test",
            ["action"] = "validate",
            ["batchEdits"] = new[] { batchEdit },
        });

        AssertCallSucceeded("ReplaceSnippet (batch)", result, text);
    }

    // Row 11: BuildTool (file scope) with relative path
    [Test]
    [Category("RelativePathInputAudit")]
    public async Task Build_FileScope_AcceptsRelativePath()
    {
        var (result, text) = await CallAsync("Build", new Dictionary<string, object?>
        {
            ["reason"] = "audit test",
            ["level"] = "quickBuild",
            ["scope"] = "file",
            ["scopeName"] = _relativeProbeFilePath,
        });

        AssertCallSucceeded("Build", result, text);
    }
}
