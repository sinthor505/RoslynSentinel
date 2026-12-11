using Microsoft.CodeAnalysis;

namespace RoslynSentinel.Tests.Resolution.Corpus;

public sealed record AmbiguityCase(string Id, string Name, string? Container, string? Snippet, ExpectedOutcome Expected, IReadOnlyList<ExpectedTarget> Targets, ExpectedOutcome? SingleExpected = null, ExpectedOutcome? UsageExpected = null);

public sealed record ExpectedTarget(string FilePath, int Line);

public enum ExpectedOutcome
{
    Resolved,
    NotFound,
    Ambiguous,
}

// Shared ambiguity corpus (D7). Expected and Targets describe the candidate query (count to outcome:
// 0 NotFound, 1 Resolved, 2+ Ambiguous). SingleExpected overrides Expected for RequireSingle where the
// partial-type collapse makes it differ. For snippet cases Targets is the candidate set; only a Resolved
// outcome compares the picked line against it. Interface members against their implementation are
// Ambiguous for every entry point (plan Step 16).
public static class AmbiguityCorpus
{
    private static readonly Dictionary<string, TestProjectSpec[]> SourcesById = new(StringComparer.Ordinal);

    public static readonly IReadOnlyList<AmbiguityCase> Cases = Define();

    public static string Root { get; } = Path.Combine(Path.GetTempPath(), "RoslynSentinelAmbiguityCorpus");

    public static Solution BuildSolution(AmbiguityCase testCase) => TestSolutionBuilder.CreateSolution(Root, SourcesById[testCase.Id]);

    private const string Calc = """
namespace Demo;

public class Calc
{
    public int Add(int a, int b) => a + b;
    public double Add(double a, double b) => a + b;
}
""";

    private const string AlphaBeta = """
namespace Demo;

public class Alpha
{
    public void Run() { }
}

public class Beta
{
    public void Run() { }
}
""";

    private const string FooRecord = """
namespace Demo;

public class Foo { }

public record R(Foo Foo);
""";

    private const string Pair = """
namespace Demo;

public record Pair(int Left, int Right);
""";

    private const string Util = """
namespace Demo.One
{
    public class Util { }
}

namespace Demo.Two
{
    public class Util { }
}
""";

    private const string Nested = """
namespace Demo;

public class Outer1
{
    public class Inner { }
}

public class Outer2
{
    public class Inner { }
}
""";

    private const string Svc = """
namespace Demo;

public class Svc
{
    public Svc() { }
}
""";

    private const string Point = """
namespace Demo;

public class Point
{
    public int a, b;
}
""";

    private const string Processor = """
namespace Demo;

public class Processor
{
    public void Work() { }

    public void Host()
    {
        void Work() { }
        Work();
    }
}
""";

    private const string Runner = """
namespace Demo;

public class Runner
{
    public void Host()
    {
        int Helper() => 1;
        Helper();
    }
}
""";

    private const string WidgetA = """
namespace Demo;

public partial class Widget
{
    public int A() => 1;
}
""";

    private const string WidgetB = """
namespace Demo;

public partial class Widget
{
    public int B() => 2;
}
""";

    private const string InterfaceImpl = """
namespace Demo;

public interface IFoo
{
    void M();
}

public class Foo : IFoo
{
    public void M() { }
}
""";

    private const string ExplicitImpl = """
namespace Demo;

public interface IFoo
{
    void M();
}

public class Foo : IFoo
{
    void IFoo.M() { }
}
""";

    private const string CoreHelper = """
namespace Shared;

public class Helper { }
""";

    private const string AppHelper = """
namespace App;

public class Helper { }
""";

