using System.IO.Pipelines;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// Coverage for the outermost call-tool filter that stamps a <c>toolCall</c> echo (call id, tool
/// name, truncated arguments as sent) onto every response - see
/// docs/current/plans/closed/plan_tool_call_echo.md. Runs against a real in-process
/// <see cref="McpClient"/>/<see cref="ModelContextProtocol.Server.McpServer"/> pair (the same pattern
/// as <see cref="LargeResultOffloadFilterTests"/>) because the point is that the stamp survives every
/// other filter in the chain, including the ones that replace the whole response body.
/// <para>
/// <see cref="NonParallelizableAttribute"/>: some tests flip the process-wide
/// <see cref="ToolCallEchoOptions.Enabled"/> flag to capture an un-stamped baseline, and
/// <see cref="TearDown"/> restores it.
/// </para>
/// </summary>
[TestFixture]
[NonParallelizable]
public class ToolCallEchoFilterTests
{
    private IHost _host = null!;
    private McpClient _client = null!;
    private string _solutionDirectory = null!;
    private IWorkspaceManager _workspace = null!;

    // The offload tests here cover the generic offload filter, which stays the backstop until plan_wire_result_marshaller.md Step 10.
    // With the marshaller default on (Step 6) a hooked tool's oversized result is fitted before the filter sees it, so pin mode off.
    private string? _previousMarshallerMode;

    // The first echoed response of a process also carries a one-time ReplaceSnippetLimits property; clear the flag so
    // the echoed-versus-plain body comparisons do not depend on which test runs first.
    private bool _previousFreshStartup;

    private static readonly HashSet<string> ActiveModes = new(StringComparer.OrdinalIgnoreCase) { "Workspace" };

    // Enough distinct callers of one target that FindReferencesTool(kind: callers) exceeds the
    // 15 KB generic offload threshold on its own (same recipe as LargeResultOffloadFilterTests).
    private const int OffloadCallerCount = 400;

