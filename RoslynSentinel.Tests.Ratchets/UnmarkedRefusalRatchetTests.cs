using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Ratchets;

// Ratchet for refusals that name neither a retry nor a block reason. It counts "new XException(...)" sites in Engines.* and
// Services.* whose type derives from SentinelException and that pass none of the markers Facts, BlockReason, RetryInputsHint,
// Candidates or MissingTargetKind. Counts are kept per file name in docs/known-unmarked-refusals.txt.
// The check is syntactic: it looks at names, not types, so a BlockReason held in a differently named local counts as unmarked.
// The first positional argument (the message) is not searched. Target-typed new(...) is not counted.
[TestFixture]
[Category("Ratchet")]
public class UnmarkedRefusalRatchetTests
{
    private const string BaselineRelativePath = "docs/known-unmarked-refusals.txt";
    private const string FamilyRoot = "SentinelException";
    private const string NotFoundRoot = "NotFoundException";
    private const string AmbiguousRoot = "AmbiguousTargetException";

    private const string FailureAdvice =
        "Pass a marker at the throw site: a retry fact (RetryInputsHint or another fact in Facts), candidates, a missingTargetKind, "
        + "or new BlockReason(cause) when no changed call would get past it.";

    private static readonly string[] MarkerSuffixes = { "Facts", "BlockReason", "RetryInputsHint", "Candidates" };
    private static readonly string[] MarkerPrefixes = { "MissingTargetKind" };

    private static readonly string[] HeaderLines =
    {
        "# SentinelException-family creations in Engines.* and Services.* that pass neither a retry fact nor a block reason, per source file.",
        "# Counted by UnmarkedRefusalRatchetTests. Markers: Facts, BlockReason, RetryInputsHint, Candidates, MissingTargetKind.",
        "# Growth fails: name a verified retry or a block reason at the new site. A decrease passes with a warning.",
        "# Refresh after lowering counts: set ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1 and run",
        "# UnmarkedRefusalRatchetTests.UnmarkedRefusals_NeverExceedTheBaseline.",
        "# Line format: <File.cs> | <count> (file name, not path; equal names are summed)",
    };

    [Test]
    public void UnmarkedRefusals_NeverExceedTheBaseline()
    {
        var repo = RepoRootLocator.Find(AppContext.BaseDirectory);
        var declarations = RepoSourceScan.ParseSources(repo, IsProductProject).Select(source => source.Root).ToList();
        var family = Family.From(declarations);
        Assert.That(family.Types, Does.Contain("TargetIneligibleException"), "The exception family was not found; the scanner matches nothing.");

        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (relativePath, root) in RepoSourceScan.ParseSources(repo, IsScannedProject))
        {
            SourceCountBaseline.Tally(counts, Path.GetFileName(relativePath), CountIn(root, family));
        }

        foreach (var (name, count) in counts)
        {
            TestContext.Out.WriteLine($"{name}: {count}");
        }

