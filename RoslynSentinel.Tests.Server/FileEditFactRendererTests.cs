using System;
using System.Collections.Generic;
using System.Linq;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Rendering;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class FileEditFactRendererTests
{
    private static readonly string MemberTool = MemberCallArgs.ToolName;

    private static readonly string ReplaceSnippetTool = ReplaceSnippetCallArgs.ToolName;

    private static readonly string EditSnippetsTool = EditSnippetsCallArgs.ToolName;

    private static readonly string WriteFileTool = WriteFileCallArgs.ToolName;

    private static readonly string DeleteFileTool = DeleteFileCallArgs.ToolName;

    private static readonly string UndoChangeTool = UndoChangeCallArgs.ToolName;

    private static readonly string OperationDetailTool = GetOperationDetailCallArgs.ToolName;

    private static RenderContext Context(params string[] callableTools)
    {
        var callable = new HashSet<string>(callableTools, StringComparer.Ordinal);
        return new RenderContext(null, name => callable.Contains(name));
    }

    [Test]
    public void ExistingFileEditHint_CsFileMemberAndReplaceSnippetCallable_RendersMemberReplaceThenReplaceSnippetApply()
    {
        IFactRenderer renderer = new ExistingFileEditHintRenderer();

        var hints = renderer.Render(new ExistingFileEditHint("Src/Order.cs"), Context(MemberTool, ReplaceSnippetTool));

        Assert.That(hints.Select(hint => (hint.Kind, hint.Tool)).ToArray(), Is.EqualTo(new[]
        {
            (ResponseHintKind.NextCall, MemberTool),
            (ResponseHintKind.NextCall, ReplaceSnippetTool),
        }));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(hints[0].Arguments!["operation"], Is.EqualTo(nameof(MemberAction.replace)));
            Assert.That(hints[0].Arguments!["filePath"], Is.EqualTo("Src/Order.cs"));
            Assert.That(hints[1].Arguments!["action"], Is.EqualTo(nameof(ProposedChangeAction.apply)));
            Assert.That(hints[1].Arguments!["filePath"], Is.EqualTo("Src/Order.cs"));
        }
    }

    [Test]
    public void ExistingFileEditHint_CsFileReplaceSnippetNotCallable_RendersMemberOnly()
    {
        IFactRenderer renderer = new ExistingFileEditHintRenderer();

        var hints = renderer.Render(new ExistingFileEditHint("Src/Order.cs"), Context(MemberTool));

        Assert.That(hints.Select(hint => hint.Tool).ToArray(), Is.EqualTo(new[] { MemberTool }));
    }

    [Test]
    public void ExistingFileEditHint_ReplaceSnippetNotCallable_RendersEditSnippetsApply()
    {
        IFactRenderer renderer = new ExistingFileEditHintRenderer();

        var hints = renderer.Render(new ExistingFileEditHint("Src/Order.cs"), Context(MemberTool, EditSnippetsTool));

        Assert.That(hints.Select(hint => (hint.Kind, hint.Tool)).ToArray(), Is.EqualTo(new[]
        {
            (ResponseHintKind.NextCall, MemberTool),
            (ResponseHintKind.NextCall, EditSnippetsTool),
        }));
        Assert.That(hints[1].Arguments, Is.EqualTo(new Dictionary<string, string>
        {
            ["action"] = nameof(ProposedChangeAction.apply),
        }));
    }

    [Test]
    public void ExistingFileEditHint_NonCsPath_RendersNoMemberCall()
    {
        IFactRenderer renderer = new ExistingFileEditHintRenderer();

        var hints = renderer.Render(new ExistingFileEditHint("Config/app.json"), Context(MemberTool, ReplaceSnippetTool));

        Assert.That(hints.Select(hint => hint.Tool).ToArray(), Is.EqualTo(new[] { ReplaceSnippetTool }));
    }

    [Test]
    public void EmptyFileHint_WriteFileCallable_RendersWriteFileReplaceFile()
    {
        IFactRenderer renderer = new EmptyFileHintRenderer();

        var hints = renderer.Render(new EmptyFileHint("Src/Empty.cs"), Context(WriteFileTool));

        Assert.That(hints, Has.Count.EqualTo(1));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(hints[0].Kind, Is.EqualTo(ResponseHintKind.NextCall));
            Assert.That(hints[0].Tool, Is.EqualTo(WriteFileTool));
            Assert.That(hints[0].Arguments!["operation"], Is.EqualTo(nameof(WriteFileOperation.ReplaceFile)));
            Assert.That(hints[0].Arguments!["filePath"], Is.EqualTo("Src/Empty.cs"));
        }
    }

    [Test]
    public void EmptyFileHint_WriteFileNotCallable_RendersNothing()
    {
        IFactRenderer renderer = new EmptyFileHintRenderer();

        var hints = renderer.Render(new EmptyFileHint("Src/Empty.cs"), Context(MemberTool, DeleteFileTool));

        Assert.That(hints, Is.Empty);
    }

    [Test]
    public void UndoChangeHint_UndoChangeCallable_RendersUndoChangeWithChangeId()
    {
        IFactRenderer renderer = new UndoChangeHintRenderer();

        var hints = renderer.Render(new UndoChangeHint("1a2b3c4d"), Context(UndoChangeTool));

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Kind, Is.EqualTo(ResponseHintKind.NextCall));
        Assert.That(hints[0].Tool, Is.EqualTo(UndoChangeTool));
        Assert.That(hints[0].Arguments, Is.EqualTo(new Dictionary<string, string> { ["changeId"] = "1a2b3c4d" }));
    }

    [Test]
    public void UndoChangeHint_UndoChangeNotCallable_RendersNothing()
    {
        IFactRenderer renderer = new UndoChangeHintRenderer();

        var hints = renderer.Render(new UndoChangeHint("1a2b3c4d"), Context(OperationDetailTool));

        Assert.That(hints, Is.Empty);
    }

    [Test]
    public void OperationDetailHint_GetOperationDetailCallable_RendersGetOperationDetailWithChangeId()
    {
        IFactRenderer renderer = new OperationDetailHintRenderer();

        var hints = renderer.Render(new OperationDetailHint("1a2b3c4d"), Context(OperationDetailTool));

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Kind, Is.EqualTo(ResponseHintKind.NextCall));
        Assert.That(hints[0].Tool, Is.EqualTo(OperationDetailTool));
        Assert.That(hints[0].Arguments, Is.EqualTo(new Dictionary<string, string> { ["changeId"] = "1a2b3c4d" }));
    }

    [Test]
    public void OperationDetailHint_GetOperationDetailNotCallable_RendersNothing()
    {
        IFactRenderer renderer = new OperationDetailHintRenderer();

        var hints = renderer.Render(new OperationDetailHint("1a2b3c4d"), Context(UndoChangeTool));

        Assert.That(hints, Is.Empty);
    }

    [Test]
    public void NoTypeLeftHint_AllCallable_RendersDeleteThenRemoveEachTypeThenWriteFile()
    {
        IFactRenderer renderer = new NoTypeLeftHintRenderer();
        var fact = new NoTypeLeftHint("Shop/Order.cs", ["Order", "Invoice"]);

        var hints = renderer.Render(fact, Context(DeleteFileTool, MemberTool, WriteFileTool));

        Assert.That(hints.Select(hint => (hint.Kind, hint.Tool)).ToArray(), Is.EqualTo(new[]
        {
            (ResponseHintKind.NextCall, DeleteFileTool),
            (ResponseHintKind.NextCall, MemberTool),
            (ResponseHintKind.NextCall, MemberTool),
            (ResponseHintKind.NextCall, WriteFileTool),
        }));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(hints[0].Arguments, Is.EqualTo(new Dictionary<string, string> { ["filePath"] = "Shop/Order.cs" }));
            Assert.That(hints[1].Arguments, Is.EqualTo(new Dictionary<string, string>
            {
                ["operation"] = nameof(MemberAction.remove),
                ["filePath"] = "Shop/Order.cs",
                ["memberName"] = "Order",
                ["preferredTarget"] = nameof(PreferredTarget.@class),
            }));
            Assert.That(hints[2].Arguments, Is.EqualTo(new Dictionary<string, string>
            {
                ["operation"] = nameof(MemberAction.remove),
                ["filePath"] = "Shop/Order.cs",
                ["memberName"] = "Invoice",
                ["preferredTarget"] = nameof(PreferredTarget.@class),
            }));
            Assert.That(hints[3].Arguments!["operation"], Is.EqualTo(nameof(WriteFileOperation.ReplaceFile)));
            Assert.That(hints[3].Arguments!["filePath"], Is.EqualTo("Shop/Order.cs"));
        }
    }

    [Test]
    public void NoTypeLeftHint_MemberNotCallable_KeepsDeleteAndWriteFileOnly()
    {
        IFactRenderer renderer = new NoTypeLeftHintRenderer();
        var fact = new NoTypeLeftHint("Shop/Order.cs", ["Order", "Invoice"]);

        var hints = renderer.Render(fact, Context(DeleteFileTool, WriteFileTool));

        Assert.That(hints.Select(hint => hint.Tool).ToArray(), Is.EqualTo(new[] { DeleteFileTool, WriteFileTool }));
    }

    [Test]
    public void NoTypeLeftHint_DeleteFileNotCallable_OmitsDeleteAndKeepsRemovalsAndWriteFile()
    {
        IFactRenderer renderer = new NoTypeLeftHintRenderer();
        var fact = new NoTypeLeftHint("Shop/Order.cs", ["Order", "Invoice"]);

        var hints = renderer.Render(fact, Context(MemberTool, WriteFileTool));

        Assert.That(hints.Select(hint => hint.Tool).ToArray(), Is.EqualTo(new[] { MemberTool, MemberTool, WriteFileTool }));
    }

    [Test]
    public void BatchEditHint_ReplaceSnippetCallable_RendersOneCaveatAndNoCall()
    {
        IFactRenderer renderer = new BatchEditHintRenderer();

        var hints = renderer.Render(new BatchEditHint(), Context(ReplaceSnippetTool));

        Assert.That(hints, Has.Count.EqualTo(1));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(hints[0].Kind, Is.EqualTo(ResponseHintKind.Caveat));
            Assert.That(hints[0].Tool, Is.Null);
            Assert.That(hints[0].Arguments, Is.Null);
            Assert.That(hints[0].Text, Is.EqualTo(BatchEditHintRenderer.Caveat));
        }
    }

    [Test]
    public void BatchEditHint_ReplaceSnippetNotCallable_RendersNothing()
    {
        IFactRenderer renderer = new BatchEditHintRenderer();

        var hints = renderer.Render(new BatchEditHint(), Context(EditSnippetsTool, MemberTool, WriteFileTool));

        Assert.That(hints, Is.Empty);
    }

    [Test]
    public void Render_NothingCallable_RendersNothingForEverySample()
    {
        IFactRenderer[] renderers =
        [
            new ExistingFileEditHintRenderer(),
            new EmptyFileHintRenderer(),
            new UndoChangeHintRenderer(),
            new OperationDetailHintRenderer(),
            new NoTypeLeftHintRenderer(),
            new BatchEditHintRenderer(),
        ];

        var hints = renderers
            .SelectMany(renderer => renderer.Samples.SelectMany(sample => renderer.Render(sample, Context())))
            .ToList();

        Assert.That(hints, Is.Empty);
    }
}