    [SetUp]
    public async Task SetUp()
    {
        _previousMarshallerMode = Environment.GetEnvironmentVariable(ResultMarshallerOptions.EnvVarName);
        Environment.SetEnvironmentVariable(ResultMarshallerOptions.EnvVarName, "off");
        _previousFreshStartup = Program.isFreshStartup;
        Program.isFreshStartup = false;
        _solutionDirectory = Path.Combine(Path.GetTempPath(), "ToolCallEchoFilterTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_solutionDirectory);

        // Enough distinct callers of one target that FindReferencesTool(kind: callers) exceeds the
        // 15 KB generic offload threshold on its own (same recipe as LargeResultOffloadFilterTests).
        var callers = Enumerable.Range(0, OffloadCallerCount)
            .Select(i => $"    public void EchoOffloadCaller{i}() {{ EchoOffloadTarget(); }}");
        var source = "namespace ContosoOrders.Core;" + Environment.NewLine +
                     "public class ToolCallEchoProbe" + Environment.NewLine +
                     "{" + Environment.NewLine +
                     "    public void EchoLone() { }" + Environment.NewLine +
                     "    public void EchoLoneCaller() { EchoLone(); }" + Environment.NewLine +
                     "    public void EchoOffloadTarget() { }" + Environment.NewLine +
                     string.Join(Environment.NewLine, callers) + Environment.NewLine +
                     "}" + Environment.NewLine;

        var projectDirectory = Path.Combine(_solutionDirectory, "ContosoOrders.Core");
        Directory.CreateDirectory(projectDirectory);
        File.WriteAllText(Path.Combine(projectDirectory, "ToolCallEchoProbe.cs"), source);

        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();

        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
        mcpBuilder.AddRoslynSentinelToolsBasic(services, LegacyModeToolset.ForModes(ActiveModes));
        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());
        // A tool that returns a plain string (not a JSON envelope), to exercise the wrap path.
        mcpBuilder.WithTools<CaseCollisionProbeTool>();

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
            new[] { ("ToolCallEchoProbe.cs", source, Path.Combine(projectDirectory, "ToolCallEchoProbe.cs")) }));
        _ = _host.RunAsync();

        var clientTransport = new StreamClientTransport(
            serverInput: clientToServer.Writer.AsStream(),
            serverOutput: serverToClient.Reader.AsStream(),
            loggerFactory: NullLoggerFactory.Instance);

        _client = await McpClient.CreateAsync(clientTransport, cancellationToken: TestContext.CurrentContext.CancellationToken);

        ToolCallEchoOptions.Configure(["--echo-tool-args=true"]);
    }

    [TearDown]
    public async Task TearDown()
    {
        ToolCallEchoOptions.Configure(["--echo-tool-args=false"]); // static state: restore the default (off) for whatever test runs next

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
        Environment.SetEnvironmentVariable(ResultMarshallerOptions.EnvVarName, _previousMarshallerMode);
        Program.isFreshStartup = _previousFreshStartup;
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

    private static Dictionary<string, object?> FindEchoLoneArgs() => new()
    {
        ["reason"] = "test message",
        ["symbolName"] = "EchoLone",
        ["kind"] = "callers",
    };

    [Test]
    public async Task SuccessfulEnvelopeResponse_ToolCallIsFirstProperty_AndRestOfBodyIsUnchanged()
    {
        var (stamped, stampedText) = await CallAsync("FindReferences", FindEchoLoneArgs());
        Assert.That(stamped.IsError, Is.Not.True, $"The lookup itself must succeed. Got: {stampedText}");

        var stampedBody = JsonNode.Parse(stampedText)!.AsObject();
        Assert.That(stampedBody.First().Key, Is.EqualTo("toolCall"), "toolCall must be the first property of the body.");

        var toolCall = stampedBody["toolCall"]!.AsObject();
        Assert.That(toolCall["name"]!.GetValue<string>(), Is.EqualTo("FindReferences"));
        Assert.That(toolCall["toolCallId"]!.GetValue<string>(), Does.Match("^[0-9a-f]{12}$"));
        var echoedArgs = toolCall["arguments"]!.AsObject();
        Assert.That(echoedArgs["symbolName"]!.GetValue<string>(), Is.EqualTo("EchoLone"));
        Assert.That(echoedArgs["kind"]!.GetValue<string>(), Is.EqualTo("callers"));
        Assert.That(echoedArgs["reason"]!.GetValue<string>(), Is.EqualTo("test message"));

        // Baseline: the very same call with the echo switched off must carry no toolCall at all,
        // and must equal the stamped body once toolCall is removed (nothing else may change).
        ToolCallEchoOptions.Configure(["--echo-tool-args=false"]);
        var (_, plainText) = await CallAsync("FindReferences", FindEchoLoneArgs());
        var plainBody = JsonNode.Parse(plainText)!.AsObject();
        Assert.That(plainBody.ContainsKey("toolCall"), Is.False, "A disabled echo must be a pure pass-through.");

        stampedBody.Remove("toolCall");
        Assert.That(JsonNode.DeepEquals(stampedBody, plainBody), Is.True,
            $"Stamping must leave every other property unchanged.{Environment.NewLine}stamped: {stampedBody.ToJsonString()}{Environment.NewLine}plain:   {plainBody.ToJsonString()}");
    }

    [Test]
    public async Task ArgumentValidationRejection_IsWrapped_ErrorCodeIsInvalidArgument_EqualsUnechoedBody_AndEchoShowsPreNormalizationName()
    {
        // "filepath" (case-only mismatch, silently repaired by the validation filter) plus an
        // unknown parameter, which the validator then rejects. The echo must show "filepath"
        // as sent, not the repaired "filePath".
        var args = FindEchoLoneArgs();
        args["filepath"] = "c:\\somewhere\\Foo.cs";
        args["bogusParam"] = "x";

        var (result, text) = await CallAsync("FindReferences", args);
        Assert.That(result.IsError, Is.True, $"The rejection must still be reported as an error. Got: {text}");

        var body = JsonNode.Parse(text)!.AsObject();
        Assert.That(body.ContainsKey("toolCall"), Is.True, "The echo must add a toolCall property.");
        Assert.That(body["errorData"]!["errorCode"]!.GetValue<string>(), Is.EqualTo(FailureCode.InvalidArgument));
        var echoedArgs = body["toolCall"]!["arguments"]!.AsObject();
        Assert.That(echoedArgs.ContainsKey("filepath"), Is.True, "The echo must show the argument name as sent.");
        Assert.That(echoedArgs.ContainsKey("filePath"), Is.False, "The echo must be taken before case normalization.");
        Assert.That(echoedArgs.ContainsKey("bogusParam"), Is.True);

        var message = body["errorData"]!["message"]!.GetValue<string>();
        Assert.That(message, Does.Contain("bogusParam"));
        ToolCallEchoOptions.Configure(["--echo-tool-args=false"]);
        var (plainResult, plainText) = await CallAsync("FindReferences", args);
        Assert.That(plainResult.IsError, Is.True);
        // With the toolCall property removed, the echoed body must equal the un-echoed body.
        body.Remove("toolCall");
        Assert.That(JsonNode.DeepEquals(body, JsonNode.Parse(plainText)), Is.True,
            $"The echoed body minus toolCall must deep-equal the un-echoed body. Got: {plainText}");
    }

    [Test]
    public async Task CaseNormalizedCall_EchoShowsParameterNameAsSent()
    {
        var args = FindEchoLoneArgs();
        args["filepath"] = Path.Combine(_solutionDirectory, "ContosoOrders.Core", "ToolCallEchoProbe.cs");

        var (result, text) = await CallAsync("FindReferences", args);
        Assert.That(result.IsError, Is.Not.True, $"A case-only mismatch is repaired and the call succeeds. Got: {text}");

        var echoedArgs = JsonNode.Parse(text)!["toolCall"]!["arguments"]!.AsObject();
        Assert.That(echoedArgs.ContainsKey("filepath"), Is.True, "The echo must show 'filepath' as sent.");
        Assert.That(echoedArgs.ContainsKey("filePath"), Is.False, "The echo must not show the repaired spelling.");
    }

    [Test]
    public async Task OffloadedLargeResult_StubCarriesToolCall()
    {
        var (result, text) = await CallAsync("FindReferences", new Dictionary<string, object?>
        {
            ["reason"] = "test message",
            ["symbolName"] = "EchoOffloadTarget",
            ["kind"] = "callers",
        });
        Assert.That(result.IsError, Is.Not.True);

        var stub = JsonNode.Parse(text)!.AsObject();
        Assert.That(stub["offloaded"]!.GetValue<bool>(), Is.True, "Precondition: the response must have been offloaded.");
        Assert.That(stub.First().Key, Is.EqualTo("toolCall"));
        Assert.That(stub["toolCall"]!["name"]!.GetValue<string>(), Is.EqualTo("FindReferences"));
        Assert.That(stub["toolCall"]!["arguments"]!["symbolName"]!.GetValue<string>(), Is.EqualTo("EchoOffloadTarget"));
    }

    [Test]
    public async Task OffloadedLargeResult_StoredPayloadHasSummary_AndPointerHasNoFilePaths()
    {
        var (result, text) = await CallAsync("FindReferences", new Dictionary<string, object?>
        {
            ["reason"] = "test message",
            ["symbolName"] = "EchoOffloadTarget",
            ["kind"] = "callers",
        });
        Assert.That(result.IsError, Is.Not.True);

        var stub = JsonNode.Parse(text)!.AsObject();
        Assert.That(stub["offloaded"]!.GetValue<bool>(), Is.True, "Precondition: the response must have been offloaded.");

        // The stored payload carries the per-file breakdown, since the pointer does not
        // repeat the file paths.
        var storedFile = Directory.GetFiles(
            Path.Combine(_solutionDirectory, ".roslynsentinel", "largeresults"),
            $"largeresult_*_{stub["resultId"]!.GetValue<string>()}.json").Single();
        var summary = JsonNode.Parse(File.ReadAllText(storedFile))!["Data"]!["successData"]!["summary"]!.AsObject();
        Assert.That(summary["fileCount"]!.GetValue<int>(), Is.GreaterThan(0));
        var byFile = summary["byFile"]!.AsArray();
        Assert.That(byFile, Is.Not.Empty);
        Assert.That(byFile[0]!["filePath"]!.GetValue<string>(), Does.Contain("ToolCallEchoProbe.cs"));

        // The pointer carries no file paths anywhere, its own message included.
        Assert.That(text, Does.Not.Contain("ToolCallEchoProbe.cs"));

        // The pointer's own message embeds quotes around the resultId; it must not be HTML-escaped.
        Assert.That(text, Does.Not.Contain("\\u00"));
    }

    [Test]
    public async Task PlainTextToolResponse_IsWrapped_WithOriginalTextAsMessage()
    {
        // The probe tool declares no "reason" parameter, so none is sent.
        var (result, text) = await CallAsync("CaseCollisionProbe", new Dictionary<string, object?>
        {
            ["id"] = "a",
            ["Id"] = "b",
        });
        Assert.That(result.IsError, Is.Not.True, $"Got: {text}");

        var body = JsonNode.Parse(text)!.AsObject();
        Assert.That(body.Select(p => p.Key), Is.EqualTo(new[] { "toolCall", "message" }));
        Assert.That(body["message"]!.GetValue<string>(), Is.EqualTo("id=a Id=b"));
        Assert.That(body["toolCall"]!["name"]!.GetValue<string>(), Is.EqualTo("CaseCollisionProbe"));
    }
}

