using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Tests.Harness;

namespace RoslynSentinel.Tests.ModelEval;

// DTO-EXEMPT: static name lists, no data carrier.
/// <summary>
/// Tool-name lists the Live model-eval fixtures share (read-only block lists, the minimal schema list, the edit-tool
/// error metric). EvalToolNameListsDriftTests checks them against the shipped eval-lean toolset, so a toolset
/// change that leaves a list stale fails a fast test instead of silently weakening a live fixture.
/// </summary>
public static class EvalToolNameLists
{
    /// <summary>Tools eval-lean serves that write to the workspace or to disk.</summary>
    public static readonly IReadOnlySet<string> LeanWriteToolNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "ReplaceSnippet", "ReplaceRange", "Member", "RenameSymbol", "CreateFile", "UndoChange",
        "ChangeSignature", "ChangeAccessibility", "ModifyModifier", "UsingDirective",
    };

    /// <summary>Tools eval-lean serves that only read or build.</summary>
    public static readonly IReadOnlySet<string> LeanReadToolNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "ReadFile", "GetFileOutline", "Search", "ListSolutionItems", "GetLargeResult", "GetMethodSource", "Build", "RunTest",
    };

    /// <summary>Write tools of the eval-full surface that eval-lean does not serve; kept in block lists so a full-surface run stays read-only.</summary>
    public static readonly IReadOnlySet<string> FullOnlyWriteToolNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "ApplyDiff", "ApplyUnifiedDiff", "WriteFile", "DeleteFile",
    };

    /// <summary>Tools some fixture prompts name that eval-lean does not serve; fixtures add them on top of the toolset.</summary>
    public static readonly IReadOnlySet<string> FixtureAddedToolNames = new HashSet<string>(StringComparer.Ordinal) { "ListAll" };

    /// <summary>Tools a read-only fixture (plan-only, paging, plan and verify phases) refuses: every lean write tool plus the full-only ones.</summary>
    public static readonly IReadOnlySet<string> ReadOnlyBlockedToolNames =
        new HashSet<string>(LeanWriteToolNames.Concat(FullOnlyWriteToolNames), StringComparer.Ordinal);

    /// <summary>Narrow schema for PlanImplementVerify when LlmOptions.MinimalToolSchema is set: read tools, a general edit pair and the few tools the fixture needs.</summary>
    public static readonly IReadOnlySet<string> PlanImplementVerifyMinimalToolNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "ReadFile", "Search", "Build", "ListAll", "ListSolutionItems",
        "ReplaceSnippet", "Member", "ChangeAccessibility", "UsingDirective", "ModifyModifier",
    };

    /// <summary>The served edit tools whose failed calls the size-threshold sweep counts.</summary>
    public static readonly IReadOnlySet<string> SizeThresholdEditToolNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "ReplaceSnippet", "Member",
    };
}

/// <summary>Fails when a Live fixture's tool-name list drifts from the shipped eval-lean toolset. No model needed.</summary>
[TestFixture]
public class EvalToolNameListsDriftTests
{
    private static HashSet<string> LeanNames() =>
        new(ModelEvalSurface.Resolve(ToolSurfaceNames.EvalLean).EnabledToolNames, StringComparer.Ordinal);

    [Test]
    public void LeanWriteAndReadLists_PartitionTheLeanToolset()
    {
        var lean = LeanNames();
        var classified = EvalToolNameLists.LeanWriteToolNames.Concat(EvalToolNameLists.LeanReadToolNames).ToHashSet(StringComparer.Ordinal);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(lean.Except(classified).OrderBy(n => n).ToList(), Is.Empty, "lean tools in neither list");
            Assert.That(classified.Except(lean).OrderBy(n => n).ToList(), Is.Empty, "listed tools lean does not serve");
            Assert.That(EvalToolNameLists.LeanWriteToolNames.Intersect(EvalToolNameLists.LeanReadToolNames), Is.Empty);
        }
    }

    [Test]
    public void ReadOnlyBlockedToolNames_CoverEveryLeanWriteTool_AndNameOnlyKnownTools()
    {
        var blocked = EvalToolNameLists.ReadOnlyBlockedToolNames;
        var known = LeanNames().Concat(EvalToolNameLists.FullOnlyWriteToolNames).ToHashSet(StringComparer.Ordinal);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(EvalToolNameLists.LeanWriteToolNames.Except(blocked).OrderBy(n => n).ToList(), Is.Empty, "write tools not blocked");
            Assert.That(blocked.Except(known).OrderBy(n => n).ToList(), Is.Empty, "blocked names that no surface serves");
            Assert.That(blocked.Intersect(EvalToolNameLists.LeanReadToolNames), Is.Empty, "read tools must stay available");
        }
    }

    [Test]
    public void PlanImplementVerifyMinimalToolNames_AreServed_AndIncludeAGeneralEditTool()
    {
        var minimal = EvalToolNameLists.PlanImplementVerifyMinimalToolNames;
        var served = LeanNames().Concat(EvalToolNameLists.FixtureAddedToolNames).ToHashSet(StringComparer.Ordinal);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(minimal.Except(served).OrderBy(n => n).ToList(), Is.Empty, "minimal names that are not served");
            Assert.That(minimal, Does.Contain("ReplaceSnippet"));
            Assert.That(minimal, Does.Contain("Member"));
        }
    }

    [Test]
    public void SizeThresholdEditToolNames_AreServedWriteTools()
    {
        var edit = EvalToolNameLists.SizeThresholdEditToolNames;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(edit, Is.Not.Empty);
            Assert.That(edit.Except(LeanNames()).ToList(), Is.Empty, "counted edit tools lean does not serve");
            Assert.That(edit.Except(EvalToolNameLists.LeanWriteToolNames).ToList(), Is.Empty);
        }
    }
}
