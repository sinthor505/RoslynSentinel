using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Ratchets;

/// <summary>
/// Architecture ratchet for positional picks over syntax or symbol sets (see FindSymbolPicks): ElementAt(0), [0],
/// ?[0] and the Prefer* helpers. The bare First/Last family is banned by the RS0030 intent-selection rule instead.
/// The baseline may only shrink.
/// </summary>
[TestFixture]
[Category("FirstMatchRatchet")]
[Category("Ratchet")]
public class FirstMatchRatchetTests
{
    private static string RepoRoot() => RepoRootLocator.Find(AppContext.BaseDirectory);

    internal static bool IsProductionProject(string projectName) =>
    projectName == "RoslynSentinel.Common"
    || projectName == "RoslynSentinel.Git"
    || projectName.StartsWith("RoslynSentinel.Engines.", StringComparison.Ordinal)
    || projectName.StartsWith("RoslynSentinel.Services.", StringComparison.Ordinal)
    || projectName == "RoslynSentinel.Rendering"
    || projectName.StartsWith("RoslynSentinel.Tools.", StringComparison.Ordinal)
    || projectName.StartsWith("RoslynSentinel.Server.", StringComparison.Ordinal)
    || projectName == "RoslynSentinel.AgentLoop"
        || projectName == "RoslynSentinel.SubAgent.Harness"
    || projectName.StartsWith("RoslynSentinel.Utilities.", StringComparison.Ordinal)
    || projectName == "RoslynSentinel.CodeFixAnalyzer";

    private static string? InvokedMemberName(InvocationExpressionSyntax invocation) => invocation.Expression switch
    {
        MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
        SimpleNameSyntax simple => simple.Identifier.ValueText,
        _ => null,
    };

    private static string EnclosingMemberName(SyntaxNode node)
    {
        var member = node.Ancestors().OfType<MemberDeclarationSyntax>().FirstOrDefault();
        return member switch
        {
            MethodDeclarationSyntax method => method.Identifier.ValueText,
            ConstructorDeclarationSyntax constructor => constructor.Identifier.ValueText,
            PropertyDeclarationSyntax property => property.Identifier.ValueText,
            null => "<no member>",
            _ => "<" + member.Kind() + ">",
        };
    }

    // Parses every non-test production .cs file under the projects IsProductionProject admits,
    // skipping bin, obj and Worktree folders. Returned in relative-path order for stable messages.
    private static List<(string RelativePath, SyntaxNode Root)> ParseProductionSources()
    {
        var repo = RepoRoot();
        var result = new List<(string RelativePath, SyntaxNode Root)>();
        foreach (var projectDir in Directory.GetDirectories(repo))
        {
            var name = Path.GetFileName(projectDir);
            if (name.Contains("Tests", StringComparison.Ordinal) || !IsProductionProject(name))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(projectDir, "*.cs", SearchOption.AllDirectories))
            {
                var relativePath = Path.GetRelativePath(repo, file).Replace('\\', '/');
                if (relativePath.Split('/').Any(segment => segment is "bin" or "obj" or "Worktree"))
                {
                    continue;
                }

                var root = CSharpSyntaxTree.ParseText(File.ReadAllText(file), path: file).GetRoot();
                result.Add((relativePath, root));
            }
        }