/// <summary>
/// Unit coverage for <see cref="ToolCallEcho.CreateEcho"/>'s shape-based truncation rules. No
/// server or workspace involved.
/// </summary>
[TestFixture]
public class ToolCallEchoTruncationTests
{
    private static Dictionary<string, JsonElement> Args(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
    }

    private static JsonObject EchoArgs(string json) =>
        ToolCallEcho.CreateEcho("0123456789ab", "SomeTool", Args(json))["arguments"]!.AsObject();

    [Test]
    [Category("ToolCallEcho")] // sentinel:auto-category
    public void CreateEcho_BuildsIdNameAndArguments()
    {
        var echo = ToolCallEcho.CreateEcho("0123456789ab", "SomeTool", Args("{\"a\":1}"));
        Assert.That(echo.Select(p => p.Key), Is.EqualTo(new[] { "toolCallId", "name", "arguments" }));
        Assert.That(echo["toolCallId"]!.GetValue<string>(), Is.EqualTo("0123456789ab"));
        Assert.That(echo["name"]!.GetValue<string>(), Is.EqualTo("SomeTool"));
    }

    [Test]
    [Category("ToolCallEcho")] // sentinel:auto-category
    public void CreateEcho_NullArguments_YieldsEmptyArgumentsObject()
    {
        var echo = ToolCallEcho.CreateEcho("0123456789ab", "SomeTool", null);
        Assert.That(echo["arguments"]!.AsObject(), Is.Empty);
    }

