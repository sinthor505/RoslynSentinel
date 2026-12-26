using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Basic.DeclarationEdit;
using RoslynSentinel.Engines.Basic.ProjectStructure;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Engines.Modernization;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Services.Advanced.Asyncify;
using RoslynSentinel.Services.Basic.BuildTest;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Services.Core.WorkspaceManagement;
using RoslynSentinel.Tests.Engines.Advanced;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Advanced;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// The hint sites of Build, RunTest, ExternalFileDrift, ProjectDoc, LoadSolution and the mutation breaker: each case renders
/// through the real route (CallToolFailureHandler for a thrown error, RenderingResultMarshaller for a returned one), so a
/// site whose fact renders nothing fails. Asserts error codes, hint tool names and argument values, never wording.
/// </summary>
[TestFixture]
public class ServiceHintRenderingTests
{
    private const string CandidateSolution = @"C:\repo\Candidate.slnx";

    private FakeWorkspaceManager _workspace = null!;
    private string _tempDir = null!;
    private ServiceProvider _tools = null!;
    private ServiceProvider _rendering = null!;

    public enum DriftCase
    {
        AcknowledgeWithoutFiles,
        AcknowledgeUnmatchedName,
        AcknowledgeBlankNames,
        AcknowledgePartlyUnmatched,
        LedgerListUnresolved,
        LedgerFixWithoutIds,
        LedgerFixUnknownId,
        LedgerFixBlankIds,
        LedgerFixLeavesUnresolved,
    }

    public enum DocCase
    {
        ReadMissWithSimilarName,
        ReadMissWithoutSimilarName,
        ReadAmbiguous,
        ReadWithoutSolution,
        ValidateInvalidId,
        CloseInvalidId,
        CloseMissingId,
    }

    public enum BreakerCase
    {
        BulkComment,
        FlagMigrationCandidates,
    }

