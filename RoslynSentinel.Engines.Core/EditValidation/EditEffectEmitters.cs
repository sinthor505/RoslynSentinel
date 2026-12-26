using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Vocabulary;

namespace RoslynSentinel.Engines.Core.EditValidation;

/// <summary>
/// Edit effect emitters (see <see cref="EditEffect"/>). Each returns the hook ValidateAndApplyService runs just before the write
/// chokepoint, so the effect is recorded only for a real apply and committed only if the write stands. Facts are gathered when the
/// emitter is called, before the write, while the committed solution still holds the old declarations.
/// </summary>
public static class EditEffectEmitters
{
    /// <summary>One Added effect per row (see <see cref="MemberEditEffectFacts.DescribeAdded"/>), declared in <paramref name="filePath"/>.</summary>
    public static Action Added(IWorkspaceManager workspaceManager, IReadOnlyList<(string Display, string SimpleName, string? Container)> added, FilePathWrapper filePath)
    {
        var path = EditEffectNames.DisplayPath(filePath.Absolute, workspaceManager.GetSolutionRoot());
        return () =>
        {
            foreach (var (display, simpleName, container) in added)
                OperationContext.Current?.RecordEffect(EditEffectKind.Added, display, null, simpleName, null, container, path);
        };
    }

    /// <summary>A Removed effect for one declaration of <paramref name="filePath"/>, resolved with the call's selectors.</summary>
    public static async Task<Action> RemovedAsync(IWorkspaceManager workspaceManager, FilePathWrapper filePath, string memberName, string? containerName, string? contextSnippet, string? lineBefore, string? lineAfter, CancellationToken cancellationToken, PreferredTarget? preferredTarget = null)
    {
        var committed = await workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var (display, docId, simpleName) = await MemberEditEffectFacts.DescribeExistingAsync(committed, filePath, memberName, containerName, contextSnippet, lineBefore, lineAfter, cancellationToken, preferredTarget);
        var path = EditEffectNames.DisplayPath(filePath.Absolute, workspaceManager.GetSolutionRoot());
        return () => OperationContext.Current?.RecordEffect(EditEffectKind.Removed, display, docId, simpleName, null, null, path);
    }

    /// <summary>
    /// One Moved effect per name declared in <paramref name="filePath"/>: the old container-qualified display name and doc id, the new
    /// container (null when the container did not change or is the global namespace) and the file that declares it after the move (null when unknown).
    /// </summary>
    public static async Task<Action> MovedAsync(IWorkspaceManager workspaceManager, FilePathWrapper filePath, string? containerName, IReadOnlyList<string> memberNames, string? newContainer, string? targetFile, CancellationToken cancellationToken)
    {
        var committed = await workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var moved = new List<(string Display, string? DocId, string SimpleName)>(memberNames.Count);
        foreach (var memberName in memberNames)
        {
            moved.Add(await MemberEditEffectFacts.DescribeExistingAsync(committed, filePath, memberName, containerName, contextSnippet: null, lineBefore: null, lineAfter: null, cancellationToken));
        }

        var newFilePath = targetFile is null ? null : EditEffectNames.DisplayPath(targetFile, workspaceManager.GetSolutionRoot());
        return () =>
        {
            foreach (var (display, docId, simpleName) in moved)
            {
                OperationContext.Current?.RecordEffect(EditEffectKind.Moved, display, docId, simpleName, newName: null, newContainer, newFilePath);
            }
        };
    }

    /// <summary>
    /// One Moved effect per symbol the caller already resolved, each with the file that declares it after the move (null when unknown).
    /// The symbols are the old declarations, so their display names carry the old container.
    /// </summary>
    public static Action Moved(IWorkspaceManager workspaceManager, IReadOnlyList<(ISymbol Symbol, string? TargetFile)> moved, string? newContainer)
    {
        var solutionRoot = workspaceManager.GetSolutionRoot();
        var rows = moved.Select(m => (Display: EditEffectNames.Display(m.Symbol), DocId: m.Symbol.GetDocumentationCommentId(), SimpleName: m.Symbol.Name, NewFile: m.TargetFile is null ? null : EditEffectNames.DisplayPath(m.TargetFile, solutionRoot))).ToList();
        return () =>
        {
            foreach (var (display, docId, simpleName, newFile) in rows)
            {
                OperationContext.Current?.RecordEffect(EditEffectKind.Moved, display, docId, simpleName, newName: null, newContainer, newFile);
            }
        };
    }

    /// <summary>A SignatureChanged effect for one method or constructor, resolved with the call's selectors.</summary>
    public static async Task<Action> SignatureChangedAsync(IWorkspaceManager workspaceManager, FilePathWrapper filePath, string methodName, string? contextSnippet, string? lineBefore, string? lineAfter, bool isConstructor, CancellationToken cancellationToken, string? containerName)
    {
        var committed = await workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var (display, docId, simpleName) = await MemberEditEffectFacts.DescribeExistingAsync(committed, filePath, methodName, containerName: containerName, contextSnippet, lineBefore, lineAfter, cancellationToken);
        // A constructor shares its type's name, so DescribeExistingAsync resolves it to the type: its doc id would name the type, not the constructor.
        var symbolDocId = isConstructor ? null : docId;
        var path = EditEffectNames.DisplayPath(filePath.Absolute, workspaceManager.GetSolutionRoot());
        return () => OperationContext.Current?.RecordEffect(EditEffectKind.SignatureChanged, display, symbolDocId, simpleName, newName: null, newContainer: null, path);
    }

    /// <summary>
    /// The namespace that declares the non-nested type <paramref name="typeName"/> in <paramref name="text"/> (a proposed file text);
    /// null for the global namespace or when the text declares no such type.
    /// </summary>
    public static string? NamespaceOfTopLevelType(string text, string typeName)
    {
        var simple = EditEffectNames.SimpleName(typeName);
        var root = CSharpSyntaxTree.ParseText(text).GetRoot();
        var type = root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>()
            .Where(t => t.Identifier.ValueText == simple && t.Parent is not TypeDeclarationSyntax)
            .FirstInOrderOrDefault();
        if (type is null)
        {
            return null;
        }

        var names = type.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(n => n.Name.ToString()).ToList();
        return names.Count == 0 ? null : string.Join('.', names);
    }
}
