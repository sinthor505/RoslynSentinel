using System;
using System.Collections.Generic;
using System.Linq;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Rendering;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class OversizedEditHintRendererTests
{
    private static readonly string MemberTool = MemberCallArgs.ToolName;

    private static readonly string ReplaceSnippetTool = ReplaceSnippetCallArgs.ToolName;

    private static readonly string EditSnippetsTool = EditSnippetsCallArgs.ToolName;

    private static readonly string WriteFileTool = WriteFileCallArgs.ToolName;

    // Tools that must never be advised for an oversized edit: they are callable in AllTools, so only the renderer's choice keeps them out.
    private const string RenameSymbolTool = "RenameSymbol";

    private const string ChangeSignatureTool = "ChangeSignature";

    private const string ExtractMethodTool = "ExtractMethod";

    private const string ApplyDiffTool = "ApplyDiff";

    private static readonly string[] NameOnlyTools = [RenameSymbolTool, ChangeSignatureTool, ExtractMethodTool, ApplyDiffTool];

    private static readonly string[] AllTools =
    [
        MemberTool, ReplaceSnippetTool, EditSnippetsTool, WriteFileTool, RenameSymbolTool, ChangeSignatureTool, ExtractMethodTool, ApplyDiffTool,
    ];

    private static readonly (ResponseHintKind Kind, string? Tool) Caveat = (ResponseHintKind.Caveat, null);

    private static RenderContext Context(params string[] callableTools)
    {
        var callable = new HashSet<string>(callableTools, StringComparer.Ordinal);
        return new RenderContext(null, name => callable.Contains(name));
    }

    private static (ResponseHintKind Kind, string? Tool) Call(string tool) => (ResponseHintKind.NextCall, tool);

    [TestCaseSource(nameof(ClauseOrderRows))]
    public void Render_AllCallable_RendersExpectedClauseOrderForShape(
        RejectedContentShape shape, (ResponseHintKind Kind, string? Tool)[] expected)
    {
        IFactRenderer renderer = new OversizedEditHintRenderer();

        var hints = renderer.Render(new OversizedEditHint(shape), Context(AllTools));

        Assert.That(hints.Select(hint => (hint.Kind, hint.Tool)).ToArray(), Is.EqualTo(expected));
    }

    [Test]
    public void MultipleMembers_AllCallable_AddMemberThenReplace()
    {
        IFactRenderer renderer = new OversizedEditHintRenderer();

        var hints = renderer.Render(new OversizedEditHint(RejectedContentShape.MultipleMembers), Context(AllTools));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(hints[0].Arguments!["operation"], Is.EqualTo(nameof(MemberAction.addMember)));
            Assert.That(hints[1].Arguments!["operation"], Is.EqualTo(nameof(MemberAction.replace)));
        }
    }

    [Test]
    public void FileLevel_AllCallable_UsingCaveatNamesReplaceSnippetThenAddMemberThenReplace()
    {
        IFactRenderer renderer = new OversizedEditHintRenderer();

        var hints = renderer.Render(new OversizedEditHint(RejectedContentShape.FileLevel), Context(AllTools));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(hints[0].Text, Is.EqualTo(string.Format(OversizedEditHintRenderer.UsingLinesCaveat, ReplaceSnippetTool)));
            Assert.That(hints[1].Arguments!["operation"], Is.EqualTo(nameof(MemberAction.addMember)));
            Assert.That(hints[2].Arguments!["operation"], Is.EqualTo(nameof(MemberAction.replace)));
        }
    }

    [Test]
    public void SnippetPick_ReplaceSnippetAndEditSnippetsCallable_SplitCaveatNamesReplaceSnippet()
    {
        IFactRenderer renderer = new OversizedEditHintRenderer();

        var hints = renderer.Render(new OversizedEditHint(RejectedContentShape.Unspecified), Context(AllTools));

        Assert.That(hints[1].Text, Is.EqualTo(string.Format(OversizedEditHintRenderer.OtherwiseSplitCaveat, ReplaceSnippetTool)));
    }

    [Test]
    public void SnippetPick_EditSnippetsOnly_SplitCaveatNamesEditSnippets()
    {
        IFactRenderer renderer = new OversizedEditHintRenderer();

        var hints = renderer.Render(
            new OversizedEditHint(RejectedContentShape.Unspecified), Context(MemberTool, EditSnippetsTool, WriteFileTool));

        Assert.That(hints.Select(hint => (hint.Kind, hint.Tool)).ToArray(), Is.EqualTo(new[]
        {
            Call(MemberTool),
            Caveat,
            Call(WriteFileTool),
        }));
        Assert.That(hints[1].Text, Is.EqualTo(string.Format(OversizedEditHintRenderer.OtherwiseSplitCaveat, EditSnippetsTool)));
    }

    [Test]
    public void SnippetPick_NoSnippetTool_UnspecifiedHasNoSplitCaveat()
    {
        IFactRenderer renderer = new OversizedEditHintRenderer();

        var hints = renderer.Render(new OversizedEditHint(RejectedContentShape.Unspecified), Context(MemberTool, WriteFileTool));

        Assert.That(hints.Select(hint => (hint.Kind, hint.Tool)).ToArray(), Is.EqualTo(new[]
        {
            Call(MemberTool),
            Call(WriteFileTool),
        }));
    }

    [Test]
    public void SnippetPick_NoSnippetTool_FileLevelHasNoUsingCaveatAndNoSplitCaveat()
    {
        IFactRenderer renderer = new OversizedEditHintRenderer();

        var hints = renderer.Render(new OversizedEditHint(RejectedContentShape.FileLevel), Context(MemberTool, WriteFileTool));

        Assert.That(hints.Select(hint => (hint.Kind, hint.Tool)).ToArray(), Is.EqualTo(new[]
        {
            Call(MemberTool),
            Call(MemberTool),
            Call(WriteFileTool),
        }));
    }

    [Test]
    public void WriteFileNotCallable_NoWriteFileHintAndNoWholeFileCaveat()
    {
        IFactRenderer renderer = new OversizedEditHintRenderer();

        var hints = renderer.Render(new OversizedEditHint(RejectedContentShape.Unspecified), Context(MemberTool, ReplaceSnippetTool));

        Assert.That(hints.Select(hint => (hint.Kind, hint.Tool)).ToArray(), Is.EqualTo(new[]
        {
            Call(MemberTool),
            Caveat,
        }));
    }

    [Test]
    public void WriteFileCallable_MemberNotCallable_RendersSplitCaveatThenWriteFile()
    {
        IFactRenderer renderer = new OversizedEditHintRenderer();

        var hints = renderer.Render(new OversizedEditHint(RejectedContentShape.Unspecified), Context(ReplaceSnippetTool, WriteFileTool));

        Assert.That(hints.Select(hint => (hint.Kind, hint.Tool)).ToArray(), Is.EqualTo(new[]
        {
            Caveat,
            Call(WriteFileTool),
        }));
        Assert.That(hints[0].Text, Is.EqualTo(string.Format(OversizedEditHintRenderer.SplitCaveat, ReplaceSnippetTool)));
    }

    [Test]
    public void WriteFileAndMemberNotCallable_RendersSplitCaveatThenNoWholeFileWriteCaveat()
    {
        IFactRenderer renderer = new OversizedEditHintRenderer();

        var hints = renderer.Render(new OversizedEditHint(RejectedContentShape.Unspecified), Context(ReplaceSnippetTool));

        Assert.That(hints.Select(hint => (hint.Kind, hint.Tool)).ToArray(), Is.EqualTo(new[]
        {
            Caveat,
            Caveat,
        }));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(hints[0].Text, Is.EqualTo(string.Format(OversizedEditHintRenderer.SplitCaveat, ReplaceSnippetTool)));
            Assert.That(hints[1].Text, Is.EqualTo(OversizedEditHintRenderer.NoWholeFileWriteCaveat));
        }
    }

    [TestCase(RejectedContentShape.Unspecified)]
    [TestCase(RejectedContentShape.SingleMember)]
    [TestCase(RejectedContentShape.MultipleMembers)]
    [TestCase(RejectedContentShape.FileLevel)]
    public void NothingCallable_RendersOnlyNoWholeFileWriteCaveat(RejectedContentShape shape)
    {
        IFactRenderer renderer = new OversizedEditHintRenderer();

        var hints = renderer.Render(new OversizedEditHint(shape), Context());

        Assert.That(hints.Select(hint => (hint.Kind, hint.Tool)).ToArray(), Is.EqualTo(new[] { Caveat }));
        Assert.That(hints[0].Text, Is.EqualTo(OversizedEditHintRenderer.NoWholeFileWriteCaveat));
    }

    [Test]
    [Category("MessageTextSubject")]
    public void NameOnlyTools_NeverAdvisedInAnyShape()
    {
        IFactRenderer renderer = new OversizedEditHintRenderer();

        using (Assert.EnterMultipleScope())
        {
            foreach (var shape in Enum.GetValues<RejectedContentShape>())
            {
                foreach (var hint in renderer.Render(new OversizedEditHint(shape), Context(AllTools)))
                {
                    foreach (var name in NameOnlyTools)
                    {
                        Assert.That(hint.Tool, Is.Not.EqualTo(name), $"shape {shape} advised {name} as a call");
                        Assert.That(hint.Text, Does.Not.Contain(name), $"shape {shape} named {name} in advice text");
                    }
                }
            }
        }
    }

    private static IEnumerable<TestCaseData> ClauseOrderRows()
    {
        yield return new TestCaseData(
                RejectedContentShape.Unspecified,
                new[] { Call(MemberTool), Caveat, Call(WriteFileTool) })
            .SetName("Unspecified_AllCallable_MemberReplaceSplitWriteFile");

        yield return new TestCaseData(
                RejectedContentShape.SingleMember,
                new[] { Call(MemberTool), Caveat, Call(WriteFileTool) })
            .SetName("SingleMember_AllCallable_MemberReplaceSplitWriteFile");

        yield return new TestCaseData(
                RejectedContentShape.MultipleMembers,
                new[] { Call(MemberTool), Call(MemberTool), Caveat, Call(WriteFileTool) })
            .SetName("MultipleMembers_AllCallable_AddMemberReplaceSplitWriteFile");

        yield return new TestCaseData(
                RejectedContentShape.FileLevel,
                new[] { Caveat, Call(MemberTool), Call(MemberTool), Caveat, Call(WriteFileTool) })
            .SetName("FileLevel_AllCallable_UsingCaveatAddMemberReplaceSplitWriteFile");
    }
}
