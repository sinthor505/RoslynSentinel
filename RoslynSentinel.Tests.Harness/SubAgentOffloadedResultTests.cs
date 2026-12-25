using System.Text.Json.Nodes;

using RoslynSentinel.AgentLoop;
using RoslynSentinel.SubAgent.Harness;

namespace RoslynSentinel.Tests.Harness;

/// <summary>
/// <see cref="SubAgentSnapshotReader.ResolveOffloadedResult"/>: a child BuildTool/RunTestTool result that was too
/// large to return inline is a pointer to a file in the child's worktree. Found by the live smoke
/// run, where a full-solution BuildTool came back as a pointer and BuildSucceeded was reported false.
/// </summary>
[TestFixture]
public class SubAgentOffloadedResultTests
{
    private string _worktree = null!;
    private string _largeResults = null!;

    [SetUp]
    public void SetUp()
    {
        _worktree = Path.Combine(Path.GetTempPath(), "subagent-offload-tests-" + Guid.NewGuid().ToString("N")[..8], "Worktree");
        _largeResults = Path.Combine(_worktree, ".roslynsentinel", "largeresults");
        Directory.CreateDirectory(_largeResults);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(Path.GetDirectoryName(_worktree)!, recursive: true);

    private static string LargeResultPointer(string resultId, string? solutionRoot = null) =>
        new JsonObject
        {
            ["solutionRoot"] = solutionRoot,
            ["isError"] = false,
            ["largeResult"] = new JsonObject { ["resultType"] = "BuildResult", ["writtenToFile"] = true, ["resultId"] = resultId },
        }.ToJsonString();

    [Test]
    public void TypedLargeResult_IsResolvedToInlineSuccessData()
    {
        var file = Path.Combine(_largeResults, "largeresult_20261001T221837Z_9ec8361b2614411fa7c69d895dd5e5eb.json");
        File.WriteAllText(file, """{"Type":"Raw","Data":{"Outcome":"Succeeded","ErrorCount":0,"WarningCount":110}}""");

        var resolved = SubAgentSnapshotReader.ResolveOffloadedResult(LargeResultPointer("9ec8361b2614411fa7c69d895dd5e5eb"), _worktree);
        var result = SubAgentEvalFromRun.Build(AgentRun(), resolved, null, []);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.BuildSucceeded, Is.True);
            Assert.That(result.BuildErrorCount, Is.EqualTo(0));
        }
    }

    [Test]
    public void GenericBackstopOffload_IsResolvedByResultId()
    {
        File.WriteAllText(
            Path.Combine(_largeResults, "largeresult_20261001T220405Z_4c74d82908f845e4a294755f2c044019.json"),
            """{"Type":"Raw","Data":{"isError":false,"successData":{"outcome":"TestsFailed","passedCount":9,"failedCount":1}}}""");
        var pointer = """{"offloaded":true,"resultId":"4c74d82908f845e4a294755f2c044019","sizeBytes":31231,"isError":false}""";

        var resolved = SubAgentSnapshotReader.ResolveOffloadedResult(pointer, _worktree);
        var result = SubAgentEvalFromRun.Build(AgentRun(), """{"successData":{"outcome":"Succeeded","errorCount":0}}""", resolved, []);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.TestPassedCount, Is.EqualTo(9));
            Assert.That(result.TestFailedCount, Is.EqualTo(1));
        }
    }

    [Test]
    public void SolutionRootOutsideTheWorktree_IsNotFollowed()
    {
        var outsideRoot = Path.GetDirectoryName(_worktree)!;
        var outsideStore = Path.Combine(outsideRoot, ".roslynsentinel", "largeresults");
        Directory.CreateDirectory(outsideStore);
        File.WriteAllText(Path.Combine(outsideStore, "largeresult_20261001T221837Z_abc123.json"), """{"Type":"Raw","Data":{"Outcome":"Succeeded"}}""");
        var pointer = LargeResultPointer("abc123", outsideRoot);

        Assert.That(SubAgentSnapshotReader.ResolveOffloadedResult(pointer, _worktree), Is.EqualTo(pointer));
    }

    [Test]
    public void SolutionRootBelowTheWorktree_HoldsTheStoredResult()
    {
        var solutionRoot = Path.Combine(_worktree, "src");
        var store = Path.Combine(solutionRoot, ".roslynsentinel", "largeresults");
        Directory.CreateDirectory(store);
        File.WriteAllText(Path.Combine(store, "largeresult_20261001T221837Z_abc123.json"), """{"Type":"Raw","Data":{"outcome":"Succeeded","errorCount":0}}""");

        var resolved = SubAgentSnapshotReader.ResolveOffloadedResult(LargeResultPointer("abc123", solutionRoot), _worktree);

        Assert.That(SubAgentEvalFromRun.Build(AgentRun(), resolved, null, []).BuildSucceeded, Is.True);
    }

    [Test]
    public void MissingFile_AndNonPointerText_AreReturnedUnchanged()
    {
        var missing = LargeResultPointer("nope");
        const string inline = """{"successData":{"outcome":"Failed","errorCount":2}}""";

        using (Assert.EnterMultipleScope())
        {
            Assert.That(SubAgentSnapshotReader.ResolveOffloadedResult(missing, _worktree), Is.EqualTo(missing));
            Assert.That(SubAgentSnapshotReader.ResolveOffloadedResult(inline, _worktree), Is.EqualTo(inline));
            Assert.That(SubAgentSnapshotReader.ResolveOffloadedResult("not json", _worktree), Is.EqualTo("not json"));
            Assert.That(SubAgentSnapshotReader.ResolveOffloadedResult(null, _worktree), Is.Null);
        }
    }

    [Test]
    public void ResultIdWithPathCharacters_IsNotUsedToBuildAFilePattern()
    {
        const string pointer = """{"offloaded":true,"resultId":"..\\..\\x"}""";

        Assert.That(SubAgentSnapshotReader.ResolveOffloadedResult(pointer, _worktree), Is.EqualTo(pointer));
    }

    private static AgentRunResult AgentRun() => new()
    {
        StopReason = AgentStopReason.ModelFinished,
        Transcript = new AgentTranscript(),
        TranscriptPath = "t.json",
        TurnCount = 1,
    };
}
