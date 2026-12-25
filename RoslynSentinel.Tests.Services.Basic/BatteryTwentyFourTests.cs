// Battery #24 service test (split from the tool-level battery in Tests.Tools.Advanced).
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
public class BatteryTwentyFourTests
{
    [Test]
    public void IsRefusalThatMustNotBeMasked_SelectsCollateralEolAndGuardFailureRefusalsOnly()
    {
        Assert.That(CoreRefactoringService.IsRefusalThatMustNotBeMasked(FailureCode.CollateralChangeRefused), Is.True);
        Assert.That(CoreRefactoringService.IsRefusalThatMustNotBeMasked(FailureCode.EolChangeRefused), Is.True);
        Assert.That(CoreRefactoringService.IsRefusalThatMustNotBeMasked(FailureCode.WriteGuardFailed), Is.True);
        Assert.That(CoreRefactoringService.IsRefusalThatMustNotBeMasked(FailureCode.UnresolvedCallSites), Is.False);
    }
}
