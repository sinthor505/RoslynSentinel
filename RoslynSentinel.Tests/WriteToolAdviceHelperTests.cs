using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ToolSurface;

namespace RoslynSentinel.Tests;

/// <summary>
/// Guards the one invariant that matters here: advice never names a tool the server didn't
/// register. Run 20260910-013550-398 livelocked for 24 turns on a size error whose only stated
/// escape hatch was WriteFileTool, which that run had gated off -> the advice was unfollowable.
/// </summary>
/// <remarks>
/// Plain unit tests with no server bootstrap: <see cref="WriteToolAdviceHelper"/> takes the
/// callability predicate as a constructor argument, so each case can just pass the tool groups it
/// wants. The server wiring to <see cref="ActiveToolSurface.IsCallable"/> is covered by ClaudeLeanModeTests.
/// </remarks>
[TestFixture]
public class WriteToolAdviceHelperTests
{
    private const string WholeFileWriteClass = "WholeFileWriteTools";
    private const string RefactoringClass = "RefactoringStructuralTools";

    private static WriteToolAdviceHelper HelperFor(params string[] classes)
    {
        var callable = new HashSet<string>(StringComparer.Ordinal);
        if (classes.Contains(WholeFileWriteClass))
        {
            callable.UnionWith(["WriteFile", "DeleteFile", "ApplyDiff", "ApplyUnifiedDiff"]);
        }

        if (classes.Contains(RefactoringClass))
        {
            callable.Add("Member");
        }

        return new WriteToolAdviceHelper(callable.Contains);
    }

    [Test]
    public void IsExposed_UnknownToolName_ReturnsFalse()
    {
        // A name that is not an escape-hatch tool can't be vouched for, so it must not be advertised ->
        // even on the all-exposed helper.
        var helper = WriteToolAdviceHelper.WithAllToolsExposed();

        Assert.That(helper.IsExposed("SomeToolThatDoesNotExist"), Is.False);
    }

    [Test]
    public void IsExposed_LiveFilter_FollowsRuntimeEnableAndDisable_AndAdviceDropsTheToolWhenDisabled()
    {
        // The predicate is read on each use, so a runtime name switch shows in IsExposed and in the advice on the
        // next call, with no new helper built.
        var filter = new ToolSurfaceFilter(["WriteFile"], []);
        var helper = new WriteToolAdviceHelper(filter.IsEnabled);

        Assert.That(helper.IsExposed("WriteFile"), Is.True, "enabled at startup");
        Assert.That(helper.AdviseForOversizedEdit("ReplaceSnippet").ToolNames, Does.Contain("WriteFile"));

        filter.Set("WriteFile", false);
        Assert.That(helper.IsExposed("WriteFile"), Is.False, "a runtime disable is seen on the next call");
        Assert.That(helper.AdviseForOversizedEdit("ReplaceSnippet").ToolNames, Does.Not.Contain("WriteFile"));

        filter.Set("WriteFile", true);
        Assert.That(helper.IsExposed("WriteFile"), Is.True, "a runtime enable is seen on the next call");
    }

