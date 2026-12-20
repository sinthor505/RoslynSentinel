using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using RoslynSentinel.Common;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Services.Basic.FileEdits;

/// <summary>
/// Checks on a .cs file's type declarations, shared by the partial-edit writers (ReplaceSnippet, ReplaceRange,
/// ApplyDiff changesetFormat=diff, ApplyUnifiedDiff): they compare the file's text before and after an edit.
/// </summary>
internal static class TypeDeclarationEditGuard
{
    /// <summary>Source of the warning <see cref="DescribeMovedToGlobalNamespace"/> returns.</summary>
    public const string NamespaceRemovedFindingSource = "NamespaceRemoved";

    // 10-chain batch E run R2 (2026-11-10): a whole-file oldContent with empty newContent emptied an interface file and no tool could recover it.
    // NOTE: a type that already exists in another file is not pre-checked here; compile validation is what catches the duplicate.
    /// <summary>
    /// Refuses an edit that leaves a .cs file with no type declaration when it had one before (empty, whitespace or only
    /// usings/namespace/comments). Returns the refusal message, or null when the edit may proceed.
    /// </summary>
    [Obsolete("Use NoTypeLeft")]
    public static string? DescribeNoTypeLeft(string path, string before, string after, bool batch, string toolName, ActiveToolSurface? activeToolSurface)
    {
        if (!LeavesNoType(path, before, after))
        {
            return null;
        }

        bool Callable(string tool) => activeToolSurface is null || activeToolSurface.IsCallable(tool);
        var names = TopLevelTypeNames(before);
        var steps = new List<string>();
        var including = names.Count == 1 ? "that type" : "those types";
        if (Callable("DeleteFile")) steps.Add($"To delete the file (this removes the whole file including {including}), use {ToolCallHint.Call("DeleteFile")}.");
        // memberName is optional in Member's schema, so Call adds no placeholder for it: name it explicitly (eval run
        // 20261111-061005-246 followed this hint without memberName twice).
        if (Callable("Member"))
        {
            foreach (var name in names)
            {
                steps.Add($"To remove {name} only, use {ToolCallHint.Call("Member", ("operation", "remove"), ("memberName", name))}.");
            }
        }
        if (Callable("WriteFile")) steps.Add($"To replace the whole file, use {ToolCallHint.Call("WriteFile", ("operation", "ReplaceFile"))}.");

        var message = ComposeNoTypeLeftMessage(path, names, batch, toolName);
        return steps.Count == 0 ? message : message + " " + string.Join(" ", steps);
    }

    /// <summary>
    /// Refuses an edit that leaves a .cs file with no type declaration when it had one before (empty, whitespace or only
    /// usings/namespace/comments). Returns the refusal, carrying a <see cref="NoTypeLeftHint"/>, or null when the edit may proceed.
    /// </summary>
    public static TargetIneligibleException? NoTypeLeft(string path, string before, string after, bool batch, string toolName)
    {
        if (!LeavesNoType(path, before, after))
        {
            return null;
        }

        var names = TopLevelTypeNames(before);
        return new TargetIneligibleException(ComposeNoTypeLeftMessage(path, names, batch, toolName))
        {
            Facts = [new NoTypeLeftHint(path, names)]
        };
    }

    private static bool LeavesNoType(string path, string before, string after)
    {
        static bool HasTypeContent(string text) =>
            CSharpSyntaxTree.ParseText(text).GetRoot().DescendantNodes().Any(node =>
                node is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax or GlobalStatementSyntax);

        return path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && HasTypeContent(before) && !HasTypeContent(after);
    }

    // Top-level declared type names in source order; nested types are skipped (their parent is a type declaration).
    private static List<string> TopLevelTypeNames(string text) =>
        CSharpSyntaxTree.ParseText(text).GetRoot().DescendantNodes()
            .OfType<BaseTypeDeclarationSyntax>()
            .Where(type => type.Parent is not BaseTypeDeclarationSyntax)
            .Select(type => type.Identifier.Text)
            .Distinct(StringComparer.Ordinal)
            .ToList();

    private static string ComposeNoTypeLeftMessage(string path, IReadOnlyList<string> names, bool batch, string toolName)
    {
        var prefix = batch ? $"{toolName} batch: " : $"{toolName}: ";
        var suffix = batch ? "; nothing in the batch was written" : "";
        var declared = names.Count == 0
            ? string.Empty
            : names.Count == 1
                ? $" This file declares {names[0]}; the replaced text contains it."
                : $" This file declares {string.Join(", ", names)}; the replaced text contains all of them.";
        return $"{prefix}this edit would leave '{path}' with no type declaration (the result is empty or only usings/comments) - not applied{suffix}.{declared}";
    }

    /// <summary>
    /// Warning for an edit that moves top-level types of a .cs file from a namespace into the global namespace (for
    /// example by removing the file-scoped namespace line); such an edit is not refused. Null when no type moved.
    /// </summary>
    public static OtherDataItem? DescribeMovedToGlobalNamespace(string path, string before, string after)
    {
        if (!path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // Types and delegates that are not nested in another type, each with whether it sits in the global namespace.
        static List<(string Name, bool Global)> TopLevelDeclarations(string text) =>
            CSharpSyntaxTree.ParseText(text).GetRoot().DescendantNodes()
                .Where(node => node.Parent is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax)
                .Select(node => (Name: node switch
                {
                    BaseTypeDeclarationSyntax type => type.Identifier.Text,
                    DelegateDeclarationSyntax @delegate => @delegate.Identifier.Text,
                    _ => null
                }, Global: node.Parent is CompilationUnitSyntax))
                .Where(declaration => declaration.Name is not null)
                .Select(declaration => (declaration.Name!, declaration.Global))
                .ToList();

        var declaredBefore = TopLevelDeclarations(before);
        var namespacedBefore = declaredBefore.Where(d => !d.Global).Select(d => d.Name).ToHashSet(StringComparer.Ordinal);
        namespacedBefore.ExceptWith(declaredBefore.Where(d => d.Global).Select(d => d.Name));
        var moved = TopLevelDeclarations(after)
            .Where(d => d.Global && namespacedBefore.Contains(d.Name))
            .Select(d => d.Name)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return moved.Count == 0
            ? null
            : new OtherDataItem(NamespaceRemovedFindingSource,
                $"'{path}': after this edit {string.Join(", ", moved)} {(moved.Count == 1 ? "is" : "are")} declared in the global namespace (declared in a namespace before the edit).",
                FindingSeverity.Warning);
    }
}
