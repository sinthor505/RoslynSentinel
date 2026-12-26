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
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Engines.Modernization;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Services.Advanced.Asyncify;
using RoslynSentinel.Services.Core.Vocabulary;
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

    private static void AssertReadsFile(JsonDocument wire, string fileName) =>
        Assert.That(RefusalRetryCallAssertions.ReadFileArguments(wire).GetProperty("filePath").GetString(), Does.EndWith(fileName));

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

        using var wire = await RefusalRetryCallAssertions.MarshalAsync(SentinelCallToolResult<object>.Ok(payload));

        AssertReadsFile(wire, "A.cs");
    }

    [TestCase(UnstampedSource, TestName = "BulkComment_SeedWriteRefused_RendersReadFile")]
    [TestCase(StaleStampSource, TestName = "BulkComment_FileWriteRefused_RendersReadFile")]
    public async Task BulkComment_RefusedWrite_RendersReadFile(string source)
    {
        var path = SetSource(source);
        MakeStale(path);
        var commentingEngine = new CommentingEngine(_workspaceManager, new SummaryCommentEditor(_workspaceManager), new FakeLlmClient());
        var tools = new CommentingTools(
            new RoslynSentinel.Services.Advanced.Refactoring.CommentingService(commentingEngine, _workspaceManager, NullLogger<CommentingTools>.Instance),
            NullLogger<CommentingTools>.Instance);

        var result = await ToolCall.RunAsync("test", NullLogger.Instance, () => tools.BulkCommentTool(reason: "test message", scope: ScopeLevel.file, filePath: path, dryRun: false));
        using var wire = await RefusalRetryCallAssertions.MarshalAsync(result);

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
        using var wire = await RefusalRetryCallAssertions.MarshalAsync(result);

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
        using var wire = await RefusalRetryCallAssertions.MarshalAsync(result);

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

        var arguments = RefusalRetryCallAssertions.ReadFileArguments(wire);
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

        using var wire = await RefusalRetryCallAssertions.MarshalAsync(refusal);

        var arguments = RefusalRetryCallAssertions.CallArguments(wire, "ReplaceSnippet");
        Assert.Multiple(() =>
        {
            Assert.That(arguments.GetProperty("action").GetString(), Is.EqualTo("apply"));
            Assert.That(arguments.GetProperty("filePath").GetString(), Does.EndWith("Counters.cs"));
            Assert.That(arguments.GetProperty("oldContent").GetString(), Is.EqualTo("/// <summary>Running counts.</summary>\n    [System.Obsolete(\"old\")]\n    private int _first = 1, _second = 2;"));
            Assert.That(arguments.GetProperty("newContent").GetString(), Is.EqualTo("/// <summary>Running counts.</summary>\n[System.Obsolete(\"old\")]\nprivate int _first = 1;\n/// <summary>Running counts.</summary>\n[System.Obsolete(\"old\")]\nprivate int _second = 2;"));
            Assert.That(arguments.GetProperty("matchLine").ToString(), Is.EqualTo("5"));
        });
    }

    // The near-miss removal writes nothing; the rendered hint repeats the call with the near name, and that call removes it.
    [Test]
    public async Task ModifyBaseType_RemoveNearName_RenderedRetryRemovesTheBaseType()
    {
        var path = SetSource("public interface IPriced { }\npublic class Calculator : IPriced { }\n", "Calculator.cs");
        using var container = TestTools.ToolContainer(_workspaceManager);
        var tools = ActivatorUtilities.CreateInstance<RefactoringStructuralTools>(container);

        var miss = await tools.ModifyBaseTypeTool("test message", path, "Calculator", "IPriceed", AddRemoveAction.remove);

        using var wire = await RefusalRetryCallAssertions.MarshalAsync(SentinelCallToolResult<object>.Ok(miss), "ModifyBaseType", new Dictionary<string, object?>
        {
            ["reason"] = "test message",
            ["filePath"] = path,
            ["typeName"] = "Calculator",
            ["baseTypeName"] = "IPriceed",
            ["action"] = "remove",
        });
        var arguments = RefusalRetryCallAssertions.CallArguments(wire, "ModifyBaseType");
        var corrected = arguments.GetProperty("baseTypeName").GetString()!;
        Assert.That(corrected, Is.EqualTo("IPriced"));

        var retried = await tools.ModifyBaseTypeTool(
            "test message", arguments.GetProperty("filePath").GetString(), arguments.GetProperty("typeName").GetString(), corrected, AddRemoveAction.remove);

        Assert.That(retried.AffectedFiles, Has.Count.EqualTo(1));
    }
}
