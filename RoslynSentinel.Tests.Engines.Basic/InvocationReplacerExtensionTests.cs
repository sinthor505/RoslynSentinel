using Microsoft.CodeAnalysis;
using NUnit.Framework;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.SemanticReplace;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// plan_explicit_intent_selection_helpers Step 2: replaceInvocation retargets calls written in extension syntax
/// (<c>recv.Old()</c> to <c>recv.New()</c>) when the source and the factory are both extension methods, and keeps skipping them otherwise.
/// Fixture justification: the speculative binding needs real compilations, built in memory by TestSolutionBuilder.CreateSolution (no disk writes).
/// Asserts are structural only: site roles, the rewritten sites' After text and that skip reasons are non-empty; never message text.
/// </summary>
[TestFixture]
public sealed class InvocationReplacerExtensionTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "rs-replacer-ext-tests");

    private static Task<SemanticReplaceOutcome> PlanAsync(string source, string oldId, string newId)
    {
        var solution = TestSolutionBuilder.CreateSolution(
            Root,
            new TestProjectSpec("ExtProj", [], [new TestSourceFile("Ext.cs", source)]));
        return InvocationReplacer.PlanAsync(solution, oldId, newId, null, "Pass a method id.", CancellationToken.None);
    }

    private static List<SemanticReplaceSite> Rewritten(SemanticReplaceOutcome outcome) =>
        outcome.Sites.Where(site => site.Role == SemanticReplaceRole.Invocation).ToList();

    private static List<SemanticReplaceSite> Skipped(SemanticReplaceOutcome outcome) =>
        outcome.Sites.Where(site => site.Role == SemanticReplaceRole.Unsupported).ToList();

    [Test]
    [Description("Both methods are extensions: only the name changes, the receiver and the arguments are untouched, nothing is skipped")]
    public async Task Extension_FactoryIsExtension_RewritesNameOnly()
    {
        const string source = """
            namespace Ext1;

            public static class Old
            {
                public static int Twice(this int value) => value * 2;
                public static int Plus(this int value, int other) => value + other;
            }

            public static class New
            {
                public static int Double(this int value) => value * 2;
                public static int Add(this int value, int other) => value + other;
            }

            public class User
            {
                public int Arrow() => 5.Twice();

                public int Block(int x)
                {
                    var y = (x + 1).Plus(x.Twice());
                    return y;
                }
            }
            """;

        var twice = await PlanAsync(source, "M:Ext1.Old.Twice(System.Int32)", "M:Ext1.New.Double(System.Int32)");

        Assert.That(twice.Error, Is.Null);
        Assert.That(Skipped(twice), Is.Empty);
        Assert.That(Rewritten(twice).Select(site => site.After), Is.EquivalentTo(new[] { "5.Double()", "x.Double()" }));
        Assert.That(twice.Changes, Has.Count.EqualTo(1));

        var plus = await PlanAsync(source, "M:Ext1.Old.Plus(System.Int32,System.Int32)", "M:Ext1.New.Add(System.Int32,System.Int32)");

        Assert.That(plus.Error, Is.Null);
        Assert.That(Skipped(plus), Is.Empty);
        Assert.That(Rewritten(plus).Select(site => site.After), Is.EquivalentTo(new[] { "(x + 1).Add(x.Twice())" }));
    }

    [Test]
    [Description("Explicit type arguments of the call carry over to the renamed call")]
    public async Task Extension_ExplicitTypeArguments_AreKept()
    {
        const string source = """
            namespace Ext2;

            public static class Old
            {
                public static T Echo<T>(this T value) => value;
            }

            public static class New
            {
                public static T Pass<T>(this T value) => value;
            }

            public class User
            {
                public int Call(int recv) => recv.Echo<int>();
            }
            """;

        var outcome = await PlanAsync(source, "M:Ext2.Old.Echo``1(``0)", "M:Ext2.New.Pass``1(``0)");

        Assert.That(outcome.Error, Is.Null);
        Assert.That(Skipped(outcome), Is.Empty);
        Assert.That(Rewritten(outcome).Select(site => site.After), Is.EquivalentTo(new[] { "recv.Pass<int>()" }));
    }

    [Test]
    [Description("A factory that is a plain static method keeps the old skip: the receiver would have to move into the argument list")]
    public async Task Extension_FactoryNotExtension_IsSkipped()
    {
        const string source = """
            namespace Ext3;

            public static class Old
            {
                public static int Twice(this int value) => value * 2;
            }

            public static class New
            {
                public static int Double(int value) => value * 2;
            }

            public class User
            {
                public int Call() => 5.Twice();
            }
            """;

        var outcome = await PlanAsync(source, "M:Ext3.Old.Twice(System.Int32)", "M:Ext3.New.Double(System.Int32)");

        Assert.That(outcome.Error, Is.Null);
        Assert.That(Rewritten(outcome), Is.Empty);
        var skipped = Skipped(outcome);
        Assert.That(skipped, Has.Count.EqualTo(1));
        Assert.That(skipped[0].UnsupportedReason, Is.Not.Empty);
        Assert.That(outcome.Changes, Is.Empty);
    }

    [Test]
    [Description("The factory's namespace is not imported at the site, so the renamed call does not bind and the site is skipped")]
    public async Task Extension_FactoryNamespaceNotInScope_IsSkipped()
    {
        const string source = """
            namespace Ext4.Src
            {
                public static class Old
                {
                    public static int Twice(this int value) => value * 2;
                }
            }

            namespace Ext4.Dst
            {
                public static class New
                {
                    public static int Double(this int value) => value * 2;
                }
            }

            namespace Ext4.Use
            {
                using Ext4.Src;

                public class User
                {
                    public int Call() => 5.Twice();
                }
            }
            """;

        var outcome = await PlanAsync(source, "M:Ext4.Src.Old.Twice(System.Int32)", "M:Ext4.Dst.New.Double(System.Int32)");

        Assert.That(outcome.Error, Is.Null);
        Assert.That(Rewritten(outcome), Is.Empty);
        var skipped = Skipped(outcome);
        Assert.That(skipped, Has.Count.EqualTo(1));
        Assert.That(skipped[0].UnsupportedReason, Is.Not.Empty);
        Assert.That(outcome.Changes, Is.Empty);
    }

    [Test]
    [Description("On the extension path too, a sibling of the target is rewritten with a recursion flag and TODO, and the call in the target method is skipped")]
    public async Task Extension_InsideTargetContainingType_FlagsSiblingAndSkipsTargetMethod()
    {
        const string source = """
            namespace Ext5;

            public static class Old
            {
                public static int Twice(this int value) => value * 2;
            }

            public static class New
            {
                public static int Double(this int value) => value.Twice();
                public static int Helper(int value) => value.Twice();
            }
            """;

        var outcome = await PlanAsync(source, "M:Ext5.Old.Twice(System.Int32)", "M:Ext5.New.Double(System.Int32)");

        Assert.That(outcome.Error, Is.Null);
        var rewritten = Rewritten(outcome);
        Assert.That(rewritten, Has.Count.EqualTo(1));
        Assert.That(rewritten[0].RecursionReview, Is.True);
        Assert.That(Skipped(outcome), Has.Count.EqualTo(1));
        var lines = outcome.Changes.Values.Single().Split('\n').Select(line => line.Trim()).ToList();
        var helper = lines.IndexOf("public static int Helper(int value) => value.Double();");
        Assert.That(helper, Is.GreaterThan(0));
        Assert.That(lines[helper - 1], Does.StartWith("// TODO:"));
        Assert.That(lines, Does.Contain("public static int Double(this int value) => value.Twice();"));
    }

    [Test]
    [Description("Member-binding callees (a?.Name() and x?.Items.Name()) take the same route: the name is replaced, the ?. chain is untouched")]
    public async Task Extension_ConditionalAccessChain_IsRewritten()
    {
        const string source = """
            namespace Ext6;

            public static class Old
            {
                public static string Shout(this string value) => value;
            }

            public static class New
            {
                public static string Yell(this string value) => value;
            }

            public class Box
            {
                public string Items => "";
            }

            public class User
            {
                public string Direct(string a) => a?.Shout();

                public string Chain(Box x) => x?.Items.Shout();
            }
            """;

        var outcome = await PlanAsync(source, "M:Ext6.Old.Shout(System.String)", "M:Ext6.New.Yell(System.String)");

        Assert.That(outcome.Error, Is.Null);
        Assert.That(Skipped(outcome), Is.Empty);
        Assert.That(Rewritten(outcome).Select(site => site.After), Is.EquivalentTo(new[] { ".Yell()", ".Items.Yell()" }));
        var text = outcome.Changes.Values.Single();
        Assert.That(text, Does.Contain("a?.Yell()"));
        Assert.That(text, Does.Contain("x?.Items.Yell()"));
    }

    [Test]
    [Description("The call is the receiver of a later ?. link (a?.B?.First()?.C): the leading member binding is bound inside the whole chain, so the site is rewritten and never throws")]
    public async Task Extension_CallIsReceiverInsideConditionalChain_IsRewritten()
    {
        const string source = """
            using System.Collections.Generic;

            namespace Ext7;

            public static class Old
            {
                public static T First<T>(this IEnumerable<T> items) => default;
            }

            public static class New
            {
                public static T FirstIn<T>(this IEnumerable<T> items) => default;
            }

            public class Item
            {
                public string Name => "";
                public Item Version => this;
            }

            public class Holder
            {
                public Holder Next => this;
                public List<Item> Items => new();
            }

            public class User
            {
                private readonly string _field = new Holder()?.Items?.First()?.Name;

                public string Chain(Holder a) => a?.Next?.Items?.First()?.Name;

                public string Tail(List<Item> x) => x.First()?.Version.Name;

                public string Lambda(Holder a)
                {
                    System.Func<string> f = () => a?.Items?.First()?.Name;
                    return f();
                }

                public string MultiLine(Holder a) =>
                    a?.Next
                        ?.Items
                        ?.First()
                        ?.Name;
            }
            """;

        var outcome = await PlanAsync(source, "M:Ext7.Old.First``1(System.Collections.Generic.IEnumerable{``0})", "M:Ext7.New.FirstIn``1(System.Collections.Generic.IEnumerable{``0})");

        Assert.That(outcome.Error, Is.Null);
        Assert.That(Skipped(outcome), Is.Empty);
        Assert.That(Rewritten(outcome), Has.Count.EqualTo(5));
        Assert.That(outcome.Changes.Values.Single(), Does.Not.Contain(".First()"));
    }

    [Test]
    [Description("A call in a helper the factory reaches is skipped: rewriting it would recurse; an unrelated call is rewritten")]
    public async Task CallInHelperReachedByFactory_IsSkipped()
    {
        const string source = """
        namespace Rec1;

        public static class Old
        {
            public static int Twice(int value) => value * 2;
        }

        public static class Factory
        {
            public static int Double(int value) => Helper.Through(value);
        }

        public static class Helper
        {
            public static int Through(int value) => Old.Twice(value);
        }

        public static class User
        {
            public static int Call(int value) => Old.Twice(value);
        }
        """;

        var outcome = await PlanAsync(source, "M:Rec1.Old.Twice(System.Int32)", "M:Rec1.Factory.Double(System.Int32)");

        Assert.That(outcome.Error, Is.Null);
        Assert.That(Rewritten(outcome), Has.Count.EqualTo(1));
        Assert.That(Skipped(outcome), Has.Count.EqualTo(1));
        Assert.That(Skipped(outcome)[0].Line, Is.EqualTo(17));
    }
}
