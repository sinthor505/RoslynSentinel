using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>Member(replace) of a whole class or record reports the members it removes in OtherData.</summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("RefactoringStructuralTools")]
public sealed class MemberReplaceTypeToolTests
{
    private const string ClassSource = "namespace ContosoOrders.Core;\r\n\r\npublic class Totals\r\n{\r\n    public int Count() => 1;\r\n\r\n    public int Sum() => 2;\r\n}\r\n";

    private const string RecordSource = "namespace ContosoOrders.Core;\r\n\r\npublic record Totals\r\n{\r\n    public int Count() => 1;\r\n\r\n    public int Sum() => 2;\r\n}\r\n";

    [TestCase(ClassSource, "public class Totals\r\n{\r\n    public int Count() => 3;\r\n}", false)]
    [TestCase(RecordSource, "public record Totals\r\n{\r\n    public int Count() => 3;\r\n}", false)]
    [TestCase(ClassSource, "public class Totals\r\n{\r\n    public int Count() => 3;\r\n}", true)]
    [Category("MessageTextSubject")]
    public async Task Member_Replace_TypeOmittingAMember_ReportsItInOtherDataAsync(string source, string newMemberSource, bool dryRun)
    {
        using var workspace = InMemoryWorkspace.Create(("Totals.cs", source));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Totals.cs"), operation: MemberAction.replace, memberName: "Totals", newMemberSource: newMemberSource, dryRun: dryRun, autoStage: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var notes = MemberNotes(result.SuccessData);
        Assert.That(notes, Has.Count.EqualTo(1));
        Assert.That(notes[0].Severity, Is.EqualTo(FindingSeverity.Caution));
        Assert.That(notes[0].Message, Does.Contain("Sum()"));
        Assert.That(workspace.ReadText("Totals.cs").Contains("Sum()", StringComparison.Ordinal), Is.EqualTo(dryRun));
    }

    [TestCase(ClassSource, "public class Totals\r\n{\r\n    public int Count() => 3;\r\n\r\n    public int Sum() => 4;\r\n}")]
    [TestCase(RecordSource, "public record Totals\r\n{\r\n    public int Count() => 3;\r\n\r\n    public int Sum() => 4;\r\n}")]
    public async Task Member_Replace_TypeKeepingEveryMember_ReportsNoneAsync(string source, string newMemberSource)
    {
        using var workspace = InMemoryWorkspace.Create(("Totals.cs", source));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Totals.cs"), operation: MemberAction.replace, memberName: "Totals", newMemberSource: newMemberSource, autoStage: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(MemberNotes(result.SuccessData), Is.Empty);
        Assert.That(workspace.ReadText("Totals.cs"), Does.Contain("=> 4"));
    }

    [Test]
    public async Task Member_Replace_OneLineStruct_ReadyReplaceSnippetCallReplacesItAsync()
    {
        const string source = "namespace ContosoOrders.Core;\r\n\r\npublic struct Totals { }\r\n";
        using var workspace = InMemoryWorkspace.Create(("Totals.cs", source));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var refusal = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Totals.cs"), operation: MemberAction.replace, memberName: "Totals", newMemberSource: "public struct Totals { public int Count; }", autoStage: true));

        ErrorAssert.Is(refusal.ErrorData, FailureCode.TargetIneligible);
        Assert.That(workspace.ReadText("Totals.cs"), Is.EqualTo(source));
        var call = refusal.ErrorData!.Facts.OfType<TypeReplaceHint>().Single();
        Assert.That(call.Key, Is.EqualTo(TypeReplaceHintKey.SingleLine));
        Assert.That(call.MatchLine, Is.EqualTo(3));

        var replaced = await TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager).WorkspaceFileEdit.ReplaceSnippet(
            reason: "run the ready ReplaceSnippet call from the refusal",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf("Totals.cs"),
            oldContent: call.OldContent,
            newContent: "public struct Totals { public int Count; }",
            matchLine: call.MatchLine));

        Assert.That(replaced.IsError, Is.False, replaced.ErrorData?.Message);
        Assert.That(workspace.ReadText("Totals.cs"), Does.Contain("public struct Totals { public int Count; }"));
    }

    private static List<OtherDataItem> MemberNotes(object? successData)
    {
        Assert.That(successData, Is.InstanceOf<AppliedChangeSummary>());
        return (((AppliedChangeSummary)successData!).OtherData ?? []).Where(item => item.Source == OtherDataItem.Sources.Member).ToList();
    }
}
