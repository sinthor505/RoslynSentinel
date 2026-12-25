using System.Reflection;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Modernization;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Services.Advanced.Asyncify;
using RoslynSentinel.Tests.Engines.Advanced;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Advanced;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// Refusals and findings whose next call travels as a typed fact: each case drives the real tool and then the real render
/// point, so a carrier that renders nothing fails.
/// </summary>
[TestFixture]
public class RefusalRetryCallRenderingTests
{
    // No MigrationCandidateAttribute here: the flag engine injects its own file, and a second declaration would fail the
    // write at validation instead of at the stale-read guard.
    private const string FlagSource = """
        using System.Threading.Tasks;

        public class OrderService
        {
            public int LoadOne(Task<int> t) { return t.Result; }
        }
        """;

    private const string FlaggedSource = """
        public sealed class MigrationCandidateAttribute : System.Attribute
        {
            public MigrationCandidateAttribute(string pattern) { }
        }

        public class OrderService
        {
            [MigrationCandidate("AsyncBridgeCandidate")]
            public int LoadOne() => 1;
        }
        """;

    private const string UnstampedSource = """
        public sealed class ContentHashAttribute(string purpose, string hash) : System.Attribute { }

        public class OrderService
        {
            public int Count() => 1;
        }
        """;

    private const string StaleStampSource = """
        public sealed class ContentHashAttribute(string purpose, string hash) : System.Attribute { }

        public class OrderService
        {
            [ContentHash("Comment", "stale-hash")]
            public int Count() => 1;
        }
        """;

    private static readonly MethodInfo AnyMethod = typeof(RefusalRetryCallRenderingTests).GetMethod(nameof(AnyMethodTarget), BindingFlags.NonPublic | BindingFlags.Static)!;

    private FakeWorkspaceManager _workspaceManager = null!;
    private string _tempDir = null!;

