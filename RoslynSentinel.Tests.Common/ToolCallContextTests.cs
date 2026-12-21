using RoslynSentinel.Common.CallContext;

namespace RoslynSentinel.Tests.Common;

public class ToolCallContextTests
{
    [SetUp]
    public void SetUp() => OperationContext.Set(null);

    [TearDown]
    public void TearDown() => OperationContext.Set(null);

    [Test]
    public void Current_NothingSet_IsNull()
    {
        Assert.That(OperationContext.Current, Is.Null);
    }

    [Test]
    public async Task Current_SetThenReadAfterYield_ReturnsSameInstance()
    {
        var context = new OperationContext("agent-1", "general", "Search", "reason text", 1);
        OperationContext.Set(context);

        await Task.Yield();

        Assert.That(OperationContext.Current, Is.SameAs(context));
    }

    [Test]
    public async Task Current_SetBeforeTaskRun_VisibleInsideTaskRun()
    {
        var context = new OperationContext("agent-1", "general", "Search", "reason text", 1);
        OperationContext.Set(context);

        var seen = await Task.Run(() => OperationContext.Current);

        Assert.That(seen, Is.SameAs(context));
    }

    [Test]
    public async Task MarkGatePassed_InsideAwaitedHelperAndTaskRunChild_VisibleToCaller()
    {
        var context = new OperationContext("agent-1", "general", "Search", "reason text", 1);
        OperationContext.Set(context);
        Assert.That(context.GatePassed, Is.False);

        await MarkInsideAwaitedHelperAsync();
        Assert.That(context.GatePassed, Is.True);

        var fresh = new OperationContext(null, null, "Search", null, 2);
        OperationContext.Set(fresh);
        await Task.Run(() => OperationContext.Current!.MarkGatePassed());

        Assert.That(OperationContext.Current, Is.SameAs(fresh));
        Assert.That(fresh.GatePassed, Is.True);
    }

    [Test]
    public async Task Set_InsideAwaitedHelper_DoesNotReplaceCallerValueAfterReturn()
    {
        var callerContext = new OperationContext("agent-1", "general", "Search", "reason text", 1);
        OperationContext.Set(callerContext);

        await SetInsideAwaitedHelperAsync(new OperationContext("agent-2", null, "Other", null, 9));

        Assert.That(OperationContext.Current, Is.SameAs(callerContext));
    }

    [Test]
    public void Constructor_Values_RoundTripThroughProperties()
    {
        var context = new OperationContext(null, "explore", "ReplaceSnippet", "fix the thing", 42L);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(context.AgentId, Is.Null);
            Assert.That(context.AgentType, Is.EqualTo("explore"));
            Assert.That(context.OperationName, Is.EqualTo("ReplaceSnippet"));
            Assert.That(context.Reason, Is.EqualTo("fix the thing"));
            Assert.That(context.StartSeq, Is.EqualTo(42L));
        }
    }

    private static async Task MarkInsideAwaitedHelperAsync()
    {
        await Task.Yield();
        OperationContext.Current!.MarkGatePassed();
    }

    private static async Task SetInsideAwaitedHelperAsync(OperationContext replacement)
    {
        await Task.Yield();
        OperationContext.Set(replacement);
    }
}
