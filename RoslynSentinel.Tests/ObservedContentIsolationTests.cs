// Observed-content ledger (read-ledger plan step 2): each agent, and the no-context caller, has its own entry
// (FakeWorkspaceManager forwards to the real ledger), and the StaleRead error code is pinned to its wire string.

#pragma warning disable CS8618

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ContentHash;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests;

[TestFixture]
public class ObservedContentIsolationTests
{
    private FilePathWrapper _file;

    [SetUp]
    public void Setup()
    {
        _file = new FilePathWrapper(Path.Combine(Path.GetTempPath(), "observed-ledger-isolation.cs"));
        OperationContext.Set(null);
    }

    [TearDown]
    public void TearDown() => OperationContext.Set(null);

    private static OperationContext AgentContext(string agentId) =>
        new(agentId, "test-agent", "TestTool", "observed-ledger isolation test", 0);

    [Test]
    public void FakeWorkspaceManager_PerAgentIsolation_EachAgentAndNoContextHasOwnEntry()
    {
        const string text1 = "fake agent A content";
        const string text2 = "fake agent B content";
        const string text3 = "fake no-context content";
        using var fake = FakeWorkspaceManager.ReadWrite();

        Assert.That(fake.TryGetObservedHash(_file, out _), Is.False);

        OperationContext.Set(AgentContext("A"));
        fake.RecordObserved(_file, text1);

        OperationContext.Set(AgentContext("B"));
        Assert.That(fake.TryGetObservedHash(_file, out _), Is.False,
            "Agent B must not see a hash recorded by agent A.");
        fake.RecordObserved(_file, text2);

        OperationContext.Set(AgentContext("A"));
        Assert.That(fake.TryGetObservedHash(_file, out var hashA), Is.True);
        Assert.That(hashA, Is.EqualTo(ContentFingerprint.Compute(text1)),
            "Agent A's entry must survive agent B's write.");

        OperationContext.Set(null);
        Assert.That(fake.TryGetObservedHash(_file, out _), Is.False,
            "The null (no-context) key is separate from every agent key.");
        fake.RecordObserved(_file, text3);
        Assert.That(fake.TryGetObservedHash(_file, out var hashNull), Is.True);
        Assert.That(hashNull, Is.EqualTo(ContentFingerprint.Compute(text3)));
    }

    [Test]
    public void ToolErrorCode_StaleRead_EqualsWireString()
    {
        Assert.That(FailureCode.StaleRead, Is.EqualTo("StaleRead"));
    }
}
