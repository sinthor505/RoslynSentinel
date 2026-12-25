using System.Reflection;
using System.Text.Json;

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Git;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

// End-to-end seam: a real temp git repo, the real GitRemoteTools and the real rendering marshaller. Pins that the Git engine's
// TargetNotFound fact reaches the envelope's hints, with the engine message unchanged. Only this fixture crosses all three layers.
[TestFixture]
[Category("OutOfProcess")] // starts git processes; excluded from RunTest suite "fast" (the default), run with suite "full"
public class GitHintRenderSeamTests
{
    private string _repoDir = null!;
    private GitRemoteTools _gitRemote = null!;

    [SetUp]
    public void SetUp()
    {
        _repoDir = Path.Combine(Path.GetTempPath(), "RoslynSentinelGitHintRenderSeam_" + Guid.NewGuid());
        GitTestRepo.InitRepo(_repoDir);
        File.WriteAllText(Path.Combine(_repoDir, "README.md"), "readme");
        GitTestRepo.CommitAll(_repoDir, "init");

        // Same wiring as GitHintTableGoldenHunksTests: the tools only need the fake solution path to find the git root.
        var workspaceManager = new FakeWorkspaceManager(WorkspaceAccess.ReadOnly) { SolutionPath = Path.Combine(_repoDir, "Fake.sln") };
        _gitRemote = new GitRemoteTools(workspaceManager, NullLogger<GitRemoteTools>.Instance);
    }

    [TearDown]
    public void TearDown()
    {
        // Windows can leave .git object files read-only; clear that before the recursive delete.
        if (!Directory.Exists(_repoDir))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(_repoDir, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_repoDir, recursive: true);
    }

    [Test]
    public async Task MissingTagDelete_HintsCarryNextCall()
    {
        var result = await ToolCall.RunAsync("test", NullLogger.Instance, () => _gitRemote.GitRemoteTool(
            reason: "render seam tag delete missing",
            GitRemoteOperation.tag,
            action: GitAction.delete,
            tagName: "no-such-tag"));

        var rendered = await RenderedAsync(result);

        Assert.That(rendered.IsError, Is.True, "fixture must produce a refusal");
        Assert.That(rendered.ErrorData?.Message, Is.EqualTo(result.ErrorData?.Message), "the engine message is not rewritten");
        Assert.That(rendered.ErrorData?.Message, Does.Contain("Tag 'no-such-tag' does not exist."));
        Assert.That(rendered.Hints, Is.Not.Null.And.Not.Empty, "the TargetNotFound fact must render at least one next call");

        // The first call the TargetNotFound fact renders: list the tags, to check the exact tag name.
        var check = rendered.Hints![0];
        Assert.That(check.Tool, Is.EqualTo("GitRemote"));
        Assert.That(check.Arguments!["operation"], Is.EqualTo("tag"));
        Assert.That(check.Arguments["action"], Is.EqualTo("list"));
    }

    // Routes the refusal through the rendering decorator (the marshaller the server registers in mode on), over a pass-through
    // inner marshaller so the envelope comes back unserialized.
    private static async Task<SentinelCallToolResult<object>> RenderedAsync(SentinelCallToolResult<object> refusal)
    {
        var marshaller = new RenderingResultMarshaller(
            new PassThroughMarshaller(),
            new FactRenderDispatcher(new IFactRenderer[] { new GitHintRenderer() }),
            null);
        var rendered = await marshaller.MarshalAsync(
            "GitRemote", null!, refusal, typeof(SentinelCallToolResult<object>), SentinelToolFactory.WireSerializerOptions, CancellationToken.None);
        return (SentinelCallToolResult<object>)rendered!;
    }

    private sealed class PassThroughMarshaller : IToolResultMarshaller
    {
        public ValueTask<object?> MarshalAsync(
            string toolName, MethodInfo method, object? result, Type? returnType, JsonSerializerOptions serializerOptions, CancellationToken cancellationToken) =>
            new(result);
    }
}
