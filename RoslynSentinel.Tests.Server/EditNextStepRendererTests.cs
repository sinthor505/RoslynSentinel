using System;
using System.Collections.Generic;
using System.Linq;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.EditValidation;
using RoslynSentinel.Rendering;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class EditNextStepRendererTests
{
    private static readonly string RenameTool = RenameSymbolCallArgs.ToolName;

    private static readonly string AccessibilityTool = ChangeAccessibilityCallArgs.ToolName;

    private static readonly string DeleteTool = DeleteFileCallArgs.ToolName;

    private static readonly string ChangeSignatureTool = ChangeSignatureCallArgs.ToolName;

    private static readonly string ReplaceSnippetTool = ReplaceSnippetCallArgs.ToolName;

    private const string MethodSignatureTool = "MethodSignature";

    // Caveats carry no Tool, so a caveat is matched on its kind alone; the signature and batch caveats are told apart by their text naming a tool.
    private static readonly (ResponseHintKind Kind, string? Tool) Caveat = (ResponseHintKind.Caveat, null);

    private static readonly (ResponseHintKind Kind, string? Tool)[] NoHints = [];

    [TestCaseSource(nameof(RouteRows))]
    public void Render_RouteRows_RendersExpectedHintSequence(
        EditNextStep fact, string[] callableTools, (ResponseHintKind Kind, string? Tool)[] expected)
    {
        IFactRenderer renderer = new EditNextStepRenderer();

        var hints = renderer.Render(fact, Context(callableTools));

        Assert.That(hints.Select(hint => (hint.Kind, hint.Tool)).ToArray(), Is.EqualTo(expected));
    }

    [Test]
    public void RenameBreaksUses_WithHandle_CarriesProjectDocCommentAndNewName()
    {
        IFactRenderer renderer = new EditNextStepRenderer();
        var fact = new EditNextStep(EditNextStepKey.RenameBreaksUses, "Shop.Order", "Total", "Sum", ProjectName: "Shop", DocCommentId: "M:Shop.Order.Total");

        var hints = renderer.Render(fact, Context(RenameTool));

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Tool, Is.EqualTo(RenameTool));
        Assert.That(hints[0].Arguments, Is.EqualTo(new Dictionary<string, string>
        {
            ["projectName"] = "Shop",
            ["docCommentId"] = "M:Shop.Order.Total",
            ["newName"] = "Sum",
        }));
    }

    [Test]
    public void RenameBreaksUses_WithoutHandle_CarriesFilePathSymbolNameAndNewName()
    {
        IFactRenderer renderer = new EditNextStepRenderer();
        var fact = new EditNextStep(EditNextStepKey.RenameBreaksUses, "Shop.Order", "Total", "Sum", DeclarationFile: "Order.cs");

        var hints = renderer.Render(fact, Context(RenameTool));

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Tool, Is.EqualTo(RenameTool));
        var arguments = hints[0].Arguments!;
        Assert.That(arguments, Has.Count.EqualTo(4));
        Assert.That(arguments["filePath"], Is.EqualTo("Order.cs"));
        Assert.That(arguments["symbolName"], Is.EqualTo("Total"));
        Assert.That(arguments["newName"], Is.EqualTo("Sum"));
        Assert.That(arguments["contextSnippet"], Is.Not.Empty);
    }

    [Test]
    public void RenameBreaksUses_WithNewAccessibility_FollowUpNamesRenamedTargetAndAccessibility()
    {
        IFactRenderer renderer = new EditNextStepRenderer();
        var fact = new EditNextStep(
            EditNextStepKey.RenameBreaksUses, "Shop.Order", "Total", "Sum", NewAccessibility: "internal",
            ProjectName: "Shop", DocCommentId: "M:Shop.Order.Total", DeclarationFile: "Order.cs");

        var hints = renderer.Render(fact, Context(RenameTool, AccessibilityTool));

        Assert.That(hints, Has.Count.EqualTo(2));
        Assert.That(hints[1].Tool, Is.EqualTo(AccessibilityTool));
        Assert.That(hints[1].Arguments, Is.EqualTo(new Dictionary<string, string>
        {
            ["filePath"] = "Order.cs",
            ["targetName"] = "Sum",
            ["accessibility"] = "internal",
        }));
    }

    [Test]
    public void RenameBreaksUses_AlsoRenamed_CarriesThatRenamesHandleAndNames()
    {
        IFactRenderer renderer = new EditNextStepRenderer();
        var fact = new EditNextStep(
            EditNextStepKey.RenameBreaksUses, "Shop.Order", "Total", "Sum", ProjectName: "Shop", DocCommentId: "M:Shop.Order.Total",
            AlsoRenamed: new[] { new EditRename("Discount", "Rebate", "Shop", "P:Shop.Order.Discount") });

        var hints = renderer.Render(fact, Context(RenameTool));

        Assert.That(hints, Has.Count.EqualTo(2));
        Assert.That(hints[1].Tool, Is.EqualTo(RenameTool));
        Assert.That(hints[1].Arguments, Is.EqualTo(new Dictionary<string, string>
        {
            ["projectName"] = "Shop",
            ["docCommentId"] = "P:Shop.Order.Discount",
            ["newName"] = "Rebate",
        }));
    }

    [Test]
    public void RenameOntoTakenType_DeleteFileNamesTakenFile()
    {
        IFactRenderer renderer = new EditNextStepRenderer();
        var fact = new EditNextStep(EditNextStepKey.RenameOntoTakenType, "Shop", "Order", "Invoice", TakenInFile: "Invoice.cs");

        var hints = renderer.Render(fact, Context(DeleteTool));

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Tool, Is.EqualTo(DeleteTool));
        Assert.That(hints[0].Arguments, Is.EqualTo(new Dictionary<string, string> { ["filePath"] = "Invoice.cs" }));
    }

    [Test]
    public void AccessibilityChanged_ChangeAccessibilityNamesOldNameAndAccessibility()
    {
        IFactRenderer renderer = new EditNextStepRenderer();
        var fact = new EditNextStep(
            EditNextStepKey.AccessibilityChanged, "Shop.Order", "Total", OldAccessibilityOrSignature: "internal", DeclarationFile: "Order.cs");

        var hints = renderer.Render(fact, Context(AccessibilityTool));

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Tool, Is.EqualTo(AccessibilityTool));
        Assert.That(hints[0].Arguments, Is.EqualTo(new Dictionary<string, string>
        {
            ["filePath"] = "Order.cs",
            ["targetName"] = "Total",
            ["accessibility"] = "internal",
        }));
    }

    [Test]
    public void AccessibilityChanged_NoOldAccessibility_DefaultsToPublic()
    {
        IFactRenderer renderer = new EditNextStepRenderer();
        var fact = new EditNextStep(EditNextStepKey.AccessibilityChanged, "Shop.Order", "Total", DeclarationFile: "Order.cs");

        var hints = renderer.Render(fact, Context(AccessibilityTool));

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Arguments!["accessibility"], Is.EqualTo("public"));
    }

    [Test]
    public void SignatureParametersChanged_ChangeSignatureCallable_CaveatNamesChangeSignature()
    {
        IFactRenderer renderer = new EditNextStepRenderer();
        var fact = new EditNextStep(
            EditNextStepKey.SignatureParametersChanged, "Shop.Order", "Total", DeclarationFile: "Order.cs", SignatureToolsFit: true);

        var hints = renderer.Render(fact, Context(ChangeSignatureTool));

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Kind, Is.EqualTo(ResponseHintKind.Caveat));
        Assert.That(hints[0].Tool, Is.Null);
        Assert.That(hints[0].Text, Does.Contain(ChangeSignatureTool));
    }

    [Test]
    public void SignatureParametersChanged_OnlyMethodSignatureCallable_CaveatNamesMethodSignature()
    {
        IFactRenderer renderer = new EditNextStepRenderer();
        var fact = new EditNextStep(
            EditNextStepKey.SignatureParametersChanged, "Shop.Order", "Total", DeclarationFile: "Order.cs", SignatureToolsFit: true);

        var hints = renderer.Render(fact, Context(MethodSignatureTool));

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Kind, Is.EqualTo(ResponseHintKind.Caveat));
        Assert.That(hints[0].Text, Does.Contain(MethodSignatureTool));
        Assert.That(hints[0].Text, Does.Not.Contain(ChangeSignatureTool));
    }

    [Test]
    public void RenameBreaksUses_ReplaceSnippetOnly_BatchCaveatNamesReplaceSnippet()
    {
        IFactRenderer renderer = new EditNextStepRenderer();
        var fact = new EditNextStep(EditNextStepKey.RenameBreaksUses, "Shop.Order", "Total", "Sum", ProjectName: "Shop", DocCommentId: "M:Shop.Order.Total");

        var hints = renderer.Render(fact, Context(ReplaceSnippetTool));

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Kind, Is.EqualTo(ResponseHintKind.Caveat));
        Assert.That(hints[0].Tool, Is.Null);
        Assert.That(hints[0].Text, Does.Contain(ReplaceSnippetTool));
    }

    [Test]
    public void Render_NothingCallable_RendersNoHintForAnySample()
    {
        IFactRenderer renderer = new EditNextStepRenderer();

        var hints = renderer.Samples.SelectMany(sample => renderer.Render(sample, Context())).ToList();

        Assert.That(hints, Is.Empty);
    }

    private static IEnumerable<TestCaseData> RouteRows()
    {
        yield return new TestCaseData(
                new EditNextStep(EditNextStepKey.RenameBreaksUses, "Shop.Order", "Total", "Sum", ProjectName: "Shop", DocCommentId: "M:Shop.Order.Total"),
                new[] { RenameTool },
                new[] { Call(RenameTool) })
            .SetName("RenameBreaksUses_RenameCallable_RendersRenameCall");

        yield return new TestCaseData(
                new EditNextStep(EditNextStepKey.RenameBreaksUses, "Shop.Order", "Total", "Sum", ProjectName: "Shop", DocCommentId: "M:Shop.Order.Total"),
                new[] { ReplaceSnippetTool },
                new[] { Caveat })
            .SetName("RenameBreaksUses_RenameNotCallable_RendersBatchCaveatOnly");

        yield return new TestCaseData(
                new EditNextStep(EditNextStepKey.RenameBreaksUses, "Shop.Order", "Total", "Sum", NewAccessibility: "internal", ProjectName: "Shop", DocCommentId: "M:Shop.Order.Total"),
                new[] { RenameTool, AccessibilityTool },
                new[] { Call(RenameTool), Call(AccessibilityTool) })
            .SetName("RenameBreaksUses_RenameAndAccessibilityCallable_RendersBothCalls");

        yield return new TestCaseData(
                new EditNextStep(EditNextStepKey.RenameBreaksUses, "Shop.Order", "Total", "Sum", NewAccessibility: "internal", ProjectName: "Shop", DocCommentId: "M:Shop.Order.Total"),
                new[] { RenameTool },
                new[] { Call(RenameTool) })
            .SetName("RenameBreaksUses_AccessibilityNotCallable_OmitsFollowUp");

        yield return new TestCaseData(
                new EditNextStep(
                    EditNextStepKey.RenameBreaksUses, "Shop.Order", "Total", "Sum", ProjectName: "Shop", DocCommentId: "M:Shop.Order.Total",
                    AlsoRenamed: new[] { new EditRename("Discount", "Rebate", "Shop", "P:Shop.Order.Discount") }),
                new[] { RenameTool },
                new[] { Call(RenameTool), Call(RenameTool) })
            .SetName("RenameBreaksUses_RenameCallable_AlsoRenamedAddsOneRenameCall");

        yield return new TestCaseData(
                new EditNextStep(
                    EditNextStepKey.RenameBreaksUses, "Shop.Order", "Total", "Sum", ProjectName: "Shop", DocCommentId: "M:Shop.Order.Total",
                    AlsoRenamed: new[] { new EditRename("Discount", "Rebate", "Shop", "P:Shop.Order.Discount") }),
                new[] { ReplaceSnippetTool },
                new[] { Caveat })
            .SetName("RenameBreaksUses_RenameNotCallable_AlsoRenamedAddsNoCall");

        yield return new TestCaseData(
                new EditNextStep(EditNextStepKey.Unverified, "Shop.Order", "Total", "Sum", DeclarationFile: "Order.cs"),
                new[] { RenameTool },
                new[] { Call(RenameTool) })
            .SetName("Unverified_RenameCallableWithNewName_RendersRenameCall");

        yield return new TestCaseData(
                new EditNextStep(EditNextStepKey.Unverified, "Shop.Order", "Total", "Sum", DeclarationFile: "Order.cs"),
                new[] { ReplaceSnippetTool },
                new[] { Caveat })
            .SetName("Unverified_RenameNotCallable_RendersBatchCaveatOnly");

        yield return new TestCaseData(
                new EditNextStep(EditNextStepKey.Unverified, "Shop.Order", "Total", DeclarationFile: "Order.cs"),
                new[] { RenameTool, ReplaceSnippetTool },
                new[] { Caveat })
            .SetName("Unverified_NoNewName_RendersBatchCaveatOnlyEvenWhenRenameCallable");

        yield return new TestCaseData(
                new EditNextStep(EditNextStepKey.Unverified, "Shop.Order", "Total", "Sum", TakenInFile: "Invoice.cs", DeclarationFile: "Order.cs"),
                new[] { RenameTool, ReplaceSnippetTool },
                new[] { Caveat })
            .SetName("Unverified_TakenInFile_RendersBatchCaveatOnlyEvenWhenRenameCallable");

        yield return new TestCaseData(
                new EditNextStep(EditNextStepKey.RenameOntoTakenType, "Shop", "Order", "Invoice", TakenInFile: "Invoice.cs"),
                new[] { DeleteTool },
                new[] { Call(DeleteTool) })
            .SetName("RenameOntoTakenType_DeleteCallable_RendersDeleteCall");

        yield return new TestCaseData(
                new EditNextStep(EditNextStepKey.RenameOntoTakenType, "Shop", "Order", "Invoice", TakenInFile: "Invoice.cs"),
                new[] { ReplaceSnippetTool },
                new[] { Caveat })
            .SetName("RenameOntoTakenType_DeleteNotCallable_RendersBatchCaveatOnly");

        yield return new TestCaseData(
                new EditNextStep(EditNextStepKey.RenameOntoTakenMember, "Shop.Order", "Total", "Sum"),
                new[] { ReplaceSnippetTool },
                NoHints)
            .SetName("RenameOntoTakenMember_ReplaceSnippetCallable_RendersNothing");

        yield return new TestCaseData(
                new EditNextStep(EditNextStepKey.SignatureParametersChanged, "Shop.Order", "Total", DeclarationFile: "Order.cs", SignatureToolsFit: true),
                new[] { ChangeSignatureTool },
                new[] { Caveat })
            .SetName("SignatureParametersChanged_ChangeSignatureCallable_RendersCaveatOnly");

        yield return new TestCaseData(
                new EditNextStep(EditNextStepKey.SignatureParametersChanged, "Shop.Order", "Total", DeclarationFile: "Order.cs", SignatureToolsFit: true),
                new[] { MethodSignatureTool },
                new[] { Caveat })
            .SetName("SignatureParametersChanged_OnlyMethodSignatureCallable_RendersCaveatOnly");

        yield return new TestCaseData(
                new EditNextStep(EditNextStepKey.SignatureParametersChanged, "Shop.Order", "Total", DeclarationFile: "Order.cs", SignatureToolsFit: true),
                new[] { ReplaceSnippetTool },
                new[] { Caveat })
            .SetName("SignatureParametersChanged_NoSignatureToolCallable_RendersBatchCaveatOnly");

        yield return new TestCaseData(
                new EditNextStep(EditNextStepKey.SignatureRetyped, "Shop.Order", "Total", DeclarationFile: "Order.cs"),
                new[] { ReplaceSnippetTool },
                new[] { Caveat })
            .SetName("SignatureRetyped_ReplaceSnippetCallable_RendersBatchCaveatOnly");

        yield return new TestCaseData(
                new EditNextStep(EditNextStepKey.SignatureRetyped, "Shop.Order", "Total", DeclarationFile: "Order.cs"),
                Array.Empty<string>(),
                NoHints)
            .SetName("SignatureRetyped_ReplaceSnippetNotCallable_RendersNothing");

        yield return new TestCaseData(
                new EditNextStep(EditNextStepKey.AccessibilityChanged, "Shop.Order", "Total", OldAccessibilityOrSignature: "public", DeclarationFile: "Order.cs"),
                new[] { AccessibilityTool },
                new[] { Call(AccessibilityTool) })
            .SetName("AccessibilityChanged_ChangeAccessibilityCallable_RendersAccessibilityCall");

        yield return new TestCaseData(
                new EditNextStep(EditNextStepKey.AccessibilityChanged, "Shop.Order", "Total", OldAccessibilityOrSignature: "public", DeclarationFile: "Order.cs"),
                new[] { ReplaceSnippetTool },
                new[] { Caveat })
            .SetName("AccessibilityChanged_ChangeAccessibilityNotCallable_RendersBatchCaveatOnly");

        yield return new TestCaseData(
                new EditNextStep(EditNextStepKey.Removed, "Shop.Order", "Total"),
                new[] { ReplaceSnippetTool },
                new[] { Caveat })
            .SetName("Removed_ReplaceSnippetCallable_RendersBatchCaveatOnly");

        yield return new TestCaseData(
                new EditNextStep(EditNextStepKey.Removed, "Shop.Order", "Total"),
                Array.Empty<string>(),
                NoHints)
            .SetName("Removed_ReplaceSnippetNotCallable_RendersNothing");

        yield return new TestCaseData(
                new EditNextStep(EditNextStepKey.Unapplied, string.Empty, "Total"),
                new[] { ReplaceSnippetTool },
                new[] { Caveat })
            .SetName("Unapplied_ReplaceSnippetCallable_RendersBatchCaveatOnly");

        yield return new TestCaseData(
                new EditNextStep(EditNextStepKey.Unapplied, string.Empty, "Total"),
                Array.Empty<string>(),
                NoHints)
            .SetName("Unapplied_ReplaceSnippetNotCallable_RendersNothing");

        yield return new TestCaseData(
                new EditNextStep(EditNextStepKey.Local, "Order.Total", "sum", "total"),
                new[] { ReplaceSnippetTool },
                new[] { Caveat })
            .SetName("Local_ReplaceSnippetCallable_RendersBatchCaveatOnly");

        yield return new TestCaseData(
                new EditNextStep(EditNextStepKey.Local, "Order.Total", "sum", "total"),
                Array.Empty<string>(),
                NoHints)
            .SetName("Local_ReplaceSnippetNotCallable_RendersNothing");
    }

    private static (ResponseHintKind Kind, string? Tool) Call(string tool) => (ResponseHintKind.NextCall, tool);

    private static RenderContext Context(params string[] callableTools) =>
        new RenderContext(null, name => Array.IndexOf(callableTools, name) >= 0);
}
