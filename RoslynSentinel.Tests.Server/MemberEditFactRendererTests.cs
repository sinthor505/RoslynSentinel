using System.Text.Json;
using RoslynSentinel.Common;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Rendering;
using RoslynSentinel.Services.Basic.Refactoring;

namespace RoslynSentinel.Tests.Server;

// Asserts only the typed fields of the rendered hints: Tool, Arguments and the hint count.
[TestFixture]
public class MemberEditFactRendererTests
{
    private static readonly IEngineHint References = new ReferencesSearchHint("Run", "Worker");
    private static readonly IEngineHint EnumEdit = new EnumEditHint("State.cs", "State");
    private static readonly IEngineHint UnusedDelete = new UnusedSymbolDeleteHint("Worker.cs", "Worker");
    private static readonly IEngineHint SingleLine = new TypeReplaceHint(TypeReplaceHintKey.SingleLine, "Point.cs", 3, "record Point(int X);", null, null);
    private static readonly IEngineHint Range = new TypeReplaceHint(TypeReplaceHintKey.Range, "Worker.cs", 5, null, "class Worker", "} // Worker");
    private static readonly IEngineHint SharedRemoval = new SharedMethodRemovalHint("M:A.Make", "M:B.Make");

    private static IReadOnlyList<ResponseHint> Render(IEngineHint fact, RenderContext context)
    {
        IFactRenderer renderer = fact switch
        {
            ReferencesSearchHint => new ReferencesSearchHintRenderer(),
            EnumEditHint => new EnumEditHintRenderer(),
            UnusedSymbolDeleteHint => new UnusedSymbolDeleteHintRenderer(),
            TypeReplaceHint => new TypeReplaceHintRenderer(),
            SharedMethodRemovalHint => new SharedMethodRemovalHintRenderer(),
            _ => throw new ArgumentException($"no renderer for {fact.GetType().Name}"),
        };
        return renderer.Render(fact, context);
    }

    private static IEnumerable<TestCaseData> CallableRows()
    {
        yield return Row(References, "Search", new()
        {
            ["mode"] = "references",
            ["query"] = "Run",
            ["containerName"] = "Worker",
            ["includeTests"] = "true",
        });
        yield return Row(EnumEdit, "ModifyEnum", new()
        {
            ["filePath"] = "State.cs",
            ["enumName"] = "State",
            ["values"] = EnumEditHintRenderer.ValuesPlaceholder,
        });
        yield return Row(UnusedDelete, "DeleteUnusedSymbol", new()
        {
            ["filePath"] = "Worker.cs",
            ["symbolName"] = "Worker",
        });
        yield return Row(SingleLine, "ReplaceSnippet", new()
        {
            ["action"] = "apply",
            ["filePath"] = "Point.cs",
            ["matchLine"] = "3",
            ["oldContent"] = "record Point(int X);",
            ["newContent"] = TypeReplaceHintRenderer.NewContentPlaceholder,
        });
        yield return Row(Range, "ReplaceRange", new()
        {
            ["filePath"] = "Worker.cs",
            ["firstLineText"] = "class Worker",
            ["lastLineText"] = "} // Worker",
            ["newContent"] = TypeReplaceHintRenderer.NewContentPlaceholder,
        });
        yield return Row(SharedRemoval, "SemanticFindReplace", new()
        {
            ["mode"] = "apply",
            ["operation"] = "replaceInvocation",
            ["symbol"] = "M:A.Make",
            ["factory"] = "M:B.Make",
        });

        static TestCaseData Row(IEngineHint fact, string tool, Dictionary<string, string> arguments)
            => new TestCaseData(fact, tool, arguments).SetArgDisplayNames(tool);
    }

    private static IEnumerable<TestCaseData> NotCallableRows()
    {
        yield return Row(References, "Search");
        yield return Row(EnumEdit, "ModifyEnum");
        yield return Row(UnusedDelete, "DeleteUnusedSymbol");
        yield return Row(SingleLine, "ReplaceSnippet");
        yield return Row(Range, "ReplaceRange");
        yield return Row(SharedRemoval, "SemanticFindReplace");

        static TestCaseData Row(IEngineHint fact, string tool) => new TestCaseData(fact, tool).SetArgDisplayNames(tool);
    }

    [TestCaseSource(nameof(CallableRows))]
    public void Callable_RendersTheCall(IEngineHint fact, string tool, Dictionary<string, string> arguments)
    {
        var hints = Render(fact, new RenderContext(null, _ => true));

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(hints[0].Tool, Is.EqualTo(tool));
            Assert.That(hints[0].Arguments, Is.EquivalentTo(arguments));
        });
    }

    [TestCaseSource(nameof(NotCallableRows))]
    public void ToolNotCallable_RendersNothing(IEngineHint fact, string tool)
    {
        var originalArguments = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>("""{"operation":"remove"}""");
        var context = new RenderContext("Member", name => name != tool, null, originalArguments);

        Assert.That(Render(fact, context), Is.Empty);
    }

    [Test]
    public void SharedRemoval_RepeatsTheCallersCallAfterTheReplacement()
    {
        var originalArguments = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
            """{"reason":"remove the old factory","operation":"remove","filePath":"A.cs","memberName":"Make"}""");

        var hints = Render(SharedRemoval, new RenderContext("Member", _ => true, null, originalArguments));

        Assert.That(hints, Has.Count.EqualTo(2));
        Assert.Multiple(() =>
        {
            Assert.That(hints[0].Tool, Is.EqualTo("SemanticFindReplace"));
            Assert.That(hints[1].Tool, Is.EqualTo("Member"));
            Assert.That(
                hints[1].Arguments,
                Is.EquivalentTo(new Dictionary<string, string> { ["operation"] = "remove", ["filePath"] = "A.cs", ["memberName"] = "Make" }));
        });
    }
}