        result.Sort((left, right) => string.CompareOrdinal(left.RelativePath, right.RelativePath));
        return result;
    }

    private static SyntaxNode ParseSnippet(string code) => CSharpSyntaxTree.ParseText(code).GetRoot();

    /// <summary>
    /// Keys of <paramref name="actual"/> (and, in strict mode, of <paramref name="baseline"/>) that the baseline refuses.
    /// Strict: any difference - a higher or lower count, a new key or a stale key. Tolerant: only a key whose actual count
    /// exceeds the baseline count or that is absent from the baseline. Returned in ordinal order.
    /// Every caller now passes false; the parameter stays only because the Compare_Strict_* tests name it.
    /// </summary>
    internal static List<string> RefusedKeys(
        IReadOnlyDictionary<string, int> actual,
        IReadOnlyDictionary<string, int> baseline,
        bool tolerateDecreases)
    {
        var refused = new List<string>();
        foreach (var (key, count) in actual)
        {
            var allowed = baseline.GetValueOrDefault(key);
            if (tolerateDecreases ? count > allowed : count != allowed)
            {
                refused.Add(key);
            }
        }

        if (!tolerateDecreases)
        {
            refused.AddRange(baseline.Keys.Where(key => !actual.ContainsKey(key)));
        }

        refused.Sort(StringComparer.Ordinal);
        return refused;
    }

    private static readonly IReadOnlyDictionary<string, int> RatchetBaselineSample = new Dictionary<string, int>
    {
        ["a.cs::M"] = 2,
        ["b.cs::N"] = 1,
    };

    [Test]
    public void Compare_Strict_LowerCountIsRefused()
    {
        var actual = new Dictionary<string, int> { ["a.cs::M"] = 1, ["b.cs::N"] = 1 };
        Assert.That(RefusedKeys(actual, RatchetBaselineSample, tolerateDecreases: false), Is.EqualTo(new[] { "a.cs::M" }));
    }

    [Test]
    public void Compare_Strict_RemovedKeyIsRefused()
    {
        var actual = new Dictionary<string, int> { ["a.cs::M"] = 2 };
        Assert.That(RefusedKeys(actual, RatchetBaselineSample, tolerateDecreases: false), Is.EqualTo(new[] { "b.cs::N" }));
    }

    private const string SymbolPickBaselinePath = "docs/known-symbol-picks.txt";

    private static readonly Regex SymbolSetSource = new(
        @"OfType<[^<>()]*(?:Syntax|Symbol)\??>|GetSymbolsWithName|GetMembers|GetTypeMembers|DescendantNodes|DescendantTokens|"
        + "CandidateSymbols|DeclaringSyntaxReferences|GetTypeByMetadataName|LocateSymbol",
        RegexOptions.CultureInvariant);

    private static readonly string[] CandidateSetSuffixes = ["matches", "candidates", "decls", "declared", "declarators", "symbols"];

    // The expressions a receiver chain is built from, outermost first. Lambda bodies and other arguments are not part of it.
    private static IEnumerable<ExpressionSyntax> Chain(ExpressionSyntax expression)
    {
        yield return expression;
        ExpressionSyntax[] next = expression switch
        {
            InvocationExpressionSyntax invocation => [invocation.Expression],
            MemberAccessExpressionSyntax access => [access.Expression],
            ElementAccessExpressionSyntax element => [element.Expression],
            ConditionalAccessExpressionSyntax conditional => [conditional.Expression, conditional.WhenNotNull],
            ParenthesizedExpressionSyntax parenthesized => [parenthesized.Expression],
            AwaitExpressionSyntax awaited => [awaited.Expression],
            CastExpressionSyntax cast => [cast.Expression],
            PostfixUnaryExpressionSyntax postfix => [postfix.Operand],
            BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.CoalesceExpression) => [binary.Left, binary.Right],
            _ => [],
        };

        foreach (var inner in next)
        {
            foreach (var link in Chain(inner))
            {
                yield return link;
            }
        }
    }

    // What a pick reads from: the direct receiver, plus the left side of every ?. the pick sits behind.
    private static List<ExpressionSyntax> Receivers(ExpressionSyntax pick, ExpressionSyntax? direct)
    {
        var receivers = new List<ExpressionSyntax>();
        if (direct is not null)
        {
            receivers.Add(direct);
        }

        receivers.AddRange(pick.Ancestors().OfType<ConditionalAccessExpressionSyntax>()
            .Where(conditional => conditional.WhenNotNull.Span.Contains(pick.Span))
            .Select(conditional => conditional.Expression));
        return receivers;
    }

    private static bool ReadsSymbolSet(ExpressionSyntax receiver) =>
        SymbolSetSource.IsMatch(receiver.ToString())
        || receiver.DescendantTokens().Any(token => token.IsKind(SyntaxKind.IdentifierToken)
            && CandidateSetSuffixes.Any(suffix => token.ValueText.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)));

    // An ancestor walk or a Locations list is ordered by construction, so its first element is not a guess.
    private static bool IsOrderedChainLink(ExpressionSyntax link)
    {
        var name = link switch
        {
            MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
            MemberBindingExpressionSyntax binding => binding.Name.Identifier.ValueText,
            SimpleNameSyntax simple => simple.Identifier.ValueText,
            _ => null,
        };

        return name is not null
            && (name.StartsWith("Ancestors", StringComparison.Ordinal)
                || name is "FirstAncestorOrSelf" or "Parent" or "Locations");
    }

    private static bool ReadsPosition(ArgumentSyntax argument) =>
        argument.Expression is LambdaExpressionSyntax lambda
        && lambda.Body.DescendantNodesAndSelf().OfType<SimpleNameSyntax>()
            .Any(name => name.Identifier.ValueText is "Span" or "SpanStart" or "GetLocation" or "GetLineSpan");

    private static bool IsCountedPick(ExpressionSyntax pick, ExpressionSyntax? direct, ArgumentListSyntax? pickArguments)
    {
        var receivers = Receivers(pick, direct);
        if (!receivers.Any(ReadsSymbolSet))
        {
            return false;
        }

        var chain = receivers.SelectMany(Chain).ToList();
        var arguments = chain.OfType<InvocationExpressionSyntax>()
            .SelectMany(call => call.ArgumentList.Arguments)
            .Concat(pickArguments?.Arguments ?? default);
        return !chain.Any(IsOrderedChainLink) && !arguments.Any(ReadsPosition);
    }

    private static bool IsSingleZero(BaseArgumentListSyntax arguments) =>
        arguments.Arguments is [{ Expression: LiteralExpressionSyntax { Token.ValueText: "0" } }];

    // Positional picks over syntax or symbol sets: ElementAt(0), [0] and ?[0] whose
    // receiver chain reads such a set, plus every call to a preference helper.
    private static IEnumerable<ExpressionSyntax> FindSymbolPicks(SyntaxNode root)
    {
        foreach (var node in root.DescendantNodes())
        {
            if (node is InvocationExpressionSyntax invocation)
            {
                var name = InvokedMemberName(invocation)
                    ?? (invocation.Expression as MemberBindingExpressionSyntax)?.Name.Identifier.ValueText;
                if (name is null)
                {
                    continue;
                }

                if (name is "RequireSinglePreferringInterfacePair" or "ResolveBySnippetTrustingSingleCandidate"
                    || (name.Length > 6 && name.StartsWith("Prefer", StringComparison.Ordinal) && char.IsUpper(name[6])))
                {
                    yield return invocation;
                }
                else if (name == "ElementAt" && IsSingleZero(invocation.ArgumentList)
                    && IsCountedPick(invocation, (invocation.Expression as MemberAccessExpressionSyntax)?.Expression, invocation.ArgumentList))
                {
                    yield return invocation;
                }
            }
            else if (node is ElementAccessExpressionSyntax element
                && IsSingleZero(element.ArgumentList)
                && IsCountedPick(element, element.Expression, null))
            {
                yield return element;
            }
            else if (node is ElementBindingExpressionSyntax binding
                && IsSingleZero(binding.ArgumentList)
                && IsCountedPick(binding, null, null))
            {
                yield return binding;
            }
        }
    }

    private static Dictionary<string, int> ReadSymbolPickBaseline()
    {
        var baseline = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var line in File.ReadAllLines(Path.Combine(RepoRoot(), SymbolPickBaselinePath)))
        {
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var parts = line.Split('\t');
            Assert.That(parts, Has.Length.EqualTo(2), $"{SymbolPickBaselinePath}: expected count<TAB>file::member, got '{line}'.");
            baseline.Add(parts[1], int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture));
        }

        return baseline;
    }

    [Test]
    public void SymbolPicks_AreOnlyInTheBaseline()
    {
        var sources = ParseProductionSources();
        Assert.That(sources, Is.Not.Empty, "The scan found no production .cs files; the repo root lookup is broken.");

        var actual = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (relativePath, root) in sources)
        {
            foreach (var pick in FindSymbolPicks(root))
            {
                var key = relativePath + "::" + EnclosingMemberName(pick);
                actual[key] = actual.GetValueOrDefault(key) + 1;
            }
        }

        var baseline = ReadSymbolPickBaseline();

        var refused = RefusedKeys(actual, baseline, tolerateDecreases: false);
        // A stale baseline key is refused too but has no count in the tree: it is dropped from the pasted lines.
        var changed = refused.Where(actual.ContainsKey).Select(key => $"{actual[key]}\t{key}").ToList();

        var problems = new List<string>();
        if (refused.Count > 0)
        {
            problems.Add("Symbol picks differ from " + SymbolPickBaselinePath + ". A pick by position over syntax or symbols guesses "
                + "a target; resolve it through a shared lookup that refuses several matches. "
                + "Lines as the tree has them now (a baseline key missing here is stale: delete its line):"
                + Environment.NewLine + string.Join(Environment.NewLine, changed)
                + Environment.NewLine + "Stale keys: " + string.Join(", ", refused.Where(key => !actual.ContainsKey(key))));
        }

        Assert.That(problems, Is.Empty, string.Join(Environment.NewLine + Environment.NewLine, problems));
    }

    [TestCase("var r = type.GetMembers(name)[0];")]
    [TestCase("var r = info.CandidateSymbols.ElementAt(0);")]
    [TestCase("var r = PreferNonInterfaceMember(list);")]
    [TestCase("var r = info.CandidateSymbols.Where(n => n.IsAbstract).ElementAt(0);")]
    public void FindSymbolPicks_CountsAPick(string code)
    {
        Assert.That(FindSymbolPicks(ParseSnippet(code)).Count(), Is.EqualTo(1));
    }

    // Each case has a counted twin above with the same pick shape (ElementAt(0) or [0] over a candidate set);
    // only the ordered chain, the position-reading lambda, the index or the receiver differs.
    [TestCase("var r = info.CandidateSymbols.Ancestors().ElementAt(0);")]
    [TestCase("var r = info.CandidateSymbols.Parent[0];")]
    [TestCase("var r = info.CandidateSymbols.Where(n => n.SpanStart > position).ElementAt(0);")]
    [TestCase("var r = info.CandidateSymbols.ElementAt(1);")]
    [TestCase("var r = lines[0];")]
    public void FindSymbolPicks_IgnoresOrderedChainsAndOtherSets(string code)
    {
        Assert.That(FindSymbolPicks(ParseSnippet(code)).ToList(), Is.Empty);
    }
}
