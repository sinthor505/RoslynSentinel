using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;

namespace RoslynSentinel.Engines.Basic;

/// <summary>
/// The references of a forwarder method, and whether a receiver can reach it. SymbolFinder cascades over interface
/// implementations, so a type implementing two interfaces that declare the same method links the forwarder to calls that
/// never reach it.
/// </summary>
internal static class ForwarderReferenceFilter
{
    /// <summary>
    /// The reference locations of <paramref name="forwarder"/>, without those grouped under a method of an unrelated type:
    /// one that is not the old class, a base or a subclass, and not an interface the old class or a subclass implements.
    /// An ambiguous (candidate) reference is always kept.
    /// </summary>
    public static async Task<IReadOnlyList<ReferenceLocation>> FindLocationsAsync(Solution solution, IMethodSymbol forwarder, CancellationToken cancellationToken)
    {
        var references = (await SymbolFinder.FindReferencesAsync(forwarder, solution, cancellationToken)).ToList();
        var related = await RelatedTypeNamesAsync(solution, forwarder.ContainingType, cancellationToken);
        var locations = new List<ReferenceLocation>();
        foreach (var reference in references)
        {
            var declaringType = reference.Definition.ContainingType;
            var isRelated = declaringType is null || related.Contains(QualifiedName(declaringType));
            locations.AddRange(reference.Locations.Where(location => isRelated || location.IsCandidateLocation));
        }

        return locations;
    }

    /// <summary>
    /// True when the receiver's static type is known and is not the old class or a subclass, so a call on it is not a call
    /// the forwarder's callers can be retargeted from. An unknown (error) type is not foreign.
    /// </summary>
    public static bool IsForeignReceiver(ITypeSymbol? receiverType, INamedTypeSymbol oldClass)
    {
        if (receiverType is null || receiverType.TypeKind == TypeKind.Error)
        {
            return false;
        }

        if (receiverType is ITypeParameterSymbol typeParameter)
        {
            return typeParameter.ConstraintTypes.All(constraint => IsForeignReceiver(constraint, oldClass));
        }

        var oldName = QualifiedName(oldClass);
        for (var current = receiverType; current is not null; current = current.BaseType)
        {
            if (string.Equals(QualifiedName(current), oldName, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    // Names, not symbols: one type seen through two compilations compares unequal.
    private static async Task<HashSet<string>> RelatedTypeNamesAsync(Solution solution, INamedTypeSymbol oldClass, CancellationToken cancellationToken)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var current = oldClass; current is not null; current = current.BaseType)
        {
            names.Add(QualifiedName(current));
        }

        var derived = await SymbolFinder.FindDerivedClassesAsync(oldClass, solution, transitive: true, cancellationToken: cancellationToken);
        foreach (var type in derived.Prepend(oldClass))
        {
            names.Add(QualifiedName(type));
            names.UnionWith(type.AllInterfaces.Select(QualifiedName));
        }

        return names;
    }

    private static string QualifiedName(ITypeSymbol type) => type.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
}
