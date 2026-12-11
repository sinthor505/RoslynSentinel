using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// Architecture ratchet for silent first-match lookups. A name-keyed First/FirstOrDefault/Single/SingleOrDefault
/// returns the first match without reporting ambiguity, so production code must use the lookup helpers instead.
/// A second rule counts positional picks over syntax or symbol sets (see FindSymbolPicks).
/// Both baselines may only shrink.
/// </summary>
// TODO: one baseline mechanism for both ratchet rules
[TestFixture]
[Category("FirstMatchRatchet")]
[Category("Ratchet")]
public class FirstMatchRatchetTests
{
    private static string RepoRoot() => RepoRootLocator.Find(AppContext.BaseDirectory);

    private static bool IsProductionProject(string projectName) =>
    projectName == "RoslynSentinel.Common"
    || projectName == "RoslynSentinel.Git"
    || projectName.StartsWith("RoslynSentinel.Engines.", StringComparison.Ordinal)
    || projectName.StartsWith("RoslynSentinel.Services.", StringComparison.Ordinal)
    || projectName == "RoslynSentinel.Rendering"
    || projectName.StartsWith("RoslynSentinel.Tools.", StringComparison.Ordinal)
    || projectName.StartsWith("RoslynSentinel.Server.", StringComparison.Ordinal)
    || projectName == "RoslynSentinel.AgentLoop"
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

    // A pair is name-keyed when one side reads a name-like member and the other side is not a kind check
    // (a string literal, nameof(...) or an interpolated string without holes).
    private static bool IsNameKeyedPair(ExpressionSyntax left, ExpressionSyntax right)
    {
        static bool IsNameAccessor(ExpressionSyntax expression)
        {
            if (expression is InvocationExpressionSyntax call && InvokedMemberName(call) == "ToDisplayString")
            {
                return true;
            }

            var text = expression.ToString();
            return new[] { ".Name", ".MetadataName", ".FilePath", ".Identifier.Text", ".Identifier.ValueText", ".Identifier.Value", ".ValueText" }
                .Any(suffix => text.EndsWith(suffix, StringComparison.Ordinal));
        }

        static bool IsKindLiteral(ExpressionSyntax expression) => expression switch
        {
            LiteralExpressionSyntax => true,
            InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" } } => true,
            InterpolatedStringExpressionSyntax interpolated => !interpolated.Contents.OfType<InterpolationSyntax>().Any(),
            _ => false,
        };

        return (IsNameAccessor(left) && !IsKindLiteral(right)) || (IsNameAccessor(right) && !IsKindLiteral(left));
    }

