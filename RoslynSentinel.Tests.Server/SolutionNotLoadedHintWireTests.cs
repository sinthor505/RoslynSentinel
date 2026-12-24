using System.Text.Json.Nodes;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// The not-loaded and load-timeout facts reach the response <c>hints</c> as ready calls through CallToolFailureHandler.
/// Asserts error codes, hint tools and argument values only, never wording.
/// </summary>
[TestFixture]
public class SolutionNotLoadedHintWireTests
{
    private ServiceProvider _provider = null!;

    [SetUp]
    public void SetUp()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddRendering();
        _provider = services.BuildServiceProvider();
    }

    [TearDown]
    public void TearDown() => _provider.Dispose();

    private JsonObject BodyFor(Exception thrown)
    {
        CallToolResult result = CallToolFailureHandler.ToFailureResult(thrown, "FailureProbe", _provider);
        return JsonNode.Parse(string.Join(" ", result.Content.OfType<TextContentBlock>().Select(b => b.Text)))!.AsObject();
    }

    [Test]
    public void NotLoaded_GetsALoadSolutionHint()
    {
        var body = BodyFor(new SolutionNotLoadedException());

        Assert.That(body["errorData"]!["errorCode"]!.GetValue<string>(), Is.EqualTo(FailureCode.SolutionNotLoaded));
        var hints = body["hints"]!.AsArray();
        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0]!["tool"]!.GetValue<string>(), Is.EqualTo("LoadSolution"));
    }

    [Test]
    public async Task CancelledLoad_GetsALoadSolutionHintWithPathAndDoubledTimeout()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);

        var thrown = await Assert.ThrowsAsync<SolutionLoadTimeoutException>(
            async () => await workspaceManager.LoadSolutionAsync(fixture.SolutionPath, null, TimeSpan.FromMilliseconds(1), CancellationToken.None));

        var body = BodyFor(thrown!);

        Assert.That(body["errorData"]!["errorCode"]!.GetValue<string>(), Is.EqualTo(FailureCode.SolutionLoadTimeout));
        var hints = body["hints"]!.AsArray();
        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0]!["tool"]!.GetValue<string>(), Is.EqualTo("LoadSolution"));
        Assert.That(hints[0]!["arguments"]!["solutionPath"]!.GetValue<string>(), Is.EqualTo(fixture.SolutionPath).IgnoreCase);
        // 1 ms rounds up to 1 s; the retry doubles it.
        Assert.That(hints[0]!["arguments"]!["timeoutSeconds"]!.ToString(), Is.EqualTo("2"));
    }

    [Test]
    public void WaitTimeout_GetsAStatusHint()
    {
        var thrown = new SolutionLoadTimeoutException("still loading")
        {
            Facts = [new SolutionNotLoadedHint(SolutionNotLoadedHintKey.WaitTimedOut)],
        };

        var hints = BodyFor(thrown)["hints"]!.AsArray();

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0]!["tool"]!.GetValue<string>(), Is.EqualTo("McpServerStatus"));
    }
}
