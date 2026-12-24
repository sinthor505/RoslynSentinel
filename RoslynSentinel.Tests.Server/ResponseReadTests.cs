using System.IO.Pipelines;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.Response;
using RoslynSentinel.Tests.Engines.Advanced;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// Pins that the typed reads (<see cref="ResponseRead"/>) agree with the body text the client receives: the envelope
/// recorded on <see cref="OperationContext"/> and the top-level isError and errorData.errorCode in the text must say the
/// same thing. Only the first test starts a host; the other two run without one. Every test clears the ambient context
/// in teardown.
/// </summary>
[TestFixture]
public class ResponseReadTests
{
    private const string ProjectName = "Contoso.Core";

    private static readonly HashSet<string> ActiveModes = new(StringComparer.OrdinalIgnoreCase) { "Workspace" };

    private IHost? _host;
    private McpClient? _client;
    private string? _solutionDir;

    // Filled by the probe filter, one entry per call, in call order.
    private readonly List<ToolCallContext?> _probeContexts = new();

    [TearDown]
    public async Task TearDown()
    {
        OperationContext.Set(null);
        _probeContexts.Clear();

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

        if (_solutionDir is not null && Directory.Exists(_solutionDir))
        {
            Directory.Delete(_solutionDir, recursive: true);
        }

        _solutionDir = null;
    }

    [Test]
    public async Task TypedRead_EqualsTextRead_ForReachedToolCalls()
    {
        await StartHostAsync();

        var (success, successContext) = await CallAsync("ReadFile", new Dictionary<string, object?>
        {
            ["filePath"] = DocumentPath("Calculator.cs"),
            ["startLine"] = 1,
            ["endLine"] = 3,
        });

        var (failure, failureContext) = await CallAsync("GetMethodSource", new Dictionary<string, object?>
        {
            ["filePath"] = DocumentPath("Calculator.cs"),
            ["methodName"] = "NoSuchMethodForResponseRead",
        });

        var (offloaded, offloadedContext) = await CallAsync("Search", new Dictionary<string, object?>
        {
            ["mode"] = "text",
            ["query"] = "public void",
        });

        AssertReadsAgree(success, successContext, expectedIsError: false);
        AssertReadsAgree(failure, failureContext, expectedIsError: true);
        AssertReadsAgree(offloaded, offloadedContext, expectedIsError: false);

        // The large search result must really have been stored as a large result, or this case proves nothing.
        using var offloadBody = JsonDocument.Parse(BodyText(offloaded));
        Assert.That(offloadBody.RootElement.TryGetProperty("largeResult", out var largeResult), Is.True, "the large search result was not stored as a large result");
        Assert.That(largeResult.ValueKind, Is.EqualTo(JsonValueKind.Object), "largeResult is not an object");
        Assert.That(largeResult.TryGetProperty("resultId", out var resultId), Is.True, "largeResult has no resultId");
        Assert.That(resultId.GetString(), Is.Not.Null.And.Not.Empty, "largeResult resultId is empty");
    }

    [Test]
    public void TypedRead_EqualsTextRead_ForRefusals()
    {
        var context = new ToolCallContext("agent-refusal", "test", "Search", "response read refusal test", 0);
        var error = new ResultError(FailureCode.ConfigurationInvalid, "refusal under test");
        OperationContext.Set(context);
        var refusal = BreakerFilters.BuildErrorResult(error);
        try
        {
            Assert.That(OperationContext.Current, Is.SameAs(context), "the typed slot was not set");
            Assert.That(ToolCallContext.Current!.Response, Is.Not.Null, "the typed slot holds no envelope");

            Assert.That(TextIsError(refusal), Is.True, "the refusal body does not report isError");
            Assert.That(ResponseRead.IsError(refusal), Is.EqualTo(TextIsError(refusal)));
            Assert.That(ResponseRead.ErrorCode(refusal), Is.EqualTo(ToolTelemetryRecorder.ExtractErrorCode(refusal)));
            Assert.That(ResponseRead.ErrorCode(refusal), Is.EqualTo(FailureCode.ConfigurationInvalid));
        }
        finally
        {
            OperationContext.Set(null);
        }
    }

    [Test]
    public void EmptySlot_ReadsText()
    {
        var failureBody = JsonSerializer.Serialize(new { isError = true, errorData = new { errorCode = FailureCode.ConfigurationInvalid } });
        var failure = new CallToolResult
        {
            IsError = true,
            Content = [new TextContentBlock { Text = failureBody }],
        };

        var successBody = JsonSerializer.Serialize(new { isError = false, successData = new { } });
        var success = new CallToolResult
        {
            IsError = false,
            Content = [new TextContentBlock { Text = successBody }],
        };

        // No context at all: the body text is the only source.
        Assert.That(OperationContext.Current, Is.Null, "a context leaked into this test");
        Assert.That(ResponseRead.IsError(failure), Is.True);
        Assert.That(ResponseRead.ErrorCode(failure), Is.EqualTo(FailureCode.ConfigurationInvalid));
        Assert.That(ResponseRead.IsError(success), Is.False);

        // A context whose slot is empty must read the text the same way.
        var context = new ToolCallContext(null, null, "ReadFile", null, 0);
        OperationContext.Set(context);
        try
        {
            Assert.That(context.Response, Is.Null, "the slot should be empty for this case");
            Assert.That(ResponseRead.IsError(failure), Is.True);
            Assert.That(ResponseRead.ErrorCode(failure), Is.EqualTo(FailureCode.ConfigurationInvalid));
            Assert.That(ResponseRead.IsError(success), Is.False);
        }
        finally
        {
            OperationContext.Set(null);
        }
    }

