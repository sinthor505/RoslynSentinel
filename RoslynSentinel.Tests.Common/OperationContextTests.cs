using RoslynSentinel.Common.CallContext;

namespace RoslynSentinel.Tests.Common;

public class OperationContextTests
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

    [Test]
    public async Task Current_DerivedToolCallContext_FlowsAsBaseAndTypedAccessor()
    {
        var context = new ToolCallContext("agent-1", "general", "Search", "reason text", 1);
        using var scope = OperationContextScope.Begin(context);

        await Task.Yield();
        Assert.That(OperationContext.Current, Is.SameAs(context));
        Assert.That(ToolCallContext.Current, Is.SameAs(context));

        var seen = await Task.Run(() => (Base: OperationContext.Current, Typed: ToolCallContext.Current));
        Assert.That(seen.Base, Is.SameAs(context));
        Assert.That(seen.Typed, Is.SameAs(context));

        using (OperationContextScope.Begin(agentId: "agent-2"))
        {
            Assert.That(ToolCallContext.Current, Is.Null);
        }
    }

    [Test]
    public async Task Current_ParallelScopes_EachFlowSeesItsOwnContext_AndTheParentIsUntouched()
    {
        using var parent = OperationContextScope.Begin(agentId: "parent");
        var parentContext = parent.Context;

        var children = Enumerable.Range(0, 8).Select(index => Task.Run(async () =>
        {
            var own = new OperationContext($"agent-{index}", null, "Search", null, index);
            using var scope = OperationContextScope.Begin(own);

            await Task.Yield();
            OperationContext.Current!.MarkGatePassed();
            OperationContext.Current!.RecordMissingTarget($"kind-{index}");

            return (Own: own, Seen: OperationContext.Current);
        })).ToArray();

        var results = await Task.WhenAll(children);

        Assert.That(results.Select(result => result.Own).Distinct().Count(), Is.EqualTo(children.Length));
        for (var index = 0; index < results.Length; index++)
        {
            var result = results[index];
            using (Assert.EnterMultipleScope())
            {
                Assert.That(result.Seen, Is.SameAs(result.Own));
                Assert.That(result.Own.GatePassed, Is.True);
                Assert.That(result.Own.MissingTargetKind, Is.EqualTo($"kind-{index}"));
            }
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(OperationContext.Current, Is.SameAs(parentContext));
            Assert.That(parentContext.GatePassed, Is.False);
            Assert.That(parentContext.MissingTargetKind, Is.Null);
        }
    }

    [Test]
    public void Scope_Nested_DisposeRestoresTheOuterContext()
    {
        var outer = OperationContextScope.Begin(agentId: "agent-outer");
        var outerContext = outer.Context;

        using (var inner = OperationContextScope.Begin(agentId: "agent-inner"))
        {
            Assert.That(OperationContext.Current, Is.SameAs(inner.Context));
        }

        Assert.That(OperationContext.Current, Is.SameAs(outerContext));

        outer.Dispose();

        Assert.That(OperationContext.Current, Is.Null);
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
