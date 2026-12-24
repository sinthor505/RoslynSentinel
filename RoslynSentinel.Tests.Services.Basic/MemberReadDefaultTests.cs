// Service-layer coverage for the member-read default setting: with `class` a null preferredTarget reaches the engine as
// class, an explicit preferredTarget wins, and the automatic pick is carried for the note on ReadFile and Member(view).

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.Resolution;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Rendering;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Category("RefactoringStructuralImpl")]
[NonParallelizable]
public class MemberReadDefaultTests
{
    // The type shares its name with a property of another type, so strict refuses and class picks the type.
    private const string TypeAndMember = "public class Widget { }\npublic class Other { public int Widget => 1; }";
    private const string TypeAndConstructor = "public class Widget { public Widget() { } }";
    private const string FileName = "Widgets.cs";

    [TearDown]
    public void TearDown() => MemberReadDefaultOptions.Configure([]);

    [TestCase("ReadFile")]
    [TestCase("Member")]
    public async Task ClassSetting_OmittedPreferredTarget_ReturnsTheTypeWithANoteAsync(string toolName)
    {
        MemberReadDefaultOptions.Configure(["--member-read-default", "class"]);

        var result = await ReadAsync(toolName, TypeAndMember, null);

        Assert.That(result.IsError, Is.False, result.ErrorData?.ErrorCode + ": " + result.ErrorData?.Message);
        var view = (MemberSourceViewResult)result.SuccessData!;
        Assert.That(view.Member.Kind, Is.EqualTo("class"));
        Assert.That(view.Selection?.Rule, Is.EqualTo(SelectionRules.TypeOverMembers));
        Assert.That(CandidateCallRenderer.RenderSelectionNote(view.Selection!, toolName, null), Is.Not.Null);
    }

    [TestCase("ReadFile")]
    [TestCase("Member")]
    public async Task StrictSetting_OmittedPreferredTarget_IsAmbiguousAsync(string toolName)
    {
        MemberReadDefaultOptions.Configure([]);

        var result = await ReadAsync(toolName, TypeAndMember, null);

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
    }

    [TestCase("ReadFile")]
    [TestCase("Member")]
    public async Task ClassSetting_ExplicitPreferredTarget_WinsOverTheSettingAsync(string toolName)
    {
        MemberReadDefaultOptions.Configure(["--member-read-default", "class"]);

        var result = await ReadAsync(toolName, TypeAndConstructor, PreferredTarget.constructor);

        Assert.That(result.IsError, Is.False, result.ErrorData?.ErrorCode + ": " + result.ErrorData?.Message);
        Assert.That(((MemberSourceViewResult)result.SuccessData!).Member.Kind, Is.EqualTo("constructor"));
    }

    private static async Task<SentinelCallToolResult<object>> ReadAsync(string toolName, string source, PreferredTarget? preferredTarget)
    {
        using var workspace = InMemoryWorkspace.Create((FileName, source));
        if (toolName == "ReadFile")
        {
            var files = TestTools.Create<WorkspaceFileEditService>(workspace.Manager);
            return await TestCall.Run(() => files.ReadFile(reason: "read default service test", filePath: workspace.PathOf(FileName), memberName: "Widget", preferredTarget: preferredTarget));
        }

        var members = TestTools.Create<RefactoringStructuralService>(workspace.Manager);
        return await TestCall.Run(() => members.Member(reason: "read default service test", filePath: workspace.PathOf(FileName), operation: MemberAction.view, memberName: "Widget", preferredTarget: preferredTarget));
    }
}
