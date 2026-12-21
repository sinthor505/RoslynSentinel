// Resolve test for the Advanced tool construction factories (TestToolsAdvanced; the engine factories are covered in
// Tests.Engines.Advanced), same contract as
// TestFactoryResolveTests in Tests.Tools.Basic: every overload returns an instance of exactly the right type, the
// explicit arguments the caller passed are the ones the instance holds, and the manager the caller passed is the one
// the instance holds. A constructor parameter the container cannot supply (or an explicit argument no constructor takes
// any more) fails here by name.

using System.Reflection;

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Advanced;
using RoslynSentinel.Tools.Advanced;

namespace RoslynSentinel.Tests.Tools.Advanced;

[TestFixture]
[Category("TestFactories")]
// TODO: stays on the tool classes: this tests the tool factories themselves (plan_tool_tests_codemod_retarget)
public class TestFactoryResolveAdvancedTests
{
    private FakeWorkspaceManager _wm = null!;

    [OneTimeSetUp]
    public void CreateManager() => _wm = FakeWorkspaceManager.ReadWrite();

    [OneTimeTearDown]
    public void DisposeManager() => _wm?.Dispose();

    // True when any instance field (public or private, any base class) of `instance` is exactly `expected`.
    private static bool Holds(object instance, object expected)
    {
        for (var type = instance.GetType(); type != null; type = type.BaseType)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            if (type.GetFields(flags).Any(f => ReferenceEquals(f.GetValue(instance), expected)))
            {
                return true;
            }
        }

        return false;
    }

    private void AssertManagerOnly<T>(T instance) where T : class
    {
        Assert.That(instance, Is.TypeOf<T>());
        Assert.That(Holds(instance, _wm), Is.True, $"{typeof(T).Name} must hold the manager the caller passed");
    }

    // ---- tools: each resolves its whole engine graph from the container, sharing the caller's manager ----

    [Test]
    public void AdvancedRefactoringTools_Manager() => AssertManagerOnly(TestToolsAdvanced.AdvancedRefactoringTools(_wm));

    [Test]
    public void GenerationTools_Manager() => AssertManagerOnly(TestToolsAdvanced.GenerationTools(_wm));

    [Test]
    public void GenerationTools_ManagerAndLogger()
    {
        var logger = NullLogger<GenerationTools>.Instance;
        var tools = TestToolsAdvanced.GenerationTools(_wm, logger);
        AssertManagerOnly(tools);
        Assert.That(Holds(tools, logger), Is.True, "the explicit logger must be the one the tool class holds");
    }

    [Test]
    public void QualityTools_Manager() => AssertManagerOnly(TestToolsAdvanced.QualityTools(_wm));

    [Test]
    public void ScanTools_Manager() => AssertManagerOnly(TestToolsAdvanced.ScanTools(_wm));

    [Test]
    public void IntelligenceTools_Manager() => AssertManagerOnly(TestToolsAdvanced.IntelligenceTools(_wm));

    [Test]
    public void AsyncifyTools_Manager() => AssertManagerOnly(TestToolsAdvanced.AsyncifyTools(_wm));

    [Test]
    public void EveryFactoryMethod_IsNonGenericAndNamedAfterItsReturnType()
    {
        // The naming rule is what lets replaceConstruction map `new X(...)` to a factory; guard it for future additions.
        foreach (var factoryClass in new[] { typeof(TestEnginesAdvanced), typeof(TestToolsAdvanced) })
        {
            // Intentional deviation: CreateProvider is the shared container builder (public so AnalyzerRulesToolLevelTests and
            // ScanDetectorRuleMapTests can share one SentinelConfiguration with the tools), not a construction factory.
            // ToolContainer likewise returns the container tests resolve from.
            var factories = factoryClass.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(m => m.Name != nameof(TestEnginesAdvanced.CreateProvider) && m.Name != nameof(TestToolsAdvanced.ToolContainer) && m.Name != nameof(TestToolsAdvanced.Create)).ToArray();
            Assert.That(factories, Is.Not.Empty, factoryClass.Name);
            foreach (var method in factories)
            {
                Assert.That(method.IsGenericMethod, Is.False, $"{factoryClass.Name}.{method.Name} must be non-generic");
                Assert.That(method.Name, Is.EqualTo(method.ReturnType.Name), $"{factoryClass.Name}.{method.Name} must be named after its return type");
            }
        }
    }
}