    [Test]
    [Category("ToolCallEcho")] // sentinel:auto-category
    public void NewToolCallId_IsTwelveLowercaseHexChars()
    {
        Assert.That(ToolCallEcho.NewToolCallId(), Does.Match("^[0-9a-f]{12}$"));
    }

    [Test]
    public void LongSingleLineString_KeepsFirst260Chars_WithCharCountMarker()
    {
        var path = "c:\\" + new string('p', 297);
        Assert.That(path.Length, Is.EqualTo(300));

        var args = EchoArgs(JsonSerializer.Serialize(new { filePath = path }));

        Assert.That(args["filePath"]!.GetValue<string>(), Is.EqualTo(path[..260] + "...[+40 chars]"));
    }

    [Test]
    public void SingleLineString_AtOrUnder260Chars_IsVerbatim()
    {
        var path = new string('p', 260);
        var args = EchoArgs(JsonSerializer.Serialize(new { filePath = path }));
        Assert.That(args["filePath"]!.GetValue<string>(), Is.EqualTo(path));
    }

    [Test]
    public void MultiLineString_IsCutTo100Chars_WithCharAndLineCountMarker()
    {
        // 50 lines of 9 chars joined by '\n': 499 chars in total.
        var code = string.Join("\n", Enumerable.Repeat("abcdefghi", 50));
        Assert.That(code.Length, Is.EqualTo(499));

        var args = EchoArgs(JsonSerializer.Serialize(new { oldContent = code }));

        Assert.That(args["oldContent"]!.GetValue<string>(), Is.EqualTo(code[..100] + "...[+399 chars, 50 lines]"));
    }