    // An == comparison, or an Equals/StartsWith/EndsWith call on a receiver, whose operands are name-keyed.
    private static bool IsNameKeyedComparison(SyntaxNode node)
    {
        if (node is BinaryExpressionSyntax binary && binary.IsKind(SyntaxKind.EqualsExpression))
        {
            return IsNameKeyedPair(binary.Left, binary.Right);
        }

        if (node is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: var receiver } } call
            && InvokedMemberName(call) is ("Equals" or "StartsWith" or "EndsWith")
            && call.ArgumentList.Arguments.Count > 0)
        {
            // The static string.Equals(a, b) carries both operands as arguments.
            if (receiver.ToString() is "string" or "String" && call.ArgumentList.Arguments.Count >= 2)
            {
                return IsNameKeyedPair(call.ArgumentList.Arguments[0].Expression, call.ArgumentList.Arguments[1].Expression);
            }

            return IsNameKeyedPair(receiver, call.ArgumentList.Arguments[0].Expression);
        }

        return false;
    }

    // Name-keyed picks: First, FirstOrDefault, Single or SingleOrDefault with a lambda argument whose body compares a
    // name-like member with a non-literal value via == or Equals/StartsWith/EndsWith.
    private static IEnumerable<InvocationExpressionSyntax> FindNameKeyedPicks(SyntaxNode root)
    {
        foreach (var invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            var name = InvokedMemberName(invocation);
            if (name is not ("First" or "FirstOrDefault" or "Single" or "SingleOrDefault"))
            {
                continue;
            }

            if (invocation.ArgumentList.Arguments.Any(argument =>
                    argument.Expression is LambdaExpressionSyntax lambda
                    && lambda.Body.DescendantNodesAndSelf().Any(IsNameKeyedComparison)))
            {
                yield return invocation;
            }
        }
    }

    // Keys are "<relative file>::<enclosing member>"; values are the exact number of name-keyed picks that member may
    // contain. Only shrinks: a new name-keyed First/Single pick needs a lookup helper, not a new entry without a reason.
    private static readonly Dictionary<string, int> Baseline = new(StringComparer.Ordinal)
    {
        // TODO: triage: unclassified first-match pick. Each entry needs a read of the site to decide between routing it
        // through ProjectLookup.FindProject / NameTargetLookup.RequireSingle / DocumentLookup.RequireDocument and a reasoned exemption.
        ["RoslynSentinel.Common/OperationBlobWriter.cs::BuildApplyItems"] = 1, // picks the first item with identical pre-image text; any equal item is a correct source
        ["RoslynSentinel.Common/ToolCallHint.cs::FindSpec"] = 1,
        ["RoslynSentinel.Common/ValidateAndApplyHelper.cs::DetachChangedFiles"] = 1, // looks up a detached payload by name; ToolCallContext.Detach rejects a duplicate name, so the name match is exactly one, not a first-match among several
        ["RoslynSentinel.Engines.Advanced/AdvancedStructuralEngine.cs::ApplyExtractConstant"] = 1,
        ["RoslynSentinel.Engines.Advanced/AdvancedStructuralEngine.cs::ExtractMembersToPartialWithSourceAsync"] = 1,
        ["RoslynSentinel.Engines.Advanced/AdvancedStructuralEngine.cs::InlineParameterAsync"] = 1,
        ["RoslynSentinel.Engines.Advanced/AntiPatternEngine.cs::FindMissingGenericConstraintsAsync"] = 1,
        ["RoslynSentinel.Engines.Advanced/AsyncOptimizationEngine.cs::FlagCandidatesInProjectAsync"] = 3,
        ["RoslynSentinel.Engines.Advanced/CodeGenerationEngine.cs::BuildAutoProperty"] = 2, // both picks find the backing field by name inside the one TypeDeclaration of the already-selected property (propNode.Ancestors().First()); two same-named fields in one type is CS0102, so the match is unique
        ["RoslynSentinel.Engines.Advanced/MappingEngine.cs::GenerateMappingAsync"] = 1,
        ["RoslynSentinel.Engines.Advanced/ResourceSafetyEngine.cs::DetectMemoryLeaksAsync"] = 1,
        ["RoslynSentinel.Engines.Advanced/StackOverflowEngine.cs::DetectCrossFileInheritanceCyclesAsync"] = 1,
        ["RoslynSentinel.Engines.Advanced/StackOverflowEngine.cs::DetectInFileInheritanceCycles"] = 2,
        ["RoslynSentinel.Engines.Basic/BasicRefactoringEngine.cs::MoveAllTypesToFilesForDocumentAsync"] = 1,
        ["RoslynSentinel.Engines.Basic/CompilerErrorLookupHelper.cs::DescribeDuplicateDefinitionAsync"] = 1,
        ["RoslynSentinel.Engines.Basic/ExtractionSolutionOps.cs::AddImplDocumentAsync"] = 1, // sentinel class lookup by name; the sentinel name is unique in the solution by construction (NewSentinelName checks the taken set)
        ["RoslynSentinel.Engines.Basic/ExtractionSolutionOps.cs::ForwardMethodsAsync"] = 1, // sentinel class lookup by name; the sentinel name is unique in the solution by construction (NewSentinelName checks the taken set)
        ["RoslynSentinel.Engines.Basic/MemberExtractionEngine.cs::LoadClassAsync"] = 1, // looks up the sentinel class (unique in the solution by construction, NewSentinelName checks the taken set) or the new target class (RefuseExistingTarget guarantees no type of that name existed beforehand)
        ["RoslynSentinel.Engines.Basic/MemberExtractionEngine.cs::RenameSentinelBackAsync"] = 1, // sentinel class lookup by name; the sentinel name is unique in the solution by construction (NewSentinelName checks the taken set)
        ["RoslynSentinel.Engines.Basic/MsToolAugmentEngine.cs::EncapsulateFieldSafeAsync"] = 1,
        ["RoslynSentinel.Engines.Basic/MsToolAugmentEngine.cs::ExtractConstantSafeAsync"] = 1,
        ["RoslynSentinel.Engines.Basic/MsToolAugmentEngine.cs::ExtractMethodSafeAsync"] = 1,
        ["RoslynSentinel.Engines.Basic/ProjectStructureEngine.cs::FindNamespacePathMismatchesAsync"] = 1,
        ["RoslynSentinel.Engines.Basic/SemanticReplaceEngine.cs::CollectSitesAsync"] = 1,
        ["RoslynSentinel.Engines.Basic/SemanticReplaceEngine.cs::FindArgumentFor"] = 1,
        ["RoslynSentinel.Engines.Basic/SignatureEditEngine.cs::ChangeSignatureAsync"] = 1,
        ["RoslynSentinel.Engines.Basic/SignatureEditEngine.cs::GetConstructorParametersAsync"] = 1,
        ["RoslynSentinel.Engines.Basic/SignatureEditEngine.cs::RemoveConstructorParameterAsync"] = 3,
        ["RoslynSentinel.Engines.Basic/UsageTargetResolver.cs::BuildFindReferencesNextCallForFile"] = 1, // first identifier token named symbolName inside one already-resolved declaration, not a solution-wide lookup
        ["RoslynSentinel.Engines.Core/Resolution/SyntaxTargetResolver.cs::BuildDeclarationRows"] = 1, // takes the declarator named declaration.Name inside one field declaration, which cannot declare that name twice (CS0102), so the match is unique
        ["RoslynSentinel.Engines.Basic/SyntaxUpgradeEngine.cs::UpgradeToPrimaryConstructorAsync"] = 1,
        ["RoslynSentinel.Engines.Basic/TestCategoryTextEditor.cs::FindInsertionLine"] = 1,
        ["RoslynSentinel.Engines.Basic/ThreadSafetyEngine.cs::MakeMethodThreadSafeAsync"] = 1,
    };

    private static SyntaxNode ParseSnippet(string code) => CSharpSyntaxTree.ParseText(code).GetRoot();

    [Test]
    public void FindNameKeyedPicks_DetectsEqualityOnName()
    {
        var root = ParseSnippet("var r = projects.FirstOrDefault(p => p.Name == name);");
        Assert.That(FindNameKeyedPicks(root).Count(), Is.EqualTo(1));
    }

    [Test]
    public void FindNameKeyedPicks_DetectsMultiLineFilePathPick()
    {
        var root = ParseSnippet("var r = x\n    .FirstOrDefault(\n        d => d.FilePath == path);");
        Assert.That(FindNameKeyedPicks(root).Count(), Is.EqualTo(1));
    }

    [Test]
    public void FindNameKeyedPicks_IgnoresKindChecksAndNonPickCalls()
    {
        var root = ParseSnippet(
            "var hit = attrs.FirstOrDefault(a => a.AttributeClass?.Name == \"ObsoleteAttribute\");\n"
            + "var all = list.Where(d => d.Name == n);");
        Assert.That(FindNameKeyedPicks(root).ToList(), Is.Empty);
    }

    [Test]
    public void NameKeyedPicks_AreOnlyInTheBaseline()
    {
        var sources = ParseProductionSources();
        Assert.That(sources, Is.Not.Empty, "The scan found no production .cs files; the repo root lookup is broken.");

        // Name-keyed pick count per "<file>::<member>" key.
        var actual = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (relativePath, root) in sources)
        {
            foreach (var pick in FindNameKeyedPicks(root))
            {
                var key = relativePath + "::" + EnclosingMemberName(pick);
                actual[key] = actual.GetValueOrDefault(key) + 1;
            }
        }

        var unexpected = actual.Keys.Where(key => !Baseline.ContainsKey(key)).ToList();
        var stale = Baseline.Keys.Where(key => !actual.ContainsKey(key)).Order(StringComparer.Ordinal).ToList();
        var countMismatch = Baseline
            .Where(entry => actual.TryGetValue(entry.Key, out var count) && count != entry.Value)
            .OrderBy(entry => entry.Key, StringComparer.Ordinal)
            .Select(entry => $"  {entry.Key}: baseline says {entry.Value}, tree has {actual[entry.Key]}")
            .ToList();

        var problems = new List<string>();
        if (unexpected.Count > 0)
        {
            problems.Add("Unexpected name-keyed First/Single pick. A name-keyed First/Single pick returns the first match silently; "
                + "use ProjectLookup.FindProject, NameTargetLookup.RequireSingle or DocumentLookup.RequireDocument/FindDocumentOrNull, "
                + "or add a baseline entry with a reason:"
                + Environment.NewLine + string.Join(Environment.NewLine, unexpected.Select(key => "  " + key + " (" + actual[key] + " pick(s))")));
        }

        if (countMismatch.Count > 0)
        {
            problems.Add("Name-keyed pick count differs from the baseline for a baselined member. A higher count is a new silent "
                + "first-match pick to route through a lookup helper; a lower count means the baseline value must shrink to match:"
                + Environment.NewLine + string.Join(Environment.NewLine, countMismatch));
        }

        if (stale.Count > 0)
        {
            problems.Add("Stale baseline entries (no longer present in the tree). Remove them so the baseline only shrinks:"
                + Environment.NewLine + string.Join(Environment.NewLine, stale.Select(key => "  " + key)));
        }

        Assert.That(problems, Is.Empty, string.Join(Environment.NewLine + Environment.NewLine, problems));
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

    // Positional picks over syntax or symbol sets: First, FirstOrDefault, Last, LastOrDefault, ElementAt(0) and [0] whose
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
                else if ((name is "First" or "FirstOrDefault" or "Last" or "LastOrDefault"
                        || (name == "ElementAt" && IsSingleZero(invocation.ArgumentList)))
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
        var changed = actual
            .Where(entry => baseline.GetValueOrDefault(entry.Key) != entry.Value)
            .Select(entry => $"{entry.Value}\t{entry.Key}")
            .ToList();
        var stale = baseline.Keys.Where(key => !actual.ContainsKey(key)).Order(StringComparer.Ordinal).ToList();

        var problems = new List<string>();
        if (changed.Count > 0)
        {
            problems.Add("Symbol picks differ from " + SymbolPickBaselinePath + ". A pick by position over syntax or symbols guesses "
                + "a target; resolve it through a shared lookup that refuses several matches. A count that went down must be "
                + "lowered in the file. Lines as the tree has them now:"
                + Environment.NewLine + string.Join(Environment.NewLine, changed));
        }

        if (stale.Count > 0)
        {
            problems.Add("Stale lines in " + SymbolPickBaselinePath + " (no pick left). Remove them:"
                + Environment.NewLine + string.Join(Environment.NewLine, stale));
        }

        Assert.That(problems, Is.Empty, string.Join(Environment.NewLine + Environment.NewLine, problems));
    }

    [TestCase("var r = candidates.Where(c => c.IsPublic).First();")]
    [TestCase("var r = root.DescendantNodes().OfType<MethodDeclarationSyntax>().FirstOrDefault();")]
    [TestCase("var r = type.GetMembers(name)[0];")]
    [TestCase("var r = type?.GetMembers(name).LastOrDefault();")]
    [TestCase("var r = info.CandidateSymbols.ElementAt(0);")]
    [TestCase("var r = PreferNonInterfaceMember(list);")]
    public void FindSymbolPicks_CountsAPick(string code)
    {
        Assert.That(FindSymbolPicks(ParseSnippet(code)).Count(), Is.EqualTo(1));
    }

    [TestCase("var r = node.Ancestors().OfType<ClassDeclarationSyntax>().First();")]
    [TestCase("var r = node.Parent.DescendantNodes().First();")]
    [TestCase("var r = symbols[i].Locations.First();")]
    [TestCase("var r = root.DescendantNodes().Where(n => n.SpanStart > position).First();")]
    [TestCase("var r = candidates.ElementAt(1);")]
    [TestCase("var r = lines.First();")]
    public void FindSymbolPicks_IgnoresOrderedChainsAndOtherSets(string code)
    {
        Assert.That(FindSymbolPicks(ParseSnippet(code)).ToList(), Is.Empty);
    }

    [TestCase("var r = list.First(x => string.Equals(key, x.Name, StringComparison.Ordinal));", 1)]
    [TestCase("var r = list.First(x => string.Equals(x.Name, \"Fixed\", StringComparison.Ordinal));", 0)]
    public void FindNameKeyedPicks_ReadsBothArgumentsOfStaticStringEquals(string code, int expected)
    {
        Assert.That(FindNameKeyedPicks(ParseSnippet(code)).Count(), Is.EqualTo(expected));
    }
}
