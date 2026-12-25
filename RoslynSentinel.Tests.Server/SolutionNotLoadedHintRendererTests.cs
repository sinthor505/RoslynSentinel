using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// The not-loaded fact renders one LoadSolution call per solution candidate (a path-less one when there is none) and the listing of the
/// searched directory, through both render paths. Candidates come from a fake source, so nothing depends on the machine's files.
/// Asserts hint tools and argument values only, never wording.
/// </summary>
[TestFixture]
public class SolutionNotLoadedHintRendererTests
{
    private const string SearchDirectory = "SampleRepo";

    private static readonly string[] Candidates = ["First.sln", "Second.slnx", "Third.sln"];

    private static SolutionNotLoadedHint NotLoaded => new(SolutionNotLoadedHintKey.NotLoaded);

    private static IReadOnlyList<ResponseHint> Render(
        Func<SolutionCandidates?>? source, SolutionNotLoadedHint? fact = null, Func<string, bool>? isCallable = null) =>
        new FactRenderDispatcher(new IFactRenderer[] { new SolutionNotLoadedHintRenderer() })
            .Render([fact ?? NotLoaded], new RenderContext(null, isCallable ?? (_ => true), SolutionCandidates: source));

    private static string?[] Calls(IReadOnlyList<ResponseHint> hints) =>
        hints.Select(h => h.Tool + ":" + string.Join(",", (h.Arguments ?? new Dictionary<string, string>()).Select(a => a.Key + "=" + a.Value))).ToArray();

    [Test]
    public void Candidates_GiveOneLoadCallEach_ThenTheListing()
    {
        var hints = Render(() => new SolutionCandidates(SearchDirectory, Candidates));

        Assert.That(Calls(hints), Is.EqualTo(new[]
        {
            "LoadSolution:solutionPath=First.sln",
            "LoadSolution:solutionPath=Second.slnx",
            "LoadSolution:solutionPath=Third.sln",
            "ListWorkspaceSolutions:workspacePath=SampleRepo",
        }));
    }

    [Test]
    public void NoCandidates_GiveThePathlessLoadCall_AndTheListing()
    {
        var hints = Render(() => new SolutionCandidates(SearchDirectory, []));

        Assert.That(Calls(hints), Is.EqualTo(new[] { "LoadSolution:", "ListWorkspaceSolutions:workspacePath=SampleRepo" }));
    }

    [Test]
    public void NoSearchedDirectory_GivesNoListing()
    {
        var hints = Render(() => new SolutionCandidates(null, ["First.sln"]));

        Assert.That(Calls(hints), Is.EqualTo(new[] { "LoadSolution:solutionPath=First.sln" }));
    }

    [Test]
    public void ListingNotCallable_StillGivesTheCandidateLoadCalls()
    {
        var hints = Render(() => new SolutionCandidates(SearchDirectory, ["First.sln"]), isCallable: tool => tool != "ListWorkspaceSolutions");

        Assert.That(Calls(hints), Is.EqualTo(new[] { "LoadSolution:solutionPath=First.sln" }));
    }

    [Test]
    public void NoSource_GivesThePathlessLoadCall()
    {
        Assert.That(Calls(Render(null)), Is.EqualTo(new[] { "LoadSolution:" }));
    }

    [Test]
    public void ThrowingSource_GivesThePathlessLoadCall()
    {
        var hints = Render(() => throw new IOException("search failed"));

        Assert.That(Calls(hints), Is.EqualTo(new[] { "LoadSolution:" }));
    }

    [TestCase(SolutionNotLoadedHintKey.WaitTimedOut)]
    [TestCase(SolutionNotLoadedHintKey.CancelledAfterTimeout)]
    public void OtherKeys_DoNotSearch(SolutionNotLoadedHintKey key)
    {
        var searches = 0;

        Render(() => { searches++; return new SolutionCandidates(SearchDirectory, Candidates); }, new SolutionNotLoadedHint(key, 60, "Sample.slnx"));

        Assert.That(searches, Is.Zero);
    }

    [Test]
    public void ThrownError_ThroughTheFailureHandler_CarriesTheCandidateCalls()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddRendering();
        services.AddSingleton<ISolutionCandidateSource>(new FakeSource());
        using var provider = services.BuildServiceProvider();

        var result = CallToolFailureHandler.ToFailureResult(new SolutionNotLoadedException(), "FailureProbe", provider);

        var body = Body(result);
        Assert.That(body["errorData"]!["errorCode"]!.GetValue<string>(), Is.EqualTo(FailureCode.SolutionNotLoaded));
        Assert.That(LoadPaths(body), Is.EqualTo(Candidates));
    }

    [Test]
    public async Task ReturnedError_ThroughTheRegisteredMarshaller_CarriesTheCandidateCalls_InClaudeLean()
    {
        using var host = BuildLeanHost();
        var marshaller = host.Services.GetRequiredService<IToolResultMarshaller>();
        var refused = new SentinelCallToolResult<object>
        {
            IsError = true,
            ErrorData = new ResultError(FailureCode.SolutionNotLoaded, "not loaded") { Facts = [NotLoaded] },
        };

        var rendered = await marshaller.MarshalAsync(
            "ReadFile", typeof(object).GetMethod(nameof(ToString))!, refused, typeof(SentinelCallToolResult<object>),
            SentinelToolFactory.WireSerializerOptions, CancellationToken.None);

        // The wire marshaller returns the envelope already serialized; the SDK emits that string verbatim.
        Assert.That(rendered, Is.InstanceOf<string>());
        var body = JsonNode.Parse((string)rendered!)!.AsObject();
        Assert.That(LoadPaths(body), Is.EqualTo(Candidates));
        Assert.That(body["hints"]!.AsArray().Select(h => h!["tool"]!.GetValue<string>()), Has.None.EqualTo("ListWorkspaceSolutions"));
    }

    [Test]
    public void WorkspaceManager_IsRegisteredAsTheCandidateSource()
    {
        var manager = FakeWorkspaceManager.ReadWrite();
        using var provider = new ServiceCollection().AddWorkspaceRoles(manager).BuildServiceProvider();

        var source = provider.GetRequiredService<ISolutionCandidateSource>();

        Assert.That(source, Is.SameAs(manager.Candidates));
        Assert.That((object)source, Is.Not.SameAs(manager));
    }

    // The claude-lean registration of the real host, with the fake source registered last so it wins over the workspace role.
    private static IHost BuildLeanHost()
    {
        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();

        var enabled = new HashSet<string>(["LoadSolution", "ReadFile"], StringComparer.Ordinal);
        var surface = new ToolsetResolveResult("claude-lean", ToolSurfaceSource.Inline, enabled, new HashSet<string>(StringComparer.Ordinal));
        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.AddRoslynSentinelToolsBasic(services, surface);

        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());
        services.AddSingleton<ISolutionCandidateSource>(new FakeSource());

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        return hostBuilder.Build();
    }

    private static JsonObject Body(CallToolResult result) =>
        JsonNode.Parse(string.Join(" ", result.Content.OfType<TextContentBlock>().Select(b => b.Text)))!.AsObject();

    private static string[] LoadPaths(JsonObject body) =>
        body["hints"]!.AsArray()
            .Where(h => h!["tool"]!.GetValue<string>() == "LoadSolution")
            .Select(h => h!["arguments"]!["solutionPath"]!.GetValue<string>())
            .ToArray();

    private sealed class FakeSource : ISolutionCandidateSource
    {
        public SolutionCandidates GetSolutionCandidates() => new(SearchDirectory, Candidates);
    }
}
