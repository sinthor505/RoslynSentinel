using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.EditValidation;

/// <summary>Which declarations <see cref="AddedDeclarationFacts"/> reports as added.</summary>
[Flags]
public enum AddedDeclarationKinds
{
    /// <summary>Classes, structs, interfaces, records, enums and delegates.</summary>
    Types = 1,

    /// <summary>Methods, properties, events and fields (not constructors, indexers or enum members).</summary>
    Members = 2,

    /// <summary>Fields only (a field or constant an Introduce edit added).</summary>
    Fields = 4,
}

/// <summary>
/// Works out which declarations a computed change set adds, for the adding Advanced tools (ConvertAnonymousToNamed, IntroduceParameterObject,
/// IntroduceSymbol, SyncInterface, GenerateMapping) whose engines return only whole-file text: the committed text of each changed file is
/// parsed beside the proposed text and every declaration key present only in the proposed text is an added declaration.
/// Facts are gathered before the write, while the committed solution still holds the old text.
/// </summary>
public static class AddedDeclarationFacts
{
    /// <summary>
    /// The hook that records one Added effect per added declaration (per file, as <see cref="EditEffectEmitters.Added"/> takes them), or null
    /// for a dry run or when the change set adds none of the wanted <paramref name="kinds"/>.
    /// </summary>
    public static async Task<Action?> EmitterAsync(IWorkspaceManager workspaceManager, IReadOnlyDictionary<FilePathWrapper, string> changes, AddedDeclarationKinds kinds, bool dryRun, CancellationToken cancellationToken)
    {
        if (dryRun || changes.Count == 0)
        {
            return null;
        }

        var committed = await workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var emitters = new List<Action>();
        foreach (var (path, newText) in changes)
        {
            var document = DocumentLookup.FindDocumentOrNull(committed, path);
            var oldText = document is null ? string.Empty : (await document.GetTextAsync(cancellationToken)).ToString();
            var rows = Diff(oldText, newText, kinds);
            if (rows.Count > 0)
            {
                emitters.Add(EditEffectEmitters.Added(workspaceManager, rows, path));
            }
        }

        return emitters.Count == 0 ? null : () =>
        {
            foreach (var emit in emitters)
            {
                emit();
            }
        };
    }

    /// <summary>The declarations of the wanted kinds that <paramref name="newText"/> declares and <paramref name="oldText"/> does not.</summary>
    public static IReadOnlyList<(string Display, string SimpleName, string? Container)> Diff(string oldText, string newText, AddedDeclarationKinds kinds)
    {
        var existing = Declarations(oldText, kinds).Select(d => d.Key).ToHashSet(StringComparer.Ordinal);
        var rows = new List<(string, string, string?)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (key, name, container) in Declarations(newText, kinds))
        {
            if (!existing.Contains(key) && seen.Add(key))
            {
                rows.Add((container is null ? name : $"{container}.{name}", name, container));
            }
        }

        return rows;
    }

    private static IEnumerable<(string Key, string Name, string? Container)> Declarations(string text, AddedDeclarationKinds kinds)
    {
        if (string.IsNullOrEmpty(text))
        {
            yield break;
        }

        var root = CSharpSyntaxTree.ParseText(text).GetRoot();
        foreach (var node in root.DescendantNodes())
        {
            var wantsType = (kinds & AddedDeclarationKinds.Types) != 0;
            var wantsMember = (kinds & AddedDeclarationKinds.Members) != 0;
            var wantsField = wantsMember || (kinds & AddedDeclarationKinds.Fields) != 0;
            var names = new List<(string Kind, string Name)>();
            switch (node)
            {
                case BaseTypeDeclarationSyntax type when wantsType:
                    names.Add(("type", type.Identifier.Text));
                    break;
                case DelegateDeclarationSyntax del when wantsType:
                    names.Add(("type", del.Identifier.Text));
                    break;
                case MethodDeclarationSyntax method when wantsMember:
                    names.Add(($"method({string.Join(",", method.ParameterList.Parameters.Select(p => p.Type?.ToString()))})", method.Identifier.Text));
                    break;
                case PropertyDeclarationSyntax property when wantsMember:
                    names.Add(("property", property.Identifier.Text));
                    break;
                case EventDeclarationSyntax evt when wantsMember:
                    names.Add(("event", evt.Identifier.Text));
                    break;
                case BaseFieldDeclarationSyntax field when wantsField:
                    names.AddRange(field.Declaration.Variables.Select(v => ("field", v.Identifier.Text)));
                    break;
            }

            if (names.Count == 0)
            {
                continue;
            }

            var container = ContainerOf(node);
            var scope = string.Join('.', node.Ancestors().Where(a => a is BaseTypeDeclarationSyntax or BaseNamespaceDeclarationSyntax)
                .Select(a => a is BaseTypeDeclarationSyntax t ? t.Identifier.Text : ((BaseNamespaceDeclarationSyntax)a).Name.ToString()).Reverse());
            foreach (var (kind, name) in names)
            {
                yield return ($"{scope}|{kind}|{name}", name, container);
            }
        }
    }

    // The enclosing type's simple name, else the namespace (as Member addTopLevelType does), else null for the global namespace.
    private static string? ContainerOf(Microsoft.CodeAnalysis.SyntaxNode node)
    {
        var parent = node.Ancestors().Where(a => a is BaseTypeDeclarationSyntax or BaseNamespaceDeclarationSyntax).FirstInOrderOrDefault();
        return parent switch
        {
            BaseTypeDeclarationSyntax type => type.Identifier.Text,
            BaseNamespaceDeclarationSyntax ns => ns.Name.ToString(),
            _ => null,
        };
    }
}
