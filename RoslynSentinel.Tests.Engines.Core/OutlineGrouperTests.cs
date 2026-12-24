using Microsoft.CodeAnalysis.CSharp;

using RoslynSentinel.Engines.Core.Navigation;

namespace RoslynSentinel.Tests.Engines.Core;

/// <summary>
/// Unit tests for OutlineGrouper: member nesting, type chains, member counts, filters,
/// available-set reporting and paging paths (plan_get_file_outline_nesting_filters_signatures, Step 9b).
/// </summary>
[TestFixture]
public class OutlineGrouperTests
{
    /// <summary>Outer.Middle.Inner, and two nested Builder types under different outers (Outer and A).</summary>
    private const string FixtureCode = """
        namespace Sample
        {
            public class Outer
            {
                public int Count { get; set; }

                public class Middle
                {
                    public void Run() { }

                    public class Inner
                    {
                        public int Value;
                    }
                }

                public class Builder
                {
                    public void Assemble() { }
                }
            }

            public class A
            {
                public class Builder
                {
                    public void Compose() { }

                    public void Finish() { }
                }
            }
        }
        """;

    [Test]
    public void Group_NestsMembers_AndChainsNestedTypeContainers()
    {
        var grouped = GroupFixture();

        Assert.That(grouped.Types.Select(t => t.Name).ToList(),
            Is.EqualTo(new[] { "Outer", "Middle", "Inner", "Builder", "A", "Builder" }));
        Assert.That(grouped.Types.Select(t => t.Container).ToList(),
            Is.EqualTo(new string?[] { null, "Outer", "Outer.Middle", "Outer", null, "A" }));
        Assert.That(grouped.Types.SelectMany(t => t.Members).Select(m => m.Container), Is.All.Null);

        // Each member sits under its declaring type node; the two Builder rows hold different members.
        Assert.That(MemberNames(grouped.Types[0]), Is.EqualTo(new[] { "Count" }));
        Assert.That(MemberNames(grouped.Types[1]), Is.EqualTo(new[] { "Run" }));
        Assert.That(MemberNames(grouped.Types[2]), Is.EqualTo(new[] { "Value" }));
        Assert.That(MemberNames(grouped.Types[3]), Is.EqualTo(new[] { "Assemble" }));
        Assert.That(MemberNames(grouped.Types[4]), Is.Empty);
        Assert.That(MemberNames(grouped.Types[5]), Is.EqualTo(new[] { "Compose", "Finish" }));
    }

    [Test]
    public void Group_MemberCountMatches_AndEmptyTypeHasEmptyMembers()
    {
        var grouped = GroupFixture();

        foreach (OutlineTypeItem row in grouped.Types)
        {
            Assert.That(row.MemberCount, Is.EqualTo(row.Members.Count), row.Name);
        }

        // A single namespace is hoisted to the result; the type rows carry no namespace of their own.
        var single = GroupCode("""
            namespace Sample
            {
                public class Empty { }

                public class Holder
                {
                    public void M() { }
                }
            }
            """);
        Assert.That(single.Namespace, Is.EqualTo("Sample"));
        Assert.That(single.Types.Select(t => t.Namespace), Is.All.Null);
        Assert.That(single.Types[0].Name, Is.EqualTo("Empty"));
        Assert.That(single.Types[0].Members, Is.Not.Null);
        Assert.That(single.Types[0].Members, Is.Empty);
        Assert.That(single.Types[0].MemberCount, Is.EqualTo(0));

        // With two namespaces the result namespace is null and each row carries its own.
        var two = GroupCode("""
            namespace First
            {
                public class One { }
            }

            namespace Second
            {
                public class Two { }
            }
            """);
        Assert.That(two.Namespace, Is.Null);
        Assert.That(two.Types.Select(t => t.Namespace).ToList(), Is.EqualTo(new string?[] { "First", "Second" }));
    }

    [Test]
    public void Filter_ContainingType_SimpleNameMatchesAll_DottedChainIsVerified()
    {
        var grouped = GroupFixture();

        var simple = OutlineGrouper.Filter(grouped, "Builder", null);
        Assert.That(simple.Types.Select(t => t.Name), Is.All.EqualTo("Builder"));
        Assert.That(simple.Types.Select(t => t.Container).ToList(), Is.EqualTo(new string?[] { "Outer", "A" }));

        var dotted = OutlineGrouper.Filter(grouped, "A.Builder", null);
        Assert.That(dotted.Types.Count, Is.EqualTo(1));
        Assert.That(dotted.Types[0].Container, Is.EqualTo("A"));

        var wrong = OutlineGrouper.Filter(grouped, "Wrong.Builder", null);
        Assert.That(wrong.Types, Is.Empty);
    }

