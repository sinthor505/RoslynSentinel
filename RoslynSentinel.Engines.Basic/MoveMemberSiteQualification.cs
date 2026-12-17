using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Engines.Basic.MemberMove;
using RoslynSentinel.Engines.Core.Resolution;

namespace RoslynSentinel.Engines.Basic;

/// <summary>
/// Makes a retargeted call site of a moved static member name the target type in a way that resolves where the site is:
/// a namespace-qualified site keeps a namespace-qualified name, and a site that cannot see the target's namespace needs a
/// using directive (or the full name when no using can be added).
/// </summary>
public static class MoveMemberSiteQualification
{
    private static readonly SymbolDisplayFormat NameFormat = SymbolDisplayFormat.CSharpErrorMessageFormat;

    /// <summary>
    /// Adjusts one reference edit built by <see cref="MoveMemberTextEdits.BuildReferenceEdit"/> with the bare target name.
    /// NeedsUsing is true when the edit is unchanged and the document needs <c>using targetNamespace;</c>.
    /// </summary>
    public static (TextChange Edit, bool NeedsUsing) ForSite(SemanticModel model, SyntaxNode root, TextChange edit, string targetName, string? targetNamespace, string targetQualifiedName, bool canAddUsing)
    {
        var dot = edit.NewText == targetName + "." ? "." : string.Empty;
        if (edit.NewText != targetName + dot)
        {
            return (edit, false);
        }

        var full = (new TextChange(edit.Span, targetQualifiedName + dot), false);
        if (edit.Span.Length > 0)
        {
            var qualifier = root.FindNode(edit.Span, findInsideTrivia: true, getInnermostNodeForTie: true);
            if (qualifier.ToString().StartsWith("global::", StringComparison.Ordinal))
            {
                return (new TextChange(edit.Span, "global::" + targetQualifiedName + dot), false);
            }

            var leftmost = qualifier.DescendantNodesAndSelf().OfType<SimpleNameSyntax>().FirstInOrderOrDefault();
            if (leftmost != null && model.GetSymbolInfo(leftmost).Symbol is INamespaceSymbol)
            {
                return full;
            }
        }

        var visible = model.LookupNamespacesAndTypes(edit.Span.Start, name: targetName);
        if (visible.Length > 0)
        {
            // The name is taken here: it must be the target itself, otherwise only the full name reaches the target.
            return visible.All(s => s.ToDisplayString(NameFormat) == targetQualifiedName) ? (edit, false) : full;
        }

        var isNested = targetQualifiedName != (targetNamespace == null ? targetName : targetNamespace + "." + targetName);
        if (isNested)
        {
            return full;
        }

        // Nothing visible by that name: a new class (not declared yet) or a namespace the site does not import.
        if (targetNamespace == null || IsNamespaceInScope(model, root, edit.Span.Start, targetNamespace))
        {
            return (edit, false);
        }

        return canAddUsing ? (edit, true) : full;
    }

    private static bool IsNamespaceInScope(SemanticModel model, SyntaxNode root, int position, string namespaceName)
    {
        var node = root.FindToken(position, findInsideTrivia: true).Parent;
        var enclosing = string.Join(".", (node?.AncestorsAndSelf().OfType<BaseNamespaceDeclarationSyntax>() ?? []).Reverse().Select(n => n.Name.ToString()));
        if (enclosing == namespaceName || enclosing.StartsWith(namespaceName + ".", StringComparison.Ordinal))
        {
            return true;
        }

        return model.GetImportScopes(position).SelectMany(s => s.Imports).Any(i => i.NamespaceOrType is INamespaceSymbol ns && ns.ToDisplayString(NameFormat) == namespaceName);
    }
}
