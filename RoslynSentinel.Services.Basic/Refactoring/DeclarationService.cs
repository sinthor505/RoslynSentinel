using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ToolVocabulary;

namespace RoslynSentinel.Services.Basic.Refactoring;

/// <summary>
/// Changes a declaration's modifier, accessibility, attribute or base type behind a closed <see cref="DeclarationOperation"/>
/// enum: validates that only the params of the chosen operation are supplied, then delegates to the same public methods the
/// four original tools use (<see cref="RefactoringStructuralService"/> and <see cref="RefactoringSignatureService.ChangeAccessibility"/>).
/// An invalid combination throws <see cref="InvalidArgumentException"/>.
/// </summary>
public class DeclarationService
{
    private readonly RefactoringStructuralService _structural;
    private readonly RefactoringSignatureService _signature;

    public DeclarationService(RefactoringStructuralService structural, RefactoringSignatureService signature)
    {
        _structural = structural;
        _signature = signature;
    }

    public Task<AppliedChangeSummary> Declaration(
        ToolCallReason reason,
        DeclarationOperation operation,
        string? filePath,
        string? targetName,
        NonAccessibilityModifier? modifier,
        DeclarationAction? action,
        AccessibilityLevel? accessibility,
        string? existingAttribute,
        string? newAttribute,
        string? typeName,
        string? baseTypeName,
        string? contextSnippet,
        string? lineBefore,
        string? lineAfter,
        List<ModifierEdit>? modifierBatchEdits,
        List<AttributeEdit>? attributeBatchEdits,
        List<BaseTypeEdit>? baseTypeBatchEdits,
        bool dryRun,
        bool returnDiff,
        CancellationToken ct)
    {
        // Hardcoded: autoStage is hidden from the schema until the server has a real staging mode.
        bool autoStage = true;
        switch (operation)
        {
            case DeclarationOperation.modifier:
                {
                    RejectForeignParams("modifier", ("accessibility", accessibility.HasValue), ("existingAttribute", existingAttribute is not null),
                        ("newAttribute", newAttribute is not null), ("typeName", typeName is not null), ("baseTypeName", baseTypeName is not null),
                        ("attributeBatchEdits", attributeBatchEdits is not null), ("baseTypeBatchEdits", baseTypeBatchEdits is not null));

                    if (!TryToAddRemove(action, out var addRemove))
                    {
                        throw InvalidArgument("action 'replace' is only valid for operation 'attribute'; operation 'modifier' takes add or remove.");
                    }

                    return _structural.ModifyModifier(reason, filePath, targetName, modifier, addRemove, contextSnippet, lineBefore, lineAfter, modifierBatchEdits, autoStage, dryRun, returnDiff, ct);
                }

            case DeclarationOperation.accessibility:
                {
                    RejectForeignParams("accessibility", ("modifier", modifier.HasValue), ("action", action.HasValue), ("modifierBatchEdits", modifierBatchEdits is not null),
                        ("existingAttribute", existingAttribute is not null), ("newAttribute", newAttribute is not null), ("typeName", typeName is not null),
                        ("baseTypeName", baseTypeName is not null), ("attributeBatchEdits", attributeBatchEdits is not null), ("baseTypeBatchEdits", baseTypeBatchEdits is not null));

                    if (filePath is null || string.IsNullOrEmpty(targetName) || !accessibility.HasValue)
                    {
                        throw InvalidArgument("operation 'accessibility' requires 'filePath', 'targetName' and 'accessibility'.");
                    }

                    return _signature.ChangeAccessibility(reason, filePath, targetName, accessibility.Value, contextSnippet, lineBefore, lineAfter, autoStage, dryRun, returnDiff, ct);
                }

            case DeclarationOperation.attribute:
                {
                    RejectForeignParams("attribute", ("modifier", modifier.HasValue), ("accessibility", accessibility.HasValue), ("modifierBatchEdits", modifierBatchEdits is not null),
                        ("typeName", typeName is not null), ("baseTypeName", baseTypeName is not null), ("baseTypeBatchEdits", baseTypeBatchEdits is not null));

                    bool hasSingular = filePath is not null || !string.IsNullOrEmpty(targetName) || !string.IsNullOrEmpty(existingAttribute) || action.HasValue;
                    if (hasSingular && attributeBatchEdits is not null)
                    {
                        throw InvalidArgument("operation 'attribute' takes either filePath/targetName/existingAttribute/action or 'attributeBatchEdits', not both.");
                    }

                    if (attributeBatchEdits is { Count: 0 })
                    {
                        throw InvalidArgument("operation 'attribute': 'attributeBatchEdits' was supplied but is empty.");
                    }

                    if (attributeBatchEdits is null && (filePath is null || string.IsNullOrEmpty(targetName) || string.IsNullOrEmpty(existingAttribute) || !action.HasValue))
                    {
                        throw InvalidArgument("operation 'attribute' requires 'filePath', 'targetName', 'existingAttribute' and 'action' (plus 'newAttribute' for replace), unless 'attributeBatchEdits' is supplied instead.");
                    }

                    return _structural.ModifyAttribute(reason, filePath, targetName, existingAttribute, ToAttributeAction(action), newAttribute, null, contextSnippet, lineBefore, lineAfter, attributeBatchEdits, autoStage, dryRun, returnDiff, ct);
                }

            case DeclarationOperation.baseType:
                {
                    RejectForeignParams("baseType", ("modifier", modifier.HasValue), ("accessibility", accessibility.HasValue), ("targetName", targetName is not null),
                        ("existingAttribute", existingAttribute is not null), ("newAttribute", newAttribute is not null), ("modifierBatchEdits", modifierBatchEdits is not null), ("attributeBatchEdits", attributeBatchEdits is not null));

                    if (!TryToAddRemove(action, out var addRemove))
                    {
                        throw InvalidArgument("action 'replace' is only valid for operation 'attribute'; operation 'baseType' takes add or remove.");
                    }

                    bool hasSingular = filePath is not null || !string.IsNullOrEmpty(typeName) || !string.IsNullOrEmpty(baseTypeName) || action.HasValue;
                    if (hasSingular && baseTypeBatchEdits is not null)
                    {
                        throw InvalidArgument("operation 'baseType' takes either filePath/typeName/baseTypeName/action or 'baseTypeBatchEdits', not both.");
                    }

                    if (baseTypeBatchEdits is { Count: 0 })
                    {
                        throw InvalidArgument("operation 'baseType': 'baseTypeBatchEdits' was supplied but is empty.");
                    }

                    if (baseTypeBatchEdits is null && (filePath is null || string.IsNullOrEmpty(typeName) || string.IsNullOrEmpty(baseTypeName) || !addRemove.HasValue))
                    {
                        throw InvalidArgument("operation 'baseType' requires 'filePath', 'typeName', 'baseTypeName' and 'action', unless 'baseTypeBatchEdits' is supplied instead.");
                    }

                    return _structural.ModifyBaseType(reason, filePath, typeName, baseTypeName, addRemove, contextSnippet, lineBefore, lineAfter, baseTypeBatchEdits, autoStage, dryRun, returnDiff, ct);
                }

            default:
                throw InvalidArgument($"Unhandled operation '{operation}'. Valid values: {string.Join(", ", Enum.GetNames<DeclarationOperation>())}.");
        }
    }

