using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests;

[TestFixture]
public class FakeWorkspaceManagerRateLimitTests
{
    [Test]
    public void CheckRateLimit_DefaultOff_NeverRefuses()
    {
        using var manager = FakeWorkspaceManager.ReadWrite();

        var first = manager.CheckRateLimit("probe", 1);
        var second = manager.CheckRateLimit("probe", 1);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first, Is.Null);
            Assert.That(second, Is.Null);
        }
    }

    [Test]
    public void CheckRateLimit_Enforced_RefusesOverLimit()
    {
        using var manager = FakeWorkspaceManager.ReadWrite();
        manager.EnforceRateLimits = true;

        var first = manager.CheckRateLimit("probe", 1);
        var second = manager.CheckRateLimit("probe", 1);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first, Is.Null);
            Assert.That(second, Is.Not.Null);
        }
    }

    [Test]
    public void RateLimiterAccessor_HonoursEnforceRateLimits()
    {
        using var off = FakeWorkspaceManager.ReadWrite();

        var offFirst = off.RateLimiter.CheckRateLimit("probe", 1);
        var offSecond = off.RateLimiter.CheckRateLimit("probe", 1);

        using var on = FakeWorkspaceManager.ReadWrite();
        on.EnforceRateLimits = true;

        var onFirst = on.RateLimiter.CheckRateLimit("probe", 1);
        var onSecond = on.RateLimiter.CheckRateLimit("probe", 1);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(offFirst, Is.Null);
            Assert.That(offSecond, Is.Null);
            Assert.That(onFirst, Is.Null);
            Assert.That(onSecond, Is.Not.Null);
        }
    }
}
