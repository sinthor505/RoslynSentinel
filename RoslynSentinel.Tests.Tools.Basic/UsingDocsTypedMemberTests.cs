using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tools.Basic;

using System.Text.Json;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Tools.Basic;

// In-memory (FakeWorkspaceManager) tests; split out of BatteryTwentyFourTests so they cannot leak files into the bin dir.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class UsingDocsTypedMemberTests
{
    // NOTE: reflects on the tool surface, so plan_tool_tests_codemod_retarget leaves this class on RefactoringExtractionDocsTools.
    private static readonly string SimpleSource = Sources.Order;

    // The original fixture was CRLF (a verbatim literal inside a CRLF file); the EOL guard compares against the document's endings.
    private static readonly string CrlfSimpleSource = SimpleSource.ReplaceLineEndings("\r\n");

    // --- UsingDirectiveTool ---
    [Test]
    [Category("RefactoringExtractionDocsTools")] // sentinel:auto-category
    public async Task UsingDirective_AddSystemLinq_AddsUsingLine()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = Support.Basic.TestTools.RefactoringExtractionDocsTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.UsingDirectiveTool(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: AddRemoveViewAction.add, namespaceName: "System.Linq"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("using System.Linq;"));
    }

    // --- SummaryCommentTool ---
    [Test]
    [Category("RefactoringExtractionDocsTools")] // sentinel:auto-category
    public async Task SummaryComment_AddOnClass_InsertsSummaryText()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = Support.Basic.TestTools.RefactoringExtractionDocsTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.SummaryCommentTool(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: AddRemoveViewAction.add, targetName: "Order", summaryText: "Represents an order.", preferredTarget: PreferredTarget.@class));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("Represents an order."));
    }

    [Test]
    [Category("RefactoringExtractionDocsTools")] // sentinel:auto-category
    public async Task SummaryComment_RemoveWithNoSummary_IsNoWriteSuccess()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = Support.Basic.TestTools.RefactoringExtractionDocsTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.SummaryCommentTool(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: AddRemoveViewAction.remove, targetName: "Order", preferredTarget: PreferredTarget.@class));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Order.cs"), Is.EqualTo(CrlfSimpleSource));
        var summary = result.SuccessData as AppliedChangeSummary;
        Assert.That(summary, Is.Not.Null);
        Assert.That(summary!.Description, Does.Not.Contain("Removed"));
    }

    [Test]
    [Category("RefactoringExtractionDocsTools")]
    public async Task SummaryComment_RemoveWithNoSummaryWithoutAutoStage_NamesNoAffectedFile()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var service = Support.Basic.TestTools.RefactoringExtractionDocsService(workspace.Manager);
        var result = await TestCall.Run(() => service.SummaryComment(reason: "test message", workspace.PathOf("Order.cs"), AddRemoveViewAction.remove, "Order", preferredTarget: PreferredTarget.@class, autoStage: false));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Order.cs"), Is.EqualTo(CrlfSimpleSource));
        var summary = result.SuccessData as AppliedChangeSummary;
        Assert.That(summary, Is.Not.Null);
        Assert.That(summary!.AffectedFiles, Is.Empty);
    }

    [Test]
    [Category("RefactoringExtractionDocsTools")]
    public async Task SummaryComment_ViewConstructorWithNoSummary_ReturnsExplanationNotAnEmptyObject()
    {
        var original = "public class Widget\n{\n    public Widget(int x) { }\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Widget.cs", original));
        var tools = Support.Basic.TestTools.RefactoringExtractionDocsTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.SummaryCommentTool(reason: "test message", filePath: workspace.PathOf("Widget.cs"), operation: AddRemoveViewAction.view, targetName: "Widget"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var view = result.SuccessData as SummaryCommentViewResult;
        Assert.That(view, Is.Not.Null);
        Assert.That(view!.SummaryText, Is.Null);
        Assert.That(view.Message, Does.Contain("No summary comment present").And.Contain("Widget"), "A missing summary must say so, not serialize as {}.");
        Assert.That(workspace.ReadText("Widget.cs"), Is.EqualTo(original), "A view must not write.");
    }

    [Test]
    [Category("RefactoringExtractionDocsTools")]
    public async Task SummaryComment_ViewMemberWithSummary_ReturnsTextAndNoMessage()
    {
        var original = "public class Widget\n{\n    /// <summary>Builds a widget.</summary>\n    public Widget(int x) { }\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Widget.cs", original));
        var tools = Support.Basic.TestTools.RefactoringExtractionDocsTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.SummaryCommentTool(reason: "test message", filePath: workspace.PathOf("Widget.cs"), operation: AddRemoveViewAction.view, targetName: "Widget"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var view = result.SuccessData as SummaryCommentViewResult;
        Assert.That(view, Is.Not.Null);
        Assert.That(view!.SummaryText, Is.EqualTo("Builds a widget."));
        Assert.That(view.Message, Is.Null);
    }

    // --- ExtractLocalVariableTool ---
    [Test]
    [Category("RefactoringExtractionDocsTools")] // sentinel:auto-category
    public async Task ExtractLocalVariable_ValidContext_DeclaresLocal()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = Support.Basic.TestTools.RefactoringExtractionDocsTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.ExtractLocalVariableTool(reason: "test message", filePath: workspace.PathOf("Order.cs"), exactExpressionText: "OrderId == 1", variableName: "isActive"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Order.cs"), Does.Match(@"isActive\s*=\s*OrderId == 1;"));
    }

    [Test]
    [Category("RefactoringExtractionDocsTools")] // sentinel:auto-category
    public async Task ExtractLocalVariable_NonExistentFile_ReturnsStructuredError()
    {
        using var workspace = InMemoryWorkspace.Create(("Test.cs", "public class C {}".ReplaceLineEndings("\r\n")));
        var tools = Support.Basic.TestTools.RefactoringExtractionDocsTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.ExtractLocalVariableTool(reason: "test message", filePath: workspace.PathOf("NonExistent.cs"), exactExpressionText: "GetLabel", variableName: "label"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData, Is.Not.Null);
        Assert.That(result.ErrorData!.Message, Does.Contain("NonExistent.cs"));
        Assert.That(result.Code, Is.EqualTo("NotFound"));
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo("NotFound"));
    }

    [Test]
    [Category("RefactoringExtractionDocsTools")] // sentinel:auto-category
    public async Task ExtractLocalVariable_ExpressionAlreadyLocal_IsNoWriteSuccess()
    {
        const string source = "public class C\r\n{\r\n    public int Compute(int n) => n;\r\n    public void M()\r\n    {\r\n        var x = Compute(7);\r\n    }\r\n}";
        using var workspace = InMemoryWorkspace.Create(("C.cs", source));
        var tools = Support.Basic.TestTools.RefactoringExtractionDocsTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.ExtractLocalVariableTool(reason: "test message", filePath: workspace.PathOf("C.cs"), exactExpressionText: "Compute(7)", variableName: "y"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(result.SuccessData, Is.TypeOf<AppliedChangeSummary>());
        Assert.That(((AppliedChangeSummary)result.SuccessData!).AffectedFiles, Is.Empty);
        var summary = (AppliedChangeSummary)result.SuccessData!;
        Assert.That(summary.Description, Is.Not.Null);
        Assert.That(summary.Description, Does.Not.StartWith("Extracted"));
        Assert.That(workspace.ReadText("C.cs"), Is.EqualTo(source));
    }

    // --- AddProperty (TypedMemberTool) ---
    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task AddProperty_NewStringProperty_PropertyIsPresent()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = Support.Basic.TestTools.TypedMemberTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.TypedMemberTool(reason: "test message", workspace.PathOf("Order.cs"), containerName: "Order", typedKind: TypedMemberKind.property, typedName: "Description", typedType: "string"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("string Description"));
    }

    // --- AddField (TypedMemberTool) ---
    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task AddField_NewStringField_FieldIsPresent()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = Support.Basic.TestTools.TypedMemberTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.TypedMemberTool(reason: "test message", workspace.PathOf("Order.cs"), containerName: "Order", typedKind: TypedMemberKind.field, typedName: "_tag", typedType: "string"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("string _tag"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task AddField_ConstWithInitializer_EmitsConstField()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = Support.Basic.TestTools.TypedMemberTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.TypedMemberTool(reason: "test message", workspace.PathOf("Order.cs"), containerName: "Order", typedKind: TypedMemberKind.field, typedName: "LocalZone", typedType: "int", initializer: "1", isConst: true, accessibility: "private"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("private const int LocalZone = 1;"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task AddField_ConstWithStatic_IsRefused()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = Support.Basic.TestTools.TypedMemberTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.TypedMemberTool(reason: "test message", workspace.PathOf("Order.cs"), containerName: "Order", typedKind: TypedMemberKind.field, typedName: "LocalZone", typedType: "int", initializer: "1", isConst: true, isStatic: true));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData!.Message, Does.Contain("isStatic"));
        Assert.That(workspace.ReadText("Order.cs"), Is.EqualTo(CrlfSimpleSource));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task AddField_ConstWithReadonly_IsRefused()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = Support.Basic.TestTools.TypedMemberTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.TypedMemberTool(reason: "test message", workspace.PathOf("Order.cs"), containerName: "Order", typedKind: TypedMemberKind.field, typedName: "LocalZone", typedType: "int", initializer: "1", isConst: true, isReadonly: true));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData!.Message, Does.Contain("isReadonly"));
        Assert.That(workspace.ReadText("Order.cs"), Is.EqualTo(CrlfSimpleSource));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task AddField_ConstWithoutInitializer_IsRefused()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = Support.Basic.TestTools.TypedMemberTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.TypedMemberTool(reason: "test message", workspace.PathOf("Order.cs"), containerName: "Order", typedKind: TypedMemberKind.field, typedName: "LocalZone", typedType: "int", isConst: true));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData!.Message, Does.Contain("initializer"));
        Assert.That(workspace.ReadText("Order.cs"), Is.EqualTo(CrlfSimpleSource));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task AddProperty_WithConst_IsRefused()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = Support.Basic.TestTools.TypedMemberTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.TypedMemberTool(reason: "test message", workspace.PathOf("Order.cs"), containerName: "Order", typedKind: TypedMemberKind.property, typedName: "LocalZone", typedType: "int", initializer: "1", isConst: true));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData!.Message, Does.Contain("typedKind=field"));
        Assert.That(workspace.ReadText("Order.cs"), Is.EqualTo(CrlfSimpleSource));
    }

    // --- SummaryComment preferredTarget default (W15 part B) ---
    [Test]
    [Category("RefactoringExtractionDocsTools")]
    public void SummaryCommentTool_PreferredTargetParameter_IsNullableDefaultingToNull()
    {
        var parameter = typeof(RefactoringExtractionDocsTools).GetMethod(nameof(RefactoringExtractionDocsTools.SummaryCommentTool))!
            .GetParameters().Single(p => p.Name == "preferredTarget");
        Assert.That(parameter.ParameterType, Is.EqualTo(typeof(PreferredTarget?)));
        Assert.That(parameter.HasDefaultValue, Is.True);
        Assert.That(parameter.DefaultValue, Is.Null);
    }

    [Test]
    [Category("RefactoringExtractionDocsTools")]
    public void SummaryCommentImpl_PreferredTargetParameter_IsNullableDefaultingToNull()
    {
        var parameter = typeof(RefactoringExtractionDocsService).GetMethod(nameof(RefactoringExtractionDocsService.SummaryComment))!
            .GetParameters().Single(p => p.Name == "preferredTarget");
        Assert.That(parameter.ParameterType, Is.EqualTo(typeof(PreferredTarget?)));
        Assert.That(parameter.HasDefaultValue, Is.True);
        Assert.That(parameter.DefaultValue, Is.Null);
    }

    [Test]
    [Category("RefactoringExtractionDocsTools")]
    public async Task SummaryComment_PreferredTargetOmitted_OnTypeWithConstructor_IsAmbiguous()
    {
        var source = "namespace N;\npublic class Foo\n{\n    public Foo(int x) { }\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Foo.cs", source));
        var tools = Support.Basic.TestTools.RefactoringExtractionDocsTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.SummaryCommentTool(reason: "test message", filePath: workspace.PathOf("Foo.cs"), operation: AddRemoveViewAction.add, targetName: "Foo", summaryText: "Foo summary text."));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(workspace.ReadText("Foo.cs"), Is.EqualTo(source));
    }

    [Test]
    [Category("RefactoringExtractionDocsTools")]
    public async Task SummaryComment_PreferredTargetClass_AddsToClass()
    {
        var source = "namespace N;\npublic class Foo\n{\n    public Foo(int x) { }\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Foo.cs", source));
        var tools = Support.Basic.TestTools.RefactoringExtractionDocsTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.SummaryCommentTool(reason: "test message", filePath: workspace.PathOf("Foo.cs"), operation: AddRemoveViewAction.add, targetName: "Foo", summaryText: "Foo summary text.", preferredTarget: PreferredTarget.@class));

        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var text = workspace.ReadText("Foo.cs");
        Assert.That(text.IndexOf("Foo summary text.", StringComparison.Ordinal), Is.LessThan(text.IndexOf("public class Foo", StringComparison.Ordinal)));
    }

    [TestCase(PreferredTarget.constructor, "\"constructor\"")]
    [TestCase(PreferredTarget.@class, "\"class\"")]
    public void PreferredTarget_SerializesToStringName(PreferredTarget value, string expectedJson)
    {
        Assert.That(JsonSerializer.Serialize(value), Is.EqualTo(expectedJson));
    }
}
