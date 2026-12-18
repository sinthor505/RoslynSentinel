using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Tools.Basic;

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
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.MemberTool(reason: "test message", workspace.PathOf("Totals.cs"), MemberAction.replace, memberName: "Totals", newMemberSource: newMemberSource, dryRun: dryRun));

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
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.MemberTool(reason: "test message", workspace.PathOf("Totals.cs"), MemberAction.replace, memberName: "Totals", newMemberSource: newMemberSource));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(MemberNotes(result.SuccessData), Is.Empty);
        Assert.That(workspace.ReadText("Totals.cs"), Does.Contain("=> 4"));
    }

    [Test]
    public async Task Member_Replace_OneLineStruct_ReadyReplaceSnippetCallReplacesItAsync()
    {
        const string source = "namespace ContosoOrders.Core;\r\n\r\npublic struct Totals { }\r\n";
        using var workspace = InMemoryWorkspace.Create(("Totals.cs", source));
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);

        var refusal = await TestCall.Run(() => tools.MemberTool(reason: "test message", workspace.PathOf("Totals.cs"), MemberAction.replace, memberName: "Totals", newMemberSource: "public struct Totals { public int Count; }"));

        ErrorAssert.Is(refusal.ErrorData, FailureCode.TargetIneligible);
        Assert.That(workspace.ReadText("Totals.cs"), Is.EqualTo(source));
        var call = System.Text.RegularExpressions.Regex.Match(refusal.ErrorData!.Message, @"oldContent:\s*\x22([^\x22]*)\x22.*matchLine:\s*(\d+)");
        Assert.That(call.Success, Is.True, "the refusal carries a ReplaceSnippet call with oldContent and matchLine");

        var replaced = await TestCall.Run(() => Support.Basic.TestTools.WorkspaceTools(workspace.Manager).ReplaceSnippetTool(
            reason: "run the ready ReplaceSnippet call from the refusal",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf("Totals.cs"),
            oldContent: call.Groups[1].Value,
            newContent: "public struct Totals { public int Count; }",
            matchLine: int.Parse(call.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture)));

        Assert.That(replaced.IsError, Is.False, replaced.ErrorData?.Message);
        Assert.That(workspace.ReadText("Totals.cs"), Does.Contain("public struct Totals { public int Count; }"));
    }

    private static List<OtherDataItem> MemberNotes(object? successData)
    {
        Assert.That(successData, Is.InstanceOf<AppliedChangeSummary>());
        return (((AppliedChangeSummary)successData!).OtherData ?? []).Where(item => item.Source == OtherDataItem.Sources.Member).ToList();
    }
}
