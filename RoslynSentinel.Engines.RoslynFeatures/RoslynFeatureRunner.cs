using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeRefactorings;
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

            var candidates = new List<(ActionOffer Offer, CodeAction Action)>();
            Flatten(registered, candidates);
            if (candidates.Count == 0)
            {
                return new FeatureResult { Outcome = FeatureOutcome.NoActionOffered, Provider = provider };
            }

            var offers = candidates.Select(c => c.Offer).ToList();
            var matches = selector.Match(offers);
            if (matches.Count == 0)
            {
                return new FeatureResult { Outcome = FeatureOutcome.SelectorNoMatch, Provider = provider, Offers = offers };
            }

            if (matches.Count > 1)
            {
                return new FeatureResult { Outcome = FeatureOutcome.SelectorAmbiguous, Provider = provider, Offers = offers };
            }

            var chosen = matches.Single();
            var selected = candidates.Single(c => ReferenceEquals(c.Offer, chosen)).Action;
            if (selected is CodeActionWithOptions)
            {
                return new FeatureResult { Outcome = FeatureOutcome.OptionsRequired, Provider = provider, Offers = offers };
            }

            // D8: always the overload that takes the original solution; the short one cleans up against Workspace.CurrentSolution.
            var original = document.Project.Solution;
            var operations = await selected.GetOperationsAsync(original, new Progress<CodeAnalysisProgress>(), ct).ConfigureAwait(false);
            return await ConvertOperationsAsync(operations, original, provider, document, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Failed(ex, provider);
        }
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

    public Task<IReadOnlyList<Diagnostic>> RunAnalyzerAsync(Document document, ProviderKey analyzer, CancellationToken ct)
        => throw new NotImplementedException(); // TODO: implement (Step 7)

    public Task<FeatureResult> RunCodeFixAsync(Document document, Diagnostic diagnostic, ProviderKey fixer, ActionSelector selector, CancellationToken ct)
        => throw new NotImplementedException(); // TODO: implement (Step 7)

    public Task<FeatureResult> FixAllInDocumentAsync(Document document, ProviderKey analyzer, ProviderKey fixer, ActionSelector selector, int maxFixes, CancellationToken ct)
        => throw new NotImplementedException(); // TODO: implement (Step 7)

    public Task<FeatureResult> RunExtractInterfaceAsync(Document document, TextSpan span, ExtractInterfaceRequest request, CancellationToken ct)
        => throw new NotImplementedException(); // TODO: implement (Step 10)
}