    [SetUp]
    public void SetUp()
    {
        OperationContext.Set(null);
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _tempDir = Path.Combine(Path.GetTempPath(), "RefusalRetryCall_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _workspaceManager.SolutionPath = Path.Combine(_tempDir, "Test.sln");
    }

    [TearDown]
    public void TearDown()
    {
        OperationContext.Set(null);
        _workspaceManager.Dispose();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private static void AnyMethodTarget()
    {
    }

    private string SetSource(string source, string fileName = "OrderService.cs")
    {
        var path = Path.Combine(_tempDir, fileName);
        File.WriteAllText(path, source);
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj", Path.Combine(_tempDir, "TestProj.csproj"), [(fileName, source, path)]));
        return path;
    }

    // The caller last saw other text than the workspace now holds, so the next guarded write is refused as stale.
    private void MakeStale(string path) => _workspaceManager.RecordObserved(new FilePathWrapper(path), "// an older read");

    // callArguments is the caller's own call as the server records it on ToolCallContext; a RetryTargetHint renders as that call
    // with the corrected target. Null keeps the call without arguments, as before.
    internal static async Task<JsonDocument> MarshalAsync(object envelope, string toolName = "Member", IReadOnlyDictionary<string, object?>? callArguments = null)
    {
        var marshaller = new RenderingResultMarshaller(
            new ToolResultMarshaller(NullLogger<ToolResultMarshaller>.Instance),
            new FactRenderDispatcher(new IFactRenderer[] { new ReadTargetHintRenderer(), new FieldSplitHintRenderer(), new RetryTargetHintRenderer() }),
            null);
        if (callArguments is not null)
        {
            OperationContext.Set(new ToolCallContext(null, null, toolName, "miss text test", 0)
            {
                Arguments = callArguments.ToDictionary(pair => pair.Key, pair => JsonSerializer.SerializeToElement(pair.Value), StringComparer.Ordinal),
            });
        }

        try
        {
            var wire = await marshaller.MarshalAsync(
                toolName, AnyMethod, envelope, envelope.GetType(), SentinelToolFactory.WireSerializerOptions, CancellationToken.None);
            return JsonDocument.Parse((string)wire!);
        }
        finally
        {
            if (callArguments is not null)
            {
                OperationContext.Set(null);
            }
        }
    }

    internal static JsonElement ReadFileArguments(JsonDocument wire) => CallArguments(wire, "ReadFile");

    internal static JsonElement CallArguments(JsonDocument wire, string tool)
    {
        Assert.That(wire.RootElement.TryGetProperty("hints", out var hints), Is.True, "the response carries no hints");
        var calls = hints.EnumerateArray()
            .Where(hint => hint.TryGetProperty("tool", out var name) && name.GetString() == tool)
            .ToList();
        Assert.That(calls, Has.Count.EqualTo(1));
        return calls[0].GetProperty("arguments");
    }

    private static void AssertReadsFile(JsonDocument wire, string fileName) =>
        Assert.That(ReadFileArguments(wire).GetProperty("filePath").GetString(), Does.EndWith(fileName));

    // A misspelt-target refusal carries one RetryTargetHint per near name (exactly `candidate` here) and renders it as the
    // caller's own call with the target argument corrected; every other argument is kept as the caller passed it.
    internal static async Task AssertRetryCallAsync(SentinelCallToolResult<object> result, string toolName, string paramName, string path, string wanted, string candidate, string transform)
    {
        Assert.That(
            result.ErrorData!.Facts!.OfType<RetryTargetHint>().Select(hint => (hint.Selection.Name, hint.FailedValue, hint.CorrectedValue)).ToList(),
            Is.EqualTo(new[] { (candidate, wanted, candidate) }));
        using var wire = await MarshalAsync(result, toolName, new Dictionary<string, object?>
        {
            ["reason"] = "miss text test",
            ["filePath"] = path,
            [paramName] = wanted,
            ["transform"] = transform,
        });
        var arguments = CallArguments(wire, toolName);
        Assert.Multiple(() =>
        {
            Assert.That(arguments.GetProperty("filePath").GetString(), Is.EqualTo(path));
            Assert.That(arguments.GetProperty(paramName).GetString(), Is.EqualTo(candidate));
            Assert.That(arguments.GetProperty("transform").GetString(), Is.EqualTo(transform));
        });
    }

    [Test]
    public async Task ApplyUnifiedDiff_ReturnDiff_FindingFact_RendersReadFile()
    {
        var path = SetSource("public class A\n{\n    public int X;\n}\n", "A.cs");
        _workspaceManager.ApplyOtherData = [new OtherDataItem("WriteChokepoint", "m") { Fact = new ReadTargetHint(path) }];
        using var container = TestTools.ToolContainer(_workspaceManager);
        var tools = ActivatorUtilities.CreateInstance<WholeFileWriteTools>(container);

        var payload = await tools.ApplyUnifiedDiffTool(
            reason: "test message", action: ProposedChangeAction.apply, filePath: path,
            unifiedDiff: "@@ -1,4 +1,4 @@\n public class A\n {\n-    public int X;\n+    public int Y;\n }\n", returnDiff: true);

        using var wire = await MarshalAsync(SentinelCallToolResult<object>.Ok(payload));

        AssertReadsFile(wire, "A.cs");
    }

    [TestCase(UnstampedSource, TestName = "BulkComment_SeedWriteRefused_RendersReadFile")]
    [TestCase(StaleStampSource, TestName = "BulkComment_FileWriteRefused_RendersReadFile")]
    public async Task BulkComment_RefusedWrite_RendersReadFile(string source)
    {
        var path = SetSource(source);
        MakeStale(path);
        var commentingEngine = new CommentingEngine(_workspaceManager, new SummaryCommentEditor(_workspaceManager), new FakeLlmClient());
        var tools = new CommentingTools(commentingEngine, _workspaceManager, NullLogger<CommentingTools>.Instance);

        var result = await ToolCall.RunAsync("test", NullLogger.Instance, () => tools.BulkCommentTool(reason: "test message", scope: ScopeLevel.file, filePath: path, dryRun: false));
        using var wire = await MarshalAsync(result);

        AssertReadsFile(wire, "OrderService.cs");
    }

    [Test]
    public async Task FlagMigrationCandidates_RefusedWrite_RendersReadFile()
    {
        var path = SetSource(FlagSource);
        MakeStale(path);
        var tools = TestToolsAdvanced.Create<AsyncifyTools>(_workspaceManager);

        var result = await tools.FlagAsyncMigrationCandidates(
            scope: "targets",
            flagTargets: [new FlagCandidateTarget { FilePath = path, MethodName = "LoadOne", Pattern = "AsyncBridgeCandidate", Score = 55, Reason = "blocking call" }]);
        Assert.That(result.SuccessData!.Succeeded, Is.Zero);
        Assert.That(result.SuccessData.Failed, Is.EqualTo(1));
        using var wire = await MarshalAsync(result);

        AssertReadsFile(wire, "OrderService.cs");
    }

    [Test]
    public async Task ClearMigrationCandidateFlags_RefusedWrite_RendersReadFile()
    {
        var path = SetSource(FlaggedSource);
        MakeStale(path);
        var tools = TestToolsAdvanced.Create<AsyncifyTools>(_workspaceManager);

        var result = await ToolCall.RunAsync("test", NullLogger.Instance, () => tools.ClearAsyncMigrationCandidateFlagsTool(reason: "test message", scope: ScopeLevel.file, filePath: path));
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.StaleRead));
        using var wire = await MarshalAsync(result);

        AssertReadsFile(wire, "OrderService.cs");
    }