    [Test]
    public void ShortMultiLineString_IsVerbatim()
    {
        var args = EchoArgs(JsonSerializer.Serialize(new { oldContent = "a\r\nb" }));
        Assert.That(args["oldContent"]!.GetValue<string>(), Is.EqualTo("a\r\nb"));
    }

    [Test]
    public void Array_IsCappedAtThreeElements_WithMoreMarker_AndElementsAreTruncated()
    {
        var longString = new string('x', 300);
        var args = EchoArgs(JsonSerializer.Serialize(new { items = new[] { longString, "b", "c", "d", "e" } }));

        var items = args["items"]!.AsArray();
        Assert.That(items, Has.Count.EqualTo(4));
        Assert.That(items[0]!.GetValue<string>(), Is.EqualTo(longString[..260] + "...[+40 chars]"));
        Assert.That(items[1]!.GetValue<string>(), Is.EqualTo("b"));
        Assert.That(items[2]!.GetValue<string>(), Is.EqualTo("c"));
        Assert.That(items[3]!.GetValue<string>(), Is.EqualTo("...[+2 more]"));
    }

    [Test]
    public void Array_AtOrUnderThreeElements_HasNoMoreMarker()
    {
        var args = EchoArgs("{\"items\":[1,2,3]}");
        Assert.That(args["items"]!.AsArray().Select(n => n!.GetValue<int>()), Is.EqualTo(new[] { 1, 2, 3 }));
    }

    [Test]
    public void NestedObject_IsRecursedInto()
    {
        var longString = new string('y', 300);
        var args = EchoArgs(JsonSerializer.Serialize(new { edit = new { path = longString, line = 7 } }));

        var edit = args["edit"]!.AsObject();
        Assert.That(edit["path"]!.GetValue<string>(), Is.EqualTo(longString[..260] + "...[+40 chars]"));
        Assert.That(edit["line"]!.GetValue<int>(), Is.EqualTo(7));
    }

    [Test]
    public void NumbersBoolsAndNulls_AreVerbatim()
    {
        var args = EchoArgs("{\"n\":42,\"f\":1.5,\"t\":true,\"z\":null}");
        Assert.That(args["n"]!.GetValue<int>(), Is.EqualTo(42));
        Assert.That(args["f"]!.GetValue<double>(), Is.EqualTo(1.5));
        Assert.That(args["t"]!.GetValue<bool>(), Is.True);
        Assert.That(args.ContainsKey("z"), Is.True);
        Assert.That(args["z"], Is.Null);
    }

    [Test]
    [Category("ToolCallEcho")] // sentinel:auto-category
    public void OverallCap_ReplacesObjectAndArrayArguments_ButKeepsScalars()
    {
        // 20 properties of 150-char strings: each survives per-value truncation, but together the
        // serialized arguments are far over 2048 chars.
        var big = Enumerable.Range(0, 20).ToDictionary(i => "k" + i, _ => new string('z', 150));
        var json = JsonSerializer.Serialize(new { reason = "keep me", count = 5, payload = big });

        var args = EchoArgs(json);

        Assert.That(args["payload"]!.GetValue<string>(), Does.StartWith("...[omitted, ").And.EndsWith(" chars]"));
        Assert.That(args["reason"]!.GetValue<string>(), Is.EqualTo("keep me"));
        Assert.That(args["count"]!.GetValue<int>(), Is.EqualTo(5));
        Assert.That(args.ToJsonString().Length, Is.LessThanOrEqualTo(ToolCallEcho.MaxArgumentsChars));
    }

    [Test]
    public void SurrogatePair_IsNeverSplitAtTheCutPoint()
    {
        // 259 chars, then a surrogate pair straddling the 260-char cut: the high surrogate sits
        // at index 259 (the last kept char), the low surrogate at index 260.
        var value = new string('a', 259) + "\uD83D\uDE00";
        Assert.That(value.Length, Is.EqualTo(261));

        var args = EchoArgs(JsonSerializer.Serialize(new { name = value }));

        var echoed = args["name"]!.GetValue<string>();
        Assert.That(echoed, Is.EqualTo(new string('a', 259) + "...[+2 chars]"));
        Assert.That(echoed.Any(char.IsSurrogate), Is.False, "No lone surrogate may remain after truncation.");
    }
}

