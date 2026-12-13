using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Rename;
using RoslynSentinel.Common.OperationLedger;

namespace RoslynSentinel.Engines.Basic;

/// <summary>The solution after a parameter and its source counterparts were renamed, with one row per counterpart.</summary>
internal sealed record ParameterCascadeRenameResult(Solution Solution, IReadOnlyList<ParameterCounterpart> Counterparts);

/// <summary>
/// Renames a parameter together with the parameters at the same position on overrides, base declarations, interface members
/// and implementations. The public Renamer changes only the chosen declaration, so each counterpart is renamed in turn.
/// </summary>
internal static class ParameterRenameCascade
{
    public static async Task<IReadOnlyList<IParameterSymbol>> FindCounterpartsAsync(
        Solution solution, IParameterSymbol parameter, CancellationToken ct)
    {
        var ordinal = parameter.Ordinal;
        var counterparts = new List<IParameterSymbol>();

        foreach (var member in await MemberHierarchy.FindAsync(solution, parameter.ContainingSymbol, ct))
        {
            var parameters = ParametersOf(member);
            if (ordinal < parameters.Length)
            {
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

    private static System.Collections.Immutable.ImmutableArray<IParameterSymbol> ParametersOf(ISymbol member) => member switch
    {
        IMethodSymbol method => method.Parameters,
        IPropertySymbol property => property.Parameters,
        _ => []
    };
}