    private static void AssertReadsAgree(CallToolResult result, ToolCallContext context, bool expectedIsError)
    {
        Assert.That(context.Response, Is.Not.Null, "the envelope slot was not set for this call");
        Assert.That(context.Response!.IsError, Is.EqualTo(expectedIsError), "typed IsError");
        Assert.That(TextIsError(result), Is.EqualTo(expectedIsError), "text isError");

        OperationContext.Set(context);
        try
        {
            Assert.That(ResponseRead.IsError(result), Is.EqualTo(expectedIsError), "ResponseRead.IsError");
            if (expectedIsError)
            {
                Assert.That(ResponseRead.ErrorCode(result), Is.EqualTo(ToolTelemetryRecorder.ExtractErrorCode(result)), "ResponseRead.ErrorCode against the body code");
            }
        }
        finally
        {
            OperationContext.Set(null);
        }

        if (expectedIsError)
        {
            Assert.That(context.Response.Code, Is.Not.Null.And.Not.Empty, "typed Code");
            Assert.That(context.Response.Code, Is.EqualTo(ToolTelemetryRecorder.ExtractErrorCode(result)), "typed Code against the body code");
        }
    }

    private static bool TextIsError(CallToolResult result)
    {
        using var doc = JsonDocument.Parse(BodyText(result));
        return doc.RootElement.GetProperty("isError").GetBoolean();
    }

    private static string BodyText(CallToolResult result) => result.Content.OfType<TextContentBlock>().First().Text;

    private string DocumentPath(string fileName) => Path.Combine(_solutionDir!, ProjectName, fileName);

    private async Task<(CallToolResult Result, ToolCallContext Context)> CallAsync(string tool, Dictionary<string, object?> arguments)
    {
        arguments["reason"] = "response read parity test";
        int before = _probeContexts.Count;
        var result = await _client!.CallToolAsync(tool, arguments, cancellationToken: TestContext.CurrentContext.CancellationToken);
        Assert.That(_probeContexts.Count, Is.EqualTo(before + 1), "the probe did not run for this call");

        var context = _probeContexts[^1];
        Assert.That(context, Is.Not.Null, "ToolCallContext.Current was null in the probe");
        return (result, context!);
    }

    private async Task StartHostAsync()
    {
        _solutionDir = Path.Combine(Path.GetTempPath(), "roslynsentinel-response-read-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_solutionDir, ProjectName));

        var documents = new[]
        {
            (Name: "Calculator.cs", Content: CalculatorSource()),
            (Name: "BigClasses.cs", Content: BigClassesSource()),
        }
        .Select(f => (f.Name, f.Content, Path.Combine(_solutionDir, ProjectName, f.Name)))
        .ToArray();

        var fake = new FakeWorkspaceManager(WorkspaceAccess.ReadWrite, null);
        fake.SolutionPath = Path.Combine(_solutionDir, "ResponseRead.sln");
        fake.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(
            ProjectName, Path.Combine(_solutionDir, ProjectName, ProjectName + ".csproj"), documents));

        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();
        services.AddRoslynSentinelEnginesAdvanced();

        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
        mcpBuilder.AddRoslynSentinelToolsAdvanced(services, LegacyModeToolset.ForModes(ActiveModes));

        // Probe registered after the server's own filters, so it lands innermost, inside the stage pipeline where
        // ToolCallContext.Current is set. It records the context object itself, because Current is null once the call returns.
        mcpBuilder.WithRequestFilters(filters =>
            filters.AddCallToolFilter(next => new McpRequestHandler<CallToolRequestParams, CallToolResult>(
                async (context, cancellationToken) =>
                {
                    var result = await next(context, cancellationToken);
                    _probeContexts.Add(ToolCallContext.Current);
                    return result;
                })));

        services.AddWorkspaceRoles(fake);

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        _host = hostBuilder.Build();
        _ = _host.RunAsync();

        var clientTransport = new StreamClientTransport(
            serverInput: clientToServer.Writer.AsStream(),
            serverOutput: serverToClient.Reader.AsStream(),
            loggerFactory: NullLoggerFactory.Instance);

        _client = await McpClient.CreateAsync(clientTransport, cancellationToken: TestContext.CurrentContext.CancellationToken);
    }

    private static string CalculatorSource() =>
        "namespace Contoso.Core;\n\n" +
        "public class Calculator\n{\n" +
        "    public int Add(int a, int b) => a + b;\n\n" +
        "    public int Multiply(int a, int b) => a * b;\n}\n";

    // 400 matching lines of about 100 characters each, so the text search result is well past the 19200-character offload threshold.
    private static string BigClassesSource()
    {
        var sb = new StringBuilder("namespace Contoso.Core;\n\n");
        for (int i = 0; i < 400; i++)
        {
            sb.Append($"public class BigClass{i:D3}\n{{\n    public void MethodWithAVeryLongNameToPadTheSearchMatch{i:D3}() {{ }}\n}}\n\n");
        }

        return sb.ToString();
    }
}
