using System.Reflection;
using System.Text.Json;

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Git;
using RoslynSentinel.Rendering;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Server;

// End-to-end seam: a real temp git repo, the real GitRemoteTools and the real rendering marshaller. Pins that the Git engine's
// TargetNotFound fact reaches the wire error text as the next-call sentence. Only this fixture crosses all three layers.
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
    public async Task MissingTagDelete_FailureMessageCarriesNextCall()
    {
        var result = await _gitRemote.GitRemoteTool(
            reason: "render seam tag delete missing",
            GitRemoteOperation.tag,
            action: GitAction.delete,
            tagName: "no-such-tag");

        var rendered = await RenderedAsync(result);
        var message = rendered.ErrorData?.Message ?? string.Empty;
        var expectedCalls = ExpectedCalls();

        Assert.That(rendered.IsError, Is.True, "fixture must produce a refusal");
        Assert.That(expectedCalls, Is.Not.Empty, "the TargetNotFound fact must render at least one next call");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(message, Does.Contain("Tag 'no-such-tag' does not exist."));
            foreach (var call in expectedCalls)
            {
                Assert.That(Occurrences(message, call), Is.EqualTo(1), $"the call is appended exactly once: {call}");
            }

            // Literal on purpose: fails if the renderer stops rendering the check-the-tag-name call.
            Assert.That(message, Does.Contain("to check the exact tag name, then retry"));
        }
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

    // The next-call sentences the TargetNotFound fact renders to, built from the renderer's own output.
    private static List<string> ExpectedCalls() =>
        ((IFactRenderer)new GitHintRenderer())
            .Render(new GitHint(GitHintKey.TargetNotFound), new RenderContext("GitRemote", _ => true))
            .Select(hint => CallBuilder.Format(hint))
            .ToList();

    private static int Occurrences(string text, string value) => text.Split(value, StringSplitOptions.None).Length - 1;

    private sealed class PassThroughMarshaller : IToolResultMarshaller
    {
        public ValueTask<object?> MarshalAsync(
            string toolName, MethodInfo method, object? result, Type? returnType, JsonSerializerOptions serializerOptions, CancellationToken cancellationToken) =>
            new(result);
    }
}
