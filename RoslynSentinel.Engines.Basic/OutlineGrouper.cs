using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System;
using System.Collections.Generic;
using System.Linq;
using RoslynSentinel.Common.Data;

namespace RoslynSentinel.Engines.Basic;

/// <summary>Groups and filters the flat outline entries into type rows with nested members, and derives paging paths for the grouped result.</summary>
public static class OutlineGrouper
{
    /// <summary>Outline path template for a type row's members; {0} is the type index.</summary>
    public const string TypesMembersPathTemplate = "successData.types[{0}].members";

    /// <summary>Error code returned when a containingType/kind filter matches no outline rows.</summary>
    public const string FilterNoMatchCode = "OutlineFilterNoMatch";

    /// <summary>Type rows in source order, with members nested under their declaring type node.</summary>
    public static OutlineGroupResult Group(IReadOnlyList<OutlineDeclaration> entries)
    {
        var typeDeclarations = new List<OutlineDeclaration>();
        var membersByNode = new Dictionary<SyntaxNode, List<OutlineItem>>();
        foreach (OutlineDeclaration entry in entries)
        {
            if (OutlineKinds.IsTypeKind(entry.Item.Kind))
            {
                typeDeclarations.Add(entry);
                membersByNode[entry.Node] = new List<OutlineItem>();
            }
        }

        foreach (OutlineDeclaration entry in entries)
        {
            if (OutlineKinds.IsTypeKind(entry.Item.Kind) || entry.Item.Kind == OutlineKinds.Namespace)
            {
                continue;
            }

            SyntaxNode? parent = entry.Node.Parent;
            if (parent is not null && membersByNode.TryGetValue(parent, out List<OutlineItem>? members))
            {
                members.Add(entry.Item with { Container = null });
            }
        }

        var rows = new List<OutlineTypeItem>(typeDeclarations.Count);
        foreach (OutlineDeclaration type in typeDeclarations)
        {
            List<OutlineItem> members = membersByNode[type.Node];
            rows.Add(new OutlineTypeItem(
                type.Item.Kind,
                type.Item.Name,
                ContainerChain(type.Node),
                NamespaceOf(type.Node),
                type.Item.StartLine,
                type.Item.EndLine,
                members.Count,
                members));
        }

        string? ns = null;
        if (rows.Count > 0 && rows[0].Namespace is { } first && rows.All(row => row.Namespace == first))
        {
            ns = first;
            for (int i = 0; i < rows.Count; i++)
            {
                rows[i] = rows[i] with { Namespace = null };
            }
        }

        return new OutlineGroupResult(ns, rows);
    }

    /// <summary>Applies containingType and kind filters (both AND); zero matches sets AvailableKinds non-null.</summary>
    public static OutlineGroupResult Filter(OutlineGroupResult grouped, string? containingType, string? kind)
    {
        bool hasType = !string.IsNullOrWhiteSpace(containingType);
        bool hasKind = !string.IsNullOrWhiteSpace(kind);
        if (!hasType && !hasKind)
        {
            return grouped;
        }

        if (kind == OutlineKinds.Namespace)
        {
            return new OutlineGroupResult(grouped.Namespace, new List<OutlineTypeItem>());
        }

        var filtered = new List<OutlineTypeItem>();
        foreach (OutlineTypeItem source in grouped.Types)
        {
            OutlineTypeItem row = source;
            if (hasType && !ContainerChainMatches(Chain(row), containingType!))
            {
                continue;
            }

            if (hasKind)
            {
                if (OutlineKinds.IsTypeKind(kind!))
                {
                    if (row.Kind != kind)
                    {
                        continue;
                    }

                    row = row with { Members = new List<OutlineItem>(), MemberCount = 0 };
                }
                else
                {
                    List<OutlineItem> matches = row.Members.Where(member => member.Kind == kind).ToList();
                    if (matches.Count == 0)
                    {
                        continue;
                    }

                    row = row with { Members = matches, MemberCount = matches.Count };
                }
            }

            filtered.Add(row);
        }

        if (filtered.Count > 0)
        {
            return new OutlineGroupResult(grouped.Namespace, filtered);
        }

        List<string> availableTypes = grouped.Types.Select(Chain).Distinct(StringComparer.Ordinal).ToList();
        List<string> availableKinds = grouped.Types
            .SelectMany(type => new[] { type.Kind }.Concat(type.Members.Select(member => member.Kind)))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(KindOrder)
            .ToList();
        return new OutlineGroupResult(grouped.Namespace, filtered, availableTypes, availableKinds);
    }

    /// <summary>A filter without a dot matches the last type-chain segment; a dotted filter equals the chain or a dot-boundary suffix of it (ordinal).</summary>
    public static bool ContainerChainMatches(string typeChain, string filter)
    {
        if (filter.IndexOf('.') < 0)
        {
            int lastDot = typeChain.LastIndexOf('.');
            string lastSegment = lastDot < 0 ? typeChain : typeChain.Substring(lastDot + 1);
            return string.Equals(lastSegment, filter, StringComparison.Ordinal);
        }

        return string.Equals(typeChain, filter, StringComparison.Ordinal)
            || typeChain.EndsWith("." + filter, StringComparison.Ordinal);
    }

    /// <summary>One path per type index that has members, built from TypesMembersPathTemplate.</summary>
    public static IReadOnlyList<string> PagingPaths(OutlineGroupResult grouped)
    {
        var paths = new List<string>();
        for (int i = 0; i < grouped.Types.Count; i++)
        {
            if (grouped.Types[i].Members.Count > 0)
            {
                paths.Add(string.Format(TypesMembersPathTemplate, i));
            }
        }

        return paths;
    }

    /// <summary>Dotted chain of the enclosing type declarations (outermost first), or null when the node has none.</summary>
    private static string? ContainerChain(SyntaxNode node)
    {
        List<string> names = node.Ancestors().OfType<TypeDeclarationSyntax>()
            .Reverse()
            .Select(type => type.Identifier.ValueText)
            .ToList();
        return names.Count == 0 ? null : string.Join(".", names);
    }

    /// <summary>Namespace name of the nearest namespace ancestor (nested and file-scoped), or null in the global namespace.</summary>
    private static string? NamespaceOf(SyntaxNode node)
    {
        BaseNamespaceDeclarationSyntax? ns = node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault();
        if (ns is null)
        {
            return null;
        }

        string? docId = OutlineWalker.NamespaceDocCommentId(ns);
        if (docId is null)
        {
            return null;
        }

        return docId.StartsWith("N:", StringComparison.Ordinal) ? docId.Substring(2) : docId;
    }

    /// <summary>Type-chain text of a row: Container.Name, or Name alone when there is no container.</summary>
    private static string Chain(OutlineTypeItem row) =>
        row.Container is null ? row.Name : row.Container + "." + row.Name;

    /// <summary>Position of a kind in OutlineKinds.All; kinds not listed there sort after all listed kinds.</summary>
    private static int KindOrder(string kind)
    {
        int index = 0;
        foreach (string known in OutlineKinds.All)
        {
            if (known == kind)
            {
                return index;
            }

            index++;
        }

        return int.MaxValue;
    }
}

/// <summary>Grouped, optionally filtered outline; AvailableContainingTypes and AvailableKinds are set only when a filter matched nothing.</summary>
public sealed record OutlineGroupResult(string? Namespace, List<OutlineTypeItem> Types, List<string>? AvailableContainingTypes = null, List<string>? AvailableKinds = null);
