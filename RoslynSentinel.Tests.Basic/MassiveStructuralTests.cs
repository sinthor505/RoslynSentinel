using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Engines.Basic;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Advanced;

[TestFixture]
[Category("SolutionStructureEngine")] // sentinel:auto-category
public class MassiveStructuralTests
{
    private IWorkspaceManager _workspaceManager;
    private SolutionStructureEngine _structureEngine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = Battery.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        _structureEngine = Battery.Basic.TestEngines.SolutionStructureEngine(_workspaceManager, Battery.Basic.TestEngines.SentinelConfiguration());
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", new[] { (fileName, source) });
        _workspaceManager.SetTestSolution(solution);
    }

    [Test]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    [TestCase(5)]
    public async Task StructuralSmells_MultiTypeFile(int id)
    {
        SetSource($"public class C{id} {{}} public class D{id} {{}}", $"C{id}.cs");
        var smells = await _structureEngine.FindStructuralSmellsAsync();
        Assert.That(smells, Has.Some.Contains("[MULTI_TYPE]"));
    }

    [Test]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    [TestCase(5)]
    [TestCase(6)]
    [TestCase(7)]
    [TestCase(8)]
    [TestCase(9)]
    [TestCase(10)]
    public async Task StructuralSmells_NameMismatch(int id)
    {
        SetSource($"public class WrongName{id} {{}}", $"RightName{id}.cs");
        var smells = await _structureEngine.FindStructuralSmellsAsync();
        Assert.That(smells, Has.Some.Contains("[NAME_MISMATCH]"));
    }

    [Test]
    public async Task StructuralSmells_NestedTypes()
    {
        SetSource("public class Outer { public class Inner {} }", "Outer.cs");
        var smells = await _structureEngine.FindStructuralSmellsAsync();
        // Since Nested types aren't explicitly flagged in the code I read (only MultiType and NameMismatch), 
        // I'll check for MultiType if they are counted as separate types.
        Assert.That(smells, Has.Some.Contains("[MULTI_TYPE]"));
    }

    [Test]
    [TestCase("Foo x = new Foo();", true)]
    [TestCase("var x = new Foo();", false)]
    [TestCase("Foo x = new Bar();", false)]
    public async Task StructuralSmells_RedundantTypeSpecification(string declaration, bool expectFinding)
    {
        SetSource($"public class Foo {{ }} public class Bar : Foo {{ }} public class Holder {{ public void M() {{ {declaration} }} }}", "Holder.cs");
        var smells = await _structureEngine.FindStructuralSmellsAsync();
        var hasFinding = smells.Any(s => s.Contains("[VERBOSITY]") && s.Contains("Redundant type specification"));
        Assert.That(hasFinding, Is.EqualTo(expectFinding));
    }
}
