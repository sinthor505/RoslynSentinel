using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.EditValidation;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>
/// Renders <see cref="EditNextStep"/> into the calls that carry out what the rejected edit tried to do, or into the
/// reason no call can be built. Never names a tool that is not callable.
/// </summary>
public sealed class EditNextStepRenderer : FactRenderer<EditNextStep>
{
    /// <summary>Purpose text for a rename call.</summary>
    public const string RenamePurpose = "to rename the symbol and all its uses instead, then redo the rest of your edit.";

    /// <summary>Purpose text for a further rename; the {0} and {1} slots are the old and new name.</summary>
    public const string AlsoRenamePurpose =
        "because the same edit also renames {0} to {1}; one call per rename, members before their containing type (a member's docCommentId contains the type name).";

    /// <summary>Purpose text for the accessibility change that follows a rename; the {0} slot is the new accessibility.</summary>
    public const string AccessibilityAfterRenamePurpose =
        "after the rename, because the edit also makes it {0} (use the new path if the rename moved the file).";

    /// <summary>Purpose text for the accessibility change that replaces a rejected accessibility edit.</summary>
    public const string AccessibilityPurpose = "to set the accessibility with the callers checked.";

    /// <summary>Purpose text for deleting the file that already declares the new type name.</summary>
    public const string DeletePurpose =
        "if this file is the superseded copy that already declares the new name; make this change in the same step.";

    /// <summary>Caveat for a parameter-list change; the {0}, {1} slots are the file path and method name.</summary>
    public const string ChangeSignatureCaveat =
        "ChangeSignature (filePath: {0}, methodName: {1}) changes the parameter list and updates the callers; no ready call, because its parameters list is not known here.";

    /// <summary>Caveat for a parameter-list change when only MethodSignature is callable; same slots.</summary>
    public const string MethodSignatureCaveat =
        "MethodSignature (filePath: {0}, methodName: {1}) adds or removes a parameter and updates the callers; no ready call, because the parameters to add or remove are not known here.";

    /// <summary>Caveat for every case without a ready call.</summary>
    public const string BatchCaveat =
        "No ready call: one ReplaceSnippet call with batchEdits can carry this edit and every affected file (one item per file, each with its own filePath).";

    /// <summary>Pending reason for a member renamed onto a name its container already declares.</summary>
    public const string TakenMemberPendingReason =
        "a member renamed onto a name its container already declares has no ready call: the new name is a choice";

    private const string FilePathPlaceholder = "<filePath>";

    private const string NewNamePlaceholder = "<newName>";

    /// <summary>One sample per key.</summary>
    protected override IReadOnlyList<EditNextStep> SampleFacts =>
    [
        new(EditNextStepKey.RenameBreaksUses, "Shop.Order", "Total", "Sum", ProjectName: "Shop", DocCommentId: "M:Shop.Order.Total"),
        new(EditNextStepKey.RenameOntoTakenType, "Shop", "Order", "Invoice", TakenInFile: "Invoice.cs"),
        new(EditNextStepKey.RenameOntoTakenMember, "Shop.Order", "Total", "Sum"),
        new(EditNextStepKey.SignatureParametersChanged, "Shop.Order", "Total", DeclarationFile: "Order.cs", SignatureToolsFit: true),
        new(EditNextStepKey.SignatureRetyped, "Shop.Order", "Total", DeclarationFile: "Order.cs"),
        new(EditNextStepKey.AccessibilityChanged, "Shop.Order", "Total", OldAccessibilityOrSignature: "public", DeclarationFile: "Order.cs"),
        new(EditNextStepKey.Removed, "Shop.Order", "Total"),
        new(EditNextStepKey.Unapplied, string.Empty, "Total"),
        new(EditNextStepKey.Local, "Order.Total", "sum", "total"),
        new(EditNextStepKey.Unverified, "Shop.Order", "Total", "Sum", DeclarationFile: "Order.cs"),
    ];

