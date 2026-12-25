using RoslynSentinel.Common;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Paging;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Services.Basic;

// Both member-read entry points (ReadFile memberName, Member view) name the line to continue at when the source is cut.
// NonParallelizable: the inline budget is static state that other fixtures reconfigure.
[TestFixture]
[NonParallelizable]
public sealed class MemberSourcePagingTests
{
    // Line 1 is the class, line 2 its brace, so the method's declaration is on line 3.
    private const int MethodStartLine = 3;

    public enum EntryPoint
    {
        ReadFileMemberName,
        MemberView,
    }

    [TestCase(EntryPoint.ReadFileMemberName)]
    [TestCase(EntryPoint.MemberView)]
    public async Task MemberRead_PastTheLineCap_NamesTheNextLineAsync(EntryPoint entryPoint)
    {
        const int bodyLines = 300;
        var source = ClassWithMethod(bodyLines, "x++;");

        var view = await ReadBigAsync(source, entryPoint);

        var returnedLines = view.Member.Source.Split('\n').Length;
        Assert.That(ContentBudget.WireLength(view.Member.Source), Is.LessThan(LargeResultHelper.BudgetChars(InlineBudgetClass.Default)), "fixture sanity: only the line cap cuts");
        Assert.That(view.Member.IsComplete, Is.False);
        Assert.That(view.Member.MemberStartLine, Is.EqualTo(MethodStartLine));
        Assert.That(view.NextStartLine, Is.EqualTo(MethodStartLine + returnedLines));
        Assert.That(view.Member.ReturnedStartLine, Is.EqualTo(MethodStartLine));
        Assert.That(view.Member.ReturnedEndLine, Is.EqualTo(MethodStartLine + returnedLines - 1));
        Assert.That(view.Member.MemberEndLine, Is.EqualTo(MethodStartLine + bodyLines + 2));
    }

    [TestCase(EntryPoint.ReadFileMemberName)]
    [TestCase(EntryPoint.MemberView)]
    public async Task MemberRead_ThatFits_HasNoReturnedRangeAsync(EntryPoint entryPoint)
    {
        var view = await ReadBigAsync(ClassWithMethod(3, "x++;"), entryPoint);

        Assert.That(view.Member.IsComplete, Is.True);
        Assert.That(view.Member.ReturnedStartLine, Is.Null);
        Assert.That(view.Member.ReturnedEndLine, Is.Null);
    }

    [TestCase(EntryPoint.ReadFileMemberName)]
    [TestCase(EntryPoint.MemberView)]
    public async Task MemberRead_OverTheInlineBudget_CutsAtAWholeLineAndNamesTheNextLineAsync(EntryPoint entryPoint)
    {
        const int bodyLines = 150;
        // Long enough that the 150 lines are twice the offload threshold, while staying under the line cap.
        int lineLength = 2 * LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default) / bodyLines;
        var source = ClassWithMethod(bodyLines, "// " + new string('a', lineLength));

        var view = await ReadBigAsync(source, entryPoint);

        var returnedLines = view.Member.Source.Count(c => c == '\n');
        Assert.That(view.Member.IsComplete, Is.False);
        Assert.That(view.Member.Source, Does.EndWith("\n"));
        Assert.That(source.Substring(source.IndexOf("public void Big", StringComparison.Ordinal)), Does.StartWith(view.Member.Source));
        Assert.That(ContentBudget.WireLength(view.Member.Source), Is.LessThanOrEqualTo(LargeResultHelper.BudgetChars(InlineBudgetClass.Default)));
        Assert.That(returnedLines, Is.GreaterThan(0).And.LessThan(bodyLines));
        Assert.That(view.NextStartLine, Is.EqualTo(MethodStartLine + returnedLines));
        Assert.That(view.Member.ReturnedStartLine, Is.EqualTo(MethodStartLine));
        Assert.That(view.Member.ReturnedEndLine, Is.EqualTo(MethodStartLine + returnedLines - 1));
        Assert.That(view.Member.MemberEndLine, Is.EqualTo(MethodStartLine + bodyLines + 2));
    }

    [TestCase(EntryPoint.ReadFileMemberName)]
    [TestCase(EntryPoint.MemberView)]
    public async Task MemberRead_LongFirstLine_IsReturnedAloneWithNoticeAsync(EntryPoint entryPoint)
    {
        var longComment = new string('x', 2 * LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default));
        var source = $"public class Holder\n{{\n    public void Big() // {longComment}\n    {{\n    }}\n}}\n";

        var view = await ReadBigAsync(source, entryPoint);

        Assert.That(view.Notice, Is.EqualTo(ReadNotice.LineExceedsBudget));
        Assert.That(view.NextStartLine, Is.EqualTo(MethodStartLine + 1));
        Assert.That(view.Member.IsComplete, Is.False);
        Assert.That(view.Member.Source.Count(c => c == '\n'), Is.EqualTo(1));
        var next = (RoslynSentinel.Engines.Core.NotFound.ReadTargetHint)view.OtherData!.Single(i => i.Source == nameof(ReadNotice.LineExceedsBudget)).Fact!;
        Assert.That(next.StartLine, Is.EqualTo(view.NextStartLine));
    }

    [Test]
    public void ConstructorViewOfATypeName_CarriesThePreferredTargetClassRetry()
    {
        var member = new SymbolNavigationEngine.MemberSourceInfo("Order", "constructor", "public Order() { }", 1, 1, true) { IsConstructorForTypeName = true };

        var view = RoslynSentinel.Services.Core.Navigation.MemberSourcePaging.ToViewResult(member, "note", "Order.cs");

        var retry = (RetryInputsHint)view.OtherData!.Single().Fact!;
        Assert.That(retry.Set["preferredTarget"], Is.EqualTo("class"));
        Assert.That(retry.Remove, Is.EqualTo(new[] { "contextSnippet", "lineBefore", "lineAfter" }));
    }

    [TestCase(EntryPoint.ReadFileMemberName)]
    [TestCase(EntryPoint.MemberView)]
    public async Task MemberRead_WithAShadowedLocalFunction_OffersItsContainerNameAsync(EntryPoint entryPoint)
    {
        const string source = "public class Holder\n{\n    public int Big() => 1;\n\n    public void Run()\n    {\n        int Big() => 2;\n    }\n}\n";

        var view = await ReadBigAsync(source, entryPoint);

        var retry = (RetryInputsHint)view.OtherData!.Single().Fact!;
        Assert.That(retry.Set, Is.EqualTo(new Dictionary<string, string> { ["containerName"] = "Run" }));
    }

    private static string ClassWithMethod(int bodyLines, string bodyLine) =>
        "public class Holder\n{\n    public void Big()\n    {\n"
        + string.Concat(Enumerable.Repeat($"        {bodyLine}\n", bodyLines))
        + "    }\n}\n";

    private static async Task<MemberSourceViewResult> ReadBigAsync(string source, EntryPoint entryPoint)
    {
        using var workspace = InMemoryWorkspace.Create(("Holder.cs", source));
        var path = workspace.PathOf("Holder.cs");

        if (entryPoint == EntryPoint.ReadFileMemberName)
        {
            var read = await RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager).WorkspaceFileEdit.ReadFile(reason: "test message", filePath: path, memberName: "Big");
            Assert.That(ServiceError.IsError(read), Is.False);
            return (MemberSourceViewResult)read;
        }

        var viewed = await RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager).Member(reason: "test message", filePath: path, operation: MemberAction.view, memberName: "Big", autoStage: true);
        Assert.That(ServiceError.IsError(viewed), Is.False);
        return (MemberSourceViewResult)viewed;
    }
}
