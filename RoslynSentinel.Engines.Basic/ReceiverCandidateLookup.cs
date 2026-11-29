using Microsoft.CodeAnalysis;

namespace RoslynSentinel.Engines.Basic;

/// <summary>
/// Finds the in-scope fields, properties, parameters and locals of a destination type that a rewritten call site could use as its receiver.
/// Shared by the MoveMember call-site preview and the forwarder retarget engine.
/// </summary>
public static class ReceiverCandidateLookup
{
    /// <summary>
    /// Returns the symbols visible at <paramref name="position"/> in <paramref name="semanticModel"/> whose type is
    /// <paramref name="destinationType"/> and that can be named without a qualifier there. The caller chooses the position
    /// (see the comment on lookupPosition in PreviewInstanceMoveCallSitesAsync: use the receiver expression's SpanStart, not the member name).
    /// </summary>
    public static IReadOnlyList<ISymbol> FindCandidates(SemanticModel semanticModel, int position, INamedTypeSymbol destinationType, CancellationToken cancellationToken)
    {
        // destinationType was resolved from the semantic model of whichever document first
        // matched the destination class name - almost always a DIFFERENT Project/Compilation than
        // semanticModel's whenever the destination class lives in a different project from the
        // call site (e.g. AntiPatternEngine in RoslynSentinel.Engines.Advanced vs. a call site in
        // RoslynSentinel.Tests.Advanced). INamedTypeSymbol instances are compilation-scoped:
        // SymbolEqualityComparer.Default.Equals(typeFromCompilationA, typeFromCompilationB)
        // is false for "the same" type seen through two different compilations, even when one
        // references the other's assembly directly, because they are genuinely distinct symbol
        // objects. Every sibling field/property/parameter/local of the destination type at the
        // call site therefore compared unequal and the site was misclassified as
        // NoCandidateIntroducible despite an in-scope, correctly-typed, correctly-initialized
        // candidate existing. Resolving destinationType's counterpart symbol IN the call site's compilation
        // (via its fully-qualified metadata name) before comparing fixes this: same-compilation
        // moves are unaffected (the round-trip is a no-op), and cross-project moves now compare
        // two symbols that both belong to the call site's compilation. See
        // docs/current/blockers/closed/blocking_error_movemember_candidate_lookup_misses_sibling_field.md.
        var destinationTypeMetadataName = destinationType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat.WithGlobalNamespaceStyle(SymbolDisplayGlobalNamespaceStyle.Omitted));
        var destinationTypeInRefCompilation = (ITypeSymbol?)semanticModel.Compilation.GetTypeByMetadataName(destinationTypeMetadataName) ?? destinationType;

        // The type-identity comparison below must not rely solely on SymbolEqualityComparer
        // across a compilation boundary: destinationType was bound in the destination class's
        // OWN document/project compilation, while every field/property/parameter/local found
        // by LookupSymbols here is bound in semanticModel's compilation (a DIFFERENT
        // Project/Compilation whenever the destination class lives in another project, e.g.
        // AntiPatternEngine in RoslynSentinel.Engines.Advanced vs. a call site in
        // RoslynSentinel.Tests.Advanced). destinationTypeInRefCompilation above re-resolves it
        // by metadata name so the SymbolEqualityComparer path can succeed, but as a
        // compilation-independent guarantee this also falls back to comparing fully-qualified
        // display names directly - a check that cannot be defeated by any cross-compilation
        // symbol-identity subtlety, since it never compares ITypeSymbol instances against each
        // other at all. See
        // docs/current/blockers/closed/blocking_error_movemember_candidate_lookup_misses_sibling_field.md.
        bool IsDestinationType(ISymbol s)
        {
            var candidateType = GetSymbolType(s);
            if (candidateType == null)
            {
                return false;
            }

            if (SymbolEqualityComparer.Default.Equals(candidateType, destinationTypeInRefCompilation))
            {
                return true;
            }

            var candidateTypeName = candidateType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat.WithGlobalNamespaceStyle(SymbolDisplayGlobalNamespaceStyle.Omitted));
            return string.Equals(candidateTypeName, destinationTypeMetadataName, StringComparison.Ordinal);
        }

        // LookupSymbols surfaces a field/property by NAME as soon as it is lexically visible,
        // which for a nested class includes every instance member declared on its enclosing
        // type(s) - C# nested classes see enclosing-type member names in scope for lookup
        // purposes, but (unlike VB.NET/Java inner classes) hold no implicit outer-instance
        // reference, so referencing an outer instance field/property unqualified is always
        // CS0120 ("An object reference is required..."), never a valid rewrite target. Without
        // this check, a same-named/same-typed field declared on an outer or unrelated type
        // (reachable only by name, not by instance) was picked as the "resolved" receiver for
        // an already-correctly-compiling call site, corrupting it. See
        // docs/current/blockers/blocking_error_movemember_batch_false_cs0120_cross_nested_class.md.
        // A static candidate member needs no instance and is always fine; an instance candidate
        // is only usable unqualified if it is declared on the call site's own enclosing type or
        // one of that type's base types.
        var enclosingTypeAtCallSite = semanticModel.GetEnclosingSymbol(position, cancellationToken)?.ContainingType;
        bool IsReachableUnqualified(ISymbol s)
        {
            if (s.IsStatic)
            {
                return true;
            }

            if (enclosingTypeAtCallSite == null)
            {
                return false;
            }

            for (var t = enclosingTypeAtCallSite; t != null; t = t.BaseType)
            {
                if (SymbolEqualityComparer.Default.Equals(t, s.ContainingType))
                {
                    return true;
                }
            }

            return false;
        }

        return semanticModel.LookupSymbols(position).Where(s => (s is IFieldSymbol || s is IPropertySymbol || s is IParameterSymbol || s is ILocalSymbol) && IsDestinationType(s) && IsReachableUnqualified(s)).ToList();
    }

    internal static ITypeSymbol? GetSymbolType(ISymbol symbol) => symbol switch
    {
        IFieldSymbol f => f.Type,
        IPropertySymbol p => p.Type,
        IParameterSymbol pa => pa.Type,
        ILocalSymbol l => l.Type,
        _ => null
    };
}
