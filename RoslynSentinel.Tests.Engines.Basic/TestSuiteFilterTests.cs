using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Tests.Engines.Basic;

// RunTest `suite`: the fast suite excludes [Category("OutOfProcess")] fixtures through the NUnit adapter's TestCategory
// filter property; the full suite passes the caller's filter through unchanged. Pure string logic, no process is started.
// Not parallelizable: TearDown resets the static ToolCallHint.Current.
[TestFixture]
[NonParallelizable]
public class TestSuiteFilterTests
{
    private string _tempDirectory = "";

    [SetUp]
    public void SetUp()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "rs_suite_filter_" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(_tempDirectory);
    }

    [TearDown]
    public void TearDown()
    {
        ToolCallHint.Current = null!;
        Directory.Delete(_tempDirectory, recursive: true);
    }


    [Test]
    public void Compose_FastWithNoFilter_IsTheCategoryExclusionAlone()
    {
        Assert.That(TestSuiteFilter.Compose(null, TestSuite.fast), Is.EqualTo("TestCategory!=OutOfProcess"));
        Assert.That(TestSuiteFilter.Compose("   ", TestSuite.fast), Is.EqualTo("TestCategory!=OutOfProcess"));
    }

    [Test]
    public void Compose_FastWithFilter_WrapsTheFilterInParentheses()
    {
        Assert.That(
            TestSuiteFilter.Compose("FullyQualifiedName~Foo|FullyQualifiedName~Bar", TestSuite.fast),
            Is.EqualTo("(FullyQualifiedName~Foo|FullyQualifiedName~Bar)&TestCategory!=OutOfProcess"));
    }

    [Test]
    public void Compose_FastWithExactSingleTestFilter_KeepsTheFilterWithoutTheExclusion()
    {
        const string exact = "FullyQualifiedName=RoslynSentinel.Tests.Engines.Basic.SomeOutOfProcessTests.RunsGit";

        Assert.That(TestSuiteFilter.Compose(exact, TestSuite.fast), Is.EqualTo(exact));
        Assert.That(TestSuiteFilter.Compose("  " + exact + " ", TestSuite.fast), Does.Not.Contain("TestCategory"));
    }

    [TestCase("FullyQualifiedName~Foo")]
    [TestCase("Name=Foo")]
    [TestCase("FullyQualifiedName=A.B.Foo|FullyQualifiedName=A.B.Bar")]
    [TestCase("FullyQualifiedName=A.B.Foo&Category=X")]
    [TestCase("FullyQualifiedName=A.B.Foo.Method(1,2)")]
    [TestCase("FullyQualifiedName!=A.B.Foo")]
    [TestCase("FullyQualifiedName=")]
    [TestCase("fullyqualifiedname=A.B.Foo")]
    public void Compose_FastWithBroadFilter_KeepsTheExclusion(string filter)
    {
        Assert.That(TestSuiteFilter.IsExactSingleTestFilter(filter), Is.False);
        Assert.That(TestSuiteFilter.Compose(filter, TestSuite.fast), Is.EqualTo($"({filter})&TestCategory!=OutOfProcess"));
    }

    [Test]
    public void ExactSingleTestFilter_ZeroMatchFactIsZeroMatchAndAllSkippedFactIsNull()
    {
        const string exact = "FullyQualifiedName=A.B.Foo.Method";

        Assert.That(TestSuiteFilter.ZeroMatchFact(TestSuite.fast, exact, totalCount: 0), Is.EqualTo(new TestRunHint(TestRunHintKey.ZeroMatch, exact)));
        Assert.That(TestSuiteFilter.AllSkippedFact(TestSuite.fast, exact, 0, 0, 1), Is.Null);
    }

    [Test]
    public void Compose_Full_PassesTheFilterThroughUnchanged()
    {
        Assert.That(TestSuiteFilter.Compose("FullyQualifiedName~Foo", TestSuite.full), Is.EqualTo("FullyQualifiedName~Foo"));
        Assert.That(TestSuiteFilter.Compose(null, TestSuite.full), Is.Null);
    }

    [Test]
    public void ZeroMatchFact_FastWithFilterAndZeroTests_ReturnsZeroMatchFastSuiteFact()
    {
        const string filter = "FullyQualifiedName~GitToolsSmoke";

        Assert.That(TestSuiteFilter.ZeroMatchFact(TestSuite.fast, filter, totalCount: 0), Is.EqualTo(new TestRunHint(TestRunHintKey.ZeroMatchFastSuite, filter)));
    }

    [Test]
    public void ZeroMatchFact_FullSuiteWithFilterAndZeroTests_ReturnsZeroMatchFact()
    {
        const string filter = "FullyQualifiedName~GitToolsSmoke";

        Assert.That(TestSuiteFilter.ZeroMatchFact(TestSuite.full, filter, totalCount: 0), Is.EqualTo(new TestRunHint(TestRunHintKey.ZeroMatch, filter)));
    }

    [Test]
    public void ZeroMatchFact_NoFilterOrSomeTestsMatched_IsNull()
    {
        Assert.That(TestSuiteFilter.ZeroMatchFact(TestSuite.fast, null, totalCount: 0), Is.Null, "no filter given");
        Assert.That(TestSuiteFilter.ZeroMatchFact(TestSuite.fast, "FullyQualifiedName~Foo", totalCount: 3), Is.Null, "tests matched");
    }

    [Test]
    public void ZeroMatchFact_ScopedFilter_CarriesScopeAndScopeName()
    {
        const string filter = "FullyQualifiedName~Foo";

        Assert.That(
            TestSuiteFilter.ZeroMatchFact(TestSuite.fast, filter, totalCount: 0, ToolScope.project, "P.Tests"),
            Is.EqualTo(new TestRunHint(TestRunHintKey.ZeroMatchFastSuite, filter, ToolScope.project, "P.Tests")));
    }

    [Test]
    public void ZeroMatchFact_DefaultScope_CarriesNoScopeName()
    {
        const string filter = "FullyQualifiedName~Foo";

        Assert.That(
            TestSuiteFilter.ZeroMatchFact(TestSuite.fast, filter, totalCount: 0),
            Is.EqualTo(new TestRunHint(TestRunHintKey.ZeroMatchFastSuite, filter, ToolScope.solution, null)));
    }

    [Test]
    public void AllSkippedFact_FastWithFilterAllSkipped_ReturnsAllSkippedFact()
    {
        const string filter = "FullyQualifiedName~Budget_";

        Assert.That(
            TestSuiteFilter.AllSkippedFact(TestSuite.fast, filter, passedCount: 0, failedCount: 0, skippedCount: 15),
            Is.EqualTo(new TestRunHint(TestRunHintKey.AllSkipped, filter)));
    }

    [Test]
    public void AllSkippedFact_ScopedFilter_CarriesScopeAndScopeName()
    {
        const string filter = "FullyQualifiedName~Budget_";

        Assert.That(
            TestSuiteFilter.AllSkippedFact(TestSuite.fast, filter, 0, 0, 15, ToolScope.project, "P.Tests"),
            Is.EqualTo(new TestRunHint(TestRunHintKey.AllSkipped, filter, ToolScope.project, "P.Tests")));
    }

    [Test]
    public void AllSkippedFact_FullSuite_IsNull()
    {
        Assert.That(TestSuiteFilter.AllSkippedFact(TestSuite.full, "FullyQualifiedName~Budget_", 0, 0, 15), Is.Null, "full suite");
    }

    [Test]
    public void AllSkippedFact_NoFilter_IsNull()
    {
        Assert.That(TestSuiteFilter.AllSkippedFact(TestSuite.fast, null, 0, 0, 15), Is.Null, "no filter given");
        Assert.That(TestSuiteFilter.AllSkippedFact(TestSuite.fast, "   ", 0, 0, 15), Is.Null, "blank filter");
    }

    [Test]
    public void AllSkippedFact_SomeTestsPassed_IsNull()
    {
        Assert.That(TestSuiteFilter.AllSkippedFact(TestSuite.fast, "FullyQualifiedName~Budget_", passedCount: 1, failedCount: 0, skippedCount: 14), Is.Null, "a test passed");
    }

    [Test]
    public void AllSkippedFact_SomeTestsFailed_IsNull()
    {
        Assert.That(TestSuiteFilter.AllSkippedFact(TestSuite.fast, "FullyQualifiedName~Budget_", passedCount: 0, failedCount: 1, skippedCount: 14), Is.Null, "a test failed");
    }

    [Test]
    public void AllSkippedFact_NoSkippedTests_IsNull()
    {
        Assert.That(TestSuiteFilter.AllSkippedFact(TestSuite.fast, "FullyQualifiedName~Budget_", passedCount: 0, failedCount: 0, skippedCount: 0), Is.Null, "nothing skipped");
    }

    [Test]
    public void UsesNUnitAdapter_ReadsTheProjectFile()
    {
        var nunit = Path.Combine(_tempDirectory, "NUnitTests.csproj");
        File.WriteAllText(nunit, "<Project><ItemGroup><PackageReference Include=\"NUnit3TestAdapter\" Version=\"6.3.1\" /></ItemGroup></Project>");
        var xunit = Path.Combine(_tempDirectory, "XunitTests.csproj");
        File.WriteAllText(xunit, "<Project><ItemGroup><PackageReference Include=\"xunit\" Version=\"2.9.0\" /></ItemGroup></Project>");

        Assert.That(TestProjectDetector.UsesNUnitAdapter(nunit), Is.True);
        Assert.That(TestProjectDetector.UsesNUnitAdapter(xunit), Is.False);
        Assert.That(TestProjectDetector.UsesNUnitAdapter(Path.Combine(_tempDirectory, "Missing.csproj")), Is.False);
    }
}
