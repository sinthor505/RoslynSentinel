// Real MCP client/server round-trip coverage for the orientation breaker request filter
// registered in ServiceRegistrationExtensionsBasic.AddRoslynSentinelToolsBasic (see
// docs/current/plan-orientation-breaker.md). Unlike OrientationBreakerTests.cs (which calls
// a workspace manager's breaker interfaces directly, with no server), this drives genuine JSON-RPC
// tool calls through the full filter chain, so it also proves the filter itself -> not just
// the breaker state machine -> behaves correctly: short-circuiting non-allowlisted tools while
// tripped, letting allowlisted tools through, and auto-resetting on success.
//
// Harness pattern (paired Pipes + WithStreamServerTransport + StreamClientTransport) copied
// from RoslynSentinel.Tests.Advanced\McpTasksHarnessTests.cs, the first fixture to prove this
// works at all -> that one drives AddRoslynSentinelToolsAdvanced; this one drives
// AddRoslynSentinelToolsBasic, which is where the orientation breaker filter is registered.

using System.IO.Pipelines;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class OrientationBreakerFilterTests
{
    private IHost _host = null!;
    private McpClient _client = null!;
    // Per-test temp directory standing in for the solution directory; no MSBuild load, no sample copy.
    private string _solutionDirectory = null!;

    private static readonly HashSet<string> ActiveModes = new(StringComparer.OrdinalIgnoreCase) { "Workspace" };

    [SetUp]
    public async Task SetUp()
    {
        _solutionDirectory = Path.Combine(Path.GetTempPath(), "OrientationBreakerFilterTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_solutionDirectory);

        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();

        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
        mcpBuilder.AddRoslynSentinelToolsBasic(services, LegacyModeToolset.ForModes(ActiveModes));
        // This fixture asserts trip-at-3 behaviour; the fake pins the threshold to 3.
        services.AddWorkspaceRoles(new FakeWorkspaceManager(WorkspaceAccess.ReadWrite, orientationBreakerThreshold: 3));

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        _host = hostBuilder.Build();
        SetInMemorySolution(_host.Services.GetRequiredService<IWorkspaceManager>());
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
    }

    // Installs an in-memory ContosoOrders.Core project (no MSBuild load) on the FakeWorkspaceManager and points SolutionPath at the temp directory.
    // The one document carries the token 'class' so non-zero-match searches have a hit.
    private void SetInMemorySolution(IWorkspaceManager workspace)
    {
        var projectDirectory = Path.Combine(_solutionDirectory, "ContosoOrders.Core");
        var docs = new[]
        {
            ("Probe.cs", "namespace ContosoOrders.Core;" + Environment.NewLine + "public class Probe { }" + Environment.NewLine, Path.Combine(projectDirectory, "Probe.cs")),
        };
        workspace.SolutionPath = Path.Combine(_solutionDirectory, "ContosoOrders.sln");
        workspace.SetTestSolution(RoslynSentinel.Tests.TestSolutionBuilder.CreateSolutionWithProject(
            "ContosoOrders.Core", Path.Combine(projectDirectory, "ContosoOrders.Core.csproj"), docs));
    }

    private async Task<CallToolResult> SearchForGuaranteedNoMatchAsync(string pattern) =>
        await _client.CallToolAsync(
            "Search",
            new Dictionary<string, object?> { ["reason"] = "test message", ["mode"] = "text", ["query"] = pattern }!,
            cancellationToken: TestContext.CurrentContext.CancellationToken);

    [Test]
    public async Task NormalSession_NeverTripped_AllToolsUnaffected()
    {
        var result = await _client.CallToolAsync(
            "ListAll",
            new Dictionary<string, object?> { ["reason"] = "test message" }!,
            cancellationToken: TestContext.CurrentContext.CancellationToken);

        Assert.That(result.IsError, Is.Not.True);
        var body = System.Text.Json.Nodes.JsonNode.Parse(string.Join(" ", result.Content.OfType<TextContentBlock>().Select(b => b.Text)))!.AsObject();
        var notes = body["successData"]?["otherData"] as System.Text.Json.Nodes.JsonArray ?? new System.Text.Json.Nodes.JsonArray();
        var breakerNotes = notes.Where(n => n?["source"]?.GetValue<string>() == "OrientationBreaker").ToList();
        Assert.That(breakerNotes, Is.Empty, "a normal session must surface no breaker note");
    }

    [Test]
    public async Task ThreeConsecutiveZeroMatchSearches_TripsBreaker_NonAllowlistedToolShortCircuited()
    {
        for (int i = 0; i < 3; i++)
        {
            var result = await SearchForGuaranteedNoMatchAsync($"ZzzNoSuchTokenAnywhereInTheSolution{i}Zzz");
            Assert.That(result.IsError, Is.Not.True, "a zero-match search is a valid empty answer; only the breaker's refusal is an error");
        }

        // ListWorkspaceSolutionsTool is not on the allowlist (ListAllTool, ListSolutionItemsTool, GetFileOutlineTool, ReadFileTool).
        var blocked = await _client.CallToolAsync(
            "ListWorkspaceSolutions",
            new Dictionary<string, object?> { ["reason"] = "test message", ["workspacePath"] = _solutionDirectory }!,
            cancellationToken: TestContext.CurrentContext.CancellationToken);

        Assert.That(blocked.IsError, Is.True, "A non-allowlisted tool call should be short-circuited while the orientation breaker is tripped.");
        var text = string.Join(" ", blocked.Content.OfType<TextContentBlock>().Select(b => b.Text));
        var refusalBody = System.Text.Json.Nodes.JsonNode.Parse(text)!;
        Assert.That(refusalBody["isError"]!.GetValue<bool>(), Is.True, $"The refusal body must be an error envelope. Got: {text}");
        Assert.That(refusalBody["errorData"]!["errorCode"]!.GetValue<string>(), Is.EqualTo(FailureCode.OrientationRequired));
        Assert.That(refusalBody["hints"]!.AsArray().Select(h => h!["tool"]!.GetValue<string>()), Does.Contain("ListAll"));
    }
    [Test]
    public async Task ThirdZeroMatchSearch_OwnResultCarriesOrientationBreakerFinding_NotFourthCall()
    {
        CallToolResult? thirdResult = null;
        for (int i = 0; i < 3; i++)
        {
            thirdResult = await SearchForGuaranteedNoMatchAsync($"ZzzNoSuchTokenAnywhereInTheSolution{i}Zzz");
        }

        Assert.That(thirdResult, Is.Not.Null);
        Assert.That(thirdResult!.IsError, Is.Not.True, "The 3rd zero-match call is a valid empty answer; the trip is reported via otherData, not isError.");

        var text = string.Join(" ", thirdResult.Content.OfType<TextContentBlock>().Select(b => b.Text));
        using var doc = JsonDocument.Parse(text);
        Assert.That(doc.RootElement.TryGetProperty("successData", out var successData), Is.True);
        Assert.That(successData.TryGetProperty("otherData", out var otherProp), Is.True,
            "The triggering call's own payload should carry an otherData array, not just a bare error.");
        Assert.That(otherProp.GetArrayLength(), Is.GreaterThan(0),
            "The 3rd call is the one that trips the breaker, so it should carry a non-empty otherData array - not a 4th call.");

        var breaker = otherProp.EnumerateArray()
            .Where(item => item.GetProperty("source").GetString() == "OrientationBreaker")
            .ToList();
        Assert.That(breaker, Has.Count.EqualTo(1), "exactly one OrientationBreaker note is added by the call that trips the breaker");
        Assert.That(breaker[0].GetProperty("severity").GetString(), Is.EqualTo("Warning"), "the breaker note is a Warning finding");
        Assert.That(breaker[0].GetProperty("message").GetString(), Is.Not.Empty, "the breaker note carries the zero-match warnings");
    }

    [Test]
    public async Task TrippedBreaker_StaysTrippedAfterSuccessfulZeroMatchSearch()
    {
        for (int i = 0; i < 3; i++)
        {
            var result = await SearchForGuaranteedNoMatchAsync($"ZzzNoSuchTokenAnywhereInTheSolution{i}Zzz");
            Assert.That(result.IsError, Is.Not.True, "zero-match searches are valid empty answers");
        }

        // The breaker should be tripped now. Make another zero-match search to confirm it is still tripped.
        var fourthResult = await SearchForGuaranteedNoMatchAsync("ZzzNoSuchTokenAnywhereInTheSolution3Zzz");
        Assert.That(fourthResult.IsError, Is.True, "Once tripped, a zero-match search should be refusal, not a success");
        var text = string.Join(" ", fourthResult.Content.OfType<TextContentBlock>().Select(b => b.Text));
        Assert.That(System.Text.Json.Nodes.JsonNode.Parse(text)!["errorData"]!["errorCode"]!.GetValue<string>(), Is.EqualTo(FailureCode.OrientationRequired),
            "the trip is in effect, so this search is refused");
    }

    [Test]
    public async Task TrippedBreaker_AllowlistedToolStillReachesRealTool_AndResetsBreaker()
    {
        for (int i = 0; i < 3; i++)
        {
            await SearchForGuaranteedNoMatchAsync($"ZzzNoSuchTokenAnywhereInTheSolution{i}Zzz");
        }

        var listAllResult = await _client.CallToolAsync(
            "ListAll",
            new Dictionary<string, object?> { ["reason"] = "test message" }!,
            cancellationToken: TestContext.CurrentContext.CancellationToken);
        Assert.That(listAllResult.IsError, Is.Not.True, "ListAll is allowlisted, so it should reach the real tool and succeed even while tripped.");

        // Breaker should now be reset -> a previously-blocked, non-allowlisted tool should succeed again.
        var afterReset = await _client.CallToolAsync(
            "ListWorkspaceSolutions",
            new Dictionary<string, object?> { ["reason"] = "test message", ["workspacePath"] = _solutionDirectory }!,
            cancellationToken: TestContext.CurrentContext.CancellationToken);

        Assert.That(afterReset.IsError, Is.Not.True, "A successful allowlisted call while tripped should auto-reset the breaker.");
    }

    [Test]
    public async Task TrippedBreaker_EmptyListAll_DoesNotResetBreaker()
    {
        for (int i = 0; i < 3; i++)
        {
            await SearchForGuaranteedNoMatchAsync($"ZzzNoSuchTokenAnywhereInTheSolution{i}Zzz");
        }

        // ListAll on a real project with a kind that has no declarations (the fixture holds only a class) returns an empty symbol list.
        // An unknown project name is NotFound (an error), so it cannot produce the empty success this test needs.
        var emptyListAllResult = await _client.CallToolAsync(
            "ListAll",
            new Dictionary<string, object?> { ["reason"] = "test message", ["projectName"] = "ContosoOrders.Core", ["kind"] = "interface" }!,
            cancellationToken: TestContext.CurrentContext.CancellationToken);

        // Verify that the result itself shows an empty successData.symbols
        var listAllText = string.Join(" ", emptyListAllResult.Content.OfType<TextContentBlock>().Select(b => b.Text));
        using (var doc = JsonDocument.Parse(listAllText))
        {
            Assert.That(doc.RootElement.GetProperty("successData").GetProperty("symbols").GetArrayLength(), Is.EqualTo(0),
                "ListAll with a kind that matches nothing must return no symbols");
        }

        // Now try a previously-blocked non-allowlisted tool. It should still be blocked
        // because ListAllTool with empty result should NOT reset the breaker.
        var blocked = await _client.CallToolAsync(
            "ListWorkspaceSolutions",
            new Dictionary<string, object?> { ["reason"] = "test message", ["workspacePath"] = _solutionDirectory }!,
            cancellationToken: TestContext.CurrentContext.CancellationToken);

        Assert.That(blocked.IsError, Is.True, "An empty ListAll should not reset the breaker.");
        var blockedText = string.Join(" ", blocked.Content.OfType<TextContentBlock>().Select(b => b.Text));
        Assert.That(System.Text.Json.Nodes.JsonNode.Parse(blockedText)!["errorData"]!["errorCode"]!.GetValue<string>(), Is.EqualTo(FailureCode.OrientationRequired));
    }

    [Test]
    public async Task TrippedBreaker_AllowlistedErrorResult_DoesNotResetBreaker()
    {
        for (int i = 0; i < 3; i++)
        {
            await SearchForGuaranteedNoMatchAsync($"ZzzNoSuchTokenAnywhereInTheSolution{i}Zzz");
        }

        // ReadFile is allowlisted, so it reaches the real tool; the missing file makes it a returned failure (isError in the body).
        var missing = await _client.CallToolAsync(
            "ReadFile",
            new Dictionary<string, object?> { ["reason"] = "test message", ["filePath"] = Path.Combine(_solutionDirectory, "NoSuchFileZzz.cs") }!,
            cancellationToken: TestContext.CurrentContext.CancellationToken);
        Assert.That(missing.IsError, Is.True, "ReadFile on a missing file must return a failure.");

        // A returned failure is not orientation: the breaker must stay tripped, so a non-allowlisted tool is still refused.
        var blocked = await _client.CallToolAsync(
            "ListWorkspaceSolutions",
            new Dictionary<string, object?> { ["reason"] = "test message", ["workspacePath"] = _solutionDirectory }!,
            cancellationToken: TestContext.CurrentContext.CancellationToken);

        Assert.That(blocked.IsError, Is.True, "A returned failure from an allowlisted tool must not reset the breaker.");
        var text = string.Join(" ", blocked.Content.OfType<TextContentBlock>().Select(b => b.Text));
        var refusalBody = System.Text.Json.Nodes.JsonNode.Parse(text)!;
        Assert.That(refusalBody["errorData"]!["errorCode"]!.GetValue<string>(), Is.EqualTo(FailureCode.OrientationRequired));
    }

    [Test]
    public async Task NonZeroMatchSearch_MidStreak_PreventsTripAndNonAllowlistedToolStillWorks()
    {
        await SearchForGuaranteedNoMatchAsync("ZzzNoSuchTokenAnywhereInTheSolution0Zzz");
        await SearchForGuaranteedNoMatchAsync("ZzzNoSuchTokenAnywhereInTheSolution1Zzz");

        // A pattern virtually certain to exist in the sample solution's own source.
        var matchResult = await _client.CallToolAsync(
            "Search",
            new Dictionary<string, object?> { ["reason"] = "test message", ["mode"] = "text", ["query"] = "class" }!,
            cancellationToken: TestContext.CurrentContext.CancellationToken);
        Assert.That(matchResult.IsError, Is.Not.True);

        var notBlocked = await _client.CallToolAsync(
            "ListWorkspaceSolutions",
            new Dictionary<string, object?> { ["reason"] = "test message", ["workspacePath"] = _solutionDirectory }!,
            cancellationToken: TestContext.CurrentContext.CancellationToken);

        Assert.That(notBlocked.IsError, Is.Not.True, "A non-zero-match search mid-streak should reset the streak, so the breaker should never have tripped.");
    }
}
