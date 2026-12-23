using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Server.Advanced.Delivery;

namespace RoslynSentinel.Tests.Server;

public class ToolCallContextTests
{
    [SetUp]
    public void SetUp() => OperationContext.Set(null);

    [TearDown]
    public void TearDown() => OperationContext.Set(null);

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
}