    private static List<AmbiguityCase> Define()
    {
        var cases = new List<AmbiguityCase>();

        void Add(string id, string name, ExpectedOutcome expected, TestProjectSpec[] projects, ExpectedTarget[] targets,
            string? container = null, string? snippet = null, ExpectedOutcome? singleExpected = null, ExpectedOutcome? usageExpected = null)
        {
            cases.Add(new AmbiguityCase(id, name, container, snippet, expected, targets, singleExpected, usageExpected));
            SourcesById[id] = projects;
        }

        Add("overloads_same_class", "Add", ExpectedOutcome.Ambiguous, OneFile(Calc),
            [At("App/Main.cs", Calc, "int Add("), At("App/Main.cs", Calc, "double Add(")]);
        Add("overloads_snippet_selects_one", "Add", ExpectedOutcome.Resolved, OneFile(Calc),
            [At("App/Main.cs", Calc, "int Add("), At("App/Main.cs", Calc, "double Add(")],
            snippet: "public double Add(double a, double b) => a + b;");
        Add("overloads_snippet_matches_none", "Add", ExpectedOutcome.NotFound, OneFile(Calc),
            [At("App/Main.cs", Calc, "int Add("), At("App/Main.cs", Calc, "double Add(")],
            snippet: "public void Missing() { }");

        Add("same_name_unrelated_types", "Run", ExpectedOutcome.Ambiguous, OneFile(AlphaBeta),
            [At("App/Main.cs", AlphaBeta, "public void Run()", 1), At("App/Main.cs", AlphaBeta, "public void Run()", 2)]);
        Add("same_name_unrelated_types_with_container", "Run", ExpectedOutcome.Resolved, OneFile(AlphaBeta),
            [At("App/Main.cs", AlphaBeta, "public void Run()", 2)], container: "Beta");
        Add("wrong_case_container", "Run", ExpectedOutcome.NotFound, OneFile(AlphaBeta), [], container: "beta");
        Add("same_name_snippet_matches_both", "Run", ExpectedOutcome.Ambiguous, OneFile(AlphaBeta),
            [At("App/Main.cs", AlphaBeta, "public void Run()", 1), At("App/Main.cs", AlphaBeta, "public void Run()", 2)],
            snippet: "public void Run() { }");

        Add("positional_property_shares_type_name", "Foo", ExpectedOutcome.Ambiguous, OneFile(FooRecord),
            [At("App/Main.cs", FooRecord, "public class Foo"), At("App/Main.cs", FooRecord, "public record R(")]);
        Add("positional_property_with_container", "Foo", ExpectedOutcome.Resolved, OneFile(FooRecord),
            [At("App/Main.cs", FooRecord, "public record R(")], container: "R");
        Add("positional_property_alone", "Left", ExpectedOutcome.Resolved, OneFile(Pair),
            [At("App/Main.cs", Pair, "public record Pair(")]);

        Add("same_type_two_namespaces", "Util", ExpectedOutcome.Ambiguous, OneFile(Util),
            [At("App/Main.cs", Util, "public class Util", 1), At("App/Main.cs", Util, "public class Util", 2)]);
        Add("same_type_two_projects", "Helper", ExpectedOutcome.Ambiguous, TwoProjects(),
            [At("Core/Types.cs", CoreHelper, "public class Helper"), At("App/Main.cs", AppHelper, "public class Helper")]);
        Add("partial_type_two_files", "Widget", ExpectedOutcome.Ambiguous, TwoFiles(WidgetA, WidgetB),
            [At("App/A.cs", WidgetA, "public partial class Widget"), At("App/B.cs", WidgetB, "public partial class Widget")],
            singleExpected: ExpectedOutcome.Resolved, usageExpected: ExpectedOutcome.Resolved);

        Add("nested_type_no_container", "Inner", ExpectedOutcome.Ambiguous, OneFile(Nested),
            [At("App/Main.cs", Nested, "public class Inner", 1), At("App/Main.cs", Nested, "public class Inner", 2)]);
        Add("nested_type_with_container", "Inner", ExpectedOutcome.Resolved, OneFile(Nested),
            [At("App/Main.cs", Nested, "public class Inner", 2)], container: "Outer2");

        Add("nested_type_wrong_qualifier", "Inner", ExpectedOutcome.NotFound, OneFile(Nested), [], container: "Outer3.Inner");
        Add("nested_type_qualified_container", "Inner", ExpectedOutcome.Resolved, OneFile(Nested),
            [At("App/Main.cs", Nested, "public class Inner", 2)], container: "Demo.Outer2");

        Add("constructor_against_type_name", "Svc", ExpectedOutcome.Ambiguous, OneFile(Svc),
            [At("App/Main.cs", Svc, "public class Svc"), At("App/Main.cs", Svc, "public Svc()")],
            usageExpected: ExpectedOutcome.Resolved);

        Add("field_declarator_second_name", "b", ExpectedOutcome.Resolved, OneFile(Point),
            [At("App/Main.cs", Point, "public int a, b;")]);
        Add("field_declarator_first_name", "a", ExpectedOutcome.Resolved, OneFile(Point),
            [At("App/Main.cs", Point, "public int a, b;")]);

        Add("local_function_against_method", "Work", ExpectedOutcome.Ambiguous, OneFile(Processor),
            [At("App/Main.cs", Processor, "public void Work()"), At("App/Main.cs", Processor, "        void Work()")],
            usageExpected: ExpectedOutcome.Resolved);
        Add("local_function_only", "Helper", ExpectedOutcome.Resolved, OneFile(Runner),
            [At("App/Main.cs", Runner, "int Helper()")],
            usageExpected: ExpectedOutcome.NotFound);

        // Usage search treats an interface member and its implementation as one family (Q40 B).
        Add("interface_member_against_implementation", "M", ExpectedOutcome.Ambiguous, OneFile(InterfaceImpl),
            [At("App/Main.cs", InterfaceImpl, "void M();"), At("App/Main.cs", InterfaceImpl, "public void M()")],
            usageExpected: ExpectedOutcome.Resolved);
        Add("interface_member_against_explicit_implementation", "M", ExpectedOutcome.Ambiguous, OneFile(ExplicitImpl),
            [At("App/Main.cs", ExplicitImpl, "void M();"), At("App/Main.cs", ExplicitImpl, "void IFoo.M()")],
            usageExpected: ExpectedOutcome.Resolved);

        return cases;
    }

    private static TestProjectSpec[] OneFile(string source) =>
    [
        new TestProjectSpec("App", [], [new TestSourceFile("Main.cs", source)]),
    ];

    private static TestProjectSpec[] TwoFiles(string first, string second) =>
    [
        new TestProjectSpec("App", [], [new TestSourceFile("A.cs", first), new TestSourceFile("B.cs", second)]),
    ];

    private static TestProjectSpec[] TwoProjects() =>
    [
        new TestProjectSpec("Core", [], [new TestSourceFile("Types.cs", CoreHelper)]),
        new TestProjectSpec("App", ["Core"], [new TestSourceFile("Main.cs", AppHelper)]),
    ];

    // Target for the nth line containing needle; the needle is resolved against the same source the case builds,
    // so the expected line numbers track the corpus text instead of being hand counted.
    private static ExpectedTarget At(string filePath, string source, string needle, int occurrence = 1) =>
        new(filePath, LineOf(source, needle, occurrence));

    private static int LineOf(string source, string needle, int occurrence)
    {
        var lines = source.Split('\n');
        var seen = 0;
        for (var index = 0; index < lines.Length; index++)
        {
            if (lines[index].Contains(needle, StringComparison.Ordinal) && ++seen == occurrence)
            {
                return index + 1;
            }
        }

        throw new InvalidOperationException($"Corpus needle '{needle}' occurrence {occurrence} not found.");
    }
}
