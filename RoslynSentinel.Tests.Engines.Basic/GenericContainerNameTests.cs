// containerName resolution for generic types (defect A5 of run 20260910-013550-398).
//
// Turn 19 passed containerName: "EngineResultWrapper<T>" -> the type's own declared spelling -> and
// was rejected; turn 20 passed the bare "EngineResultWrapper" and succeeded. The cause was a single
// comparison in ResolveTypeByNameOrSnippet: Roslyn's Identifier.Text is already arity-stripped, so
// it could never equal a caller's raw generic string. Third recorded instance of this class of miss
// (cf. docs/current/project_qwen36_35b_smoketest_and_member_containername_gap.md).
//
// Driven through BasicRefactoringEngine rather than the RefactoringStructuralTools surface: the fix is one
// engine-level chokepoint shared by 13 call sites across MemberTool, ModifyEnumTool and ModifyBaseTypeTool, and
// the engine needs three constructor arguments where the tool class needs sixteen.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ErrorVocabulary;

using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
[Category("SyntaxTargetResolver")] // sentinel:auto-category
public class GenericContainerNameTests
{
    private FakeWorkspaceManager _workspaceManager = null!;
    private BasicRefactoringEngine _refactoringEngine = null!;

    private const string GenericSource = """
        namespace TestProj;

        public class EngineResultWrapper<T>
        {
            public T? Value { get; set; }
        }

        public class PairWrapper<TKey, TValue>
        {
            public TKey? Key { get; set; }
        }

        public class PlainType
        {
            public int Count { get; set; }
        }
        """;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _refactoringEngine = Support.Basic.TestTools.Create<BasicRefactoringEngine>(_workspaceManager);

        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Wrappers.cs", GenericSource)]);
        _workspaceManager.SetTestSolution(solution);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    [Test]
    public void NormalizeTypeName_LeavesANonTrailingAngleBracketAlone()
    {
        // Guard on the deliberate narrowness of the normalizer: only a *trailing* argument list is
        // arity. Truncating at any '<' would make a caller who pasted a whole declaration line
        // silently resolve to a type they didn't name, which is worse than reporting the miss.
        using (Assert.EnterMultipleScope())
        {
            Assert.That(SyntaxTargetResolver.NormalizeTypeName("Foo<T>"), Is.EqualTo("Foo"));
            Assert.That(SyntaxTargetResolver.NormalizeTypeName("Foo<TKey, TValue>"), Is.EqualTo("Foo"));
            Assert.That(SyntaxTargetResolver.NormalizeTypeName("Foo`1"), Is.EqualTo("Foo"));
            Assert.That(SyntaxTargetResolver.NormalizeTypeName("  Foo<T>  "), Is.EqualTo("Foo"));
            Assert.That(SyntaxTargetResolver.NormalizeTypeName("Foo"), Is.EqualTo("Foo"));
            Assert.That(SyntaxTargetResolver.NormalizeTypeName("public class Foo<T> : IBar"),
                Is.EqualTo("public class Foo<T> : IBar"),
                "no trailing '>', so nothing is stripped");
        }
    }