    [Test]
    public void AdviseForOversizedEdit_AllToolsExposed_NamesMemberReplaceFirst()
    {
        // An oversized snippet is almost always a whole-member rewrite, so MemberTool(replace) must
        // lead - the old WriteFileTool-first order steered agents to a whole-file rewrite instead.
        var helper = HelperFor([WholeFileWriteClass, RefactoringClass]);

        var advice = helper.AdviseForOversizedEdit("ReplaceSnippet");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(advice.Route, Is.EqualTo(WriteEscapeRoute.StructuredEdit));
            Assert.That(advice.ToolNames[0], Is.EqualTo("Member"));
            Assert.That(advice.Sentence, Does.StartWith("If you are replacing a whole method/property/constructor, use ").And.Contain("Member(reason:").And.Contain("operation: replace"));
            Assert.That(advice.Sentence, Does.Contain("ApplyDiff"));
            Assert.That(advice.Sentence, Does.Contain("smaller ReplaceSnippet calls"));
        }
    }

    [Test]
    public void AdviseForOversizedEdit_WriteFileExposed_IsNamedLastAfterMemberAndDiff()
    {
        var helper = HelperFor([WholeFileWriteClass, RefactoringClass]);

        var advice = helper.AdviseForOversizedEdit("ReplaceSnippet");
        var sentence = advice.Sentence;
        var writeFileIndex = sentence.IndexOf("WriteFile", StringComparison.Ordinal);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(advice.Route, Is.Not.EqualTo(WriteEscapeRoute.WholeFileRewrite));
            Assert.That(advice.ToolNames[^1], Is.EqualTo("WriteFile"));
            Assert.That(writeFileIndex, Is.GreaterThan(sentence.IndexOf("Member(reason:", StringComparison.Ordinal)));
            Assert.That(writeFileIndex, Is.GreaterThan(sentence.IndexOf("ApplyDiff", StringComparison.Ordinal)));
            Assert.That(writeFileIndex, Is.GreaterThan(sentence.IndexOf("smaller ReplaceSnippet calls", StringComparison.Ordinal)));
            Assert.That(sentence, Does.Contain("Only if you are genuinely rewriting most of the file, use ").And.Contain("WriteFile(reason:").And.Contain("ReplaceFile"));
        }
    }

    [Test]
    public void AdviseForOversizedEdit_OnlyWholeFileWriteClass_PrefersDiffAndStillPutsWriteFileLast()
    {
        var helper = HelperFor([WholeFileWriteClass]);

        var advice = helper.AdviseForOversizedEdit("ReplaceSnippet");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(advice.Route, Is.EqualTo(WriteEscapeRoute.UnifiedDiff));
            Assert.That(advice.Sentence, Does.Not.Contain("Member"));
            Assert.That(advice.ToolNames[^1], Is.EqualTo("WriteFile"));
            Assert.That(advice.Sentence.IndexOf("WriteFile", StringComparison.Ordinal),
                Is.GreaterThan(advice.Sentence.IndexOf("ApplyDiff", StringComparison.Ordinal)));
        }
    }

    [Test]
    public void AdviseForOversizedEdit_NoWholeFileWriteClass_FallsBackToStructuralTools()
    {
        // The exact run-398 gating: WholeFileWriteTools is off, so all four of WriteFileTool,
        // DeleteFileTool, ApplyDiffTool and ApplyUnifiedDiffTool are unmentionable at once.
        var helper = HelperFor([RefactoringClass]);

        var advice = helper.AdviseForOversizedEdit("ReplaceSnippet");

        Assert.That(advice.Route, Is.EqualTo(WriteEscapeRoute.StructuredEdit));
        Assert.That(advice.Sentence, Does.Not.Contain("WriteFile"));
        Assert.That(advice.Sentence, Does.Not.Contain("ApplyDiff"));
        Assert.That(advice.Sentence, Does.Not.Contain("ApplyUnifiedDiff"));
        Assert.That(advice.Sentence, Does.Contain("ReplaceSnippet"), "must still say how to proceed");
    }

    [Test]
    public void AdviseForOversizedEdit_NoWriteToolAtAll_StillReturnsAReachableRoute()
    {
        var helper = HelperFor([]);

        var advice = helper.AdviseForOversizedEdit("ReplaceSnippet");

        Assert.That(advice.Route, Is.EqualTo(WriteEscapeRoute.SplitIntoSmallerEdits));
        Assert.That(advice.ToolNames, Is.Not.Empty, "advice must never be empty");
        Assert.That(advice.Sentence, Does.Contain("ReplaceSnippet"));
    }

    [Test]
    public void AdviseForOversizedEdit_NamesOnlyRegisteredTools_AcrossEveryClassSubset()
    {
        // Exhaustive over the two classes that declare escape-hatch tools: whatever the subset,
        // every tool named in the advice must be exposed. This is the invariant, stated directly.
        string[][] subsets =
        [
            [],
            [WholeFileWriteClass],
            [RefactoringClass],
            [WholeFileWriteClass, RefactoringClass],
        ];

        foreach (var subset in subsets)
        {
            var helper = HelperFor(subset);
            var advice = helper.AdviseForOversizedEdit("ReplaceSnippet");

            foreach (var toolName in advice.ToolNames)
            {
                // The split step names the rejecting tool itself, which is by definition callable
                // (the agent just called it) but isn't in the escape-hatch map.
                if (toolName == "ReplaceSnippet")
                {
                    continue;
                }

                Assert.That(helper.IsExposed(toolName), Is.True,
                    $"advice for classes [{string.Join(", ", subset)}] named unexposed tool '{toolName}'");
            }
        }
    }

    [Test]
    public void WithAllToolsExposed_ExposesEveryEscapeHatchTool()
    {
        var helper = WriteToolAdviceHelper.WithAllToolsExposed();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(helper.IsExposed("WriteFile"), Is.True);
            Assert.That(helper.IsExposed("ApplyUnifiedDiff"), Is.True);
            Assert.That(helper.IsExposed("Member"), Is.True);
        }
    }

    [Test]
    public void AdviseForOversizedEdit_SingleMemberShape_KeepsWholeMemberWordingAndNamesMember()
    {
        // One declaration per call is exactly what Member(replace) takes, so a single-member rejection keeps the original whole-member sentence.
        var helper = HelperFor([WholeFileWriteClass, RefactoringClass]);

        var advice = helper.AdviseForOversizedEdit("ReplaceSnippet", RejectedContentShape.SingleMember);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(advice.Sentence, Does.Contain("whole method/property/constructor"));
            Assert.That(advice.Sentence, Does.Contain("Member(reason:"));
            Assert.That(advice.ToolNames[0], Is.EqualTo("Member"));
        }
    }

    [Test]
    public void AdviseForOversizedEdit_MultipleMembersShape_SaysSeveralMembersNotWholeMember()
    {
        // addMember takes several declarations in one call; replace takes one existing member plus any declarations after it, so the advice names both.
        var helper = HelperFor([WholeFileWriteClass, RefactoringClass]);

        var advice = helper.AdviseForOversizedEdit("ReplaceSnippet", RejectedContentShape.MultipleMembers);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(advice.Sentence, Does.Contain("several members"));
            Assert.That(advice.Sentence, Does.Contain("Member call"));
            Assert.That(advice.Sentence, Does.Contain("addMember"));
            Assert.That(advice.Sentence, Does.Contain("replace"));
            Assert.That(advice.Sentence, Does.Contain("adds any further declarations after it"));
            Assert.That(advice.Sentence, Does.Not.Contain("one call per member"));
            Assert.That(advice.Sentence, Does.Not.Contain("whole method/property/constructor"));
        }
    }

    [Test]
    public void AdviseForOversizedEdit_FileLevelShape_SaysUsingsNotWholeMember()
    {
        // Usings and whole type declarations cannot go through Member(replace) at all, so the advice must say so.
        var helper = HelperFor([WholeFileWriteClass, RefactoringClass]);

        var advice = helper.AdviseForOversizedEdit("ReplaceSnippet", RejectedContentShape.FileLevel);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(advice.Sentence, Does.Contain("usings"));
            Assert.That(advice.Sentence, Does.Contain("after it"));
            Assert.That(advice.Sentence, Does.Not.Contain("whole method/property/constructor"));
        }
    }

    [Test]
    public void AdviseForOversizedEdit_MemberNotExposed_MultipleMembersAndFileLevelNameNeitherMemberNorAddMember()
    {
        // The neighbouring ToolNames test checks only advice.ToolNames, not the sentence prose, so this case guards a gated tool being named in the text.
        var helper = HelperFor([WholeFileWriteClass]);

        var multiple = helper.AdviseForOversizedEdit("ReplaceSnippet", RejectedContentShape.MultipleMembers);
        var fileLevel = helper.AdviseForOversizedEdit("ReplaceSnippet", RejectedContentShape.FileLevel);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(multiple.Sentence, Does.Not.Contain("Member"));
            Assert.That(multiple.Sentence, Does.Not.Contain("addMember"));
            Assert.That(fileLevel.Sentence, Does.Not.Contain("Member"));
            Assert.That(fileLevel.Sentence, Does.Not.Contain("addMember"));
        }
    }

    [Test]
    public void AdviseForOversizedEdit_EveryShape_NamesOnlyExposedToolsWithAndWithoutMember()
    {
        // The shape only changes wording, never the tool set: for every shape, with Member exposed and
        // with Member gated off, every tool named must be exposed.
        RejectedContentShape[] shapes =
        [
            RejectedContentShape.Unspecified,
            RejectedContentShape.SingleMember,
            RejectedContentShape.MultipleMembers,
            RejectedContentShape.FileLevel,
        ];
        var helpers = new[]
        {
            WriteToolAdviceHelper.WithAllToolsExposed(),
            HelperFor([WholeFileWriteClass]),
        };

        foreach (var shape in shapes)
        {
            foreach (var helper in helpers)
            {
                var advice = helper.AdviseForOversizedEdit("ReplaceSnippet", shape);

                foreach (var toolName in advice.ToolNames)
                {
                    // The split step names the rejecting tool itself, which is callable by definition.
                    if (toolName == "ReplaceSnippet")
                    {
                        continue;
                    }

                    Assert.That(helper.IsExposed(toolName), Is.True,
                        $"shape {shape} named unexposed tool '{toolName}'");
                }
            }
        }
    }
}
