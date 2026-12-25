using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Rendering;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class EngineFactRendererTests
{
    private static readonly RenderContext CallableContext = new RenderContext(null, _ => true);

    private static readonly RenderContext NotCallableContext = new RenderContext(null, _ => false);

    [Test]
    public void MissingMethodHint_ToolCallable_RendersOneMemberAddMemberCall()
    {
        IFactRenderer renderer = new MissingMethodHintRenderer();

        var hints = renderer.Render(new MissingMethodHint("Run", "Worker"), CallableContext);

        Assert.That(hints, Has.Count.EqualTo(1));
        var hint = hints[0];
        Assert.That(hint.Kind, Is.EqualTo(ResponseHintKind.NextCall));
        Assert.That(hint.Tool, Is.EqualTo(MemberCallArgs.ToolName));
        Assert.That(hint.Arguments, Has.Count.EqualTo(4));
        Assert.That(hint.Arguments["operation"], Is.EqualTo(nameof(MemberAction.addMember)));
        Assert.That(hint.Arguments["containerName"], Is.EqualTo("Worker"));
        Assert.That(hint.Arguments["filePath"], Is.Not.Empty);
        Assert.That(hint.Arguments["newMemberSource"], Is.Not.Empty);
    }

    [Test]
    public void MissingMethodHint_NullContainerName_RendersPlaceholderContainerName()
    {
        IFactRenderer renderer = new MissingMethodHintRenderer();

        var hints = renderer.Render(new MissingMethodHint("Run", null), CallableContext);

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Tool, Is.EqualTo(MemberCallArgs.ToolName));
        Assert.That(hints[0].Arguments["containerName"], Is.Not.Empty);
    }

    [Test]
    public void MissingMethodHint_ToolNotCallable_ReturnsEmpty()
    {
        IFactRenderer renderer = new MissingMethodHintRenderer();

        var hints = renderer.Render(new MissingMethodHint("Run", "Worker"), NotCallableContext);

        Assert.That(hints, Is.Empty);
    }

    [Test]
    public void ExtensionLookupHint_ToolCallable_RendersOneExtensionsForCall()
    {
        IFactRenderer renderer = new ExtensionLookupHintRenderer();

        var hints = renderer.Render(new ExtensionLookupHint("Worker"), CallableContext);

        Assert.That(hints, Has.Count.EqualTo(1));
        var hint = hints[0];
        Assert.That(hint.Kind, Is.EqualTo(ResponseHintKind.NextCall));
        Assert.That(hint.Tool, Is.EqualTo(QuerySymbolRelationshipsCallArgs.ToolName));
        Assert.That(hint.Arguments, Is.EqualTo(new Dictionary<string, string>
        {
            ["name"] = "Worker",
            ["searchKind"] = nameof(FindUsagesSearchKind.extensionsFor),
        }));
    }

    [Test]
    public void ExtensionLookupHint_OnlySearchCallable_RendersTextSearch()
    {
        IFactRenderer renderer = new ExtensionLookupHintRenderer();
        var searchOnly = new RenderContext(null, name => name == SearchCallArgs.ToolName);

        var hints = renderer.Render(new ExtensionLookupHint("Sample.Worker<int>"), searchOnly);

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Tool, Is.EqualTo(SearchCallArgs.ToolName));
        Assert.That(hints[0].Arguments, Is.EqualTo(new Dictionary<string, string>
        {
            ["mode"] = "text",
            ["query"] = @"this\s+(\S+\.)?Worker\b",
        }));
    }

    [Test]
    public void ExtensionLookupHint_OnlySearchCallable_FrameworkTypeAddsKeywordAlias()
    {
        IFactRenderer renderer = new ExtensionLookupHintRenderer();
        var searchOnly = new RenderContext(null, name => name == SearchCallArgs.ToolName);

        var hints = renderer.Render(new ExtensionLookupHint("Int32"), searchOnly);

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Arguments["query"], Is.EqualTo(@"this\s+(\S+\.)?(?:Int32|int)\b"));
    }

    [Test]
    public void ExtensionLookupHint_ToolNotCallable_ReturnsEmpty()
    {
        IFactRenderer renderer = new ExtensionLookupHintRenderer();

        var hints = renderer.Render(new ExtensionLookupHint("Worker"), NotCallableContext);

        Assert.That(hints, Is.Empty);
    }

    [Test]
    public void SupersededFileHint_ToolCallable_RendersOneDeleteFileCall()
    {
        IFactRenderer renderer = new SupersededFileHintRenderer();

        var hints = renderer.Render(new SupersededFileHint("Src/Worker.cs"), CallableContext);

        Assert.That(hints, Has.Count.EqualTo(1));
        var hint = hints[0];
        Assert.That(hint.Kind, Is.EqualTo(ResponseHintKind.NextCall));
        Assert.That(hint.Tool, Is.EqualTo(DeleteFileCallArgs.ToolName));
        Assert.That(hint.Arguments, Is.EqualTo(new Dictionary<string, string> { ["filePath"] = "Src/Worker.cs" }));
    }

    [Test]
    public void SupersededFileHint_OnlyReadFileCallable_RendersReadFile()
    {
        IFactRenderer renderer = new SupersededFileHintRenderer();
        var readOnly = new RenderContext(null, name => name == ReadFileCallArgs.ToolName);

        var hints = renderer.Render(new SupersededFileHint("Src/Worker.cs"), readOnly);

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Tool, Is.EqualTo(ReadFileCallArgs.ToolName));
        Assert.That(hints[0].Arguments, Is.EqualTo(new Dictionary<string, string> { ["filePath"] = "Src/Worker.cs" }));
    }

    [Test]
    public void SupersededFileHint_ToolNotCallable_ReturnsEmpty()
    {
        IFactRenderer renderer = new SupersededFileHintRenderer();

        var hints = renderer.Render(new SupersededFileHint("Src/Worker.cs"), NotCallableContext);

        Assert.That(hints, Is.Empty);
    }

    [Test]
    public void ExistingFileNameHint_ToolCallable_RendersOneCreateFileCall()
    {
        IFactRenderer renderer = new ExistingFileNameHintRenderer();

        var hints = renderer.Render(new ExistingFileNameHint("New/Worker.cs", "Old/Worker.cs"), CallableContext);

        Assert.That(hints, Has.Count.EqualTo(1));
        var hint = hints[0];
        Assert.That(hint.Kind, Is.EqualTo(ResponseHintKind.NextCall));
        Assert.That(hint.Tool, Is.EqualTo(CreateFileCallArgs.ToolName));
        Assert.That(hint.Arguments, Has.Count.EqualTo(2));
        Assert.That(hint.Arguments["filePath"], Is.EqualTo("New/Worker.cs"));
        Assert.That(hint.Arguments["content"], Is.Not.Empty);
    }

    [Test]
    public void ExistingFileNameHint_ToolNotCallable_ReturnsEmpty()
    {
        IFactRenderer renderer = new ExistingFileNameHintRenderer();

        var hints = renderer.Render(new ExistingFileNameHint("New/Worker.cs", "Old/Worker.cs"), NotCallableContext);

        Assert.That(hints, Is.Empty);
    }
}