        SourceCountBaseline.Verify(repo, BaselineRelativePath, counts, HeaderLines, FailureAdvice);
    }

    [Test]
    public void Scanner_CountsSitesWithoutAMarker_IncludingSubclasses()
    {
        var count = Count("""
            var a = new TargetIneligibleException("no");
            var b = new Common.CustomRefusedException("no", inner);
            var c = new NotFoundException($"none of {candidates.Count}");
            var d = new AmbiguousTargetException("two", null);
            """);

        Assert.That(count, Is.EqualTo(4));
    }

    [Test]
    public void Scanner_SkipsSitesThatPassAMarker()
    {
        var count = Count("""
            var a = new TargetIneligibleException("no", new BlockReason("generated code"));
            var b = new TargetIneligibleException("no") { Facts = [hint] };
            var c = new CustomRefusedException("no", blockReason);
            var d = new NotFoundException("no", "member", name);
            var e = new NotFoundException("no", missingTargetKind: kind);
            var f = new NotFoundException("no", candidates: found);
            var g = new AmbiguousTargetException("two", matches);
            var h = new SelfMarkedException("no");
            """);

        Assert.That(count, Is.Zero);
    }

    [Test]
    public void Scanner_IgnoresTypesOutsideTheFamily()
    {
        var count = Count("""
            var a = new InvalidOperationException("no");
            var b = new StringBuilder();
            """);

        Assert.That(count, Is.Zero);
    }

    private static int Count(string statements)
    {
        const string types = """
            class SentinelException : Exception { }
            class TargetIneligibleException : SentinelException
            {
                TargetIneligibleException(string message) { }
                TargetIneligibleException(string message, BlockReason reason) { Facts = [reason]; }
            }
            class CustomRefusedException : TargetIneligibleException { }
            class NotFoundException : SentinelException { }
            class AmbiguousTargetException : SentinelException { }
            class SelfMarkedException : SentinelException { SelfMarkedException(string message) { Facts = [new Hint()]; } }
            """;
        var family = Family.From([Parse(types)]);
        return CountIn(Parse("class C { void M() { " + statements + " } }"), family);
    }

    private static SyntaxNode Parse(string source) => CSharpSyntaxTree.ParseText(source).GetRoot();

    private static bool IsProductProject(string dirName) =>
        dirName.StartsWith("RoslynSentinel.", StringComparison.Ordinal)
        && !dirName.StartsWith("RoslynSentinel.Tests", StringComparison.Ordinal);

    private static bool IsScannedProject(string dirName) =>
        dirName.StartsWith("RoslynSentinel.Engines.", StringComparison.Ordinal)
        || dirName.StartsWith("RoslynSentinel.Services.", StringComparison.Ordinal);

    private static int CountIn(SyntaxNode root, Family family) =>
        root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>().Count(creation => IsUnmarkedRefusal(creation, family));

    private static bool IsUnmarkedRefusal(ObjectCreationExpressionSyntax creation, Family family)
    {
        var type = SimpleName(creation.Type);
        if (!family.Types.Contains(type) || family.SelfMarked.Contains(type))
        {
            return false;
        }

        var arguments = creation.ArgumentList?.Arguments.ToList() ?? [];

        // The second positional parameter of the two lookup families is itself a marker (missingTargetKind, candidates).
        if ((family.NotFound.Contains(type) || family.Ambiguous.Contains(type))
            && arguments.Count > 1
            && arguments[1].NameColon is null
            && !arguments[1].Expression.IsKind(SyntaxKind.NullLiteralExpression))
        {
            return false;
        }

        var searched = arguments.Where((argument, index) => index > 0 || argument.NameColon is not null).Cast<SyntaxNode>();
        if (creation.Initializer is not null)
        {
            searched = searched.Append(creation.Initializer);
        }

        return !searched
            .SelectMany(node => node.DescendantTokens())
            .Any(token => token.IsKind(SyntaxKind.IdentifierToken) && IsMarker(token.ValueText));
    }

    private static bool IsMarker(string identifier) =>
        MarkerSuffixes.Any(marker => identifier.EndsWith(marker, StringComparison.OrdinalIgnoreCase))
        || MarkerPrefixes.Any(marker => identifier.StartsWith(marker, StringComparison.OrdinalIgnoreCase));

    private static string SimpleName(TypeSyntax type) => type switch
    {
        QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
        AliasQualifiedNameSyntax alias => alias.Name.Identifier.ValueText,
        SimpleNameSyntax simple => simple.Identifier.ValueText,
        _ => string.Empty,
    };

    // The exception family by simple name, found through base lists. SelfMarked: every constructor of the class assigns Facts.
    // DTO-EXEMPT: test-local scan result.
    private sealed record Family(HashSet<string> Types, HashSet<string> NotFound, HashSet<string> Ambiguous, HashSet<string> SelfMarked)
    {
        public static Family From(IReadOnlyList<SyntaxNode> roots)
        {
            var classes = roots.SelectMany(root => root.DescendantNodes().OfType<ClassDeclarationSyntax>()).ToList();
            var selfMarked = classes
                .Where(declaration => AssignsFactsInEveryConstructor(declaration))
                .Select(declaration => declaration.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            return new Family(
                DerivedFrom(classes, FamilyRoot),
                DerivedFrom(classes, NotFoundRoot),
                DerivedFrom(classes, AmbiguousRoot),
                selfMarked);
        }

        private static HashSet<string> DerivedFrom(List<ClassDeclarationSyntax> classes, string rootName)
        {
            var names = new HashSet<string>(StringComparer.Ordinal) { rootName };
            bool added;
            do
            {
                added = false;
                foreach (var declaration in classes)
                {
                    if (declaration.BaseList?.Types.Any(baseType => names.Contains(SimpleName(baseType.Type))) == true)
                    {
                        added |= names.Add(declaration.Identifier.ValueText);
                    }
                }
            }
            while (added);

            return names;
        }

        private static bool AssignsFactsInEveryConstructor(ClassDeclarationSyntax declaration)
        {
            var constructors = declaration.Members.OfType<ConstructorDeclarationSyntax>().ToList();
            return constructors.Count > 0
                && constructors.All(constructor => constructor.DescendantNodes()
                    .OfType<AssignmentExpressionSyntax>()
                    .Any(assignment => assignment.Left.ToString() == "Facts"));
        }
    }
}
