using Microsoft.CodeAnalysis;

using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>The walk over related declarations, and where it stops.</summary>
[TestFixture]
[Category("RenameSymbol")]
public class MemberHierarchyTests
{
    private const string Source = @"
public class Chosen
{
    public override bool Equals(object obj) => false;

    public override int GetHashCode() => 0;
}

public class ChosenChild : Chosen
{
    public override bool Equals(object obj) => true;

    public override int GetHashCode() => 1;
}

public class Sibling
{
    public override bool Equals(object obj) => false;

    public override int GetHashCode() => 0;
}

public interface IShape
{
    void Draw(int size);
}

public class ShapeBase : IShape
{
    public virtual void Draw(int size) { }
}

public class ShapeDerived : ShapeBase
{
    public override void Draw(int size) { }
}

public class OtherShape : IShape
{
    public void Draw(int size) { }
}
";

    private Solution _solution = null!;

    [SetUp]
    public void Setup()
    {
        _solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Hierarchy.cs", Source)]);
    }

    private async Task<IMethodSymbol> MethodAsync(string typeName, string methodName)
    {
        var compilation = await _solution.Projects.Single().GetCompilationAsync();
        return compilation!.GetTypeByMetadataName(typeName)!.GetMembers(methodName).OfType<IMethodSymbol>().Single();
    }

    [Test]
    public async Task MetadataMember_StopsDownwardExpansion()
    {
        var chosen = await MethodAsync("Chosen", "Equals");

        var related = await MemberHierarchy.FindAsync(_solution, chosen, CancellationToken.None);

        // object is the metadata declaration: listed, but its other overrides (Sibling) are not walked.
        Assert.That(
            related.Select(s => s.ContainingType.Name),
            Is.EquivalentTo(new[] { "Object", "ChosenChild" }));
        var metadataMember = related.Single(s => s.ContainingType.SpecialType == SpecialType.System_Object);
        Assert.That(metadataMember.Locations.Any(l => l.IsInSource), Is.False);
    }

    [Test]
    public async Task ClassAndInterface_ReturnsAllDeclarations()
    {
        var chosen = await MethodAsync("ShapeDerived", "Draw");

        var related = await MemberHierarchy.FindAsync(_solution, chosen, CancellationToken.None);

        Assert.That(
            related.Select(s => s.ContainingType.Name),
            Is.EquivalentTo(new[] { "ShapeBase", "IShape", "OtherShape" }));
    }
}
