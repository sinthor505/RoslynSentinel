using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.ServerControl;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// The hint sites of the file, read and listing tools: each case calls the real tool and renders through the real route
/// (CallToolFailureHandler for a thrown error, RenderingResultMarshaller for a returned one), so a site whose fact renders
/// nothing fails. Asserts error codes, hint tool names and argument values, never wording.
/// </summary>
[TestFixture]
public class FileToolHintRenderingTests
{
    private const string Source = "namespace Old;\n\npublic class A\n{\n    public int X;\n}\n";
    private const string Diff = "@@ -3,4 +3,4 @@\n public class A\n {\n-    public int X;\n+    public int Y;\n }\n";
    private const string CandidateSolution = @"C:\repo\Candidate.slnx";

    private FakeWorkspaceManager _workspace = null!;
    private string _tempDir = null!;
    private string _path = null!;
    private ServiceProvider _tools = null!;
    private ServiceProvider _rendering = null!;

    public enum Writer
    {
        ReplaceSnippet,
        ReplaceRange,
        CreateFile,
        ApplyDiffText,
        ApplyDiffTextReturningDiff,
        ApplyDiffFiles,
        ApplyDiffFilesReturningDiff,
        ApplyUnifiedDiff,
        ChangeNamespace,
    }

    public enum Reader
    {
        InspectSymbol,
        ListSolutionItems,
        GetLargeResult,
    }

