using System.Reflection;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Server;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// T7a (plan_shared_text_builders_typed_facts Step 26, slice 26e): a file-not-found raised by the real ReadFile tool
/// carries its Candidate fact to the rendered response as one ReadFile NextCall hint. The error comes from the tool
/// entry point over an in-memory solution; the render runs through the same pass-through seam as RenderSeamTests,
/// with FileNotFoundHintRenderer in the dispatcher. Asserts structured fields only (Kind, Tool, Arguments), never wording.
/// </summary>
[TestFixture]
[Category("WorkspaceTools")]
public class FileNotFoundHintReachesResponseTests
{
    private const string ProjectName = "TestProj";
    private const string NearFileName = "OrderPricingCalculator.cs";
    private const string MisspeltFileName = "OrderPricingCalculater.cs";
    private const string ReadFileToolName = "ReadFile";

    private const string NearSource = """
        public class OrderPricingCalculator
        {
            public int ComputeTotal(int rate) => rate;
        }
        """;

    private ServiceProvider _provider = null!;
    private IWorkspaceManager _workspace = null!;
    private WorkspaceTools _tools = null!;

    [SetUp]
    public void SetUp()
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddRoslynSentinelEnginesBasic();
        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.AddRoslynSentinelToolsBasic(services, ShippedToolsets.Resolve(new HashSet<string>(["Workspace"], StringComparer.OrdinalIgnoreCase)));

        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());
        _provider = services.BuildServiceProvider();
        _workspace = _provider.GetRequiredService<IWorkspaceManager>();
        _tools = _provider.GetRequiredService<WorkspaceTools>();
    }

    [TearDown]
    public void TearDown() => _provider.Dispose();

    [Test]
    public async Task ReadFile_MisspeltFile_CandidateHintReachesResponse()
    {
        var root = Path.Combine(Path.GetTempPath(), ProjectName);
        var nearPath = Path.Combine(root, NearFileName);
        var misspeltPath = Path.Combine(root, MisspeltFileName);
        _workspace.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(ProjectName, [(nearPath, NearSource)]));

        var result = await ToolCall.RunAsync("test", NullLogger.Instance, () => _tools.ReadFileTool(reason: "test message", misspeltPath));
        var rendered = await RenderedReturnedAsync(result);

        Assert.That(rendered.IsError, Is.True);
        Assert.That(rendered.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var hints = rendered.Hints;
        Assert.That(hints, Is.Not.Null);
        Assert.That(hints!, Has.Count.EqualTo(1));
        Assert.That(hints![0].Kind, Is.EqualTo(ResponseHintKind.NextCall));
        Assert.That(hints[0].Tool, Is.EqualTo(ReadFileToolName));
        Assert.That(hints[0].Arguments!["filePath"], Is.EqualTo(nearPath), "the hint names the candidate the misspelling meant");
    }

    // Routes a returned result through the rendering marshaller over a pass-through inner marshaller, as RenderSeamTests does,
    // with FileNotFoundHintRenderer in the dispatcher (RenderSeamTests' own dispatcher has only the DocHint and ThreadSafety renderers).
    private static async Task<SentinelCallToolResult<object>> RenderedReturnedAsync(SentinelCallToolResult<object> result)
    {
        var marshaller = new RenderingResultMarshaller(
            new PassThroughMarshaller(),
            new FactRenderDispatcher(new IFactRenderer[] { new FileNotFoundHintRenderer() }),
            null);
        var rendered = await marshaller.MarshalAsync(
            ReadFileToolName, null!, result, typeof(SentinelCallToolResult<object>), SentinelToolFactory.WireSerializerOptions, CancellationToken.None);
        return (SentinelCallToolResult<object>)rendered!;
    }

    private sealed class PassThroughMarshaller : IToolResultMarshaller
    {
        public ValueTask<object?> MarshalAsync(
            string toolName, MethodInfo method, object? result, Type? returnType, JsonSerializerOptions serializerOptions, CancellationToken cancellationToken) =>
            new(result);
    }
}