    [Test]
    public async Task DescribeContainerNotFoundAsync_TypeDeclaredInAnotherFile_NamesThatFile()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("A.cs", "public class Other {}"), ("B.cs", "public class Target {}")]);
        var root = await solution.Projects.First().Documents.First().GetSyntaxRootAsync();

        var text = await SyntaxTargetMessages.DescribeContainerNotFoundAsync(solution, root!, "Target", CancellationToken.None);

        // The local file has no similar name and no retry; the type exists in B.cs.
        Assert.That(text.Facts.OfType<RetryTargetHint>(), Is.Empty);
        Assert.That(text.Facts.OfType<DeclarationNotFoundHint>().Select(h => h.Key), Is.EqualTo(new[] { DeclarationNotFoundHintKey.NoSimilarName }));
        // SIGNAL-GAP: SyntaxTargetMessages.cs (DescribeContainerNotFoundAsync) - the other-file hit is text only; no fact or candidate row carries B.cs.
        Assert.That(text.Message, Does.Contain("B.cs"));
    }

    [Test]
    public async Task DescribeContainerNotFoundAsync_MisspeltTypeName_ListsTheSimilarTypeFirst()
    {
        // Candidate case: the requested name is one edit away from a declared type, so that type gets the first retry fact.
        // The unrelated PlainType keeps its source-order place after it.
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Source.cs", "public class PlainType {}\npublic class OrderPricingCalculator {}")]);
        var root = await solution.Projects.First().Documents.First().GetSyntaxRootAsync();

        var text = await SyntaxTargetMessages.DescribeContainerNotFoundAsync(solution, root!, "OrderPricingCalculater", CancellationToken.None);

        var retry = text.Facts.OfType<RetryTargetHint>().ToList();
        Assert.That(retry, Has.Count.GreaterThanOrEqualTo(1));
        Assert.That(retry[0].Selection.Name, Is.EqualTo("OrderPricingCalculator"));
        Assert.That(retry[0].FailedValue, Is.EqualTo("OrderPricingCalculater"));
        Assert.That(retry[0].CorrectedValue, Is.EqualTo("OrderPricingCalculator"));
        Assert.That(text.Facts.OfType<DeclarationNotFoundHint>(), Is.Empty, "a similar type exists, so the no-similar-name fact is not added");
        // SIGNAL-GAP: SyntaxTargetMessages.cs (DescribeContainerNotFoundCore) - the source-order listing of declared types has no fact.
        Assert.That(text.Message, Does.Contain("Types declared here: OrderPricingCalculator, PlainType"));
    }

    [Test]
    public async Task DescribeContainerNotFoundAsync_UnrelatedTypeName_SaysNoSimilarNameAndOffersOutline()
    {
        // No-candidate case: nothing declared here is similar, so the file gets the outline hint and no retry.
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Source.cs", "public class PlainType {}\npublic class OrderPricingCalculator {}")]);
        var root = await solution.Projects.First().Documents.First().GetSyntaxRootAsync();

        var text = await SyntaxTargetMessages.DescribeContainerNotFoundAsync(solution, root!, "ShippingLabelPrinter", CancellationToken.None);

        Assert.That(text.Facts.OfType<RetryTargetHint>(), Is.Empty);
        Assert.That(text.Facts.OfType<DeclarationNotFoundHint>().Select(h => h.Key), Is.EqualTo(new[] { DeclarationNotFoundHintKey.NoSimilarName }));
        // SIGNAL-GAP: SyntaxTargetMessages.cs (DescribeContainerNotFoundCore) - the "no file declares it" sentence has no fact of its own.
        Assert.That(text.Message, Does.Contain("A type named 'ShippingLabelPrinter' that no file declares does not exist."));
    }

    [Test]
    public async Task MisspeltContainer_ReportsRetryTarget()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Source.cs", "public class OrderPricingCalculator\n{\n    public void Run() { }\n}\n")]);
        var document = solution.Projects.First().Documents.First();
        var root = (await document.GetSyntaxRootAsync())!;
        var sourceText = await document.GetTextAsync();

        var miss = await SyntaxTargetMessages.DescribeContainerMissAsync(solution, root, sourceText, "Run", "OrderPricingCalculater", "Source.cs", methodsOnly: false);

        var retry = miss.Facts.OfType<RetryTargetHint>().Single();
        Assert.That(retry.FailedValue, Is.EqualTo("OrderPricingCalculater"));
        Assert.That(retry.CorrectedValue, Is.EqualTo("OrderPricingCalculator"));
        Assert.That(retry.Selection.Name, Is.EqualTo("OrderPricingCalculator"));
    }

    [Test]
    public async Task ContainerMiss_ReportsLinesAndRows()
    {
        var source = "public class A\n{\n    public void Run()\n    {\n    }\n    public void Run(int x)\n    {\n    }\n}\n\npublic class B\n{\n    public int X;\n}\n";
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Sample.cs", source)]);
        var document = solution.Projects.First().Documents.First();
        var root = (await document.GetSyntaxRootAsync())!;
        var sourceText = await document.GetTextAsync();

        var miss = await SyntaxTargetMessages.DescribeContainerMissAsync(solution, root, sourceText, "Run", "B", "Sample.cs", methodsOnly: false);

        // The first listed declaration is the read target by its line range; each declaration is one candidate row.
        Assert.That(miss.Facts.OfType<ReadTargetHint>().Single(), Is.EqualTo(new ReadTargetHint("Sample.cs", StartLine: 3, EndLine: 5)));
        Assert.That(miss.Candidates!.Select(c => c.Line), Is.EqualTo(new[] { 3, 6 }));
        Assert.That(miss.Candidates!.Select(c => c.ContainingType), Is.EqualTo(new[] { "A", "A" }));
    }

    [Test]
    [Category("SyntaxNodeCandidate")] // sentinel:auto-category
    public void ResolveBySnippetWithWarning_NoMatchingSnippet_ThrowsNotFoundThatKeepsSnippetDetail()
    {
        // ComposeFailure rebuilds the exception; it must stay a ToolNotFoundException and keep the Snippet detail.
        var source = """
            public class Holder
            {
                public void Run(int x) { }
            }
            """;
        var compilation = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Source.cs", source)]);
        var document = compilation.Projects.First().Documents.First();
        var root = document.GetSyntaxRootAsync().Result!;
        var sourceText = document.GetTextAsync().Result!;
        var candidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, "Run");

        var thrown = Assert.Throws<NotFoundException>(() =>
            SyntaxTargetResolver.ResolveBySnippetWithWarning(candidates, sourceText, "public void Walk(", null, null,
                (c, m, mode) => SyntaxTargetResolver.BuildHintForCandidates(c, m, mode), filePath: "Source.cs"));
        Assert.That(thrown!.Snippet, Is.Not.Null);
    }
}

[TestFixture]
[Category("SyntaxTargetResolver")] // sentinel:auto-category
public class SyntaxTargetResolverTests
{
    private const string TestSource = """
        namespace TestProj;

        public interface IService { }

        public class ServiceImpl : IService { }

        public enum Status { Active, Inactive }

        public class Container
        {
            public Container() { }
            public void Method() { }
            public int Property { get; set; }
        }

        public struct ValueType { }
        """;

