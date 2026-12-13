using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Engines.Core.Resolution;

namespace RoslynSentinel.Tests.Resolution.Corpus;

// Runs one corpus case through the three production entry points the corpus covers. Each adapter returns the
// outcome (by count, or by the exception that means zero/ambiguous) and the (FilePath, Line) set it picked.
public static class ResolverAdapters
{
    // Candidate query: every document, includeLocalFunctions and positional record properties on, then the
    // strict container filter. Outcome is the count of candidates.
    public static async Task<(ExpectedOutcome Outcome, List<ExpectedTarget> Targets)> CandidateQueryAsync(
        Solution solution, AmbiguityCase testCase, CancellationToken cancellationToken)
    {
        var candidates = await CollectCandidatesAsync(solution, testCase, cancellationToken);
        var targets = candidates.Select(c => c.Target).ToList();
        return (OutcomeOf(targets.Count), targets);
    }

    // RequireSingle over the same candidate nodes: null is NotFound, one returned node is Resolved, and
    // ToolAmbiguousMatchException is Ambiguous (its target set is not reported).
    public static async Task<(ExpectedOutcome Outcome, List<ExpectedTarget> Targets)> RequireSingleAsync(
        Solution solution, AmbiguityCase testCase, CancellationToken cancellationToken)
    {
        var candidates = await CollectCandidatesAsync(solution, testCase, cancellationToken);
        var nodes = candidates.Select(c => c.Node).ToList();
        try
        {
            var picked = NameTargetLookup.RequireSingle<SyntaxNode>(nodes, "declaration", testCase.Name);
            if (picked is null)
            {
                return (ExpectedOutcome.NotFound, []);
            }

            return (ExpectedOutcome.Resolved, [TargetOf(picked)]);
        }
        catch (ToolAmbiguousMatchException)
        {
            return (ExpectedOutcome.Ambiguous, []);
        }
    }

    // Snippet resolution: per document that has candidates, ResolveBySnippetOrThrow. A not-found in a document
    // counts as zero, a returned candidate as one, and any ambiguous match makes the whole case Ambiguous.
    public static async Task<(ExpectedOutcome Outcome, List<ExpectedTarget> Targets)> SnippetResolutionAsync(
        Solution solution, AmbiguityCase testCase, CancellationToken cancellationToken)
    {
        var picked = new List<ExpectedTarget>();
        var ambiguous = false;
        foreach (var project in solution.Projects)
        {
            foreach (var document in project.Documents)
            {
                var root = await document.GetSyntaxRootAsync(cancellationToken);
                var text = await document.GetTextAsync(cancellationToken);
                if (root is null)
                {
                    continue;
                }

                var candidates = SyntaxTargetResolver.FilterByContainingTypeStrict(
                    SyntaxTargetResolver.ResolveCandidates(root, text, testCase.Name, cancellationToken, includeLocalFunctions: true, includePositionalRecordProperties: true),
                    testCase.Container);
                if (candidates.Count == 0)
                {
                    continue;
                }

                try
                {
                    var candidate = SyntaxTargetResolver.ResolveBySnippetOrThrow(
                        candidates, text, testCase.Snippet, lineBefore: null, lineAfter: null,
                        hintBuilder: (_, _, _) => string.Empty, filePath: document.FilePath);
                    if (candidate is not null)
                    {
                        picked.Add(TargetOf(document.FilePath!, candidate.Node));
                    }
                }
                catch (ToolNotFoundException)
                {
                    // Zero matches in this document; counts as zero.
                }
                catch (ToolAmbiguousMatchException)
                {
                    ambiguous = true;
                }
            }
        }

        if (ambiguous)
        {
            return (ExpectedOutcome.Ambiguous, []);
        }

        return (OutcomeOf(picked.Count), picked);
    }

    private static async Task<List<(ExpectedTarget Target, SyntaxNode Node)>> CollectCandidatesAsync(
        Solution solution, AmbiguityCase testCase, CancellationToken cancellationToken)
    {
        var collected = new List<(ExpectedTarget Target, SyntaxNode Node)>();
        foreach (var project in solution.Projects)
        {
            foreach (var document in project.Documents)
            {
                var root = await document.GetSyntaxRootAsync(cancellationToken);
                var text = await document.GetTextAsync(cancellationToken);
                if (root is null)
                {
                    continue;
                }

                var candidates = SyntaxTargetResolver.FilterByContainingTypeStrict(
                    SyntaxTargetResolver.ResolveCandidates(root, text, testCase.Name, cancellationToken, includeLocalFunctions: true, includePositionalRecordProperties: true),
                    testCase.Container);
                foreach (var candidate in candidates)
                {
                    collected.Add((TargetOf(document.FilePath!, candidate.Node), candidate.Node));
                }
            }
        }

        return collected;
    }

    private static ExpectedOutcome OutcomeOf(int count) => count switch
    {
        0 => ExpectedOutcome.NotFound,
        1 => ExpectedOutcome.Resolved,
        _ => ExpectedOutcome.Ambiguous,
    };

    private static ExpectedTarget TargetOf(SyntaxNode node) =>
        TargetOf(node.SyntaxTree.FilePath, node);

    private static ExpectedTarget TargetOf(string filePath, SyntaxNode node)
    {
        var relative = Path.GetRelativePath(AmbiguityCorpus.Root, filePath).Replace('\\', '/');
        var line = node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
        return new ExpectedTarget(relative, line);
    }

    // Usage search through the public engine, by name: ToolAmbiguousMatchException is Ambiguous, ToolNotFoundException
    // is NotFound, and a resolved target reports its first source declaration.
    public static async Task<(ExpectedOutcome Outcome, List<ExpectedTarget> Targets)> UsageTargetAsync(
        Solution solution, AmbiguityCase testCase, CancellationToken cancellationToken)
    {
        using var workspace = RoslynSentinel.Tests.Fakes.FakeWorkspaceManager.ReadWrite();
        var engine = RoslynSentinel.Tests.Support.Basic.TestTools.Create<RoslynSentinel.Engines.Basic.SymbolNavigationEngine>(workspace);
        workspace.SetTestSolution(solution);
        try
        {
            var hits = await engine.FindCallersWithTargetAsync(
                null, testCase.Name, testCase.Snippet, containingType: testCase.Container, cancellationToken: cancellationToken);
            var location = hits.Target.Symbol!.Locations.First(l => l.IsInSource);
            var relative = Path.GetRelativePath(AmbiguityCorpus.Root, location.SourceTree!.FilePath).Replace('\\', '/');
            return (ExpectedOutcome.Resolved, [new ExpectedTarget(relative, location.GetLineSpan().StartLinePosition.Line + 1)]);
        }
        catch (ToolAmbiguousMatchException)
        {
            return (ExpectedOutcome.Ambiguous, []);
        }
        catch (ToolNotFoundException)
        {
            return (ExpectedOutcome.NotFound, []);
        }
    }
}
