using RoslynSentinel.Common;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Basic.MemberMove;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Rendering;
using RoslynSentinel.Services.Basic.Refactoring;

namespace RoslynSentinel.Tests.Server;

// Asserts only the typed fields of the rendered hints: Tool, Arguments and the hint count.
[TestFixture]
public class MoveSignatureFactRendererTests
{
    private static readonly IEngineHint Accessibility = new AccessibilityChangeHint("Worker.cs", "Run");
    private static readonly IEngineHint TypeMove = new TypeMoveHint("Worker.cs", "Worker");
    private static readonly IEngineHint NameSearch = new NameSearchHint(SearchMode.enumMember, "Idle");
    private static readonly IEngineHint FileSync = new TypeFileSyncHint("Worker.cs", "Worker");
    private static readonly IEngineHint Retarget = new ForwarderRetargetHint("Worker.cs", "Worker");

    private static IReadOnlyList<ResponseHint> Render(IEngineHint fact, RenderContext context)
    {
        IFactRenderer renderer = fact switch
        {
            AccessibilityChangeHint => new AccessibilityChangeHintRenderer(),
            TypeMoveHint => new TypeMoveHintRenderer(),
            NameSearchHint => new NameSearchHintRenderer(),
            TypeFileSyncHint => new TypeFileSyncHintRenderer(),
            ForwarderRetargetHint => new ForwarderRetargetHintRenderer(),
            _ => throw new ArgumentException($"no renderer for {fact.GetType().Name}"),
        };
        return renderer.Render(fact, context);
    }

    private static IEnumerable<TestCaseData> CallableRows()
    {
        yield return Row(Accessibility, "ChangeAccessibility", new()
        {
            ["filePath"] = "Worker.cs",
            ["targetName"] = "Run",
            ["accessibility"] = "internal",
        });
        yield return Row(TypeMove, "MoveType", new()
        {
            ["filePath"] = "Worker.cs",
            ["typeName"] = "Worker",
            ["destination"] = "ownFile",
        });
        yield return Row(NameSearch, "Search", new()
        {
            ["mode"] = "enum member",
            ["query"] = "Idle",
        });
        yield return Row(FileSync, "SyncTypeAndFilename", new()
        {
            ["filePath"] = "Worker.cs",
            ["targetTypeName"] = "Worker",
        });
        yield return Row(Retarget, "RetargetForwarderCallers", new()
        {
            ["filePath"] = "Worker.cs",
            ["className"] = "Worker",
            ["removeForwarders"] = "true",
        });

        static TestCaseData Row(IEngineHint fact, string tool, Dictionary<string, string> arguments)
            => new TestCaseData(fact, tool, arguments).SetArgDisplayNames(tool);
    }

    private static IEnumerable<TestCaseData> NotCallableRows()
    {
        yield return Row(Accessibility, "ChangeAccessibility");
        yield return Row(TypeMove, "MoveType");
        yield return Row(NameSearch, "Search");
        yield return Row(FileSync, "SyncTypeAndFilename");
        yield return Row(Retarget, "RetargetForwarderCallers");

        static TestCaseData Row(IEngineHint fact, string tool)
            => new TestCaseData(fact, tool).SetArgDisplayNames(tool);
    }

    [TestCaseSource(nameof(CallableRows))]
    public void Fact_WhenToolCallable_RendersItsCall(IEngineHint fact, string tool, Dictionary<string, string> arguments)
    {
        var hints = Render(fact, new RenderContext(null, _ => true));

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Tool, Is.EqualTo(tool));
        Assert.That(hints[0].Arguments, Is.EquivalentTo(arguments));
    }

    [TestCaseSource(nameof(NotCallableRows))]
    public void Fact_WhenToolNotCallable_RendersNothing(IEngineHint fact, string tool)
    {
        var hints = Render(fact, new RenderContext(null, name => name != tool));

        Assert.That(hints, Is.Empty);
    }
}
