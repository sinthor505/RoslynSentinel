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
}
