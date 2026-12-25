using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Tests.Server;

namespace RoslynSentinel.Tests.Tools.Experimental;

/// <summary>
/// Lookup misses of SyntaxUpgradeEngine reached through CodeTransformTools (ConvertSwitchToExpression, UpgradeToPrimaryConstructor and
/// UseExceptionExpressions, plan_not_found_error_orientation Step 5e): a near name gives the ranked retry, no near name gives the
/// no-similar-name fact and a GetFileOutline option. The error code stays NotFound and nothing is transformed.
/// </summary>
[TestFixture]
[Category("CodeTransformTools")]
[Category("MessageTextSubject")]
public class SyntaxUpgradeEngineMissTests : CodeTransformMissFixtureBase
{
    private const string CounterWithSwitch = """
        public class Counter
        {
            public int Pick(int n)
            {
                switch (n)
                {
                    case 1: return 10;
                    default: return 0;
                }
            }

            public int Plain() { return 1; }
        }
        """;

    [Test]
    public async Task ConvertSwitchToExpression_NearMethodName_OffersTheRankedRetry()
    {
        var path = SetSource("Counter.cs", CounterWithSwitch);

        var result = await Tools.ApplyMethodCodeTransform("miss test", path, "Pik", "convert_switch_to_expression");
        var message = AssertNotFound(result);

        Assert.That(message, Does.Contain("Method 'Pik' was not found in"));
        await RefusalRetryCallAssertions.AssertRetryCallAsync(result, "ApplyMethodCodeTransform", "methodName", path, "Pik", "Pick", "convert_switch_to_expression");
    }

    [Test]
    public async Task ConvertSwitchToExpression_NoSimilarMethodName_StatesTheFact()
    {
        var path = SetSource("Counter.cs", CounterWithSwitch);

        var result = await Tools.ApplyMethodCodeTransform("miss test", path, "Qzxvbnm", "convert_switch_to_expression");
        var message = AssertNotFound(result);

        Assert.That(message, Does.Contain("No method declared in"));
        Assert.That(message, Does.Contain("has a similar name to 'Qzxvbnm'"));
        DeclarationNotFoundAssert.HasHint(result.ErrorData!.Facts, DeclarationNotFoundHintKey.NoSimilarName, path);
    }

    [Test]
    public async Task ConvertSwitchToExpression_MethodWithoutSwitch_StatesTheMethodFactAndOffersTheSource()
    {
        var path = SetSource("Counter.cs", CounterWithSwitch);

        var result = await Tools.ApplyMethodCodeTransform("miss test", path, "Plain", "convert_switch_to_expression");
        var message = AssertNotFound(result);
        using var wire = await RefusalRetryCallAssertions.MarshalAsync(result);

        Assert.That(message, Does.Contain("No switch statement is declared in method 'Plain'"));
        var arguments = RefusalRetryCallAssertions.ReadFileArguments(wire);
        Assert.Multiple(() =>
        {
            Assert.That(arguments.GetProperty("filePath").GetString(), Does.EndWith("Counter.cs"));
            Assert.That(arguments.GetProperty("memberName").GetString(), Is.EqualTo("Plain"));
            Assert.That(arguments.GetProperty("containerName").GetString(), Is.EqualTo("Counter"));
        });
    }

    [Test]
    public async Task UpgradeToPrimaryConstructor_NearClassName_OffersTheRankedRetry()
    {
        var path = SetSource("Counter.cs", CounterWithSwitch);

        var result = await Tools.ApplyClassCodeTransform("miss test", path, "Cunter", "upgrade_to_primary_constructor");
        var message = AssertNotFound(result);

        Assert.That(message, Does.Contain("Class 'Cunter' was not found in"));
        await RefusalRetryCallAssertions.AssertRetryCallAsync(result, "ApplyClassCodeTransform", "className", path, "Cunter", "Counter", "upgrade_to_primary_constructor");
    }

    [Test]
    public async Task UpgradeToPrimaryConstructor_NoSimilarClassName_StatesTheFact()
    {
        var path = SetSource("Counter.cs", CounterWithSwitch);

        var result = await Tools.ApplyClassCodeTransform("miss test", path, "Qzxvbnm", "upgrade_to_primary_constructor");
        var message = AssertNotFound(result);

        Assert.That(message, Does.Contain("has a similar name to 'Qzxvbnm'"));
        DeclarationNotFoundAssert.HasHint(result.ErrorData!.Facts, DeclarationNotFoundHintKey.NoSimilarName, path);
    }

    [Test]
    public async Task UseExceptionExpressions_NearMethodName_OffersTheRankedRetry()
    {
        var path = SetSource("Counter.cs", CounterWithSwitch);

        var result = await Tools.ApplyMethodCodeTransform("miss test", path, "Pik", "use_exception_expressions");
        AssertNotFound(result);

        await RefusalRetryCallAssertions.AssertRetryCallAsync(result, "ApplyMethodCodeTransform", "methodName", path, "Pik", "Pick", "use_exception_expressions");
    }

    [Test]
    public async Task UseExceptionExpressions_NoSimilarMethodName_StatesTheFact()
    {
        var path = SetSource("Counter.cs", CounterWithSwitch);

        var result = await Tools.ApplyMethodCodeTransform("miss test", path, "Qzxvbnm", "use_exception_expressions");
        var message = AssertNotFound(result);

        Assert.That(message, Does.Contain("has a similar name to 'Qzxvbnm'"));
        DeclarationNotFoundAssert.HasHint(result.ErrorData!.Facts, DeclarationNotFoundHintKey.NoSimilarName, path);
    }
}
