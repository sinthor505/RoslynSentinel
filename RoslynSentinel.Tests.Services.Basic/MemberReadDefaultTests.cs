// Service-layer coverage for the member-read default setting: with `class` a null preferredTarget reaches the engine as
// class, an explicit preferredTarget wins, and the automatic pick is carried for the note on ReadFile and Member(view).

using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Rendering;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Services.Core.Vocabulary;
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

        Assert.That(ServiceError.IsError(result), Is.False);
        var view = (MemberSourceViewResult)result;
        Assert.That(view.Member.Kind, Is.EqualTo("class"));
        Assert.That(view.Selection?.Rule, Is.EqualTo(SelectionRules.TypeOverMembers));
        Assert.That(CandidateCallRenderer.RenderSelectionHints(view.Selection!, toolName, null, _ => true), Is.Not.Empty);
    }

    [TestCase("ReadFile")]
    [TestCase("Member")]
    public async Task StrictSetting_OmittedPreferredTarget_IsAmbiguousAsync(string toolName)
    {
        MemberReadDefaultOptions.Configure([]);

        var error = await ServiceError.ExpectAsync(() => ReadAsync(toolName, TypeAndMember, null));

        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
    }

    [TestCase("ReadFile")]
    [TestCase("Member")]
    public async Task ClassSetting_ExplicitPreferredTarget_WinsOverTheSettingAsync(string toolName)
    {
        MemberReadDefaultOptions.Configure(["--member-read-default", "class"]);

        var result = await ReadAsync(toolName, TypeAndConstructor, PreferredTarget.constructor);

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(((MemberSourceViewResult)result).Member.Kind, Is.EqualTo("constructor"));
    }

    private static async Task<object> ReadAsync(string toolName, string source, PreferredTarget? preferredTarget)
    {
        using var workspace = InMemoryWorkspace.Create((FileName, source));
        if (toolName == "ReadFile")
        {
            var files = TestTools.Create<WorkspaceFileEditService>(workspace.Manager);
            return await files.ReadFile(reason: "read default service test", filePath: workspace.PathOf(FileName), memberName: "Widget", preferredTarget: preferredTarget);
        }

        var members = TestTools.Create<RefactoringStructuralService>(workspace.Manager);
        return await members.Member(reason: "read default service test", filePath: workspace.PathOf(FileName), operation: MemberAction.view, memberName: "Widget", preferredTarget: preferredTarget);
    }
}
