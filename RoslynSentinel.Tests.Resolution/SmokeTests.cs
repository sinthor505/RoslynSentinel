namespace RoslynSentinel.Tests.Resolution;

[TestFixture]
public sealed class SmokeTests
{
    [Test]
    public void Project_Loads()
    {
        Assert.That(typeof(RoslynSentinel.Engines.Core.Resolution.NameTargetLookup), Is.Not.Null);
    }
}
