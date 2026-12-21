using RoslynSentinel.Server.Advanced.Lifecycle;

namespace RoslynSentinel.Tests.Server;

// The restart hint renders a call to McpServerControl, which is declared in Server.Advanced; only a project that loads
// that assembly gets the rendered call, so these two tests live here rather than in LaunchBuildMarkerTests.
[TestFixture]
public class LaunchBuildMarkerRestartHintTests
{
    [Test]
    public void Parse_PullOkFalse_ReadsErrorAndHintSaysServerMayBeOlder()
    {
        var result = LaunchBuildMarker.Parse("{\"utc\":\"2026-10-24T20:39:51Z\",\"attemptedSha\":\"d17ad364\",\"servedSha\":\"d17ad364\",\"buildFailed\":false,\"firstErrors\":[],\"pullOk\":false,\"pullError\":\"Unable to create index.lock: File exists.\"}");

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.PullOk, Is.False);
        Assert.That(result.BuildFailed, Is.False, "A build that succeeded on the stale HEAD is still not a build failure.");
        Assert.That(result.PullError, Is.EqualTo("Unable to create index.lock: File exists."));
        Assert.That(result.Hint, Does.Contain("OLDER than the dev repo").And.Contain("index.lock").And.Contain("StopServer"));
        Assert.That(result.Hint, Does.Contain("Unable to create index.lock: File exists."));
    }

    [Test]
    public void Parse_PullOkFalseDiverged_HintNamesCommitsTheRemoteLacksAndServedSha()
    {
        var result = LaunchBuildMarker.Parse("{\"utc\":\"2026-10-24T20:39:51Z\",\"attemptedSha\":\"d17ad364\",\"servedSha\":\"d17ad364\",\"buildFailed\":false,\"firstErrors\":[],\"pullOk\":false,\"pullError\":\"Diverging branches can't be fast-forwarded.\"}");

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.PullOk, Is.False);
        Assert.That(result.Hint, Does.Contain("commits the remote lacks").And.Contain("servedSha d17ad364").And.Contain("StopServer"));
        Assert.That(result.Hint, Does.Not.Contain("index.lock"));
    }
}