    [SetUp]
    public void SetUp()
    {
        OperationContext.Set(null);
        _workspace = FakeWorkspaceManager.ReadWrite();
        _tempDir = Path.Combine(Path.GetTempPath(), "FileToolHint_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _path = Path.Combine(_tempDir, "A.cs");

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

    // A finding the write chokepoint put on a successful apply must survive each tool's own result shape.
    [TestCase(Writer.ReplaceSnippet)]
    [TestCase(Writer.ReplaceRange)]
    [TestCase(Writer.CreateFile)]
    [TestCase(Writer.ApplyDiffText)]
    [TestCase(Writer.ApplyDiffTextReturningDiff)]
    [TestCase(Writer.ApplyDiffFiles)]
    [TestCase(Writer.ApplyDiffFilesReturningDiff)]
    [TestCase(Writer.ApplyUnifiedDiff)]
    [TestCase(Writer.ChangeNamespace)]
    public async Task SuccessfulWrite_FindingFact_RendersReadFile(Writer writer)
    {
        LoadSource();
        _workspace.ApplyOtherData = [new OtherDataItem("WriteChokepoint", "m") { Fact = new ReadTargetHint(_path) }];

        using var wire = await RunAsync(writer.ToString(), () => WriteAsync(writer));

        AssertNotError(wire);
        AssertReadsFile(wire);
    }

    [TestCase(Writer.ReplaceSnippet)]
    [TestCase(Writer.ReplaceRange)]
    [TestCase(Writer.ApplyDiffText)]
    [TestCase(Writer.ApplyDiffFiles)]
    [TestCase(Writer.ApplyUnifiedDiff)]
    [TestCase(Writer.ChangeNamespace)]
    public async Task StaleReadRefusal_RendersReadFile(Writer writer)
    {
        LoadSource();
        _workspace.RecordObserved(new FilePathWrapper(_path), "// an older read");

        using var wire = await RunAsync(writer.ToString(), () => WriteAsync(writer));

        AssertErrorCode(wire, FailureCode.StaleRead);
        AssertReadsFile(wire);
    }

    [TestCase(Writer.ReplaceSnippet)]
    [TestCase(Writer.ReplaceRange)]
    [TestCase(Writer.CreateFile)]
    [TestCase(Writer.ApplyDiffText)]
    [TestCase(Writer.ApplyDiffFiles)]
    [TestCase(Writer.ApplyUnifiedDiff)]
    [TestCase(Writer.ChangeNamespace)]
    public async Task LedgerBlockedRefusal_RendersLedgerList(Writer writer)
    {
        LoadSource();
        OpenLedgerTrackingAnotherFile();

        using var wire = await RunAsync(writer.ToString(), () => WriteAsync(writer));

        AssertErrorCode(wire, FailureCode.ScopedLedgerBlocked);
        var arguments = SingleCall(wire, "ExternalFileDrift");
        Assert.That(arguments.GetProperty("operation").GetString(), Is.EqualTo("LedgerList"));
    }

    [TestCase(Writer.ReplaceSnippet)]
    [TestCase(Writer.ReplaceRange)]
    public async Task StaleWorkspaceEditTarget_RendersForcedLoadSolution(Writer writer)
    {
        LoadSource();
        // On disk in the project folder but not a document, while the last reload failed.
        _path = Path.Combine(_tempDir, "Excluded.cs");
        File.WriteAllText(_path, Source);
        _workspace.ReloadFailure = new WorkspaceReloadFailure(WorkspaceReloadTriggerKind.ProjectFileChange, "TestProj.csproj", DateTime.UtcNow, 1, true, "boom");

        using var wire = await RunAsync(writer.ToString(), () => WriteAsync(writer));

        AssertErrorCode(wire, FailureCode.WorkspaceStale);
        var arguments = SingleCall(wire, "LoadSolution");
        Assert.Multiple(() =>
        {
            Assert.That(arguments.GetProperty("solutionPath").GetString(), Is.EqualTo(_workspace.SolutionPath));
            Assert.That(arguments.GetProperty("forceReload").GetString(), Is.EqualTo("true").IgnoreCase);
        });
    }

    [TestCase(Writer.ReplaceSnippet)]
    [TestCase(Writer.ReplaceRange)]
    [TestCase(Writer.CreateFile)]
    [TestCase(Writer.ApplyDiffText)]
    [TestCase(Writer.ApplyUnifiedDiff)]
    [TestCase(Writer.ChangeNamespace)]
    public async Task Write_NoSolutionLoaded_RendersLoadSolution(Writer writer)
    {
        _path = "A.cs";

        using var wire = await RunAsync(writer.ToString(), () => WriteAsync(writer));

        AssertLoadsCandidate(wire);
    }

    [TestCase(Reader.InspectSymbol)]
    [TestCase(Reader.ListSolutionItems)]
    [TestCase(Reader.GetLargeResult)]
    public async Task Read_NoSolutionLoaded_RendersLoadSolution(Reader reader)
    {
        Func<Task<object>> call = reader switch
        {
            Reader.InspectSymbol => () => Create<SymbolNavigationTools>().InspectSymbolTool("test message", "A.cs", "class A", InspectSymbolAspect.info),
            Reader.ListSolutionItems => () => Create<WorkspaceManagementTools>().ListSolutionItemsTool("test message", SolutionItemsKind.solutionItems),
            _ => async () => await new LargeResultTools(new LargeResultReader(_workspace, NullLogger<LargeResultReader>.Instance))
                .GetLargeResultTool("test message", "0123456789abcdef0123456789abcdef"),
        };

        using var wire = await RunAsync(reader.ToString(), call);

        AssertLoadsCandidate(wire, FailureCode.SolutionNotLoaded);
    }

    [TestCase(InspectSymbolAspect.info)]
    [TestCase(InspectSymbolAspect.blastRadius)]
    public async Task InspectSymbol_SnippetMiss_RendersFileOutline(InspectSymbolAspect aspect)
    {
        LoadSource();

        using var wire = await RunAsync("InspectSymbol", () => Create<SymbolNavigationTools>().InspectSymbolTool("test message", _path, "class Missing", aspect));

        AssertErrorCode(wire, FailureCode.NotFound);
        var arguments = SingleCall(wire, "GetFileOutline");
        Assert.That(arguments.GetProperty("filePath").GetString(), Does.EndWith("A.cs"));
    }

    [Test]
    public async Task ListSolutionItems_UnknownKind_RendersSolutionItemsListing()
    {
        LoadSource();

        using var wire = await RunAsync("ListSolutionItems", () => Create<WorkspaceManagementTools>().ListSolutionItemsTool("test message", (SolutionItemsKind)999));

        AssertErrorCode(wire, FailureCode.InvalidArgument);
        var arguments = SingleCall(wire, "ListSolutionItems");
        Assert.That(arguments.GetProperty("kind").GetString(), Is.EqualTo(nameof(SolutionItemsKind.solutionItems)));
    }

    private T Create<T>() => ActivatorUtilities.CreateInstance<T>(_tools);

    private void LoadSource()
    {
        _workspace.SolutionPath = Path.Combine(_tempDir, "Test.sln");
        File.WriteAllText(_path, Source);
        _workspace.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj", Path.Combine(_tempDir, "TestProj.csproj"), [("A.cs", Source, _path)]));
    }

    private void OpenLedgerTrackingAnotherFile()
    {
        var opened = _workspace.OperationLedger.TryOpen(
            "FileToolHint_Test",
            [
                new CallSiteLedgerEntry
                {
                    EntryId = "entry-1",
                    FilePath = Path.Combine(_tempDir, "Other.cs"),
                    Line = 1,
                    BrokenExpression = "a.Foo()",
                    OldStaticType = "A",
                    Status = CallSiteStatus.Ambiguous,
                },
            ],
            out var rejection);
        Assert.That(opened, Is.True, rejection);
    }

    private async Task<object> WriteAsync(Writer writer)
    {
        const string reason = "test message";
        switch (writer)
        {
            case Writer.ReplaceSnippet:
                return await Create<WorkspaceTools>().ReplaceSnippetTool(reason, ProposedChangeAction.apply, _path, "public int X;", "public int Y;");
            case Writer.ReplaceRange:
                return await Create<WorkspaceTools>().ReplaceRangeTool(reason, _path, "public int X;", "public int X;", "    public int Y;");
            case Writer.CreateFile:
                var newFile = Path.IsPathRooted(_path) ? Path.Combine(_tempDir, "New.cs") : "New.cs";
                return await Create<WorkspaceTools>().CreateFileTool(reason, newFile, content: "public class New\n{\n}\n");
            case Writer.ApplyDiffText:
            case Writer.ApplyDiffTextReturningDiff:
                return await Create<WholeFileWriteTools>().ApplyDiffTool(reason, ChangesetFormat.diff, ProposedChangeAction.apply,
                    filePath: _path, unifiedDiff: Diff, returnDiff: writer == Writer.ApplyDiffTextReturningDiff);
            case Writer.ApplyDiffFiles:
            case Writer.ApplyDiffFilesReturningDiff:
                return await Create<WholeFileWriteTools>().ApplyDiffTool(reason, ChangesetFormat.files, ProposedChangeAction.apply,
                    changes: new Dictionary<string, string> { [_path] = Source.Replace("int X", "int Y") },
                    returnDiff: writer == Writer.ApplyDiffFilesReturningDiff);
            case Writer.ApplyUnifiedDiff:
                return await Create<WholeFileWriteTools>().ApplyUnifiedDiffTool(reason, ProposedChangeAction.apply, _path, Diff);
            case Writer.ChangeNamespace:
                return await Create<CoreRefactoringTools>().ChangeNamespaceTool(reason, _path, "New");
            default:
                throw new ArgumentOutOfRangeException(nameof(writer), writer, null);
        }
    }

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

    private static JsonElement SingleCall(JsonDocument wire, string toolName)
    {
        Assert.That(wire.RootElement.TryGetProperty("hints", out var hints), Is.True, "no hints: " + wire.RootElement);
        var calls = hints.EnumerateArray()
            .Where(hint => hint.TryGetProperty("tool", out var tool) && tool.GetString() == toolName)
            .ToList();
        Assert.That(calls, Has.Count.EqualTo(1), "hints: " + wire.RootElement);
        return calls[0].GetProperty("arguments");
    }

    private static void AssertReadsFile(JsonDocument wire) =>
        Assert.That(SingleCall(wire, "ReadFile").GetProperty("filePath").GetString(), Does.EndWith("A.cs"));

    private static void AssertLoadsCandidate(JsonDocument wire, string errorCode = FailureCode.SolutionNotLoaded)
    {
        AssertErrorCode(wire, errorCode);
        Assert.That(SingleCall(wire, "LoadSolution").GetProperty("solutionPath").GetString(), Is.EqualTo(CandidateSolution));
    }

    private static void AssertNotError(JsonDocument wire) =>
        Assert.That(wire.RootElement.GetProperty("isError").GetBoolean(), Is.False, wire.RootElement.ToString());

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
