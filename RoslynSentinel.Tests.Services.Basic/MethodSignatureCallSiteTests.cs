using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using static RoslynSentinel.Tests.Support.Sources;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

// In-memory (FakeWorkspaceManager) tests for the ConstructorParameter and MethodSignature tools; split out of
// BatteryTwentyFourTests so they cannot leak files into the bin dir. Call sites are a second in-memory document.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class MethodSignatureCallSiteTests
{
    private static readonly string SimpleSource = Sources.Order;

    private const string RenameSource = "namespace TestProj;\npublic class Order\n{\n    public string CustomerName { get; set; }\n    public void Rename(string first, string last) { CustomerName = first; }\n    public string GetLabel() => CustomerName;\n    public string GetStatus() => CustomerName;\n}\n";

    private const string OrderCallerSource = "namespace TestProj;\npublic class Caller { public Order Make() => new Order(1, \"a\"); }";

    private const string StatusCallerSource = "namespace TestProj;\npublic class Caller { public string Use(Order o) => o.GetStatus(); }";

    private const string RenameCallerSource = "namespace TestProj;\npublic class Caller { public void Use(Order o) => o.Rename(\"a\", \"b\"); }";

    private const string NamedRenameCallerSource = "namespace TestProj;\npublic class Caller { public void Use(Order o) => o.Rename(first: \"a\", last: \"b\"); }";

    private const string ProcessSource = "namespace RefactorNs;\npublic class Dog\n{\n    public void Process(int a, int b, int c, int d, int e) { }\n}\n";

    private static readonly string CrlfSimpleSource = Crlf(SimpleSource);

    // --- ConstructorParameterTool ---
    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task ConstructorParameter_Add_NoExistingCallers_AddsParameterToConstructor()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ConstructorParameter(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: AddRemoveViewAction.add, className: "Order", paramName: "notes", paramType: "string", autoStage: true));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("string notes"));
    }

    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task ConstructorParameter_Add_WithDefaultValue_BackwardCompatibleWithExistingCaller()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource), ("Caller.cs", Crlf(OrderCallerSource)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ConstructorParameter(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: AddRemoveViewAction.add, className: "Order", paramName: "notes", paramType: "string", defaultValue: "\"\"", autoStage: true));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("string notes = \"\""));
        Assert.That(workspace.ReadText("Caller.cs"), Does.Contain("new Order(1, \"a\")"));
    }

    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task ConstructorParameter_Add_WithNullDefault_BackwardCompatibleWithExistingCaller()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource), ("Caller.cs", Crlf(OrderCallerSource)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ConstructorParameter(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: AddRemoveViewAction.add, className: "Order", paramName: "notes", paramType: "string", nullDefault: true, autoStage: true));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("notes = null"));
        Assert.That(workspace.ReadText("Caller.cs"), Does.Contain("new Order(1, \"a\")"));
    }

    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task ConstructorParameter_Add_NullDefaultAndDefaultValueBothSet_Refused()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ConstructorParameter(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: AddRemoveViewAction.add, className: "Order", paramName: "notes", paramType: "string", defaultValue: "\"\"", nullDefault: true, autoStage: true));
        Assert.That(result.IsError, Is.True, "Setting both nullDefault and defaultValue must be refused.");
        Assert.That(result.ErrorData?.Message, Does.Contain("mutually exclusive"));
        Assert.That(workspace.ReadText("Order.cs"), Is.EqualTo(CrlfSimpleSource));
    }

    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task ConstructorParameter_Add_NoDefaultValue_ExistingCallerBreaksAndIsRefused()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource), ("Caller.cs", Crlf(OrderCallerSource)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ConstructorParameter(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: AddRemoveViewAction.add, className: "Order", paramName: "notes", paramType: "string", autoStage: true));
        Assert.That(result.IsError, Is.True, "An existing caller would break without a default, so the add must be refused.");
        Assert.That(workspace.ReadText("Order.cs"), Is.EqualTo(CrlfSimpleSource));
        Assert.That(workspace.ReadText("Caller.cs"), Is.EqualTo(Crlf(OrderCallerSource)));
    }

    // --- MethodSignatureTool ---
    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task MethodSignature_View_ListsExistingParameters()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MethodSignature(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: MethodParameterAction.view, methodName: "GetLabel", contextSnippet: "public string GetLabel()", autoStage: true));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Order.cs"), Is.EqualTo(CrlfSimpleSource), "A view must not modify the file.");
    }

    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task MethodSignature_Add_AppendsRequiredParameter_NoExistingCallers()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MethodSignature(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: MethodParameterAction.add, methodName: "GetStatus", paramName: "verbose", paramType: "bool", autoStage: true));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("GetStatus(bool verbose)"));
    }

    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task MethodSignature_Add_WithDefaultValue_BackwardCompatibleWithExistingCaller()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource), ("Caller.cs", Crlf(StatusCallerSource)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MethodSignature(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: MethodParameterAction.add, methodName: "GetStatus", paramName: "verbose", paramType: "bool", defaultValue: "false", autoStage: true));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("GetStatus(bool verbose = false)"));
        Assert.That(workspace.ReadText("Caller.cs"), Does.Contain("o.GetStatus()"));
    }

    // Caller.cs is written with CRLF to match the fixture's line endings; the rewritten call site must keep them.
    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task MethodSignature_Remove_LastParameter_UpdatesCallSite()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", Crlf(RenameSource)), ("Caller.cs", Crlf(RenameCallerSource)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MethodSignature(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: MethodParameterAction.remove, methodName: "Rename", paramName: "last", autoStage: true));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("Rename(string first)").And.Not.Contain("string last"));
        Assert.That(workspace.ReadText("Caller.cs"), Does.Contain("o.Rename(\"a\")"));
    }

    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task MethodSignature_Remove_NonLastParameter_Refused()
    {
        using var workspace = InMemoryWorkspace.Create(("Dog.cs", Crlf(ProcessSource)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MethodSignature(reason: "test message", filePath: workspace.PathOf("Dog.cs"), operation: MethodParameterAction.remove, methodName: "Process", paramName: "a", autoStage: true));
        Assert.That(result.IsError, Is.True, "Removing a non-trailing parameter must be refused, not silently applied.");
        Assert.That(result.ErrorData?.Message, Does.Contain("last parameter"));
        Assert.That(workspace.ReadText("Dog.cs"), Is.EqualTo(Crlf(ProcessSource)));
    }

    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task MethodSignature_Remove_NamedArgumentCallSite_Refused()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", Crlf(RenameSource)), ("Caller.cs", Crlf(NamedRenameCallerSource)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MethodSignature(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: MethodParameterAction.remove, methodName: "Rename", paramName: "last", autoStage: true));
        Assert.That(result.IsError, Is.True, "A named-argument call site cannot be safely rewritten and must refuse the whole operation.");
        Assert.That(result.ErrorData?.Message, Does.Contain("named arguments"));
        Assert.That(workspace.ReadText("Order.cs"), Is.EqualTo(Crlf(RenameSource)));
        Assert.That(workspace.ReadText("Caller.cs"), Is.EqualTo(Crlf(NamedRenameCallerSource)));
    }

    private const string SumSource = "namespace TestProj;\npublic class Adder\n{\n    public int Sum(int[] values) => values.Length;\n}\n";

    private const string SumParamsSource = "namespace TestProj;\npublic class Adder\n{\n    public int Sum(params int[] values) => values.Length;\n}\n";

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task MethodSignature_AddParams_WritesTheModifier()
    {
        using var workspace = InMemoryWorkspace.Create(("Adder.cs", Crlf(SumSource)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MethodSignature(reason: "test message", filePath: workspace.PathOf("Adder.cs"), operation: MethodParameterAction.addParams, methodName: "Sum", autoStage: true));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Adder.cs"), Does.Contain("params int[] values"));
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task MethodSignature_RemoveParams_ExpandedCallInAnotherFile_IsRefusedAndWritesNothing()
    {
        const string caller = "namespace TestProj;\npublic class Caller { public int Use(Adder a) => a.Sum(1, 2); }";
        using var workspace = InMemoryWorkspace.Create(("Adder.cs", Crlf(SumParamsSource)), ("Caller.cs", Crlf(caller)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MethodSignature(reason: "test message", filePath: workspace.PathOf("Adder.cs"), operation: MethodParameterAction.removeParams, methodName: "Sum", autoStage: true));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(workspace.ReadText("Adder.cs"), Does.Contain("params"));
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task MethodSignature_RemoveParams_ExplicitArrayCall_RemovesTheModifier()
    {
        const string caller = "namespace TestProj;\npublic class Caller { public int Use(Adder a) => a.Sum(new[] { 1, 2 }); }";
        using var workspace = InMemoryWorkspace.Create(("Adder.cs", Crlf(SumParamsSource)), ("Caller.cs", Crlf(caller)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MethodSignature(reason: "test message", filePath: workspace.PathOf("Adder.cs"), operation: MethodParameterAction.removeParams, methodName: "Sum", autoStage: true));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Adder.cs"), Does.Not.Contain("params"));
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task MethodSignature_AddParams_WithParamType_IsInvalidArgument()
    {
        using var workspace = InMemoryWorkspace.Create(("Adder.cs", Crlf(SumSource)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MethodSignature(reason: "test message", filePath: workspace.PathOf("Adder.cs"), operation: MethodParameterAction.addParams, methodName: "Sum", paramType: "int[]", autoStage: true));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }
}
