// Battery #24 service test (split from the tool-level battery in Tests.Tools.Advanced).
using RoslynSentinel.Services.Basic.Refactoring;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
public class BatteryTwentyFourTests
{
    [Test]
    public void IsRefusalThatMustNotBeMasked_SelectsCollateralAndEolRefusalsOnly()
    {
        Assert.That(CoreRefactoringService.IsRefusalThatMustNotBeMasked(RoslynSentinel.Common.FailureCode.CollateralChangeRefused), Is.True);
        Assert.That(CoreRefactoringService.IsRefusalThatMustNotBeMasked(RoslynSentinel.Common.FailureCode.EolChangeRefused), Is.True);
        Assert.That(CoreRefactoringService.IsRefusalThatMustNotBeMasked(RoslynSentinel.Common.FailureCode.UnresolvedCallSites), Is.False);
    }
}
