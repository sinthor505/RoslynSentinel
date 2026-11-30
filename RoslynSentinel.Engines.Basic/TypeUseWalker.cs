using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace RoslynSentinel.Engines.Basic;

/// <summary>Walks a syntax tree and collects the type uses that matter for type placement.</summary>
public static class TypeUseWalker
{
    /// <summary>Collects the type uses under a syntax root, classifying each by the declaring assembly.</summary>
    /// <param name="model">The semantic model for the syntax tree.</param>
    /// <param name="root">The syntax root to walk.</param>
    /// <param name="declaringAssembly">The assembly that declares the types under analysis.</param>
    /// <param name="cancellationToken">Cancels the walk.</param>
    /// <returns>The type uses found under the root.</returns>
    public static IReadOnlyList<TypeUse> Collect(SemanticModel model, SyntaxNode root, IAssemblySymbol declaringAssembly, CancellationToken cancellationToken)
    {
        throw new NotImplementedException(); // TODO implement (Step 7)
    }

    /// <summary>Key of the top-level container type: namespace-qualified metadata name with arity. Used by the walker and the engine.</summary>
    /// <param name="type">The top-level container type.</param>
    /// <returns>The key that identifies the container type.</returns>
    public static string KeyOf(INamedTypeSymbol type)
    {
        throw new NotImplementedException(); // TODO implement (Step 7)
    }
}