    // add/remove map one-to-one onto AddRemoveAction; replace has no equivalent there (attribute only).
    private static bool TryToAddRemove(DeclarationAction? action, out AddRemoveAction? addRemove)
    {
        addRemove = action switch
        {
            DeclarationAction.add => AddRemoveAction.add,
            DeclarationAction.remove => AddRemoveAction.remove,
            _ => null,
        };
        return action != DeclarationAction.replace;
    }

    private static AttributeModifyAction? ToAttributeAction(DeclarationAction? action) => action switch
    {
        DeclarationAction.add => AttributeModifyAction.add,
        DeclarationAction.remove => AttributeModifyAction.remove,
        DeclarationAction.replace => AttributeModifyAction.replace,
        _ => null,
    };

    // Names every supplied param that belongs to another operation, so a wrong subset fails before delegation.
    private static void RejectForeignParams(string operationName, params (string Name, bool Present)[] foreign)
    {
        var present = foreign.Where(p => p.Present).Select(p => $"'{p.Name}'").ToList();
        if (present.Count > 0)
        {
            throw InvalidArgument($"operation '{operationName}' does not take {string.Join(", ", present)}; see the 'operation' description for the params each operation takes.");
        }
    }

    // The "Declaration: " prefix is part of the wire text the tool has always returned for these refusals.
    private static InvalidArgumentException InvalidArgument(string message) => new($"Declaration: {message}");
}
