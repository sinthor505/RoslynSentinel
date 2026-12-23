using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Tools.Basic;

/// <summary>
/// Tests for TestCall.Run: an envelope-returning call is passed through unchanged, and a payload-returning call is
/// wrapped as a success result, for both the async and the sync overloads.
/// </summary>
[TestFixture]
public class TestCallTests
{
    [Test]
    [Description("An async call that already returns an envelope yields that same envelope instance")]
    public async Task EnvelopeCall_PassesThrough()
    {
        var envelope = SentinelCallToolResult<string>.Ok("envelope");

        var result = await TestCall.Run(() => Task.FromResult(envelope));

        Assert.That(result, Is.SameAs(envelope));
    }

    [Test]
    [Description("An async call that returns a payload is wrapped as a success result carrying that same payload")]
    public async Task PayloadCall_IsWrapped()
    {
        var payload = "payload";

        var result = await TestCall.Run(() => Task.FromResult(payload));

        Assert.That(result.IsError, Is.False);
        Assert.That(result.SuccessData, Is.SameAs(payload));
    }

    [Test]
    [Description("A sync call that returns an envelope yields that same instance, and a sync payload call is wrapped")]
    public void SyncCalls_UseTheMatchingOverload()
    {
        var envelope = SentinelCallToolResult<string>.Ok("envelope");
        var payload = "payload";

        var passed = TestCall.Run(() => envelope);
        var wrapped = TestCall.Run(() => payload);

        Assert.That(passed, Is.SameAs(envelope));
        Assert.That(wrapped.IsError, Is.False);
        Assert.That(wrapped.SuccessData, Is.EqualTo(payload));
    }
}