    [Test]
    public void ResolveCandidates_ZeroMatches_ReturnsEmptyList()
    {
        var compilation = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Source.cs", TestSource)]);
        var document = compilation.Projects.First().Documents.First();
        var root = document.GetSyntaxRootAsync().Result!;
        var sourceText = document.GetTextAsync().Result!;

        var result = SyntaxTargetResolver.ResolveCandidates(root, sourceText, "NonExistent");

        Assert.That(result, Is.Empty);
    }

    [Test]
    [Category("CandidateKind")] // sentinel:auto-category
    [Category("SyntaxNodeCandidate")] // sentinel:auto-category
    public void PreferConstructorOverType_PicksConstructor()
    {
        var compilation = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Source.cs", TestSource)]);
        var document = compilation.Projects.First().Documents.First();
        var root = document.GetSyntaxRootAsync().Result!;
        var sourceText = document.GetTextAsync().Result!;

        var candidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, "Container");
        var preferred = SyntaxTargetResolver.PreferConstructorOverType(candidates);

        Assert.That(preferred, Has.Count.EqualTo(1));
        Assert.That(preferred[0].Kind, Is.EqualTo(CandidateKind.Constructor));
    }

    [Test]
    [Category("CandidateKind")] // sentinel:auto-category
    [Category("SyntaxNodeCandidate")] // sentinel:auto-category
    public void ResolveCandidates_EnumMemberFound()
    {
        var compilation = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Source.cs", TestSource)]);
        var document = compilation.Projects.First().Documents.First();
        var root = document.GetSyntaxRootAsync().Result!;
        var sourceText = document.GetTextAsync().Result!;

        var candidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, "Active");

        Assert.That(candidates, Has.Count.EqualTo(1));
        Assert.That(candidates[0].Kind, Is.EqualTo(CandidateKind.EnumMember));
    }

    [Test]
    [Category("CandidateKind")] // sentinel:auto-category
    [Category("SyntaxNodeCandidate")] // sentinel:auto-category
    public void ResolveCandidates_ClassFound()
    {
        var compilation = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Source.cs", TestSource)]);
        var document = compilation.Projects.First().Documents.First();
        var root = document.GetSyntaxRootAsync().Result!;
        var sourceText = document.GetTextAsync().Result!;

        var candidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, "Container");

        Assert.That(candidates, Has.Count.GreaterThanOrEqualTo(1));
        Assert.That(candidates.Any(c => c.Kind == CandidateKind.Class), Is.True);
    }

    [Test]
    [Category("CandidateKind")] // sentinel:auto-category
    [Category("SyntaxNodeCandidate")] // sentinel:auto-category
    public void ResolveCandidates_InterfaceAndImplementerShareName_ReturnsBoth()
    {
        const string source = """
            namespace TestProj;

            public interface IGreeter
            {
                void Greet();
            }

            public class Greeter : IGreeter
            {
                public void Greet() { }
            }
            """;
        var compilation = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Source.cs", source)]);
        var document = compilation.Projects.First().Documents.First();
        var root = document.GetSyntaxRootAsync().Result!;
        var sourceText = document.GetTextAsync().Result!;

        var candidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, "Greet");

        Assert.That(candidates, Has.Count.EqualTo(2));
        Assert.That(candidates.Select(c => c.Kind), Is.All.EqualTo(CandidateKind.Method));
        Assert.That(candidates.Select(c => c.ContainingTypeName), Is.EquivalentTo(new[] { "IGreeter", "Greeter" }));
    }

    [Test]
    public void BuildHintForCandidates_MemberLookup_NotFound_ReturnsExpectedMessage()
    {
        var message = SyntaxTargetResolver.BuildHintForCandidates([], [], "not found");
        Assert.That(message, Is.EqualTo("contextSnippet not found: no candidates found."));
    }

    [Test]
    public void BuildHintForCandidates_MemberLookup_Ambiguous_ReturnsExpectedMessage()
    {
        var compilation = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Source.cs", TestSource)]);
        var document = compilation.Projects.First().Documents.First();
        var root = document.GetSyntaxRootAsync().Result!;
        var candidates = SyntaxTargetResolver.ResolveCandidates(root, document.GetTextAsync().Result!, "Method");

        var message = SyntaxTargetResolver.BuildHintForCandidates(candidates, [0], "ambiguous");
        Assert.That(message, Is.EqualTo(SyntaxTargetResolver.AmbiguityMessage("Method", candidates.Count)));
    }

    [Test]
    public void BuildHintForCandidates_MemberLookup_SnippetNoMatch_WithCandidatesPresent()
    {
        var compilation = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Source.cs", TestSource)]);
        var document = compilation.Projects.First().Documents.First();
        var root = document.GetSyntaxRootAsync().Result!;
        var candidates = SyntaxTargetResolver.ResolveCandidates(root, document.GetTextAsync().Result!, "Method");

        // Empty matches array with candidates present indicates snippet did not match any candidate
        var message = SyntaxTargetResolver.BuildHintForCandidates(candidates, [], "snippet no match");
        Assert.That(message, Is.EqualTo(SyntaxTargetResolver.AmbiguityMessage("Method", candidates.Count)));
    }

    [Test]
    public void BuildHintForCandidates_TypeLookup_NotFound_ReturnsExpectedMessage()
    {
        var message = SyntaxTargetResolver.BuildHintForCandidates([], [], "not found");
        Assert.That(message, Is.EqualTo("contextSnippet not found: no candidates found."));
    }

    [Test]
    [Category("SyntaxNodeCandidate")] // sentinel:auto-category
    public void BuildHintForCandidates_TypeLookup_Ambiguous_ReturnsExpectedMessage()
    {
        var compilation = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Source.cs", TestSource)]);
        var document = compilation.Projects.First().Documents.First();
        var root = document.GetSyntaxRootAsync().Result!;
        var candidates = new[] { "IService", "ServiceImpl", "Status", "Container", "ValueType" }
            .SelectMany(n => SyntaxTargetResolver.ResolveCandidates(root, document.GetTextAsync().Result!, n))
            .Where(c => c.Node is BaseTypeDeclarationSyntax)
            .ToList();

        var message = SyntaxTargetResolver.BuildHintForCandidates(candidates, [0, 1], "ambiguous");
        Assert.That(message, Is.EqualTo(SyntaxTargetResolver.AmbiguityMessage(candidates[0].Name, candidates.Count)));
    }

    [Test]
    [Category("SyntaxNodeCandidate")] // sentinel:auto-category
    public void BuildHintForCandidates_TypeLookup_SnippetNoMatch_WithCandidatesPresent()
    {
        var compilation = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Source.cs", TestSource)]);
        var document = compilation.Projects.First().Documents.First();
        var root = document.GetSyntaxRootAsync().Result!;
        var candidates = new[] { "IService", "ServiceImpl", "Status", "Container", "ValueType" }
            .SelectMany(n => SyntaxTargetResolver.ResolveCandidates(root, document.GetTextAsync().Result!, n))
            .Where(c => c.Node is BaseTypeDeclarationSyntax)
            .ToList();

        // Empty matches array with candidates present indicates snippet did not match any candidate
        var message = SyntaxTargetResolver.BuildHintForCandidates(candidates, [], "snippet no match");
        Assert.That(message, Is.EqualTo(SyntaxTargetResolver.AmbiguityMessage(candidates[0].Name, candidates.Count)));
    }

    [Test]
    public void DescribeContainerNotFound_NoTypesInFile_ReportsNoneDeclared()
    {
        var emptySource = "namespace Empty;";
        var compilation = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Source.cs", emptySource)]);
        var document = compilation.Projects.First().Documents.First();
        var root = document.GetSyntaxRootAsync().Result!;

        var text = SyntaxTargetMessages.DescribeContainerNotFound(root, "Foo");
        Assert.That(text.Facts, Has.Count.EqualTo(1));
        Assert.That(text.Facts[0], Is.EqualTo(new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoneDeclared, root.SyntaxTree.FilePath)));
        Assert.That(text.Candidates, Is.Null);
    }

    [Test]
    public void DescribeContainerNotFound_TypesInFile_ReportsNoSimilarNameAndNoRetry()
    {
        var root = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Source.cs", TestSource)]).Projects.First().Documents.First().GetSyntaxRootAsync().Result!;

        var text = SyntaxTargetMessages.DescribeContainerNotFound(root, "NonExistent");
        Assert.That(text.Facts.OfType<RetryTargetHint>(), Is.Empty);
        Assert.That(text.Facts.OfType<DeclarationNotFoundHint>().Select(h => h.Key), Is.EqualTo(new[] { DeclarationNotFoundHintKey.NoSimilarName }));
        // SIGNAL-GAP: SyntaxTargetMessages.cs (DescribeContainerNotFoundCore) - the list of declared type names has no fact or candidate row.
        Assert.That(text.Message, Does.Contain("Types declared here:"));
        Assert.That(text.Message, Does.Contain("Container"));
    }

    [Test]
    public void BuildHintForCandidates_NotFound_ReturnsExpectedMessage()
    {
        var message = SyntaxTargetResolver.BuildHintForCandidates([], [], "not found");
        Assert.That(message, Is.EqualTo("contextSnippet not found: no candidates found."));
    }

    [Test]
    public void BuildHintForCandidates_NotFound_NoCandidates_ReturnsExpectedMessage()
    {
        var message = SyntaxTargetResolver.BuildHintForCandidates([], [], "not found");
        Assert.That(message, Is.EqualTo("contextSnippet not found: no candidates found."));
    }

    [Test]
    public void BuildHintForCandidates_Ambiguous_UsesPrecomputedStartLine()
    {
        var compilation = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Source.cs", TestSource)]);
        var document = compilation.Projects.First().Documents.First();
        var root = document.GetSyntaxRootAsync().Result!;
        var sourceText = document.GetTextAsync().Result!;
        var candidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, "Container");

        var rows = SyntaxTargetResolver.BuildDeclarationCandidates(candidates, sourceText, "Source.cs");

        Assert.That(rows.Select(r => r.Line), Is.EqualTo(candidates.Select(c => c.StartLine)));
    }

    [Test]
    public void BuildHintForCandidates_ManyOverloads_IsTheFactSentenceAndRowsSelectEachOne()
    {
        var source = string.Join(
            "\n",
            "namespace TestProj;",
            "",
            "public class Calc",
            "{",
            "    public int Compute(int firstOperand, int secondOperand) { return 0; }",
            "    public int Compute(int a, int b, int c) { return 0; }",
            "    public int Compute(int a) { return a; }",
            "}");
        var compilation = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Source.cs", source)]);
        var document = compilation.Projects.First().Documents.First();
        var root = document.GetSyntaxRootAsync().Result!;
        var sourceText = document.GetTextAsync().Result!;
        var candidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, "Compute");

        var message = SyntaxTargetResolver.BuildHintForCandidates(candidates, [], "ambiguous");
        var rows = SyntaxTargetResolver.BuildDeclarationCandidates(candidates, sourceText, "Source.cs");

        Assert.That(message, Is.EqualTo(SyntaxTargetResolver.AmbiguityMessage("Compute", 3)));
        Assert.That(rows.All(r => r.Selections is { Count: > 0 }), Is.True);
    }

    [Test]
    [Category("SyntaxNodeCandidate")] // sentinel:auto-category
    public void ResolveBySnippetWithWarning_AmbiguousSnippet_CarriesCandidatesWithOrWithoutFilePath()
    {
        var source = """
            public class Holder
            {
                public void Run(int x) { }
                public void Run(string s) { }
            }
            """;
        var compilation = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Source.cs", source)]);
        var document = compilation.Projects.First().Documents.First();
        var root = document.GetSyntaxRootAsync().Result!;
        var sourceText = document.GetTextAsync().Result!;
        var candidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, "Run");

        var withPath = Assert.Throws<AmbiguousTargetException>(() =>
            SyntaxTargetResolver.ResolveBySnippetWithWarning(candidates, sourceText, "public void Run(", null, null,
                (c, m, mode) => SyntaxTargetResolver.BuildHintForCandidates(c, m, mode), filePath: "Source.cs"));
        Assert.That(withPath!.Candidates, Has.Count.EqualTo(2));
        Assert.That(withPath.Candidates!.All(c => c.Counted && c.FilePath == "Source.cs" && c.Line > 0
            && !string.IsNullOrEmpty(c.ContextSnippet)), Is.True);

        var withoutPath = Assert.Throws<AmbiguousTargetException>(() =>
            SyntaxTargetResolver.ResolveBySnippetWithWarning(candidates, sourceText, "public void Run(", null, null,
                (c, m, mode) => SyntaxTargetResolver.BuildHintForCandidates(c, m, mode)));
        Assert.That(withoutPath!.Candidates, Has.Count.EqualTo(2));
    }

    [Test]
    public void ContainerMatches_GenericSpellings_Match_AndCaseDoesNot()
    {
        var get = MethodNamed("namespace Ns;\npublic class Box<T>\n{\n    public int Get() => 1;\n}\n", "Get");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(SyntaxTargetResolver.ContainerMatches(get, "Box"), Is.True);
            Assert.That(SyntaxTargetResolver.ContainerMatches(get, "Box<T>"), Is.True);
            Assert.That(SyntaxTargetResolver.ContainerMatches(get, "Box`1"), Is.True);
            Assert.That(SyntaxTargetResolver.ContainerMatches(get, "box"), Is.False, "container matching is case-sensitive");
        }
    }

    [Test]
    public void ContainerMatches_TopLevelDeclaration_MatchesNoContainer()
    {
        var topLevel = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText("public class Box { }\n").GetRoot()
            .DescendantNodes().OfType<ClassDeclarationSyntax>().First();

        Assert.That(SyntaxTargetResolver.ContainerMatches(topLevel, "Box"), Is.False);
    }

    private static MethodDeclarationSyntax MethodNamed(string source, string name)
    {
        return Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(source).GetRoot()
            .DescendantNodes().OfType<MethodDeclarationSyntax>().First(m => m.Identifier.Text == name);
    }

    [Test]
    public void FilterByContainingTypeStrict_SingleCandidateInOtherType_ReturnsEmpty()
    {
        var compilation = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Source.cs", TestSource)]);
        var root = compilation.Projects.First().Documents.First().GetSyntaxRootAsync().Result!;
        var candidates = new List<SyntaxNodeCandidate>
        {
            new SyntaxNodeCandidate(root, CandidateKind.Method, "Run", "Other", 1, 1, "public void Run()"),
        };

        var strict = SyntaxTargetResolver.FilterByContainingTypeStrict(candidates, "Box");

        // The strict filter drops a lone candidate of another type.
        Assert.That(strict, Is.Empty);
    }

    [Test]
    public void FilterByContainingTypeStrict_NullContainer_ReturnsInput()
    {
        var compilation = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Source.cs", TestSource)]);
        var root = compilation.Projects.First().Documents.First().GetSyntaxRootAsync().Result!;
        var candidates = new List<SyntaxNodeCandidate>
        {
            new SyntaxNodeCandidate(root, CandidateKind.Method, "Run", "Other", 1, 1, "public void Run()"),
        };

        Assert.That(SyntaxTargetResolver.FilterByContainingTypeStrict(candidates, null), Is.SameAs(candidates));
        Assert.That(SyntaxTargetResolver.FilterByContainingTypeStrict(candidates, "  "), Is.SameAs(candidates));
    }

    [Test]
    public void ContainerMatches_DottedContainer_MatchesTheDeclaringChain()
    {
        var run = MethodNamed("namespace Ns;\npublic class Outer<T>\n{\n    public class Inner<U>\n    {\n        public void Run() { }\n    }\n}\n", "Run");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(SyntaxTargetResolver.ContainerMatches(run, "Inner"), Is.True);
            Assert.That(SyntaxTargetResolver.ContainerMatches(run, "Outer.Inner"), Is.True);
            Assert.That(SyntaxTargetResolver.ContainerMatches(run, "Ns.Outer.Inner"), Is.True);
            Assert.That(SyntaxTargetResolver.ContainerMatches(run, "global::Ns.Outer.Inner"), Is.True);
            Assert.That(SyntaxTargetResolver.ContainerMatches(run, "Outer<T>.Inner<U>"), Is.True);
            Assert.That(SyntaxTargetResolver.ContainerMatches(run, "Outer.Inner<U>"), Is.True);
        }
    }

    [Test]
    public void ContainerMatches_DottedContainerWithADifferentLastSegment_IsFalse()
    {
        var run = MethodNamed("namespace Ns;\npublic class Outer\n{\n    public class Inner\n    {\n        public void Run() { }\n    }\n}\n", "Run");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(SyntaxTargetResolver.ContainerMatches(run, "Outer.Other"), Is.False);
            Assert.That(SyntaxTargetResolver.ContainerMatches(run, "Inner."), Is.False, "an empty segment never matches");
            Assert.That(SyntaxTargetResolver.ContainerMatches(run, ".Inner"), Is.False, "an empty segment never matches");
        }
    }

    [Test]
    public void ContainerMatches_WrongQualifier_DoesNotMatch()
    {
        var run = MethodNamed("namespace Ns;\npublic class Outer\n{\n    public class Inner\n    {\n        public void Run() { }\n    }\n}\n", "Run");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(SyntaxTargetResolver.ContainerMatches(run, "Wrong.Inner"), Is.False);
            Assert.That(SyntaxTargetResolver.ContainerMatches(run, "Other.Outer.Inner"), Is.False);
        }
    }

    [Test]
    public void FilterByContainingTypeStrict_DottedContainerWithNoMatchingLastSegment_ReturnsEmpty()
    {
        var compilation = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Source.cs", TestSource)]);
        var root = compilation.Projects.First().Documents.First().GetSyntaxRootAsync().Result!;
        var candidates = new List<SyntaxNodeCandidate>
        {
            new SyntaxNodeCandidate(root, CandidateKind.Method, "Run", "Inner", 1, 1, "public void Run()"),
            new SyntaxNodeCandidate(root, CandidateKind.Method, "Run", "Inner", 2, 2, "public void Run(int x)"),
        };

        var strict = SyntaxTargetResolver.FilterByContainingTypeStrict(candidates, "Outer.Other");

        Assert.That(strict, Is.Empty);
    }

    [Test]
    public async Task BuildContainerMissDetail_ContainerAbsent_ListsTypesAndWhereTheMemberLives()
    {
        var source = "public class A\n{\n    public void Run()\n    {\n    }\n}\n\npublic class B\n{\n    public int X;\n}\n";
        var compilation = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Sample.cs", source)]);
        var document = compilation.Projects.First().Documents.First();
        var root = document.GetSyntaxRootAsync().Result!;
        var sourceText = document.GetTextAsync().Result;

        var miss = await SyntaxTargetMessages.DescribeContainerMissAsync(compilation, root, sourceText, "Run", "Missing", "Sample.cs", methodsOnly: false);

        Assert.That(miss.Facts.OfType<ReadTargetHint>().Single(), Is.EqualTo(new ReadTargetHint("Sample.cs", StartLine: 3, EndLine: 5)));
        Assert.That(miss.Facts.OfType<RetryTargetHint>(), Is.Empty);
        Assert.That(miss.Candidates!.Select(c => c.ContainingType), Is.EqualTo(new[] { "A" }));
    }

    [Test]
    public async Task BuildContainerMissDetail_ContainerPresentWithoutMember_NamesTheTypesThatDeclareIt_WithRetryPerTypeAndReadFileRange()
    {
        var source = "public class A\n{\n    public void Run()\n    {\n    }\n}\n\npublic class B\n{\n    public int X;\n}\n";
        var compilation = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Sample.cs", source)]);
        var document = compilation.Projects.First().Documents.First();
        var root = document.GetSyntaxRootAsync().Result!;
        var sourceText = document.GetTextAsync().Result;

        var miss = await SyntaxTargetMessages.DescribeContainerMissAsync(compilation, root, sourceText, "Run", "B", "Sample.cs", methodsOnly: false);

        Assert.That(miss.Facts.OfType<ReadTargetHint>().Single(), Is.EqualTo(new ReadTargetHint("Sample.cs", StartLine: 3, EndLine: 5)));
        Assert.That(miss.Facts.OfType<RetryTargetHint>(), Is.Empty, "the container exists, so there is no container retry");
        Assert.That(miss.Candidates!, Has.Count.EqualTo(1));
        Assert.That(miss.Candidates![0].ContainingType, Is.EqualTo("A"));
        Assert.That(miss.Candidates![0].Selections!.Select(s => s.ContainerName), Does.Contain("A"));
    }

    [Test]
    public async Task BuildContainerMissDetail_MemberDeclaredNowhere_PointsAtGetFileOutline()
    {
        var source = "public class A\n{\n    public void Run()\n    {\n    }\n}\n\npublic class B\n{\n    public int X;\n}\n";
        var compilation = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Sample.cs", source)]);
        var document = compilation.Projects.First().Documents.First();
        var root = document.GetSyntaxRootAsync().Result!;
        var sourceText = document.GetTextAsync().Result;

        var miss = await SyntaxTargetMessages.DescribeContainerMissAsync(compilation, root, sourceText, "Nope", "A", "Sample.cs", methodsOnly: false);

        Assert.That(miss.Facts.OfType<DeclarationNotFoundHint>().Select(h => h.Key), Is.EqualTo(new[] { DeclarationNotFoundHintKey.NoSimilarName }));
        Assert.That(miss.Facts.OfType<ReadTargetHint>().Where(r => r.StartLine is not null), Is.Empty, "no declaration to read by line");
        Assert.That(miss.Candidates?.Count ?? 0, Is.EqualTo(0));
    }

    [Test]
    public async Task BuildContainerMissDetail_MethodsOnly_IgnoresAPropertyOfTheSameName()
    {
        var source = "public class A\n{\n    public int Value { get; set; }\n}\n\npublic class B\n{\n    public int Value() => 1;\n}\n";
        var compilation = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Sample.cs", source)]);
        var document = compilation.Projects.First().Documents.First();
        var root = document.GetSyntaxRootAsync().Result!;
        var sourceText = document.GetTextAsync().Result;

        var miss = await SyntaxTargetMessages.DescribeContainerMissAsync(compilation, root, sourceText, "Value", "C", "Sample.cs", methodsOnly: true);

        // Only the method in B is a row; the property in A is left out, and the read target is that method's line.
        Assert.That(miss.Candidates!, Has.Count.EqualTo(1));
        Assert.That(miss.Candidates![0].ContainingType, Is.EqualTo("B"));
        Assert.That(miss.Candidates![0].Line, Is.EqualTo(8));
        Assert.That(miss.Facts.OfType<ReadTargetHint>().Single(), Is.EqualTo(new ReadTargetHint("Sample.cs", StartLine: 8, EndLine: 8)));
    }

    [Test]
    public async Task BuildContainerMissDetail_OverloadsInOneType_OffersNoContainerRetryForThatType()
    {
        var source = "public class A\n{\n    public void Run()\n    {\n    }\n    public void Run(int x)\n    {\n    }\n}\n\npublic class B\n{\n    public int X;\n}\n";
        var compilation = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Sample.cs", source)]);
        var document = compilation.Projects.First().Documents.First();
        var root = document.GetSyntaxRootAsync().Result!;
        var sourceText = document.GetTextAsync().Result;

        var miss = await SyntaxTargetMessages.DescribeContainerMissAsync(compilation, root, sourceText, "Run", "B", "Sample.cs", methodsOnly: false);

        Assert.That(miss.Candidates!.Select(c => c.Line), Is.EqualTo(new[] { 3, 6 }));
        Assert.That(miss.Facts.OfType<ReadTargetHint>().Single(), Is.EqualTo(new ReadTargetHint("Sample.cs", StartLine: 3, EndLine: 5)));
        // Both overloads sit in A, but no row selects the container A: the overloads need the signature, not a container.
        Assert.That(miss.Candidates!.All(c => c.Selections is null || c.Selections.All(s => s.ContainerName is null)), Is.True);
    }

    [Test]
    public async Task BuildContainerMissDetail_CandidateLinesMatchTheMessage()
    {
        var source = "public class A\n{\n    public void Run()\n    {\n    }\n    public void Run(int x)\n    {\n    }\n}\n\npublic class B\n{\n    public int X;\n}\n";
        var compilation = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Sample.cs", source)]);
        var document = compilation.Projects.First().Documents.First();
        var root = document.GetSyntaxRootAsync().Result!;
        var sourceText = document.GetTextAsync().Result;

        var miss = await SyntaxTargetMessages.DescribeContainerMissAsync(compilation, root, sourceText, "Run", "B", "Sample.cs", methodsOnly: false);

        Assert.That(miss.Candidates!.Select(c => c.Line), Is.EqualTo(new[] { 3, 6 }));
        Assert.That(miss.Facts.OfType<ReadTargetHint>().Single(), Is.EqualTo(new ReadTargetHint("Sample.cs", StartLine: 3, EndLine: 5)));
    }

    [Test]
    public async Task BuildContainerMissDetail_TopLevelDeclaration_SaysOmitTheContainerAndDropsTheContainerArgument()
    {
        var source = "namespace Outer.Inner;\npublic class Run\n{\n}\n";
        var compilation = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Sample.cs", source)]);
        var document = compilation.Projects.First().Documents.First();
        var root = document.GetSyntaxRootAsync().Result!;
        var sourceText = document.GetTextAsync().Result;

        var miss = await SyntaxTargetMessages.DescribeContainerMissAsync(compilation, root, sourceText, "Run", "Missing", "Sample.cs", methodsOnly: false, includeTypeKinds: true);

        Assert.That(miss.Candidates!, Has.Count.EqualTo(1));
        Assert.That(miss.Candidates![0].ContainingType, Is.Null);
        Assert.That(miss.Candidates![0].IsTopLevel, Is.True);
        Assert.That(miss.Candidates![0].ContainingNamespace, Is.EqualTo("Outer.Inner"));
        Assert.That(miss.Facts.OfType<ReadTargetHint>().Single(), Is.EqualTo(new ReadTargetHint("Sample.cs", StartLine: 2, EndLine: 4)));
        // The verified selectors name the namespace chain as a container (DeclarationChain includes namespace segments) and
        // also one with no container, which is the retry the old "omit the container" sentence described.
        var containers = miss.Candidates![0].Selections!.Select(s => s.ContainerName).ToList();
        Assert.That(containers, Has.Member("Outer.Inner"));
        Assert.That(containers, Has.Member((string?)null));
    }

    [Test]
    public async Task BuildContainerMissDetail_IncludeTypeKinds_ListsATypeNamedLikeTheMember()
    {
        var source = "public class Holder\n{\n}\n\npublic class Run\n{\n}\n";
        var compilation = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Sample.cs", source)]);
        var document = compilation.Projects.First().Documents.First();
        var root = document.GetSyntaxRootAsync().Result!;
        var sourceText = document.GetTextAsync().Result;

        var withoutTypes = await SyntaxTargetMessages.DescribeContainerMissAsync(compilation, root, sourceText, "Run", "Holder", "Sample.cs", methodsOnly: false, includeTypeKinds: false);

        Assert.That(withoutTypes.Candidates?.Count ?? 0, Is.EqualTo(0));
        Assert.That(withoutTypes.Facts.OfType<DeclarationNotFoundHint>().Select(h => h.Key), Is.EqualTo(new[] { DeclarationNotFoundHintKey.NoSimilarName }));

        var withTypes = await SyntaxTargetMessages.DescribeContainerMissAsync(compilation, root, sourceText, "Run", "Holder", "Sample.cs", methodsOnly: false, includeTypeKinds: true);

        Assert.That(withTypes.Candidates!, Has.Count.EqualTo(1));
        Assert.That(withTypes.Candidates![0].IsTopLevel, Is.True);
        Assert.That(withTypes.Facts.OfType<ReadTargetHint>().Single(), Is.EqualTo(new ReadTargetHint("Sample.cs", StartLine: 5, EndLine: 7)));
    }

    [Test]
    public void FilterByContainingTypeStrict_TwoCandidatesInOtherTypes_ReturnsEmpty()
    {
        var compilation = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Source.cs", TestSource)]);
        var root = compilation.Projects.First().Documents.First().GetSyntaxRootAsync().Result!;
        var candidates = new List<SyntaxNodeCandidate>
        {
            new SyntaxNodeCandidate(root, CandidateKind.Method, "Run", "Other1", 1, 1, "public void Run()"),
            new SyntaxNodeCandidate(root, CandidateKind.Method, "Run", "Other2", 2, 2, "public void Run(int x)"),
        };

        var strict = SyntaxTargetResolver.FilterByContainingTypeStrict(candidates, "Box");
        Assert.That(strict, Is.Empty);
    }

    [Test]
    public async Task RequireNoContainerConflict_PrefixContradictsContainer_CarriesOneRetryPerDeclaringTypeAsync()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("A.cs", "public class Alpha { public void Run() { } }\npublic class Beta { public void Stop() { } }")]);
        var document = solution.Projects.First().Documents.First();
        var root = (await document.GetSyntaxRootAsync())!;
        var sourceText = await document.GetTextAsync();

        var thrown = Assert.Throws<NotFoundException>(() => SyntaxTargetResolver.RequireNoContainerConflict(root, sourceText, "Alpha.Run", "Beta"));

        var retry = thrown!.Facts.OfType<RoslynSentinel.Common.EngineHints.RetryInputsHint>().Single();
        Assert.That(retry.Set["memberName"], Is.EqualTo("Run"));
        Assert.That(retry.Set["containerName"], Is.EqualTo("Alpha"));
        Assert.DoesNotThrow(() => SyntaxTargetResolver.RequireNoContainerConflict(root, sourceText, "Alpha.Run", "Alpha"));
    }
}