    [SetUp]
    public void SetUp()
    {
        OperationContext.Set(null);
        _workspace = FakeWorkspaceManager.ReadWrite();
        _tempDir = Path.Combine(Path.GetTempPath(), "ServiceHint_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _workspace.SolutionPath = Path.Combine(_tempDir, "Test.sln");
        _tools = TestTools.ToolContainer(_workspace);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddRendering();
        services.AddSingleton<ISolutionCandidateSource>(new OneCandidate());
        _rendering = services.BuildServiceProvider();
    }

    [TearDown]
    public void TearDown()
    {
        OperationContext.Set(null);
        _tools.Dispose();
        _rendering.Dispose();
        _workspace.Dispose();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    // ── Build ────────────────────────────────────────────────────────────────

    [Test]
    public async Task Build_ScopeResolvesNothing_RendersSolutionListing()
    {
        _workspace.SetTestSolution(TestSolutionBuilder.CreateEmptySolution());

        using var wire = await RunAsync("Build", () => BuildAsync(BuildVerifyLevel.quickBuild));

        AssertErrorCode(wire, FailureCode.NoProjects);
        AssertCalls(wire, Call("ListAll", ("kind", "all")));
    }

    [Test]
    public async Task FailedBuild_RendersQuickBuild()
    {
        LoadProject("public class C { public int M() => \"x\"; }");

        using var wire = await RunAsync("Build", () => BuildAsync(BuildVerifyLevel.quickBuild));

        AssertCalls(wire, Call("Build", ("level", "quickBuild")));
    }

    [Test]
    public async Task FailedBuild_WithExternalDrift_RendersDriftListAndGitStatus()
    {
        var path = LoadProject("public class C { public int M() => \"x\"; }");
        _workspace.ExternalFileChanges.Add(path);

        using var wire = await RunAsync("Build", () => BuildAsync(BuildVerifyLevel.quickBuild));

        AssertCalls(wire,
            Call("Build", ("level", "quickBuild")),
            Call("ExternalFileDrift", ("operation", "List")),
            Call("Git", ("operation", "status")));
    }

    [Test]
    public async Task FailedBuild_UnrestoredProject_RendersForcedReload()
    {
        LoadProject("public class C { public Missing M; }");
        File.WriteAllText(
            Path.Combine(_tempDir, "TestProj.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");

        using var wire = await RunAsync("Build", () => BuildAsync(BuildVerifyLevel.quickBuild));

        AssertCalls(wire,
            Call("Build", ("level", "quickBuild")),
            Call("LoadSolution", ("solutionPath", _workspace.SolutionPath!), ("forceReload", "true")));
    }

    // ── RunTest ──────────────────────────────────────────────────────────────
    // A real RunTest needs a dotnet test process, so the service's own rerun fact goes on a plain result.

    [Test]
    public async Task RunTest_FailedTest_RendersRerunOfTheFirstFailure()
    {
        var run = new TestRunResult(
            TestRunOutcome.TestsFailed, 1, 1, 0, 1, 0, [],
            [new TestCaseResult("Ns.Fixture.Fails", TestOutcome.Failed, TimeSpan.Zero, "boom", null, ClassName: "Ns.Fixture")],
            null, null, TimeSpan.Zero);
        var fact = WorkspaceBuildTestService.FirstFailureRerunHint(run);
        Assert.That(fact, Is.Not.Null);

        var envelope = new SentinelCallToolResult<object> { IsError = true, SuccessData = run with { Facts = [fact!] } };
        using var wire = await RunAsync("RunTest", () => Task.FromResult<object>(envelope));

        var arguments = SingleCall(wire, "RunTest");
        Assert.That(arguments.GetProperty("filter").GetString(), Is.EqualTo(fact!.Filter).And.Contains("Ns.Fixture"));
    }

    // ── ExternalFileDrift ────────────────────────────────────────────────────

    [TestCase(DriftCase.AcknowledgeWithoutFiles, FailureCode.InvalidArgument)]
    [TestCase(DriftCase.AcknowledgeUnmatchedName, FailureCode.NotFound)]
    [TestCase(DriftCase.AcknowledgeBlankNames, FailureCode.NotFound)]
    [TestCase(DriftCase.AcknowledgePartlyUnmatched, null)]
    [TestCase(DriftCase.LedgerListUnresolved, null)]
    [TestCase(DriftCase.LedgerFixWithoutIds, FailureCode.InvalidArgument)]
    [TestCase(DriftCase.LedgerFixUnknownId, FailureCode.NotFound)]
    [TestCase(DriftCase.LedgerFixBlankIds, FailureCode.InvalidArgument)]
    [TestCase(DriftCase.LedgerFixLeavesUnresolved, null)]
    public async Task ExternalFileDrift_RendersNextCalls(DriftCase driftCase, string? errorCode)
    {
        _workspace.ExternalFileChanges.Add(Path.Combine(_tempDir, "Alpha.cs"));
        _workspace.ExternalFileChanges.Add(Path.Combine(_tempDir, "Zulu.cs"));

        var (operation, files, entryIds) = driftCase switch
        {
            DriftCase.AcknowledgeWithoutFiles => (ExternalFileDriftOperation.Acknowledge, (string?)null, (string?)null),
            DriftCase.AcknowledgeUnmatchedName => (ExternalFileDriftOperation.Acknowledge, "Alpah.cs", null),
            DriftCase.AcknowledgeBlankNames => (ExternalFileDriftOperation.Acknowledge, "[\" \"]", null),
            DriftCase.AcknowledgePartlyUnmatched => (ExternalFileDriftOperation.Acknowledge, "Zulu.cs,Alpah.cs", null),
            DriftCase.LedgerListUnresolved => (ExternalFileDriftOperation.LedgerList, null, null),
            DriftCase.LedgerFixWithoutIds => (ExternalFileDriftOperation.LedgerFix, null, null),
            DriftCase.LedgerFixUnknownId => (ExternalFileDriftOperation.LedgerFix, null, "entry-9"),
            DriftCase.LedgerFixBlankIds => (ExternalFileDriftOperation.LedgerFix, null, "[\" \"]"),
            _ => (ExternalFileDriftOperation.LedgerFix, null, "entry-1"),
        };

        if (operation is ExternalFileDriftOperation.LedgerList or ExternalFileDriftOperation.LedgerFix)
        {
            OpenLedger("entry-1", "entry-2");
        }

        var callArguments = new Dictionary<string, string> { ["operation"] = operation.ToString() };
        if (files is not null)
        {
            callArguments["files"] = files;
        }

        if (entryIds is not null)
        {
            callArguments["entryIds"] = entryIds;
        }

        SetCallArguments("ExternalFileDrift", callArguments);

        using var wire = await RunAsync("ExternalFileDrift", () => Task.FromResult<object>(
            ActivatorUtilities.CreateInstance<AdminTools>(_tools).ExternalFileDriftTool("test message", operation, files, entryIds: entryIds)));

        var list = Call("ExternalFileDrift", ("operation", "List"));
        var ledgerList = Call("ExternalFileDrift", ("operation", "LedgerList"));
        var retryName = Call("ExternalFileDrift", ("operation", "Acknowledge"), ("files", "Alpha.cs"));
        ExpectedCall[] expected = driftCase switch
        {
            DriftCase.AcknowledgeWithoutFiles =>
                [list, Call("ExternalFileDrift", ("operation", "Acknowledge"), ("acknowledgeScope", "ConfirmAll"))],
            DriftCase.AcknowledgeUnmatchedName or DriftCase.AcknowledgePartlyUnmatched => [retryName, list],
            DriftCase.AcknowledgeBlankNames => [list],
            DriftCase.LedgerListUnresolved =>
            [
                Call("ExternalFileDrift", ("operation", "LedgerFix"), ("entryIds", "entry-1")),
                Call("ExternalFileDrift", ("operation", "LedgerRelease")),
            ],
            DriftCase.LedgerFixUnknownId =>
                [Call("ExternalFileDrift", ("operation", "LedgerFix"), ("entryIds", "entry-1")),
                 Call("ExternalFileDrift", ("operation", "LedgerFix"), ("entryIds", "entry-2")), ledgerList],
            _ => [ledgerList],
        };

        if (errorCode is not null)
        {
            AssertErrorCode(wire, errorCode);
        }

        AssertCalls(wire, expected);
    }

    // ── ProjectDoc ───────────────────────────────────────────────────────────

    [TestCase(DocCase.ReadMissWithSimilarName, FailureCode.NotFound)]
    [TestCase(DocCase.ReadMissWithoutSimilarName, FailureCode.NotFound)]
    [TestCase(DocCase.ReadAmbiguous, FailureCode.Ambiguous)]
    [TestCase(DocCase.ReadWithoutSolution, FailureCode.SolutionNotLoaded)]
    [TestCase(DocCase.ValidateInvalidId, FailureCode.InvalidArgument)]
    [TestCase(DocCase.CloseInvalidId, FailureCode.InvalidArgument)]
    [TestCase(DocCase.CloseMissingId, FailureCode.InvalidArgument)]
    public async Task ProjectDocRefusal_RendersNextCalls(DocCase docCase, string errorCode)
    {
        WriteDoc("plans", "plan_alpha.md");
        WriteDoc("handoffs", "twin.md");
        WriteDoc("completed", "twin.md");
        if (docCase == DocCase.ReadWithoutSolution)
        {
            _workspace.SolutionPath = null;
        }

        var (action, name, content) = docCase switch
        {
            DocCase.ReadMissWithSimilarName => (DocAction.read, "plan_alpah.md", (string?)null),
            DocCase.ReadMissWithoutSimilarName => (DocAction.read, "qqqqqqqq.md", null),
            DocCase.ReadAmbiguous => (DocAction.read, "twin.md", null),
            DocCase.ReadWithoutSolution => (DocAction.read, "plan_alpha.md", null),
            DocCase.ValidateInvalidId => (DocAction.validate, "..", null),
            DocCase.CloseInvalidId => (DocAction.close, "..", "IMPLEMENTED"),
            _ => (DocAction.close, "no-such-doc", "IMPLEMENTED"),
        };
        SetCallArguments("ProjectDoc", new() { ["action"] = action.ToString(), ["docType"] = "plan", ["name"] = name });
        var tools = Support.Basic.TestTools.Create<DocumentationTools>(_workspace);

        using var wire = await RunAsync("ProjectDoc", () => Task.FromResult(tools.ProjectDocTool("test message", action, DocType.plan, name, content)));

        // docType is required by the tool's schema, so every rendered ProjectDoc call must carry it.
        var list = Call("ProjectDoc", ("action", "list"), ("docType", "plan"));
        var trailers = Call("ProjectDoc", ("action", "trailers"), ("docType", "plan"));
        ExpectedCall[] expected = docCase switch
        {
            DocCase.ReadMissWithSimilarName => [Call("ProjectDoc", ("action", "read"), ("name", "current/plans/plan_alpha.md")), list],
            DocCase.ReadMissWithoutSimilarName => [list],
            DocCase.ReadAmbiguous =>
            [
                Call("ProjectDoc", ("action", "read"), ("name", "current/completed/twin.md")),
                Call("ProjectDoc", ("action", "read"), ("name", "current/handoffs/twin.md")),
            ],
            DocCase.ReadWithoutSolution => [Call("LoadSolution", ("solutionPath", CandidateSolution))],
            DocCase.CloseMissingId => [list],
            _ => [trailers],
        };

        AssertErrorCode(wire, errorCode);
        AssertCalls(wire, expected);
    }

    // ── LoadSolution and CreateProject ───────────────────────────────────────

    [Test]
    public async Task LoadSolution_RestoreTimedOut_RendersForcedReload()
    {
        using var fixture = new TestSolutionFixture();
        using var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        using var container = TestTools.ToolContainer(manager);
        var service = new WorkspaceManagementService(
            manager, NullLogger<WorkspaceManagementService>.Instance, (_, _, _) => Task.FromResult(new SolutionRestoreResult(false, true, true, null, "", TimeSpan.FromSeconds(1))));

        using var wire = await RunAsync("LoadSolution", () => service.LoadSolution("test message", fixture.SolutionPath, forceReload: true, timeoutSeconds: 120));

        var reloads = Calls(wire).Where(call => call.Tool == "LoadSolution").ToList();
        Assert.That(reloads, Is.Not.Empty, wire.RootElement.ToString());
        Assert.That(reloads.Select(call => call.Arguments["forceReload"].ToLowerInvariant()), Is.All.EqualTo("true"));
        Assert.That(reloads.Select(call => Path.GetFileName(call.Arguments["solutionPath"])), Is.All.EqualTo(Path.GetFileName(fixture.SolutionPath)));
    }

    // CreateProject runs dotnet new before its restore, so its restore-timeout fact goes on a plain result.
    [Test]
    public async Task CreateProjectResult_ReloadFact_RendersForcedReload()
    {
        var result = new ProjectEditResult { Outcome = default, Facts = [new WorkspaceReloadHint(_workspace.SolutionPath!)] };

        using var wire = await RunAsync("CreateProject", () => Task.FromResult<object>(result));

        AssertCalls(wire, Call("LoadSolution", ("solutionPath", _workspace.SolutionPath!), ("forceReload", "true")));
    }

    // ── Mutation breaker ─────────────────────────────────────────────────────

    [TestCase(BreakerCase.BulkComment)]
    [TestCase(BreakerCase.FlagMigrationCandidates)]
    public async Task OpenMutationBreaker_ThrownRefusal_RendersReset(BreakerCase breakerCase)
    {
        var path = LoadProject("public class C { public int M() => 1; }");
        for (var i = 0; i < 8; i++)
        {
            _workspace.Breakers.Manual.RecordBatchOutcome(0, 1, 0, 0);
        }


        Func<Task<object>> call = breakerCase switch
        {
            BreakerCase.BulkComment => async () => await new CommentingTools(
                    new RoslynSentinel.Services.Advanced.Refactoring.CommentingService(
                        new CommentingEngine(_workspace, new SummaryCommentEditor(_workspace), new FakeLlmClient()),
                        _workspace, NullLogger<CommentingTools>.Instance),
                    NullLogger<CommentingTools>.Instance)
                .BulkCommentTool(reason: "test message", scope: ScopeLevel.file, filePath: path, dryRun: false),
            _ => async () => await TestToolsAdvanced.Create<AsyncifyTools>(_workspace).FlagAsyncMigrationCandidates(
                scope: "targets",
                flagTargets: [new FlagCandidateTarget { FilePath = path, MethodName = "M", Pattern = "AsyncBridgeCandidate", Score = 55, Reason = "blocking call" }]),
        };

        using var wire = await RunAsync(breakerCase.ToString(), call);

        AssertErrorCode(wire, FailureCode.MutationBreakerOpen);
        AssertCalls(wire, Call("ResetMutationBreaker"));
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private Task<object> BuildAsync(BuildVerifyLevel level) =>
        ActivatorUtilities.CreateInstance<WorkspaceTools>(_tools).BuildTool("test message", level);

    private string LoadProject(string source)
    {
        var path = Path.Combine(_tempDir, "C.cs");
        File.WriteAllText(path, source);
        _workspace.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj", Path.Combine(_tempDir, "TestProj.csproj"), [("C.cs", source, path)]));
        return path;
    }

    private void WriteDoc(string folder, string fileName)
    {
        var directory = Path.Combine(_tempDir, "docs", "current", folder);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, fileName), "# doc\n");
    }

    private void OpenLedger(params string[] entryIds)
    {
        var entries = entryIds.Select(id => new CallSiteLedgerEntry
        {
            EntryId = id,
            FilePath = Path.Combine(_tempDir, "Other.cs"),
            Line = 1,
            BrokenExpression = "a.Foo()",
            OldStaticType = "A",
            Status = CallSiteStatus.Ambiguous,
        }).ToArray();
        Assert.That(_workspace.OperationLedger.TryOpen("ServiceHint_Test", entries, out var rejection), Is.True, rejection);
    }

    // The caller's own call, which a retry hint repeats with inputs changed.
    private static void SetCallArguments(string toolName, Dictionary<string, string> arguments) =>
        OperationContext.Set(new ToolCallContext(null, null, toolName, null, 0)
        {
            Arguments = arguments.ToDictionary(pair => pair.Key, pair => JsonSerializer.SerializeToElement(pair.Value)),
        });

    // A thrown error renders in CallToolFailureHandler; a returned result renders in RenderingResultMarshaller.
    private async Task<JsonDocument> RunAsync(string toolName, Func<Task<object>> call)
    {
        object payload;
        try
        {
            payload = await call();
        }
        catch (Exception ex)
        {
            var failure = CallToolFailureHandler.ToFailureResult(ex, toolName, _rendering);
            return JsonDocument.Parse(failure.Content.OfType<TextContentBlock>().Single().Text);
        }

        var envelope = payload as IErrorItemsEnvelope ?? SentinelCallToolResult<object>.Ok(payload);
        var marshaller = new RenderingResultMarshaller(
            new ToolResultMarshaller(NullLogger<ToolResultMarshaller>.Instance),
            _rendering.GetRequiredService<FactRenderDispatcher>(),
            null,
            _rendering.GetRequiredService<ISolutionCandidateSource>());
        var wire = await marshaller.MarshalAsync(
            toolName, null!, envelope, envelope.GetType(), SentinelToolFactory.WireSerializerOptions, CancellationToken.None);
        return JsonDocument.Parse((string)wire!);
    }

    private sealed record ExpectedCall(string Tool, IReadOnlyDictionary<string, string> Arguments);

    private static ExpectedCall Call(string tool, params (string Name, string Value)[] arguments) =>
        new(tool, arguments.ToDictionary(a => a.Name, a => a.Value));

    private static List<ExpectedCall> Calls(JsonDocument wire)
    {
        if (!wire.RootElement.TryGetProperty("hints", out var hints))
        {
            return [];
        }

        return hints.EnumerateArray()
            .Where(hint => hint.TryGetProperty("tool", out _))
            .Select(hint => new ExpectedCall(
                hint.GetProperty("tool").GetString()!,
                hint.TryGetProperty("arguments", out var arguments)
                    ? arguments.EnumerateObject().ToDictionary(a => a.Name, a => a.Value.ToString())
                    : new Dictionary<string, string>()))
            .ToList();
    }

    // Exactly the expected calls: each one matched by a rendered call of that tool carrying at least those argument values.
    private static void AssertCalls(JsonDocument wire, params ExpectedCall[] expected)
    {
        var actual = Calls(wire);
        Assert.That(actual, Has.Count.EqualTo(expected.Length), "hints: " + wire.RootElement);
        foreach (var call in expected)
        {
            var match = actual.FirstOrDefault(a => a.Tool == call.Tool && call.Arguments.All(pair =>
                a.Arguments.TryGetValue(pair.Key, out var value) && string.Equals(value, pair.Value, StringComparison.OrdinalIgnoreCase)));
            Assert.That(match, Is.Not.Null,
                $"missing {call.Tool}({string.Join(", ", call.Arguments.Select(p => p.Key + "=" + p.Value))}) in {wire.RootElement}");
            actual.Remove(match!);
        }
    }

    private static JsonElement SingleCall(JsonDocument wire, string toolName)
    {
        Assert.That(wire.RootElement.TryGetProperty("hints", out var hints), Is.True, "no hints: " + wire.RootElement);
        var calls = hints.EnumerateArray()
            .Where(hint => hint.TryGetProperty("tool", out var tool) && tool.GetString() == toolName)
            .ToList();
        Assert.That(calls, Has.Count.EqualTo(1), "hints: " + wire.RootElement);
        return calls[0].GetProperty("arguments");
    }

    private static void AssertErrorCode(JsonDocument wire, string code)
    {
        Assert.That(wire.RootElement.TryGetProperty("errorData", out var error), Is.True, "not an error: " + wire.RootElement);
        Assert.That(error.GetProperty("errorCode").GetString(), Is.EqualTo(code), wire.RootElement.ToString());
    }

    private sealed class OneCandidate : ISolutionCandidateSource
    {
        public SolutionCandidates GetSolutionCandidates() => new(null, [CandidateSolution]);
    }
}