    [Test]
    public async Task ConvertSwitch_NoSwitch_ThrownRefusalRendersMemberRead()
    {
        var path = SetSource("public class C\n{\n    public int M() => 1;\n}\n", "C.cs");
        var engine = TestTools.Create<SyntaxUpgradeEngine>(_workspaceManager);
        var refusal = await Assert.ThrowsAsync<NotFoundException>(async () => await engine.ConvertSwitchToExpressionAsync(path, "M"));

        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();
        var surface = new ToolsetResolveResult(
            "claude-lean", ToolSurfaceSource.Inline, new HashSet<string>(StringComparer.Ordinal) { "ReadFile" }, new HashSet<string>(StringComparer.Ordinal));
        services.AddMcpServer().AddRoslynSentinelToolsBasic(services, surface);
        services.AddWorkspaceRoles(_workspaceManager);
        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        using var host = hostBuilder.Build();
        var response = await CallToolFailureHandler.InvokeAsync(
            () => ValueTask.FromException<CallToolResult>(refusal!), "ApplyMethodCodeTransform", CancellationToken.None, host.Services);
        using var wire = JsonDocument.Parse(response.Content.OfType<TextContentBlock>().Single().Text);

        var arguments = ReadFileArguments(wire);
        Assert.Multiple(() =>
        {
            Assert.That(refusal!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
            Assert.That(arguments.GetProperty("filePath").GetString(), Does.EndWith("C.cs"));
            Assert.That(arguments.GetProperty("memberName").GetString(), Is.EqualTo("M"));
            Assert.That(arguments.GetProperty("containerName").GetString(), Is.EqualTo("C"));
        });
    }

    // The split is a typed fact on the refusal; the response carries it as the ready ReplaceSnippet call.
    [Test]
    public async Task Member_Remove_OnMultiVariableField_RendersReplaceSnippetSplitCallOnResponse()
    {
        const string source = "namespace ContosoOrders.Core;\n\npublic class Counters\n{\n    /// <summary>Running counts.</summary>\n    [System.Obsolete(\"old\")]\n    private int _first = 1, _second = 2;\n}\n";
        var path = SetSource(source, "Counters.cs");
        using var container = TestTools.ToolContainer(_workspaceManager);
        var tools = ActivatorUtilities.CreateInstance<RefactoringStructuralTools>(container);

        var refusal = await ToolCall.RunAsync("test", NullLogger.Instance, () => tools.MemberTool(reason: "test message", path, MemberAction.remove, memberName: "_first"));

        RoslynSentinel.Tests.Support.ErrorAssert.Is(refusal.ErrorData, FailureCode.TargetIneligible);
        Assert.That(File.ReadAllText(path), Is.EqualTo(source));

        using var wire = await MarshalAsync(refusal);

        var arguments = CallArguments(wire, "ReplaceSnippet");
        Assert.Multiple(() =>
        {
            Assert.That(arguments.GetProperty("action").GetString(), Is.EqualTo("apply"));
            Assert.That(arguments.GetProperty("filePath").GetString(), Does.EndWith("Counters.cs"));
            Assert.That(arguments.GetProperty("oldContent").GetString(), Is.EqualTo("/// <summary>Running counts.</summary>\n    [System.Obsolete(\"old\")]\n    private int _first = 1, _second = 2;"));
            Assert.That(arguments.GetProperty("newContent").GetString(), Is.EqualTo("/// <summary>Running counts.</summary>\n[System.Obsolete(\"old\")]\nprivate int _first = 1;\n/// <summary>Running counts.</summary>\n[System.Obsolete(\"old\")]\nprivate int _second = 2;"));
            Assert.That(arguments.GetProperty("matchLine").ToString(), Is.EqualTo("5"));
        });
    }
}
