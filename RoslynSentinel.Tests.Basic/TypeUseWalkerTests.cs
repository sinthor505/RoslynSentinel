using Microsoft.CodeAnalysis;
using NUnit.Framework;
using RoslynSentinel.Engines.Basic;

namespace RoslynSentinel.Tests.Basic;

/// <summary>
/// TypeUseWalker (plan_type_consumers_tool Step 8) over in-memory solutions built by TestSolutionBuilder.CreateSolution.
/// Fixture justification: the walker needs real cross-project symbols (a consumer compilation that references the
/// declaring assembly), so most cases build a Decl/Cons pair; same-assembly cases build a single Decl project. No disk
/// writes. Asserts are structural only: UsedType and EnclosingType pairs.
/// </summary>
[TestFixture]
public sealed class TypeUseWalkerTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "rs-walker-tests");

    private const string DeclSource = """
        namespace DeclNs
        {
            public class Foo
            {
                public int Prop { get; set; }
            }

            public static class Factory
            {
                public static Foo Make() => new Foo();
            }

            public class Outer
            {
                public class Inner
                {
                }
            }

            public static class Extensions
            {
                public static int Ext(this Foo foo) => foo.Prop;
            }

            public class SomeAttr : System.Attribute
            {
            }

            public class Holder
            {
                public Foo Build() => Factory.Make();
            }
        }
        """;

    [Test]
    public async Task NamedUse_IsRecorded()
    {
        var solution = DeclAndConsSolution("""
            using DeclNs;
            namespace ConsNs
            {
                public class User
                {
                    private Foo _foo;
                }
            }
            """);

        var uses = await CollectAsync(solution, "Cons", "Decl");

        Assert.That(uses, Does.Contain(new TypeUse("DeclNs.Foo", "ConsNs.User")));
    }

    [Test]
    public async Task VarOnlyUse_IsRecorded()
    {
        // Only Factory is written in the consumer; Foo reaches the walker through the inferred type of x.
        var solution = DeclAndConsSolution("""
            using DeclNs;
            namespace ConsNs
            {
                public class User
                {
                    public int Run()
                    {
                        var x = Factory.Make();
                        return x.Prop;
                    }
                }
            }
            """);

        var uses = await CollectAsync(solution, "Cons", "Decl");

        Assert.That(uses, Does.Contain(new TypeUse("DeclNs.Foo", "ConsNs.User")));
    }

    [Test]
    public async Task MemberAccessOnReturnedValue_IsRecorded()
    {
        var solution = DeclAndConsSolution("""
            using DeclNs;
            namespace ConsNs
            {
                public class User
                {
                    public int Run() => Factory.Make().Prop;
                }
            }
            """);

        var uses = await CollectAsync(solution, "Cons", "Decl");

        Assert.That(uses, Does.Contain(new TypeUse("DeclNs.Foo", "ConsNs.User")));
    }

    [Test]
    public async Task ImplicitObjectCreation_IsRecorded()
    {
        // Foo is also named as the declared type here, so this case confirms the target-typed new() is recorded alongside the name.
        var solution = DeclAndConsSolution("""
            using DeclNs;
            namespace ConsNs
            {
                public class User
                {
                    public int Run()
                    {
                        Foo f = new();
                        return f.Prop;
                    }
                }
            }
            """);

        var uses = await CollectAsync(solution, "Cons", "Decl");

        Assert.That(uses, Does.Contain(new TypeUse("DeclNs.Foo", "ConsNs.User")));
    }

    [Test]
    public async Task DocCommentCref_IsRecorded()
    {
        var solution = DeclAndConsSolution("""
            using DeclNs;
            namespace ConsNs
            {
                public class User
                {
                    /// <summary>Refers to <see cref="Foo"/> only in documentation.</summary>
                    public int Run() => 1;
                }
            }
            """);

        var uses = await CollectAsync(solution, "Cons", "Decl");

        Assert.That(uses, Does.Contain(new TypeUse("DeclNs.Foo", "ConsNs.User")));
    }

    [Test]
    public async Task ExtensionMethodOwner_IsRecorded()
    {
        // Extensions is never named; its static extension method Ext is reached through the implicit extension scan.
        var solution = DeclAndConsSolution("""
            using DeclNs;
            namespace ConsNs
            {
                public class User
                {
                    public int Run()
                    {
                        var x = Factory.Make();
                        return x.Ext();
                    }
                }
            }
            """);

        var uses = await CollectAsync(solution, "Cons", "Decl");

        Assert.That(uses, Does.Contain(new TypeUse("DeclNs.Extensions", "ConsNs.User")));
    }

    [Test]
    public async Task NestedType_IsFoldedIntoContainer()
    {
        var solution = DeclAndConsSolution("""
            using DeclNs;
            namespace ConsNs
            {
                public class User
                {
                    public Outer.Inner Make() => throw new System.NotImplementedException();
                }
            }
            """);

        var uses = await CollectAsync(solution, "Cons", "Decl");

        // Inner is recorded as its top-level container Outer; no entry carries the nested type's own key.
        Assert.That(uses, Is.EquivalentTo(new[] { new TypeUse("DeclNs.Outer", "ConsNs.User") }));
    }

    [Test]
    public async Task UseInDeclaringProject_IsAttributedToEnclosingTopLevelType()
    {
        // Holder lives in Decl and uses Foo; the walk runs over Decl with Decl's own assembly.
        var solution = DeclAndConsSolution("namespace ConsNs { public class Unused { } }");

        var uses = await CollectAsync(solution, "Decl", "Decl");

        Assert.That(uses, Does.Contain(new TypeUse("DeclNs.Foo", "DeclNs.Holder")));
    }

    [Test]
    public async Task SelfUse_IsNotRecorded()
    {
        // Node uses itself directly and through its nested type Inner; both resolve to Node's own key.
        var solution = TypeUseWalkerSolution(
            "Decl",
            """
            namespace DeclNs
            {
                public class Node
                {
                    public Node Next;
                    public Inner In;

                    public class Inner
                    {
                        public Node Owner;
                    }
                }
            }
            """);

        var uses = await CollectAsync(solution, "Decl", "Decl");

        Assert.That(uses, Is.Empty);
    }

    [Test]
    public async Task AssemblyAttributeUse_HasNullEnclosingType()
    {
        var solution = DeclAndConsSolution("""
            using DeclNs;
            [assembly: SomeAttr]
            namespace ConsNs
            {
                public class User
                {
                }
            }
            """);

        var uses = await CollectAsync(solution, "Cons", "Decl");

        Assert.That(uses, Does.Contain(new TypeUse("DeclNs.SomeAttr", null)));
    }

    private static Solution DeclAndConsSolution(string consSource)
    {
        return TypeUseWalkerSolution(
            "Decl",
            DeclSource,
            "Cons",
            consSource);
    }

    // Builds one project per (name, source) pair: a single-project solution when given two arguments, or a Decl/Cons pair
    // when the consumer is named "Cons" (Cons references Decl). Every case uses the same shared framework references.
    private static Solution TypeUseWalkerSolution(string declName, string declSource, string? consName = null, string? consSource = null)
    {
        if (consName is null || consSource is null)
        {
            return TestSolutionBuilder.CreateSolution(
                Root,
                new TestProjectSpec(declName, [], [new TestSourceFile("Types.cs", declSource)]));
        }

        return TestSolutionBuilder.CreateSolution(
            Root,
            new TestProjectSpec(declName, [], [new TestSourceFile("Types.cs", declSource)]),
            new TestProjectSpec(consName, [declName], [new TestSourceFile("User.cs", consSource)]));
    }

    // Collects the walker output for every document of walkedProject. The walk uses declaringProject's assembly as seen by
    // walkedProject's compilation, so symbols from a referenced project match the same identity the semantic model reports.
    private static async Task<IReadOnlyList<TypeUse>> CollectAsync(Solution solution, string walkedProject, string declaringProject)
    {
        var project = solution.Projects.Single(p => p.Name == walkedProject);
        var compilation = await project.GetCompilationAsync(CancellationToken.None)
            ?? throw new InvalidOperationException("No compilation for project " + walkedProject);

        // Fixture sources must compile cleanly, otherwise an empty walk result is not attributable to the walker.
        var errorIds = compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.Id)
            .ToList();
        Assert.That(errorIds, Is.Empty, "Fixture sources in " + walkedProject + " must compile without errors.");

        var declaringAssembly = walkedProject == declaringProject
            ? compilation.Assembly
            : compilation.SourceModule.ReferencedAssemblySymbols.Single(a => a.Name == declaringProject);

        var uses = new List<TypeUse>();
        foreach (var document in project.Documents)
        {
            var tree = await document.GetSyntaxTreeAsync(CancellationToken.None)
                ?? throw new InvalidOperationException("No syntax tree for document " + document.Name);
            var root = await tree.GetRootAsync(CancellationToken.None);
            uses.AddRange(TypeUseWalker.Collect(compilation.GetSemanticModel(tree), root, declaringAssembly, CancellationToken.None));
        }

        return uses;
    }
}
