using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Engines.Core.Resolution;

namespace RoslynSentinel.Tests.Resolution;

// plan_resolver_write_residue Step 2: RequireSingleWithParts collapses partial parts and identical multi-target copies
// into one match, and keeps RequireSingle's behaviour. Trees are parsed in memory from text; asserts counts, node identity and exception type.
[TestFixture]
public sealed class NameTargetLookupPartsTests
{
    private static List<ClassDeclarationSyntax> ClassesIn(params (string Path, string Text)[] files)
        => files.SelectMany(f => CSharpSyntaxTree.ParseText(f.Text, path: f.Path).GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()).ToList();

    [Test]
    public void PartialDeclarationInTwoFiles_ReturnsOneMatchWithBothParts()
    {
        var classes = ClassesIn(
            ("A.cs", "namespace N { partial class C { } }"),
            ("B.cs", "namespace N { partial class C { } }"));

        var match = NameTargetLookup.RequireSingleWithParts(classes, "Type", "C");

        Assert.That(match, Is.Not.Null);
        Assert.That(match!.Parts.Count, Is.EqualTo(2));
        Assert.That(match.Node, Is.SameAs(classes[0]));
        Assert.That(match.Parts[0], Is.SameAs(classes[0]));
        Assert.That(match.Parts[1], Is.SameAs(classes[1]));
    }

    [Test]
    public void SameFileAndSpanTwice_CollapsesToOnePart()
    {
        var classes = ClassesIn(
            ("A.cs", "namespace N { partial class C { } }"),
            ("A.cs", "namespace N { partial class C { } }"));

        var match = NameTargetLookup.RequireSingleWithParts(classes, "Type", "C");

        Assert.That(match, Is.Not.Null);
        Assert.That(match!.Parts.Count, Is.EqualTo(1));
        Assert.That(match.Node, Is.SameAs(classes[0]));
    }

    [Test]
    public void NonPartialSingleClass_HasOnePartWhichIsTheNode()
    {
        var classes = ClassesIn(("A.cs", "namespace N { class C { } }"));

        var match = NameTargetLookup.RequireSingleWithParts(classes, "Type", "C");

        Assert.That(match, Is.Not.Null);
        Assert.That(match!.Parts.Count, Is.EqualTo(1));
        Assert.That(match.Node, Is.SameAs(classes[0]));
        Assert.That(match.Parts[0], Is.SameAs(classes[0]));
    }

    [Test]
    public void TwoDifferentNonPartialClassesWithOneName_ThrowsWithTwoCandidates()
    {
        var classes = ClassesIn(
            ("A.cs", "namespace A { class C { } }"),
            ("B.cs", "namespace B { class C { } }"));

        var ex = Assert.Throws<ToolAmbiguousMatchException>(() => NameTargetLookup.RequireSingleWithParts(classes, "Type", "C"));

        Assert.That(ex!.Candidates, Has.Count.EqualTo(2));
    }

    [Test]
    public void EmptyList_ReturnsNull()
    {
        var match = NameTargetLookup.RequireSingleWithParts(new List<ClassDeclarationSyntax>(), "Type", "C");

        Assert.That(match, Is.Null);
    }

    [Test]
    public void RequireSingle_OnPartialDeclaration_ReturnsTheSameNodeAsPartsMatch()
    {
        var classes = ClassesIn(
            ("A.cs", "namespace N { partial class C { } }"),
            ("B.cs", "namespace N { partial class C { } }"));

        var match = NameTargetLookup.RequireSingleWithParts(classes, "Type", "C");
        var single = NameTargetLookup.RequireSingle(classes, "Type", "C");

        Assert.That(match, Is.Not.Null);
        Assert.That(single, Is.SameAs(match!.Node));
    }
}
