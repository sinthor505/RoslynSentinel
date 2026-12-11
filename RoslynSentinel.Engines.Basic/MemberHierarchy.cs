using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;

namespace RoslynSentinel.Engines.Basic;

/// <summary>
/// The one definition of "related declarations" of a member: overrides, base declarations, interface members and
/// implementations, followed transitively.
/// </summary>
internal static class MemberHierarchy
{
    /// <summary>
    /// Returns the declarations related to <paramref name="member"/>, without the member itself. A member with no source
    /// location is returned but is never used to find overrides or implementations, so the walk does not spread from a
    /// metadata member to unrelated source siblings.
    /// </summary>
    public static async Task<IReadOnlyList<ISymbol>> FindAsync(Solution solution, ISymbol member, CancellationToken ct)
    {
        var start = Normalize(member);
        if (!HasCounterparts(start))
        {
            return [];
        }

        var visited = new HashSet<string>(StringComparer.Ordinal) { MemberKey(start) };
        var pending = new Queue<ISymbol>([start]);
        var found = new List<ISymbol>();

        while (pending.Count > 0)
        {
            foreach (var related in await FindRelatedMembersAsync(solution, pending.Dequeue(), ct))
            {
                var candidate = Normalize(related);
                if (!HasCounterparts(candidate) || !visited.Add(MemberKey(candidate)))
                {
                    continue;
                }

                pending.Enqueue(candidate);
                found.Add(candidate);
            }
        }

        return found;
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

        related.AddRange(await SymbolFinder.FindImplementedInterfaceMembersAsync(member, solution, cancellationToken: ct));

        if (member.Locations.Any(l => l.IsInSource))
        {
            related.AddRange(await SymbolFinder.FindOverridesAsync(member, solution, cancellationToken: ct));
            related.AddRange(await SymbolFinder.FindImplementationsAsync(member, solution, cancellationToken: ct));
        }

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

    /// <summary>Identifies one declaration across compilations: by source position, or by assembly and doc-comment id.</summary>
    private static string MemberKey(ISymbol member)
    {
        var location = member.Locations.FirstOrDefault(l => l.IsInSource);
        return location is null
            ? $"{member.ContainingAssembly?.Identity}|{member.GetDocumentationCommentId()}"
            : $"{location.SourceTree!.FilePath}|{location.SourceSpan.Start}";
    }
}
