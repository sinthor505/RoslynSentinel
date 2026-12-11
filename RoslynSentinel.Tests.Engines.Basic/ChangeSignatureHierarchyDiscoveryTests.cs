using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;

using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>Which declarations a signature change covers, and when it is refused.</summary>
[TestFixture]
[Category("ChangeSignature")]
public class ChangeSignatureHierarchyDiscoveryTests
{
    private const string Source = @"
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

public class ShapeSibling : ShapeBase
{
    public override void Draw(int size) { }
}

public class OtherShape : IShape
{
    public void Draw(int size) { }
}

public class ExplicitShape : IShape
{
    void IShape.Draw(int size) { }
}

public class Overrider
{
    public override bool Equals(object obj) => false;

    public override int GetHashCode() => 0;
}

public class Plain
{
    public Plain(int size) { }

    public void Run(int size) { }
}

public class Primary(int size)
{
    public int Size => size;
}

public static class PlainExtensions
{
    public static void Grow(this Plain plain, int size) { }
}

public partial class Halves
{
    partial void Split(int size);

    partial void Split(int size) { }
}
";

    private Solution _solution = null!;

    [SetUp]
    public void Setup()
    {
        _solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Hierarchy.cs", Source)]);
    }

    private async Task<INamedTypeSymbol> TypeAsync(string typeName)
    {
        var compilation = await _solution.Projects.Single().GetCompilationAsync();
        return compilation!.GetTypeByMetadataName(typeName)!;
    }

    private async Task<IMethodSymbol> MethodAsync(string typeName, string methodName) =>
        (await TypeAsync(typeName)).GetMembers(methodName).OfType<IMethodSymbol>().Single();

    private Task<HierarchyDeclarations> FindAsync(IMethodSymbol symbol) =>
        ChangeSignatureHierarchy.FindAsync(_solution, symbol, CancellationToken.None);

    [Test]
    public async Task OverrideAndInterface_ReturnsEveryDeclaration()
    {
        var found = await FindAsync(await MethodAsync("ShapeDerived", "Draw"));

        Assert.That(found.Refusal, Is.Null);
        Assert.That(
            found.Declarations.Select(d => d.Symbol.ContainingType.Name),
            Is.EquivalentTo(new[] { "IShape", "ShapeBase", "ShapeDerived", "ShapeSibling", "OtherShape", "ExplicitShape" }));
        Assert.That(found.Declarations.Select(d => d.ParameterList.Parameters.Count), Is.All.EqualTo(1));
    }

    [Test]
    public async Task PartialMethod_ReturnsBothParts()
    {
        var found = await FindAsync(await MethodAsync("Halves", "Split"));

        Assert.That(found.Refusal, Is.Null);
        Assert.That(found.Declarations, Has.Count.EqualTo(2));
        Assert.That(found.Declarations.Select(d => d.ParameterList.SpanStart), Is.Unique);
    }

    [TestCase("Plain", "Run")]
    [TestCase("Plain", ".ctor")]
    [TestCase("PlainExtensions", "Grow")]
    public async Task MemberWithoutHierarchy_ReturnsItsOwnDeclaration(string typeName, string methodName)
    {
        var symbol = await MethodAsync(typeName, methodName);

        var found = await FindAsync(symbol);

        Assert.That(found.Refusal, Is.Null);
        Assert.That(found.Declarations.Select(d => d.Symbol), Is.EqualTo(new[] { symbol }).Using<ISymbol>(SymbolEqualityComparer.Default));
    }

    [Test]
    public async Task PrimaryConstructor_ReturnsTheTypeParameterList()
    {
        var constructor = (await TypeAsync("Primary")).InstanceConstructors.Single();

        var found = await FindAsync(constructor);

        Assert.That(found.Refusal, Is.Null);
        Assert.That(found.Declarations, Has.Count.EqualTo(1));
        Assert.That(found.Declarations[0].ParameterList.Parameters.Single().Identifier.ValueText, Is.EqualTo("size"));
    }

    [Test]
    public async Task MetadataMemberInHierarchy_SetsRefusal()
    {
        var found = await FindAsync(await MethodAsync("Overrider", "Equals"));

        Assert.That(found.Refusal, Is.Not.Null);
    }

    [TestCase("IShape", "Draw")]
    [TestCase("ShapeBase", "Draw")]
    [TestCase("ShapeDerived", "Draw")]
    [TestCase("OtherShape", "Draw")]
    public async Task AgreesWithFindReferencesDefinitions(string typeName, string methodName)
    {
        var symbol = await MethodAsync(typeName, methodName);

        var found = await FindAsync(symbol);
        var references = await SymbolFinder.FindReferencesAsync(symbol, _solution, CancellationToken.None);

        var definitions = references.Select(r => r.Definition).OfType<IMethodSymbol>().Select(m => m.ToDisplayString()).Distinct();
        Assert.That(found.Declarations.Select(d => d.Symbol.ToDisplayString()), Is.EquivalentTo(definitions));
    }
}
