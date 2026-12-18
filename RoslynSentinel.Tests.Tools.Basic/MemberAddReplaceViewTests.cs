using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Tools.Basic;

// In-memory (FakeWorkspaceManager) tests split out of BatteryTwentyFourTests so they cannot leak files into the bin dir.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class MemberAddReplaceViewTests
{
    private static readonly string SimpleSource = Sources.Order;

    // The original fixture was CRLF (verbatim literals inside a CRLF file); the EOL guard compares against the document's endings.
    private static readonly string CrlfSimpleSource = SimpleSource.ReplaceLineEndings("\r\n");

    // --- MemberTool on enum containers (routes to AddEnumMemberAsync/RemoveEnumMemberAsync/ReplaceEnumMemberAsync) ---
    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task Member_Add_OnEnumContainer_AddsEnumMemberToEnum()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.MemberTool(reason: "test message", workspace.PathOf("Order.cs"), MemberAction.addMember, "Status", newMemberSource: "Cancelled"));
        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("Cancelled"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task Member_Remove_OnEnumMember_RemovesPendingFromEnum()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.MemberTool(reason: "test message", workspace.PathOf("Order.cs"), MemberAction.remove, memberName: "Pending", skipPrecheck: true));
        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var text = workspace.ReadText("Order.cs");
        Assert.That(text, Does.Not.Contain("Pending = 2"));
        Assert.That(text, Does.Contain("Active = 1"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task Member_Replace_OnEnumMember_ReplacesPendingWithInProgress()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.MemberTool(reason: "test message", workspace.PathOf("Order.cs"), MemberAction.replace, memberName: "Pending", newMemberSource: "InProgress=2"));
        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var text = workspace.ReadText("Order.cs");
        Assert.That(text, Does.Not.Contain("Pending = 2"));
        Assert.That(text, Does.Contain("InProgress"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task Member_Replace_OnTypeName_RefusalReadyReplaceRangeCallReplacesTheClassAsync()
    {
        string[] lines =
        [
            "namespace ContosoOrders.Core;",
            "",
            "/// <summary>Order totals.</summary>",
            "[Obsolete]",
            "public class OrderTotals",
            "{",
            "    public int Count() => 1;",
            "",
            "    public int Sum()",
            "    {",
            "        return 2;",
            "    }",
            "}",
        ];
        using var workspace = InMemoryWorkspace.Create(("Totals.cs", string.Join("\n", lines) + "\n"));
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);

        var refusal = await TestCall.Run(() => tools.MemberTool(reason: "test message", workspace.PathOf("Totals.cs"), MemberAction.replace, memberName: "OrderTotals", newMemberSource: "public struct OrderTotals { }"));

        RoslynSentinel.Tests.Support.ErrorAssert.Is(refusal.ErrorData, FailureCode.TargetIneligible);
        var message = refusal.ErrorData!.Message;
        var firstLineText = ReadCallArgument(message, "firstLineText");
        var lastLineText = ReadCallArgument(message, "lastLineText");

        var replacement = "/// <summary>Order totals, reworked.</summary>\npublic class OrderTotals\n{\n    public int Count() => 3;\n}";
        var replaced = await TestCall.Run(() => Support.Basic.TestTools.WorkspaceTools(workspace.Manager).ReplaceRangeTool(
            reason: "run the ready ReplaceRange call from the refusal",
            filePath: workspace.PathOf("Totals.cs"),
            firstLineText: firstLineText, lastLineText: lastLineText, newContent: replacement));

        Assert.That(replaced.IsError, Is.False, replaced.ErrorData?.Message);
        var expected = string.Join("\n", "namespace ContosoOrders.Core;", "", "/// <summary>Order totals, reworked.</summary>", "public class OrderTotals", "{", "    public int Count() => 3;", "}") + "\n";
        Assert.That(workspace.ReadText("Totals.cs").Replace("\r\n", "\n"), Is.EqualTo(expected));

        // Decodes one rendered argument from the refusal's ReplaceRange call (ToolCallHint quotes values and escapes only \ and ").
        static string ReadCallArgument(string message, string argument)
        {
            var match = System.Text.RegularExpressions.Regex.Match(message, argument + @":\s*\x22((?:[^\x22\\]|\\.)*)\x22");
            Assert.That(match.Success, Is.True, "the refusal carries a ReplaceRange call with " + argument);
            return System.Text.RegularExpressions.Regex.Replace(match.Groups[1].Value, @"\\(.)", "$1");
        }
    }

    private const string TwoVariableFieldSource = "namespace ContosoOrders.Core;\n\npublic class Counters\n{\n    /// <summary>Running counts.</summary>\n    [System.Obsolete(\"old\")]\n    private int _first = 1, _second = 2;\n}\n";

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task Member_Remove_OnMultiVariableField_IsRefusedAndReadyReplaceSnippetCallSplitsItAsync()
    {
        using var workspace = InMemoryWorkspace.Create(("Counters.cs", TwoVariableFieldSource));
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);

        var refusal = await TestCall.Run(() => tools.MemberTool(reason: "test message", workspace.PathOf("Counters.cs"), MemberAction.remove, memberName: "_first"));

        RoslynSentinel.Tests.Support.ErrorAssert.Is(refusal.ErrorData, FailureCode.TargetIneligible);
        Assert.That(workspace.ReadText("Counters.cs"), Is.EqualTo(TwoVariableFieldSource));

        var message = refusal.ErrorData!.Message;
        var matchLine = System.Text.RegularExpressions.Regex.Match(message, @"matchLine:\s*(\d+)");
        Assert.That(matchLine.Success, Is.True, "the refusal carries a ReplaceSnippet call with matchLine");

        var split = await TestCall.Run(() => Support.Basic.TestTools.WorkspaceTools(workspace.Manager).ReplaceSnippetTool(
            reason: "run the ready ReplaceSnippet call from the refusal",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf("Counters.cs"),
            oldContent: ReadCallArgument(message, "oldContent"),
            newContent: ReadCallArgument(message, "newContent"),
            matchLine: int.Parse(matchLine.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)));

        Assert.That(split.IsError, Is.False, split.ErrorData?.Message);
        var fields = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(workspace.ReadText("Counters.cs")).GetRoot()
            .DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.FieldDeclarationSyntax>().ToList();
        Assert.That(fields.Select(f => f.Declaration.Variables.Count), Is.EqualTo(new[] { 1, 1 }));
        Assert.That(fields.Select(f => f.Declaration.Variables[0].ToString()), Is.EqualTo(new[] { "_first = 1", "_second = 2" }));
        Assert.That(fields.Select(f => f.Modifiers.ToString()), Is.All.EqualTo("private"));
        Assert.That(fields.Select(f => f.AttributeLists.Count), Is.All.EqualTo(1));
        Assert.That(fields.Select(f => f.GetLeadingTrivia().ToFullString()), Is.All.Contains("Running counts."));

        var retried = await TestCall.Run(() => tools.MemberTool(reason: "test message", workspace.PathOf("Counters.cs"), MemberAction.remove, memberName: "_first"));

        Assert.That(retried.IsError, Is.False, retried.ErrorData?.Message);
        Assert.That(workspace.ReadText("Counters.cs"), Does.Not.Contain("_first").And.Contain("_second = 2"));

        // Decodes one rendered argument from the refusal's ReplaceSnippet call (ToolCallHint quotes values and escapes only \ and ").
        static string ReadCallArgument(string message, string argument)
        {
            var match = System.Text.RegularExpressions.Regex.Match(message, argument + @":\s*\x22((?:[^\x22\\]|\\.)*)\x22");
            Assert.That(match.Success, Is.True, "the refusal carries a ReplaceSnippet call with " + argument);
            return System.Text.RegularExpressions.Regex.Replace(match.Groups[1].Value, @"\\(.)", "$1");
        }
    }

    [TestCase("private int _first, // why\n        _second;")]
    [TestCase("private int _first, /* why */ _second;")]
    [TestCase("private int _first,\n#if DEBUG\n        _trace,\n#endif\n        _second;")]
    [Category("RefactoringStructuralTools")]
    [Category("MessageTextSubject")]
    public async Task Member_Remove_OnMultiVariableFieldWithInnerTrivia_OffersNoSplitCallAsync(string declaration)
    {
        var source = $"namespace ContosoOrders.Core;\n\npublic class Counters\n{{\n    {declaration}\n}}\n";
        using var workspace = InMemoryWorkspace.Create(("Counters.cs", source));
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);

        var refusal = await TestCall.Run(() => tools.MemberTool(reason: "test message", workspace.PathOf("Counters.cs"), MemberAction.remove, memberName: "_first"));

        RoslynSentinel.Tests.Support.ErrorAssert.Is(refusal.ErrorData, FailureCode.TargetIneligible);
        Assert.That(refusal.ErrorData!.Message, Does.Not.Contain("ReplaceSnippet("), "a split call would drop the comment or directive");
        Assert.That(workspace.ReadText("Counters.cs"), Is.EqualTo(source));
    }

    [TestCase("private int _first = 10;")]
    [TestCase("private int _first = 10;\nprivate int _other = 3;")]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task Member_Replace_DroppingASiblingVariable_IsRefusedAndWritesNothingAsync(string newMemberSource)
    {
        using var workspace = InMemoryWorkspace.Create(("Counters.cs", TwoVariableFieldSource));
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.MemberTool(reason: "test message", workspace.PathOf("Counters.cs"), MemberAction.replace, memberName: "_first", newMemberSource: newMemberSource));

        RoslynSentinel.Tests.Support.ErrorAssert.Is(result.ErrorData, FailureCode.TargetIneligible);
        Assert.That(workspace.ReadText("Counters.cs"), Is.EqualTo(TwoVariableFieldSource));
    }

    [TestCase("private int _first = 10, _second = 20;")]
    [TestCase("private int _first = 10;\nprivate int _second = 20;")]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task Member_Replace_KeepingEverySiblingVariable_IsAppliedAsync(string newMemberSource)
    {
        using var workspace = InMemoryWorkspace.Create(("Counters.cs", TwoVariableFieldSource));
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.MemberTool(reason: "test message", workspace.PathOf("Counters.cs"), MemberAction.replace, memberName: "_first", newMemberSource: newMemberSource));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(workspace.ReadText("Counters.cs"), Does.Contain("_first = 10").And.Contain("_second = 20"));
    }

    [Test]
    [Category("MemberSourceInfo")] // sentinel:auto-category
    [Category("MemberSourceViewResult")] // sentinel:auto-category
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task Member_View_WithMemberName_ReturnsThatMembersSource()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.MemberTool(reason: "test message", workspace.PathOf("Order.cs"), MemberAction.view, memberName: "GetStatus"));
        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var view = result.SuccessData as MemberSourceViewResult;
        Assert.That(view, Is.Not.Null);
        Assert.That(view!.Member.Name, Is.EqualTo("GetStatus"));
        Assert.That(view.Member.Kind, Is.EqualTo("method"));
        Assert.That(view.Member.Source, Does.Contain("public string GetStatus()"));
        Assert.That(view.Member.Source, Does.Contain("return \"Unknown\";"));
        Assert.That(view.Member.IsComplete, Is.True);
    }

    [Test]
    [Category("MemberSourceInfo")] // sentinel:auto-category
    [Category("MemberSourceViewResult")] // sentinel:auto-category
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task Member_View_WithMemberNameNamingAnInterface_ReturnsTheWholeTypeSource()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.MemberTool(reason: "test message", workspace.PathOf("Order.cs"), MemberAction.view, memberName: "IService"));
        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var view = result.SuccessData as MemberSourceViewResult;
        Assert.That(view, Is.Not.Null);
        Assert.That(view!.Member.Name, Is.EqualTo("IService"));
        Assert.That(view.Member.Kind, Is.EqualTo("interface"));
        Assert.That(view.Member.Source, Does.Contain("public interface IService"));
        Assert.That(view.Member.Source, Does.Contain("string GetLabel();"));
    }

    [Test]
    [Category("MemberSourceInfo")] // sentinel:auto-category
    [Category("MemberSourceViewResult")] // sentinel:auto-category
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task Member_View_WithMemberNameSharedByTypeAndItsConstructor_ReturnsTheTypeWithSelection()
    {
        // The type wins over its own same-named constructor, and the pick is recorded for the note.
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.MemberTool(reason: "test message", workspace.PathOf("Order.cs"), MemberAction.view, memberName: "Order"));
        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var view = result.SuccessData as MemberSourceViewResult;
        Assert.That(view, Is.Not.Null);
        Assert.That(view!.Member.Kind, Is.EqualTo("class"));
        Assert.That(view.Selection?.Rule, Is.EqualTo(RoslynSentinel.Common.Resolution.SelectionRules.TypeOverOwnConstructor));
        Assert.That(view.OtherData, Is.Null);
    }

    [Test]
    [Category("MemberSourceInfo")] // sentinel:auto-category
    [Category("MemberSourceViewResult")] // sentinel:auto-category
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task Member_View_WithMemberNameSharedByTypeAndPreferredTargetClass_ReturnsTheType()
    {
        // With preferredTarget: class the type declaration wins over the same-named constructor, and no hint is raised.
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.MemberTool(reason: "test message", workspace.PathOf("Order.cs"), MemberAction.view, memberName: "Order", preferredTarget: RoslynSentinel.Common.PreferredTarget.@class));
        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var view = result.SuccessData as MemberSourceViewResult;
        Assert.That(view, Is.Not.Null);
        Assert.That(view!.Member.Kind, Is.EqualTo("class"));
        Assert.That(view.Member.Source, Does.Contain("class Order"));
        Assert.That(view.OtherData, Is.Null);
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task Member_View_WithMissingMemberName_ReturnsNotFound()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.MemberTool(reason: "test message", workspace.PathOf("Order.cs"), MemberAction.view, memberName: "NoSuchMember"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task Member_View_OnEnumContainer_ReturnsEnumMembers()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);
        // A container-only view (no memberName) returns MemberViewResult with the container's direct members, not MemberSourceViewResult.
        var result = await TestCall.Run(() => tools.MemberTool(reason: "test message", workspace.PathOf("Order.cs"), MemberAction.view, "Status"));
        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var view = result.SuccessData as MemberViewResult;
        Assert.That(view, Is.Not.Null);
        Assert.That(view!.Members.Select(m => m.Name), Is.EqualTo(new[] { "Active", "Pending" }));
        Assert.That(view.Members.Select(m => m.Kind).Distinct(), Is.EqualTo(new[] { "enumMember" }));
    }

    // --- InsertMemberAfter ---
    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task InsertMemberAfter_GetLabel_PlacesNewMemberAfterGetLabel()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.MemberTool(reason: "test message", workspace.PathOf("Order.cs"), MemberAction.addMember, "Order", newMemberSource: "public string Description => \"\";", insertAfterMemberName: "GetLabel"));
        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var text = workspace.ReadText("Order.cs");
        Assert.That(text, Does.Contain("public string Description => \"\";"));
        Assert.That(text.IndexOf("public string Description", StringComparison.Ordinal), Is.GreaterThan(text.IndexOf("public string GetLabel()", StringComparison.Ordinal)));
    }

    // --- InsertMemberBefore ---
    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task InsertMemberBefore_GetLabel_PlacesNewMemberBeforeGetLabel()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.MemberTool(reason: "test message", workspace.PathOf("Order.cs"), MemberAction.addMember, "Order", newMemberSource: "public string Tag => \"\";", insertBeforeMemberName: "GetLabel"));
        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var text = workspace.ReadText("Order.cs");
        Assert.That(text, Does.Contain("public string Tag => \"\";"));
        Assert.That(text.IndexOf("public string Tag", StringComparison.Ordinal), Is.LessThan(text.IndexOf("public string GetLabel()", StringComparison.Ordinal)));
    }

    // --- AddAttribute ---
    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task AddAttribute_SerializableOnOrder_AddsAttributeToClass()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.ModifyAttributeTool(reason: "test message", workspace.PathOf("Order.cs"), "Order", "[System.Serializable]", AttributeModifyAction.add, contextSnippet: "public class Order"));
        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(workspace.ReadText("Order.cs"), Does.Match(@"\[System\.Serializable\]\s*\r?\npublic class Order"));
    }

    // --- AddBaseType ---
    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task AddBaseType_OrderClass_AddsIServiceBaseType()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.ModifyBaseTypeTool(reason: "test message", workspace.PathOf("Order.cs"), "Order", "IService", AddRemoveAction.add));
        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        // The tool may place the colon on the line after the class name, so the separator is matched loosely.
        Assert.That(workspace.ReadText("Order.cs"), Does.Match(@"class Order\s*:\s*IService"));
    }

    // --- RemoveAttribute ---
    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task RemoveAttribute_SerializableOnOrder_RemovesAttribute()
    {
        var source = CrlfSimpleSource.Replace("public class Order", "[Serializable]\r\npublic class Order", StringComparison.Ordinal);
        using var workspace = InMemoryWorkspace.Create(("Order.cs", source));
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.ModifyAttributeTool(reason: "test message", workspace.PathOf("Order.cs"), "Order", "Serializable", AttributeModifyAction.remove, contextSnippet: "public class Order"));
        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var text = workspace.ReadText("Order.cs");
        Assert.That(text, Does.Not.Contain("[Serializable]"));
        Assert.That(text, Does.Contain("public class Order"));
    }

    // --- RemoveBaseType ---
    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task RemoveBaseType_OrderWithIServiceBase_RemovesIServiceBaseType()
    {
        var source = CrlfSimpleSource.Replace("public class Order", "public class Order : IService", StringComparison.Ordinal);
        using var workspace = InMemoryWorkspace.Create(("Order.cs", source));
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.ModifyBaseTypeTool(reason: "test message", workspace.PathOf("Order.cs"), "Order", "IService", AddRemoveAction.remove));
        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var text = workspace.ReadText("Order.cs");
        Assert.That(text, Does.Contain("public class Order"));
        Assert.That(text, Does.Not.Match(@"class Order\s*:\s*IService"));
    }
}