/// <summary>
/// Coverage for <see cref="ToolCallEchoOptions"/> parsing. <see cref="NonParallelizableAttribute"/>
/// because <see cref="ToolCallEchoOptions.Enabled"/> and the env var are process-wide.
/// </summary>
[TestFixture]
[NonParallelizable]
public class ToolCallEchoOptionsTests
{
    private const string EnvVar = "ROSLYNSENTINEL_ECHO_TOOL_ARGS";
    private string? _originalEnv;

    [SetUp]
    public void SetUp()
    {
        _originalEnv = Environment.GetEnvironmentVariable(EnvVar);
        Environment.SetEnvironmentVariable(EnvVar, null);
    }

    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(EnvVar, _originalEnv);
        ToolCallEchoOptions.Configure(["--echo-tool-args=false"]);
    }

    [Test]
    public void Configure_Absent_LeavesItDisabled()
    {
        ToolCallEchoOptions.Configure(["--echo-tool-args=true"]);
        ToolCallEchoOptions.Configure([]);
        Assert.That(ToolCallEchoOptions.Enabled, Is.False);
    }

    [TestCase("--echo-tool-args=false")]
    [TestCase("--echo-tool-args=FALSE")]
    [TestCase("--echo-tool-args=0")]
    public void Configure_InlineFalseOrZero_Disables(string arg)
    {
        ToolCallEchoOptions.Configure(["--echo-tool-args=true"]);
        ToolCallEchoOptions.Configure([arg]);
        Assert.That(ToolCallEchoOptions.Enabled, Is.False);
    }

    [Test]
    public void Configure_SpaceSeparatedForm_IsAccepted()
    {
        ToolCallEchoOptions.Configure(["--echo-tool-args=false"]);
        ToolCallEchoOptions.Configure(["--echo-tool-args", "1"]);
        Assert.That(ToolCallEchoOptions.Enabled, Is.True);
    }

    [TestCase("--echo-tool-args=true")]
    [TestCase("--echo-tool-args=TRUE")]
    [TestCase("--echo-tool-args=1")]
    [TestCase("--echo-tool-args=yes")]
    public void Configure_TrueOneOrYes_Enables(string arg)
    {
        ToolCallEchoOptions.Configure(["--echo-tool-args=false"]);
        ToolCallEchoOptions.Configure([arg]);
        Assert.That(ToolCallEchoOptions.Enabled, Is.True);
    }

    [TestCase("--echo-tool-args=banana")]
    public void Configure_Banana_StaysDisabledAndReportsInvalidValue(string arg)
    {
        ToolCallEchoOptions.Configure(["--echo-tool-args=true"]);
        ToolCallEchoOptions.Configure([arg]);
        Assert.That(ToolCallEchoOptions.Enabled, Is.False);

        var problems = StartupSettings.ConfigureGroup(typeof(ToolCallEchoOptions), [arg]);
        Assert.That(problems, Has.Count.EqualTo(1));
        Assert.That(problems[0].Kind, Is.EqualTo(ConfigurationProblemKind.InvalidValue));
        Assert.That(problems[0].RawValue, Is.EqualTo("banana"));
    }

    [TestCase("--echo-tool-args=")]
    public void Configure_Blank_StaysDisabledWithoutProblem(string arg)
    {
        ToolCallEchoOptions.Configure(["--echo-tool-args=true"]);
        ToolCallEchoOptions.Configure([arg]);
        Assert.That(ToolCallEchoOptions.Enabled, Is.False);

        var problems = StartupSettings.ConfigureGroup(typeof(ToolCallEchoOptions), [arg]);
        Assert.That(problems, Is.Empty);
    }

    [Test]
    public void Configure_EnvVarTrue_Enables_WhenNoArgGiven()
    {
        ToolCallEchoOptions.Configure(["--echo-tool-args=false"]);
        Environment.SetEnvironmentVariable(EnvVar, "true");
        ToolCallEchoOptions.Configure([]);
        Assert.That(ToolCallEchoOptions.Enabled, Is.True);
    }

    [Test]
    public void Configure_ArgWinsOverEnvVar()
    {
        Environment.SetEnvironmentVariable(EnvVar, "true");
        ToolCallEchoOptions.Configure(["--echo-tool-args=false"]);
        Assert.That(ToolCallEchoOptions.Enabled, Is.False);
    }
}
/// <summary>
/// Unit coverage for <see cref="ToolCallEcho.Stamp"/>'s re-serialization. The default
/// <c>JsonNode.ToJsonString()</c> encoder HTML-escapes angle brackets, quotes, apostrophes and
/// ampersands into backslash-u00XX sequences, which is the transcription hazard
/// <see cref="SharedJsonOptions"/> exists to prevent; the stamp must not re-introduce it.
/// </summary>
[TestFixture]
public class ToolCallEchoStampTests
{
    // Body as the SDK's default serializer writes it: <, >, ', ", & and + all HTML-escaped.
    private const string HtmlEscapedBody =
        "{\"isError\":false,\"successData\":{\"signature\":\"List\\u003C(int, string)\\u003E Run(string a)\"," +
        "\"note\":\"it\\u0027s \\u0022quoted\\u0022 \\u0026 a\\u002Bb\"}}";

