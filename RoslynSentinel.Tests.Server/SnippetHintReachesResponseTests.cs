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
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// T7c (plan_shared_text_builders_typed_facts Step 40): a snippet miss raised by the real ReplaceSnippet tool, with
/// oldContent that matches nothing, carries its EditContentNoMatch fact to the rendered response as two Member NextCall
/// hints (operation replace, then operation remove). The error comes from the tool entry point over an in-memory
/// solution; the render runs through the same pass-through seam as FileNotFoundHintReachesResponseTests, with
/// SnippetHintRenderer in the dispatcher. Asserts structured fields only (Kind, Tool, Arguments), never wording.
/// </summary>
[TestFixture]
[Category("WorkspaceTools")]
public class SnippetHintReachesResponseTests
{
    private const string ProjectName = "TestProj";
    private const string FileName = "Notes.cs";
    private const string ReplaceSnippetToolName = "ReplaceSnippet";
    private const string MemberToolName = "Member";
    private const string MissingOldContent = "public int Missing = 9;";

    private const string Source = """
        namespace Contoso.Core;

        public class Notes
        {
            public int Count = 2;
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
    public async Task ReplaceSnippet_OldContentMatchesNothing_MemberHintsReachResponse()
    {
        var path = Path.Combine(Path.GetTempPath(), ProjectName, FileName);
        _workspace.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(ProjectName, [(path, Source)]));

        var result = await ToolCall.RunAsync("test", NullLogger.Instance, () => _tools.ReplaceSnippetTool(
            reason: "test message",
            action: ProposedChangeAction.apply,
            filePath: path,
            oldContent: MissingOldContent,
            newContent: "public int Missing = 10;"));
        var rendered = await RenderedReturnedAsync(result);

        Assert.That(rendered.IsError, Is.True);
        Assert.That(rendered.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var hints = rendered.Hints;
        Assert.That(hints, Is.Not.Null);
        Assert.That(hints!, Has.Count.EqualTo(2));
        Assert.That(hints![0].Kind, Is.EqualTo(ResponseHintKind.NextCall));
        Assert.That(hints[0].Tool, Is.EqualTo(MemberToolName));
        Assert.That(hints[0].Arguments!["operation"], Is.EqualTo("replace"));
        Assert.That(hints[1].Kind, Is.EqualTo(ResponseHintKind.NextCall));
        Assert.That(hints[1].Tool, Is.EqualTo(MemberToolName));
        Assert.That(hints[1].Arguments!["operation"], Is.EqualTo("remove"));
    }

    // Routes a returned result through the rendering marshaller over a pass-through inner marshaller, as
    // FileNotFoundHintReachesResponseTests does, with SnippetHintRenderer in the dispatcher.
    private static async Task<SentinelCallToolResult<T>> RenderedReturnedAsync<T>(SentinelCallToolResult<T> result)
    {
        var marshaller = new RenderingResultMarshaller(
            new PassThroughMarshaller(),
            new FactRenderDispatcher(new IFactRenderer[] { new SnippetHintRenderer() }),
            null);
        var rendered = await marshaller.MarshalAsync(
            ReplaceSnippetToolName, null!, result, typeof(SentinelCallToolResult<T>), SentinelToolFactory.WireSerializerOptions, CancellationToken.None);
        return (SentinelCallToolResult<T>)rendered!;
    }

    private sealed class PassThroughMarshaller : IToolResultMarshaller
    {
        public ValueTask<object?> MarshalAsync(
            string toolName, MethodInfo method, object? result, Type? returnType, JsonSerializerOptions serializerOptions, CancellationToken cancellationToken) =>
            new(result);
    }
}
