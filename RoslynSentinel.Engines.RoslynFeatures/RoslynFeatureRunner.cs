using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CodeRefactorings;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace RoslynSentinel.Engines.RoslynFeatures;

public sealed class RoslynFeatureRunner(RoslynFeatureHost host)
{
    private readonly RoslynFeatureHost _host = host;

    // A safety cap, not a measured number; the one definition.
    public const int DefaultMaxFixes = 100;

    public async Task<FeatureResult> RunRefactoringAsync(Document document, TextSpan span, ProviderKey provider, ActionSelector selector, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            if (!_host.TryGetRefactoring(provider, out var refactoring))
            {
                return new FeatureResult { Outcome = FeatureOutcome.ProviderNotFound, Provider = provider };
            }

            var registered = new List<CodeAction>();
            var context = new CodeRefactoringContext(document, span, action => { lock (registered) { registered.Add(action); } }, ct);
            await refactoring.ComputeRefactoringsAsync(context).ConfigureAwait(false);

            var (failure, operations) = await SelectOperationsAsync(registered, document, provider, selector, ct).ConfigureAwait(false);
            if (failure is not null)
            {
                return failure;
            }

            return await ConvertOperationsAsync(operations, document.Project.Solution, provider, document, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Failed(ex, provider);
        }
    }

    // Shared by the refactoring and code fix paths: registered actions -> flatten, offer, select, operations of the selected action.
    // Failure is non-null when the path stopped before operations (none offered, selector no match/ambiguous, options required).
    private static async Task<(FeatureResult? Failure, IReadOnlyList<CodeActionOperation> Operations)> SelectOperationsAsync(
        List<CodeAction> registered, Document document, ProviderKey provider, ActionSelector selector, CancellationToken ct)
    {
        var candidates = new List<(ActionOffer Offer, CodeAction Action)>();
        Flatten(registered, candidates);
        if (candidates.Count == 0)
        {
            return (new FeatureResult { Outcome = FeatureOutcome.NoActionOffered, Provider = provider }, []);
        }

        var offers = candidates.Select(c => c.Offer).ToList();
        var matches = selector.Match(offers);
        if (matches.Count == 0)
        {
            return (new FeatureResult { Outcome = FeatureOutcome.SelectorNoMatch, Provider = provider, Offers = offers }, []);
        }

        if (matches.Count > 1)
        {
            return (new FeatureResult { Outcome = FeatureOutcome.SelectorAmbiguous, Provider = provider, Offers = offers }, []);
        }

        var chosen = matches.Single();
        var selected = candidates.Single(c => ReferenceEquals(c.Offer, chosen)).Action;
        if (selected is CodeActionWithOptions)
        {
            return (new FeatureResult { Outcome = FeatureOutcome.OptionsRequired, Provider = provider, Offers = offers }, []);
        }

        // D8: always the overload that takes the original solution; the short one cleans up against Workspace.CurrentSolution.
        var operations = await selected.GetOperationsAsync(document.Project.Solution, new Progress<CodeAnalysisProgress>(), ct).ConfigureAwait(false);
        return (null, operations.ToList());
    }

    // Code fix registration + the shared select path for one diagnostic.
    private async Task<(FeatureResult? Failure, IReadOnlyList<CodeActionOperation> Operations)> FixOperationsAsync(
        Document document, Diagnostic diagnostic, ProviderKey fixer, ActionSelector selector, CancellationToken ct)
    {
        if (!_host.TryGetCodeFix(fixer, out var codeFix))
        {
            return (new FeatureResult { Outcome = FeatureOutcome.ProviderNotFound, Provider = fixer }, []);
        }

        var registered = new List<CodeAction>();
        await codeFix.RegisterCodeFixesAsync(new CodeFixContext(document, diagnostic, (action, _) => { lock (registered) { registered.Add(action); } }, ct)).ConfigureAwait(false);
        return await SelectOperationsAsync(registered, document, fixer, selector, ct).ConfigureAwait(false);
    }

    // Shared by the refactoring, code fix and dialog paths: operations of one action -> typed result.
    private static async Task<FeatureResult> ConvertOperationsAsync(IEnumerable<CodeActionOperation> operations, Solution original, ProviderKey provider, Document document, CancellationToken ct)
    {
        Solution? changed = null;
        foreach (var operation in operations)
        {
            switch (operation)
            {
                case ApplyChangesOperation apply when changed is null:
                    changed = apply.ChangedSolution;
                    break;
                case OpenDocumentOperation:
                    break;
                default:
                    // Another operation type, or a second ApplyChangesOperation: refuse rather than guess.
                    return new FeatureResult { Outcome = FeatureOutcome.UnsupportedChange, Provider = provider };
            }
        }

        if (changed is null)
        {
            return new FeatureResult { Outcome = FeatureOutcome.NoActionOffered, Provider = provider };
        }

        var projectPath = document.Project.FilePath;
        var solutionRoot = string.IsNullOrWhiteSpace(projectPath) ? null : Path.GetDirectoryName(projectPath);
        var converted = await ChangedSolutionConverter.ConvertAsync(original, changed, provider, solutionRoot, ct).ConfigureAwait(false);
        if (converted.Outcome != FeatureOutcome.Changed)
        {
            return converted;
        }

        var others = new List<string>();
        if (!string.IsNullOrWhiteSpace(document.FilePath))
        {
            foreach (var id in original.GetDocumentIdsWithFilePath(document.FilePath))
            {
                var name = original.GetDocument(id)?.Project.Name;
                if (id.ProjectId != document.Project.Id && name is not null && !others.Contains(name, StringComparer.Ordinal))
                {
                    others.Add(name);
                }
            }
        }

        return converted with { ProjectName = document.Project.Name, OtherProjects = others };
    }

