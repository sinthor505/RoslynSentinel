using System.Reflection;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Server;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;
using RoslynSentinel.Tools.Experimental;

namespace RoslynSentinel.Tests.Tools.Experimental;

/// <summary>
/// T7b (plan_shared_text_builders_typed_facts Step 38): a declaration miss with no near name, raised by the real CodeTransformTools
/// entry point, carries its DeclarationNotFoundHint fact to the rendered response as one GetFileOutline NextCall hint. The error comes
/// from the tool entry point over an in-memory solution; the render runs through the same pass-through seam as FileNotFoundHintReachesResponseTests,
/// with DeclarationNotFoundHintRenderer in the dispatcher. Asserts structured fields only (Kind, Tool), never wording.
/// </summary>
[TestFixture]
[Category("CodeTransformTools")]
public class DeclarationNotFoundHintReachesResponseTests
{
    private const string ProjectName = "TestProj";
    private const string FileName = "OrderPricingCalculator.cs";
    private const string TransformToolName = "ApplyMethodCodeTransform";
    private const string GetFileOutlineToolName = "GetFileOutline";

    private const string Source = """
        public class OrderPricingCalculator
        {
            public int ComputeTotal(int rate) => rate;
        }
        """;

    private ServiceProvider _provider = null!;
    private IWorkspaceManager _workspace = null!;
    private CodeTransformTools _tools = null!;

    [SetUp]
    public void SetUp()
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddRoslynSentinelEnginesBasic();
        services.AddRoslynSentinelEnginesAdvanced();
        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.AddRoslynSentinelToolsAdvanced(
            services, ShippedToolsets.Resolve(new HashSet<string>(["Experimental"], StringComparer.OrdinalIgnoreCase)));

        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());
        _provider = services.BuildServiceProvider();
        _workspace = _provider.GetRequiredService<IWorkspaceManager>();
        _tools = _provider.GetRequiredService<CodeTransformTools>();
    }

    [TearDown]
    public void TearDown() => _provider.Dispose();

    [Test]
    public async Task ApplyMethodCodeTransform_NoSimilarMethodName_GetFileOutlineHintReachesResponse()
    {
        var path = Path.Combine(Path.GetTempPath(), ProjectName, FileName);
        _workspace.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(ProjectName, [(path, Source)]));

        var result = await _tools.ApplyMethodCodeTransform("test message", path, "Qzxvbnm", "make_method_static");
        var rendered = await RenderedReturnedAsync(result);

        Assert.That(rendered.IsError, Is.True);
        Assert.That(rendered.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var hints = rendered.Hints;
        Assert.That(hints, Is.Not.Null);
        Assert.That(hints!, Has.Count.EqualTo(1));
        Assert.That(hints![0].Kind, Is.EqualTo(ResponseHintKind.NextCall));
        Assert.That(hints[0].Tool, Is.EqualTo(GetFileOutlineToolName));
    }

    // Routes a returned result through the rendering marshaller over a pass-through inner marshaller, as FileNotFoundHintReachesResponseTests does,
    // with DeclarationNotFoundHintRenderer in the dispatcher.
    private static async Task<SentinelCallToolResult<object>> RenderedReturnedAsync(SentinelCallToolResult<object> result)
    {
        var marshaller = new RenderingResultMarshaller(
            new PassThroughMarshaller(),
            new FactRenderDispatcher(new IFactRenderer[] { new DeclarationNotFoundHintRenderer() }),
            null);
        var rendered = await marshaller.MarshalAsync(
            TransformToolName, null!, result, typeof(SentinelCallToolResult<object>), SentinelToolFactory.WireSerializerOptions, CancellationToken.None);
        return (SentinelCallToolResult<object>)rendered!;
    }

    private sealed class PassThroughMarshaller : IToolResultMarshaller
    {
        public ValueTask<object?> MarshalAsync(
            string toolName, MethodInfo method, object? result, Type? returnType, JsonSerializerOptions serializerOptions, CancellationToken cancellationToken) =>
            new(result);
    }
}
