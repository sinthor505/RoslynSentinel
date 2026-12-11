using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Rename;

namespace RoslynSentinel.Engines.Basic;

/// <summary>The solution after a parameter and its source counterparts were renamed, with one row per counterpart.</summary>
internal sealed record ParameterCascadeRenameResult(Solution Solution, IReadOnlyList<ParameterCounterpart> Counterparts);

/// <summary>
/// Renames a parameter together with the parameters at the same position on overrides, base declarations, interface members
/// and implementations. The public Renamer changes only the chosen declaration, so each counterpart is renamed in turn.
/// </summary>
internal static class ParameterRenameCascade
{
    // TODO: a hierarchy rooted in metadata (object.Equals, IDisposable) may list every framework override as a Skipped counterpart and cascades to all source siblings.

    public static async Task<IReadOnlyList<IParameterSymbol>> FindCounterpartsAsync(
        Solution solution, IParameterSymbol parameter, CancellationToken ct)
    {
        var start = Normalize(parameter.ContainingSymbol);
        if (!HasCounterparts(start))
        {
            return [];
        }

        var ordinal = parameter.Ordinal;
        var visited = new HashSet<string>(StringComparer.Ordinal) { MemberKey(start) };
        var pending = new Queue<ISymbol>([start]);
        var counterparts = new List<IParameterSymbol>();

        while (pending.Count > 0)
        {
            var member = pending.Dequeue();
            foreach (var related in await FindRelatedMembersAsync(solution, member, ct))
            {
                var candidate = Normalize(related);
                if (!HasCounterparts(candidate) || !visited.Add(MemberKey(candidate)))
                {
                    continue;
                }

                var parameters = ParametersOf(candidate);
                if (ordinal >= parameters.Length)
                {
                    continue;
                }

                pending.Enqueue(candidate);
                counterparts.Add(parameters[ordinal]);
            }
        }

        return counterparts;
    }

    public static async Task<ParameterCascadeRenameResult> RenameWithCounterpartsAsync(
        Solution solution, IParameterSymbol parameter, string newName, SymbolRenameOptions options, CancellationToken ct)
    {
        var rows = new List<ParameterCounterpart>();
        var targets = new List<(ProjectId ProjectId, string MemberId, int Ordinal)>();

        // Locations and ids are read from the input solution: the syntax trees change with the first rename.
        foreach (var counterpart in await FindCounterpartsAsync(solution, parameter, ct))
        {
            var member = counterpart.ContainingSymbol;
            var display = member.ToDisplayString();
            var location = member.Locations.FirstOrDefault(l => l.IsInSource);
            var documentId = location is null ? null : solution.GetDocumentId(location.SourceTree);
            var memberId = member.GetDocumentationCommentId();
            if (location is null || documentId is null || memberId is null)
            {
                rows.Add(new ParameterCounterpart(display, null, null, ItemOutcome.Skipped));
                continue;
            }

            var line = location.GetLineSpan().StartLinePosition.Line + 1;
            rows.Add(new ParameterCounterpart(display, location.SourceTree!.FilePath, line, ItemOutcome.Succeeded));
            targets.Add((documentId.ProjectId, memberId, counterpart.Ordinal));
        }

        var current = await Renamer.RenameSymbolAsync(solution, parameter, options, newName, ct);

        foreach (var target in targets)
        {
            var compilation = await current.GetProject(target.ProjectId)!.GetCompilationAsync(ct)
                ?? throw new InvalidOperationException($"No compilation for the project declaring {target.MemberId}.");
            var member = DocumentationCommentId.GetFirstSymbolForDeclarationId(target.MemberId, compilation)
                ?? throw new InvalidOperationException($"Counterpart {target.MemberId} was not found after an earlier rename.");
            var counterpart = ParametersOf(member)[target.Ordinal];
            if (counterpart.Name != newName)
            {
                current = await Renamer.RenameSymbolAsync(current, counterpart, options, newName, ct);
            }
        }

        return new ParameterCascadeRenameResult(current, rows);
    }

    private static async Task<List<ISymbol>> FindRelatedMembersAsync(Solution solution, ISymbol member, CancellationToken ct)
    {
        var related = new List<ISymbol>();
        ISymbol? overridden = member switch
        {
            IMethodSymbol method => method.OverriddenMethod,
            IPropertySymbol property => property.OverriddenProperty,
            _ => null
        };
        if (overridden is not null)
        {
            related.Add(overridden);
        }

        related.AddRange(await SymbolFinder.FindOverridesAsync(member, solution, cancellationToken: ct));
        related.AddRange(await SymbolFinder.FindImplementedInterfaceMembersAsync(member, solution, cancellationToken: ct));
        related.AddRange(await SymbolFinder.FindImplementationsAsync(member, solution, cancellationToken: ct));
        return related;
    }

    /// <summary>The original definition, and for a partial method its definition part (the Renamer treats both parts as one).</summary>
    private static ISymbol Normalize(ISymbol member)
    {
        var definition = member.OriginalDefinition;
        return definition is IMethodSymbol { PartialDefinitionPart: { } partialDefinition } ? partialDefinition : definition;
    }

    private static bool HasCounterparts(ISymbol member) => member switch
    {
        IMethodSymbol method => method.MethodKind is MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation,
        IPropertySymbol property => property.IsIndexer,
        _ => false
    };

    private static System.Collections.Immutable.ImmutableArray<IParameterSymbol> ParametersOf(ISymbol member) => member switch
    {
        IMethodSymbol method => method.Parameters,
        IPropertySymbol property => property.Parameters,
        _ => []
    };

    /// <summary>Identifies one declaration across compilations: by source position, or by assembly and doc-comment id.</summary>
    private static string MemberKey(ISymbol member)
    {
        var location = member.Locations.FirstOrDefault(l => l.IsInSource);
        return location is null
            ? $"{member.ContainingAssembly?.Identity}|{member.GetDocumentationCommentId()}"
            : $"{location.SourceTree!.FilePath}|{location.SourceSpan.Start}";
    }
}