    /// <summary>Renders the calls for the fact's key, then the further renames of the same edit.</summary>
    /// <param name="fact">The next-step fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(EditNextStep fact, RenderContext context)
    {
        var hints = new List<ResponseHint>();
        var primary = PrimaryHint(fact, context);
        if (primary is not null)
        {
            hints.Add(primary);

            // The rename keeps the old accessibility, so the change to it is a second call.
            if (primary.Tool == RenameSymbolCallArgs.ToolName && fact.NewAccessibility is not null
                && AccessibilityHint(
                    context,
                    string.Format(AccessibilityAfterRenamePurpose, fact.NewAccessibility),
                    fact,
                    fact.NewName ?? NewNamePlaceholder,
                    fact.NewAccessibility) is { } followUp)
            {
                hints.Add(followUp);
            }
        }
        else if (fact.Key != EditNextStepKey.RenameOntoTakenMember && context.IsCallable(ReplaceSnippetCallArgs.ToolName))
        {
            hints.Add(new ResponseHint(ResponseHintKind.Caveat, BatchCaveat));
        }

        foreach (var rename in fact.AlsoRenamed ?? [])
        {
            var hint = RenameHint(
                context,
                string.Format(AlsoRenamePurpose, rename.OldName, rename.NewName),
                rename.OldName,
                rename.NewName,
                rename.ProjectName,
                rename.DocCommentId,
                filePath: null);
            if (hint is not null)
            {
                hints.Add(hint);
            }
        }

        if (hints.Count == 0 && fact.Key == EditNextStepKey.RenameOntoTakenMember)
        {
            NextSteps.Pending(context, TakenMemberPendingReason);
        }

        return hints;
    }

    // The hint for the key's own route; null when the key has no route or the route's tool is not callable.
    private static ResponseHint? PrimaryHint(EditNextStep fact, RenderContext context) => fact.Key switch
    {
        EditNextStepKey.RenameBreaksUses => PrimaryRenameHint(fact, context),
        EditNextStepKey.Unverified when !string.IsNullOrEmpty(fact.NewName) && fact.TakenInFile is null => PrimaryRenameHint(fact, context),
        EditNextStepKey.RenameOntoTakenType => CallBuilder.Call(
            context, DeletePurpose, DeleteFileCallArgs.FilePath(fact.TakenInFile ?? FilePathPlaceholder)),
        EditNextStepKey.SignatureParametersChanged when fact.SignatureToolsFit => SignatureHint(fact, context),
        EditNextStepKey.AccessibilityChanged => AccessibilityHint(
            context, AccessibilityPurpose, fact, fact.OldName, fact.OldAccessibilityOrSignature ?? "public"),
        _ => null,
    };

    private static ResponseHint? PrimaryRenameHint(EditNextStep fact, RenderContext context) => RenameHint(
        context,
        RenamePurpose,
        fact.OldName,
        fact.NewName ?? NewNamePlaceholder,
        fact.ProjectName,
        fact.DocCommentId,
        fact.DeclarationFile);

    // RenameSymbol takes exactly one selector: projectName + docCommentId, or filePath + contextSnippet + symbolName.
    private static ResponseHint? RenameHint(
        RenderContext context,
        string purpose,
        string oldName,
        string newName,
        string? projectName,
        string? docCommentId,
        string? filePath)
        => !string.IsNullOrEmpty(projectName) && !string.IsNullOrEmpty(docCommentId)
            ? CallBuilder.Call(
                context,
                purpose,
                RenameSymbolCallArgs.ProjectName(projectName),
                RenameSymbolCallArgs.DocCommentId(docCommentId),
                RenameSymbolCallArgs.NewName(newName))
            : CallBuilder.Call(
                context,
                purpose,
                RenameSymbolCallArgs.FilePath(filePath ?? FilePathPlaceholder),
                RenameSymbolCallArgs.ContextSnippet($"<the line that declares {oldName}>"),
                RenameSymbolCallArgs.SymbolName(oldName),
                RenameSymbolCallArgs.NewName(newName));

    // ChangeSignature needs the new parameter list, which no call argument can carry, so both routes state the inputs instead.
    private static ResponseHint? SignatureHint(EditNextStep fact, RenderContext context)
    {
        var template = context.IsCallable(ChangeSignatureCallArgs.ToolName) ? ChangeSignatureCaveat
            : context.IsCallable("MethodSignature") ? MethodSignatureCaveat
            : null;
        return template is null
            ? null
            : new ResponseHint(ResponseHintKind.Caveat, string.Format(template, fact.DeclarationFile ?? FilePathPlaceholder, fact.OldName));
    }

    private static ResponseHint? AccessibilityHint(
        RenderContext context, string purpose, EditNextStep fact, string targetName, string accessibility)
        => CallBuilder.Call(
            context,
            purpose,
            ChangeAccessibilityCallArgs.FilePath(fact.DeclarationFile ?? FilePathPlaceholder),
            ChangeAccessibilityCallArgs.TargetName(targetName),
            ChangeAccessibilityCallArgs.Accessibility(accessibility));
}
