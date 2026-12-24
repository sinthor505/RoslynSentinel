using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Llm;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Core;

#pragma warning disable CS8618

namespace RoslynSentinel.Tests.Engines.Advanced;

// BulkComment checks the model host (ILlmClient.CheckReadyAsync) before its seed write: a client that is not ready makes
// a real run refuse with the client's code and write nothing, and a dry run (which never calls the model) is unaffected.
[TestFixture]
[Category("BulkComment")]
public class BulkCommentHostCheckTests
{
    private const string Source = """
        public class OrderService
        {
            public int Count() => 1;
        }
        """;

    private IWorkspaceManager _workspaceManager;
    private string _tempDir;
    private string _path;
    private string _source;

    [SetUp]
    public void SetUp()
    {
        OperationContext.Set(null);
        _workspaceManager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);

        _tempDir = Path.Combine(Path.GetTempPath(), "BulkCommentHostCheckTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _workspaceManager.SolutionPath = Path.Combine(_tempDir, "Test.sln");

        _source = Source.Replace("\r\n", "\n");
        _path = Path.Combine(_tempDir, "OrderService.cs");
        File.WriteAllText(_path, _source);
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj", Path.Combine(_tempDir, "TestProj.csproj"), [("OrderService.cs", _source, _path)]));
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

    private CommentingTools ToolsWith(ILlmClient client) =>
        new(new CommentingEngine(_workspaceManager, new SummaryCommentEditor(_workspaceManager), client),
            _workspaceManager, NullLogger<CommentingTools>.Instance);

    [TestCase(FailureCode.PreconditionNotMet)]
    [TestCase(FailureCode.NotFound)]
    [CancelAfter(60000)]
    public async Task BulkComment_ClientNotReady_RefusesWithItsCodeAndSeedsNothing(string code)
    {
        var tools = ToolsWith(new NotReadyLlmClient(new ResultError(code, "host check refused")));

        var result = await TestCall.Run(() => tools.BulkCommentTool(
            reason: "test message", scope: ScopeLevel.file, filePath: _path, dryRun: false));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(code));
        Assert.That(File.ReadAllText(_path), Is.EqualTo(_source), "Nothing may be seeded when the host check refuses.");
        Assert.That(File.ReadAllText(_path), Does.Not.Contain("ContentHash"));
    }

    [Test, CancelAfter(60000)]
    public async Task BulkComment_DryRun_DoesNotCallTheHostCheck()
    {
        var client = new NotReadyLlmClient(new ResultError(FailureCode.PreconditionNotMet, "host check refused"));
        var tools = ToolsWith(client);

        var result = await TestCall.Run(() => tools.BulkCommentTool(
            reason: "test message", scope: ScopeLevel.file, filePath: _path, dryRun: true));

        Assert.That(result.IsError, Is.False);
        Assert.That(client.CheckCount, Is.Zero, "A dry run never calls the model, so it must not need the host.");
    }

    private sealed class NotReadyLlmClient(ResultError error) : ILlmClient
    {
        public int CheckCount { get; private set; }

        public Task<ResultError?> CheckReadyAsync(CancellationToken cancellationToken = default)
        {
            CheckCount++;
            return Task.FromResult<ResultError?>(error);
        }

        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, int maxTokens, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("The model must not be called when the host check refuses.");
    }
}
