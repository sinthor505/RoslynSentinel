using RoslynSentinel.Common.EditApplication;

namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public class ApplyChangesResultSummaryTests
{
    [Test]
    public void BuildSummary_NothingFailed_UsesTheAppliedText()
    {
        string summary = ApplyChangesResult.BuildSummary(2, 1, 0, 0, [], []);

        Assert.That(summary, Is.EqualTo("Applied changes to 2 file(s) successfully (1 delete(s)). 0 failures."));
    }

    [Test]
    public void BuildSummary_EmptyChangeSet_ReportsZeroFiles()
    {
        string summary = ApplyChangesResult.BuildSummary(0, 0, 0, 0, [], []);

        Assert.That(summary, Is.EqualTo("Applied changes to 0 file(s) successfully (0 delete(s)). 0 failures."));
    }

    [Test]
    public void BuildSummary_RolledBack_UsesThePartialFailureTextWithFailedNames()
    {
        string summary = ApplyChangesResult.BuildSummary(1, 0, 2, 3, ["A.cs", "B.cs"], []);

        Assert.That(summary, Is.EqualTo("Partial write failure - 3 already-written/deleted file(s) rolled back to keep the change atomic. 2 file(s) failed: A.cs, B.cs."));
    }

    [Test]
    public void BuildSummary_NoOpFiles_AppendsTheSemanticallyIdenticalSentence()
    {
        string summary = ApplyChangesResult.BuildSummary(1, 0, 0, 0, [], ["Same.cs"]);

        Assert.That(summary, Is.EqualTo("Applied changes to 1 file(s) successfully (0 delete(s)). 0 failures. The operation was successful. The old and new content of 1 file(s) were semantically identical: Same.cs."));
    }
}