    [Test]
    public void ContainerChainMatches_SimpleSegmentAndDotBoundarySuffix()
    {
        Assert.That(OutlineGrouper.ContainerChainMatches("Outer.Middle", "Middle"), Is.True);
        Assert.That(OutlineGrouper.ContainerChainMatches("Outer.Middle", "Outer"), Is.False);
        Assert.That(OutlineGrouper.ContainerChainMatches("Outer.Middle", "Outer.Middle"), Is.True);
        Assert.That(OutlineGrouper.ContainerChainMatches("Outer.Middle.Inner", "Middle.Inner"), Is.True);
        Assert.That(OutlineGrouper.ContainerChainMatches("XOuter.Middle", "Outer.Middle"), Is.False);
        Assert.That(OutlineGrouper.ContainerChainMatches("Outer", "Outer"), Is.True);
    }

    [Test]
    public void Filter_Kind_KeepsHoldingTypeRow_AndTypeKindReturnsTypeRowsOnly()
    {
        var grouped = GroupFixture();

        // Method filter: holding type rows are kept, members narrowed to methods, MemberCount = matches.
        var methods = OutlineGrouper.Filter(grouped, null, OutlineKinds.Method);
        Assert.That(methods.Types.Select(t => t.Name).ToList(), Is.EqualTo(new[] { "Middle", "Builder", "Builder" }));
        Assert.That(methods.Types.Select(t => t.Container).ToList(), Is.EqualTo(new string?[] { "Outer", "Outer", "A" }));
        foreach (OutlineTypeItem row in methods.Types)
        {
            Assert.That(row.Members.Select(m => m.Kind), Is.All.EqualTo(OutlineKinds.Method));
            Assert.That(row.MemberCount, Is.EqualTo(row.Members.Count));
        }

        Assert.That(methods.Types[2].MemberCount, Is.EqualTo(2));

        // Type-kind filter returns only type rows with empty members.
        var classes = OutlineGrouper.Filter(grouped, null, OutlineKinds.Class);
        Assert.That(classes.Types.Count, Is.EqualTo(6));
        Assert.That(classes.Types.Select(t => t.Kind), Is.All.EqualTo(OutlineKinds.Class));
        foreach (OutlineTypeItem row in classes.Types)
        {
            Assert.That(row.Members, Is.Empty);
            Assert.That(row.MemberCount, Is.EqualTo(0));
        }
    }

    [Test]
    public void Filter_ZeroMatch_SetsAvailableTypesAndKinds()
    {
        var grouped = GroupFixture();

        var none = OutlineGrouper.Filter(grouped, "Wrong", null);

        Assert.That(none.Types, Is.Empty);
        Assert.That(none.AvailableContainingTypes,
            Is.EqualTo(new[] { "Outer", "Outer.Middle", "Outer.Middle.Inner", "Outer.Builder", "A", "A.Builder" }));
        Assert.That(none.AvailableKinds,
            Is.EqualTo(new[] { OutlineKinds.Class, OutlineKinds.Method, OutlineKinds.Property, OutlineKinds.Field }));
    }

    [Test]
    public void Group_TopLevelDelegate_AddsRowWithNoMembers()
    {
        var grouped = GroupCode("""
            namespace Sample
            {
                public delegate void Handler(int value);
            }
            """);

        Assert.That(grouped.Types, Has.Count.EqualTo(1));
        Assert.That(grouped.Types[0].Kind, Is.EqualTo(OutlineKinds.Delegate));
        Assert.That(grouped.Types[0].Name, Is.EqualTo("Handler"));
        Assert.That(grouped.Types[0].Members, Is.Empty);
    }

    [Test]
    public void Filter_KindDelegate_KeepsTopLevelDelegate()
    {
        var grouped = GroupCode("""
            namespace Sample
            {
                public delegate void Handler(int value);

                public class Holder
                {
                    public void Run() { }
                }
            }
            """);

        var delegates = OutlineGrouper.Filter(grouped, null, OutlineKinds.Delegate);

        Assert.That(delegates.Types.Select(t => t.Name).ToList(), Is.EqualTo(new[] { "Handler" }));
        Assert.That(delegates.Types[0].Kind, Is.EqualTo(OutlineKinds.Delegate));
    }

    private static OutlineGroupResult GroupFixture() => GroupCode(FixtureCode);

    private static OutlineGroupResult GroupCode(string code) =>
        OutlineGrouper.Group(OutlineWalker.ExtractDeclarations(CSharpSyntaxTree.ParseText(code).GetRoot()));

    private static List<string> MemberNames(OutlineTypeItem row) => row.Members.Select(m => m.Name).ToList();
}