    private static string StampedText(string text, string? echoedCode = null)
    {
        var arguments = echoedCode is null
            ? null
            : new Dictionary<string, JsonElement> { ["code"] = JsonDocument.Parse(JsonSerializer.Serialize(echoedCode)).RootElement.Clone() };
        var result = new CallToolResult { Content = [new TextContentBlock { Text = text }] };
        ToolCallEcho.Stamp(result, ToolCallEcho.CreateEcho("0123456789ab", "SomeTool", arguments));
        return ((TextContentBlock)result.Content[0]).Text;
    }

    [Test]
    public void Stamp_JsonObjectBody_KeepsGenericsAndPunctuationLiteral_IsValidJson_AndToolCallIsFirst()
    {
        var text = StampedText(HtmlEscapedBody, echoedCode: "List<int> x = 'a' & b;");

        Assert.That(text, Does.Contain("List<(int, string)> Run(string a)"), "Generic syntax must stay literal.");
        Assert.That(text, Does.Contain("it's"), "Apostrophes must stay literal.");
        Assert.That(text, Does.Contain("& a+b"), "Ampersand and plus must stay literal.");
        Assert.That(text, Does.Contain("List<int> x = 'a' & b;"), "The echoed arguments must stay literal too.");
        Assert.That(text, Does.Not.Contain("\\u00"), "No HTML-safe \\u00XX escape may remain.");
        Assert.That(text, Does.Contain("\\\"quoted\\\""), "A quote is written as the two-char JSON escape, not as \\u0022.");
        Assert.That(text, Does.Not.Contain("\n"), "The stamped body must be compact (no indentation tokens).");

        var body = JsonNode.Parse(text)!.AsObject();
        Assert.That(body.First().Key, Is.EqualTo("toolCall"));
        Assert.That(body["successData"]!["signature"]!.GetValue<string>(), Is.EqualTo("List<(int, string)> Run(string a)"));
        Assert.That(body["successData"]!["note"]!.GetValue<string>(), Is.EqualTo("it's \"quoted\" & a+b"));
    }

    [Test]
    public void Stamp_PlainTextBody_IsWrappedWithLiteralCharacters()
    {
        var text = StampedText("List<(int, string)> failed: it's 'bad' & wrong");

        Assert.That(text, Does.Contain("List<(int, string)> failed: it's 'bad' & wrong"));
        Assert.That(text, Does.Not.Contain("\\u00"));
        var body = JsonNode.Parse(text)!.AsObject();
        Assert.That(body.Select(p => p.Key), Is.EqualTo(new[] { "toolCall", "message" }));
        Assert.That(body["message"]!.GetValue<string>(), Is.EqualTo("List<(int, string)> failed: it's 'bad' & wrong"));
    }
}
