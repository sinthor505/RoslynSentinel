using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Paths;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic.CopyAndObsolete;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Common.EditApplication;

namespace RoslynSentinel.Engines.Basic.NamespaceEdit;

/// <summary>Reads the namespaces a document's top-level types are declared in, for the namespace-change engines.</summary>
public static class DeclaredNamespaces
{
    // The distinct namespaces the document's top-level types (and delegates) are declared in, ordinal-sorted; empty when it declares none.
    public static async Task<List<string>> InDocumentAsync(Document document, CancellationToken cancellationToken)
    {
        if (await document.GetSyntaxRootAsync(cancellationToken) is not { } root)
        {
            return [];
        }

        return root.DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax)
            .Where(node => node is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax)
            .Select(CopyAndObsoleteEdits.DeclaredNamespace)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
    }

}
