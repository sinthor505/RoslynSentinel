using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Engines.Core.Vocabulary;

namespace RoslynSentinel.Engines.Basic.DeclarationEdit;

/// <summary>Edits base types.</summary>
public class BaseTypeEditEngine
{
    private readonly IWorkspaceManager _workspaceManager;

    public BaseTypeEditEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    public async Task<DocumentEditResult> AddBaseTypeAsync(FilePathWrapper filePath, string typeName, string baseTypeName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Syntax root not found.");
        }

        var sourceText = await document.GetTextAsync(cancellationToken);
        BaseTypeDeclarationSyntax? container = null;
        var typeCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, typeName, cancellationToken)
            .Where(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum)
            .ToList();
        container = SyntaxTargetResolver.ResolveBySnippetOrThrow(typeCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode))?.Node as BaseTypeDeclarationSyntax;

        if (container == null)
        {
            throw MemberRefactoringNotFound.Type(typeName, root, filePath.ToString());
        }

        // Idempotency check
        if (BaseTypeTextEditBuilder.IsAlreadyListed((await document.GetSemanticModelAsync(cancellationToken))!, container, baseTypeName))
        {
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                FilePath = filePath,
                Message = "// Cannot edit: base type already exists.",
                UpdatedText = root!.ToFullString()
            };
        }

        var baseType = SyntaxFactory.SimpleBaseType(SyntaxFactory.ParseTypeName(baseTypeName));
        var newContainer = container.AddBaseListTypes(baseType);
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root!, container, newContainer, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }

    public async Task<DocumentEditResult> RemoveBaseTypeAsync(FilePathWrapper filePath, string typeName, string baseTypeName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Syntax root not found.");
        }

        var sourceText = await document.GetTextAsync(cancellationToken);
        BaseTypeDeclarationSyntax? container = null;
        var typeCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, typeName, cancellationToken)
            .Where(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum)
            .ToList();
        container = SyntaxTargetResolver.ResolveBySnippetOrThrow(typeCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode))?.Node as BaseTypeDeclarationSyntax;

        if (container == null)
        {
            throw MemberRefactoringNotFound.Type(typeName, root, filePath.ToString());
        }

        if (container.BaseList == null)
        {
            var noBaseList = MemberRefactoringNotFound.BaseTypeMessage(baseTypeName, typeName, container);
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                FilePath = filePath,
                Message = noBaseList.Message,
                Facts = noBaseList.Facts,
                UpdatedText = root.ToFullString()
            };
        }

        var matches = BaseTypeTextEditBuilder.FindMatches(container.BaseList, baseTypeName);
        var remaining = container.BaseList.Types.Where(t => !matches.Contains(t)).ToList();
        if (remaining.Count == container.BaseList.Types.Count)
        {
            var miss = MemberRefactoringNotFound.BaseTypeMessage(baseTypeName, typeName, container);
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                FilePath = filePath,
                Message = miss.Message,
                Facts = miss.Facts,
                UpdatedText = root.ToFullString()
            };
        }

        var newContainer = remaining.Count == 0 ? container.WithBaseList(null) : container.WithBaseList(container.BaseList.WithTypes(SyntaxFactory.SeparatedList(remaining)));
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root!, container, newContainer, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }

    /// <summary>
    /// Batch form of <see cref="AddBaseTypeAsync"/>/<see cref="RemoveBaseTypeAsync"/>: same execution
    /// model as <see cref="ModifierEditEngine.ApplyModifierBatchAsync"/>. Resolve every edit's type target via <see cref="SyntaxTargetResolver"/>
    /// against ONE original root, reject same-node collisions, then apply all edits as text spans
    /// against the original text via <see cref="AttributeTextEditBuilder.TryApply"/> (so a nested type and its containing
    /// type compose); overlapping spans are rejected with a message naming both edits. AppliedEditIndexes lists the edits applied.
    /// </summary>
    public async Task<DocumentEditResult> ApplyBaseTypeBatchAsync(FilePathWrapper filePath, IReadOnlyList<BaseTypeBatchItem> edits, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new InvalidArgumentException("Cannot edit: syntax root not found.");
        }

        var failures = new List<BatchEditFailure>();
        var resolvedTargets = new Dictionary<int, BaseTypeDeclarationSyntax>();
        foreach (var edit in edits)
        {
            try
            {
                var typeCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, edit.TypeName, cancellationToken)
                    .Where(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum)
                    .ToList();
                var container = SyntaxTargetResolver.ResolveBySnippetOrThrow(typeCandidates, sourceText, edit.ContextSnippet, edit.LineBefore, edit.LineAfter,
                    (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode))?.Node as BaseTypeDeclarationSyntax;
                if (container == null)
                {
                    var detail = MemberRefactoringNotFound.BatchDetail(edit.Index, edit.TypeName, "type", "typeName", MemberRefactoringNotFound.TypeNames(root), filePath.ToString());
                    failures.Add(new BatchEditFailure(edit.Index, edit.TypeName, FailureCode.NotFound, detail.Message) { Facts = detail.Facts });
                    continue;
                }
                resolvedTargets[edit.Index] = container;
            }
            catch (SentinelException ex)
            {
                failures.Add(new BatchEditFailure(edit.Index, edit.TypeName, ex.ErrorCode, $"batchEdits[{edit.Index}] ({edit.TypeName}): {ex.Message}") { Facts = ex.Facts });
            }
        }

        if (failures.Count > 0)
        {
            throw new BatchEditException(string.Join("\n", failures.Select(f => f.Message)), failures);
        }

        var seen = new Dictionary<BaseTypeDeclarationSyntax, int>();
        foreach (var kvp in resolvedTargets)
        {
            if (seen.TryGetValue(kvp.Value, out var firstIndex))
            {
                var laterTargetName = edits.FirstInOrder(e => e.Index == kvp.Key).TypeName;
                failures.Add(new BatchEditFailure(kvp.Key, laterTargetName, FailureCode.InvalidArgument, $"batchEdits[{firstIndex}] and batchEdits[{kvp.Key}] both resolve to the same target in '{filePath}'. Split these into separate calls."));
            }
            else
            {
                seen[kvp.Value] = kvp.Key;
            }
        }

        if (failures.Count > 0)
        {
            throw new BatchEditException(string.Join("\n", failures.Select(f => f.Message)), failures);
        }

        // Text-span edits against the ORIGINAL text (same approach as ApplyAttributeBatchAsync). Folding ReplaceNode over
        // type nodes silently dropped a nested type's edit when its containing type was also edited, because the
        // replacement of an ancestor discards the descendant's pending replacement.
        var textEdits = new List<AttributeTextEditBuilder.TextEdit>();
        var appliedIndexes = new List<int>();
        foreach (var edit in edits)
        {
            var container = resolvedTargets[edit.Index];
            if (edit.Action == AddRemoveAction.add)
            {
                if (BaseTypeTextEditBuilder.IsAlreadyListed((await document.GetSemanticModelAsync(cancellationToken))!, container, edit.BaseTypeName))
                {
                    failures.Add(new BatchEditFailure(edit.Index, edit.TypeName, FailureCode.InvalidArgument, $"batchEdits[{edit.Index}] ({edit.TypeName}): base type already exists."));
                    continue;
                }
                textEdits.Add(BaseTypeTextEditBuilder.BuildAddEdit(edit.Index, container, edit.BaseTypeName));
                appliedIndexes.Add(edit.Index);
            }
            else
            {
                var removeEdit = BaseTypeTextEditBuilder.BuildRemoveEdit(edit.Index, container, edit.BaseTypeName);
                if (removeEdit is null)
                {
                    failures.Add(new BatchEditFailure(edit.Index, edit.TypeName, FailureCode.InvalidArgument, $"batchEdits[{edit.Index}] ({edit.TypeName}): base type '{edit.BaseTypeName}' not found."));
                    continue;
                }
                textEdits.Add(removeEdit.Value);
                appliedIndexes.Add(edit.Index);
            }
        }

        if (failures.Count > 0)
        {
            throw new BatchEditException(string.Join("\n", failures.Select(f => f.Message)), failures);
        }

        var updatedText = AttributeTextEditBuilder.TryApply(sourceText, textEdits, out var overlapError);
        if (updatedText is null)
        {
            var overlap = new BatchEditFailure(-1, filePath.ToString(), FailureCode.InvalidArgument, overlapError ?? "Edits change overlapping source text. Split these into separate calls.");
            throw new BatchEditException(overlap.Message, new List<BatchEditFailure> { overlap });
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = updatedText,
            AppliedEditIndexes = appliedIndexes
        };
    }
}
