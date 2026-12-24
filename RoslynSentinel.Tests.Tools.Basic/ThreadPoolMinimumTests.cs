namespace RoslynSentinel.Tests.Tools.Basic;

// Guards ThreadPoolMinThreads in Directory.Build.targets. Without it, concurrent MSBuildWorkspace loads exhaust the
// testhost's pool (the BuildHost pipe reads block pool threads) and the run stalls for about a minute under load.
// docs/current/findings/closed/finding_test_suite_degradation_under_load.md
[TestFixture]
[Category("AdminTools")]
public class ThreadPoolMinimumTests
{
    [Test]
    public void TestHost_ThreadPoolMinimum_IsRaisedAboveConcurrentLoadDemand()
    {
        ThreadPool.GetMinThreads(out var workerThreads, out _);

        Assert.That(workerThreads, Is.GreaterThanOrEqualTo(200));
    }
}
