using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Resolution;

namespace RoslynSentinel.Tests.Engines.Core;

/// <summary>
/// The pick helpers in NameTargetLookup (RequireClass, RequireMethod, RequireDeclared): one declaration is returned; no match
/// throws NotFoundException with typed facts (missing target kind and name, a retry hint for a near name); several matches
/// throw AmbiguousTargetException with one candidate row per declaration.
/// </summary>
[TestFixture]
[Category("NameTargetLookup")]
public class PickHelperTests
{
    private const string OrderSource = "public class Order { public int Total { get; set; } public int Count { get; set; } }";

    private const string InterfaceAndImplementationSource =
        "public interface IRunner { void Run(); } public class Runner : IRunner { public void Run() { } }";

    private static readonly FilePathWrapper Target = new("Widget.cs");

    private static SyntaxNode Root(string source) => CSharpSyntaxTree.ParseText(source, path: "Widget.cs").GetRoot();

    [Test]
    public void RequireClass_FoundOne_ReturnsTheClass()
    {
        var root = Root("public class OrderPricingCalculator { }");

        var node = NameTargetLookup.RequireClass(root, "OrderPricingCalculator", Target);

        Assert.That(node.Identifier.Text, Is.EqualTo("OrderPricingCalculator"));
    }

    [Test]
    public void RequireClass_NoMatch_ThrowsNotFoundWithTypedFacts()
    {
        var root = Root("public class OrderPricingCalculator { }");

        var ex = Assert.Throws<NotFoundException>(() => NameTargetLookup.RequireClass(root, "OrderPricingCalculater", Target));

        Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Class));
        Assert.That(ex.MissingTargetName, Is.EqualTo("OrderPricingCalculater"));
        Assert.That(ex.Facts.OfType<RetryTargetHint>().Any(), Is.True);
    }

    [Test]
    public void RequireClass_TwoNamespaces_ThrowsAmbiguousWithTwoCandidateRows()
    {
        var root = Root("namespace Alpha { public class Widget { } } namespace Beta { public class Widget { } }");

        var ex = Assert.Throws<AmbiguousTargetException>(() => NameTargetLookup.RequireClass(root, "Widget", Target));

        Assert.That(ex.Candidates?.Count, Is.EqualTo(2));
    }

    [Test]
    public void RequireMethod_FoundOne_ReturnsTheMethod()
    {
        var root = Root("public class Runner { public void Run(int x) { } public void Stop() { } }");

        var node = NameTargetLookup.RequireMethod(root, "Stop", Target);

        Assert.That(node.Identifier.Text, Is.EqualTo("Stop"));
    }

    [Test]
    public void RequireMethod_NoMatch_ThrowsNotFoundWithMethodKind()
    {
        var root = Root("public class Runner { public void Run(int x) { } }");

        var ex = Assert.Throws<NotFoundException>(() => NameTargetLookup.RequireMethod(root, "Halt", Target));

        Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Method));
        Assert.That(ex.MissingTargetName, Is.EqualTo("Halt"));
    }

    [Test]
    public void RequireMethod_TwoOverloads_ThrowsAmbiguousWithTwoCandidateRows()
    {
        var root = Root("public class Runner { public void Run(int x) { } public void Run(string s) { } }");

        var ex = Assert.Throws<AmbiguousTargetException>(() => NameTargetLookup.RequireMethod(root, "Run", Target));

        Assert.That(ex.Candidates?.Count, Is.EqualTo(2));
    }

    [Test]
    public void RequireMethod_InterfacePairWithPreference_ReturnsTheFirstMatch()
    {
        var root = Root(InterfaceAndImplementationSource);

        var node = NameTargetLookup.RequireMethod(root, "Run", Target, preferInterfacePair: true);

        Assert.That(node.Parent, Is.InstanceOf<InterfaceDeclarationSyntax>());
    }

    [Test]
    public void RequireMethod_InterfacePairWithoutPreference_ThrowsAmbiguous()
    {
        var root = Root(InterfaceAndImplementationSource);

        Assert.Throws<AmbiguousTargetException>(() => NameTargetLookup.RequireMethod(root, "Run", Target, preferInterfacePair: false));
    }

    [Test]
    public void RequireDeclared_FoundOne_ReturnsTheProperty()
    {
        var root = Root(OrderSource);

        var node = NameTargetLookup.RequireDeclared<PropertyDeclarationSyntax>(
            root, "Total", p => p.Identifier.Text, "property", "propertyName", Target, MissingTargetKinds.Property);

        Assert.That(node.Identifier.Text, Is.EqualTo("Total"));
    }

    [Test]
    public void RequireDeclared_NoMatch_ThrowsNotFoundWithTheGivenMissingKind()
    {
        var root = Root(OrderSource);

        var ex = Assert.Throws<NotFoundException>(() => NameTargetLookup.RequireDeclared<PropertyDeclarationSyntax>(
            root, "Amount", p => p.Identifier.Text, "property", "propertyName", Target, MissingTargetKinds.Property));

        Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Property));
        Assert.That(ex.MissingTargetName, Is.EqualTo("Amount"));
    }

    [Test]
    public void RequireDeclared_NarrowExcludesEveryMatch_ThrowsNotFound()
    {
        var root = Root(OrderSource);

        Assert.Throws<NotFoundException>(() => NameTargetLookup.RequireDeclared<PropertyDeclarationSyntax>(
            root, "Total", p => p.Identifier.Text, "property", "propertyName", Target, MissingTargetKinds.Property,
            narrow: p => p.Type.ToString() == "string"));
    }
}