    private static void Flatten(IEnumerable<CodeAction> actions, List<(ActionOffer Offer, CodeAction Action)> into)
    {
        foreach (var action in actions)
        {
            var nested = action.NestedActions;
            if (nested.Length > 0)
            {
                Flatten(nested, into);
            }
            else
            {
                into.Add((new ActionOffer(action.Title, action.EquivalenceKey, action is CodeActionWithOptions), action));
            }
        }
    }

    // Exception type name only: no message, no paths.
    private static FeatureResult Failed(Exception ex, ProviderKey provider)
        => new() { Outcome = FeatureOutcome.ProviderFailed, Provider = provider, FailureType = ex.GetType().Name };

    // A missing analyzer key throws: the return type has no typed failure channel.
    public async Task<IReadOnlyList<Diagnostic>> RunAnalyzerAsync(Document document, ProviderKey analyzer, CancellationToken ct)
    {
        if (!_host.TryGetAnalyzer(analyzer, out var provider))
        {
            throw new InvalidOperationException($"No analyzer registered for key '{analyzer.Name}' (kind {analyzer.Kind}).");
        }

        var tree = await document.GetSyntaxTreeAsync(ct).ConfigureAwait(false);
        var compilation = await document.Project.GetCompilationAsync(ct).ConfigureAwait(false);
        if (tree is null || compilation is null)
        {
            return [];
        }

        var withAnalyzers = compilation.WithAnalyzers(ImmutableArray.Create(provider), document.Project.AnalyzerOptions);
        var all = await withAnalyzers.GetAnalyzerDiagnosticsAsync(ct).ConfigureAwait(false);
        return all
            .Where(d => d.Location.SourceTree is not null && ReferenceEquals(d.Location.SourceTree, tree))
            .OrderBy(d => d.Location.SourceSpan.Start)
            .ToList();
    }

    public async Task<FeatureResult> RunCodeFixAsync(Document document, Diagnostic diagnostic, ProviderKey fixer, ActionSelector selector, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            var (failure, operations) = await FixOperationsAsync(document, diagnostic, fixer, selector, ct).ConfigureAwait(false);
            if (failure is not null)
            {
                return failure;
            }

            return await ConvertOperationsAsync(operations, document.Project.Solution, fixer, document, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Failed(ex, fixer);
        }
    }

    public async Task<FeatureResult> FixAllInDocumentAsync(Document document, ProviderKey analyzer, ProviderKey fixer, ActionSelector selector, int maxFixes, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            if (!_host.TryGetAnalyzer(analyzer, out _))
            {
                return new FeatureResult { Outcome = FeatureOutcome.ProviderNotFound, Provider = analyzer };
            }

            var current = document;
            var fixes = 0;
            while (fixes < maxFixes)
            {
                var diagnostics = await RunAnalyzerAsync(current, analyzer, ct).ConfigureAwait(false);
                if (diagnostics.Count == 0)
                {
                    break;
                }

                // The last diagnostic in the file, so earlier spans stay valid after the edit.
                var diagnostic = diagnostics[diagnostics.Count - 1];
                var (failure, operations) = await FixOperationsAsync(current, diagnostic, fixer, selector, ct).ConfigureAwait(false);
                if (failure is not null)
                {
                    return failure with { FixesApplied = fixes };
                }

                var applies = operations.OfType<ApplyChangesOperation>().ToList();
                var next = applies.Count == 1 ? applies.Single().ChangedSolution.GetDocument(current.Id) : null;
                if (next is null)
                {
                    // Not a plain single-solution change: let the converter classify it against the original.
                    var odd = await ConvertOperationsAsync(operations, current.Project.Solution, fixer, current, ct).ConfigureAwait(false);
                    return odd with { FixesApplied = fixes };
                }

                current = next;
                fixes++;
            }

            if (fixes == 0)
            {
                return new FeatureResult { Outcome = FeatureOutcome.NoActionOffered, Provider = fixer };
            }

            var final = new CodeActionOperation[] { new ApplyChangesOperation(current.Project.Solution) };
            var result = await ConvertOperationsAsync(final, document.Project.Solution, fixer, document, ct).ConfigureAwait(false);
            return result with { FixesApplied = fixes };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Failed(ex, fixer);
        }
    }

    public Task<FeatureResult> RunExtractInterfaceAsync(Document document, TextSpan span, ExtractInterfaceRequest request, CancellationToken ct)
        => throw new NotImplementedException(); // TODO: implement (Step 10)
}
