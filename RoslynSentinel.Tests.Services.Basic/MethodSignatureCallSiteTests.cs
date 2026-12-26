using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Core.Vocabulary;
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
        var result = await tools.ConstructorParameter(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: AddRemoveViewAction.add, className: "Order", paramName: "notes", paramType: "string", autoStage: true);
        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("string notes"));
    }

    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task ConstructorParameter_Add_WithDefaultValue_BackwardCompatibleWithExistingCaller()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource), ("Caller.cs", Crlf(OrderCallerSource)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await tools.ConstructorParameter(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: AddRemoveViewAction.add, className: "Order", paramName: "notes", paramType: "string", defaultValue: "\"\"", autoStage: true);
        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("string notes = \"\""));
        Assert.That(workspace.ReadText("Caller.cs"), Does.Contain("new Order(1, \"a\")"));
    }

    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task ConstructorParameter_Add_WithNullDefault_BackwardCompatibleWithExistingCaller()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource), ("Caller.cs", Crlf(OrderCallerSource)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await tools.ConstructorParameter(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: AddRemoveViewAction.add, className: "Order", paramName: "notes", paramType: "string", nullDefault: true, autoStage: true);
        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("notes = null"));
        Assert.That(workspace.ReadText("Caller.cs"), Does.Contain("new Order(1, \"a\")"));
    }

    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task ConstructorParameter_Add_NullDefaultAndDefaultValueBothSet_Refused()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await ServiceError.ExpectAsync(() => tools.ConstructorParameter(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: AddRemoveViewAction.add, className: "Order", paramName: "notes", paramType: "string", defaultValue: "\"\"", nullDefault: true, autoStage: true));
        Assert.That(result?.Message, Does.Contain("mutually exclusive"));
        Assert.That(workspace.ReadText("Order.cs"), Is.EqualTo(CrlfSimpleSource));
    }

    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task ConstructorParameter_Add_NoDefaultValue_ExistingCallerBreaksAndIsRefused()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource), ("Caller.cs", Crlf(OrderCallerSource)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await ServiceError.ExpectAsync(() => tools.ConstructorParameter(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: AddRemoveViewAction.add, className: "Order", paramName: "notes", paramType: "string", autoStage: true));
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
        var result = await tools.MethodSignature(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: MethodParameterAction.view, methodName: "GetLabel", contextSnippet: "public string GetLabel()", autoStage: true);
        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(workspace.ReadText("Order.cs"), Is.EqualTo(CrlfSimpleSource), "A view must not modify the file.");
    }

    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task MethodSignature_Add_AppendsRequiredParameter_NoExistingCallers()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await tools.MethodSignature(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: MethodParameterAction.add, methodName: "GetStatus", paramName: "verbose", paramType: "bool", autoStage: true);
        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("GetStatus(bool verbose)"));
    }

    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task MethodSignature_Add_WithDefaultValue_BackwardCompatibleWithExistingCaller()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource), ("Caller.cs", Crlf(StatusCallerSource)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await tools.MethodSignature(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: MethodParameterAction.add, methodName: "GetStatus", paramName: "verbose", paramType: "bool", defaultValue: "false", autoStage: true);
        Assert.That(ServiceError.IsError(result), Is.False);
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
        var result = await tools.MethodSignature(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: MethodParameterAction.remove, methodName: "Rename", paramName: "last", autoStage: true);
        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("Rename(string first)").And.Not.Contain("string last"));
        Assert.That(workspace.ReadText("Caller.cs"), Does.Contain("o.Rename(\"a\")"));
    }

    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task MethodSignature_Remove_MiddleParameter_UpdatesCallSite()
    {
        const string caller = "namespace RefactorNs;\npublic class Caller { public void Use(Dog d) => d.Process(1, 2, 3, 4, 5); }\n";
        using var workspace = InMemoryWorkspace.Create(("Dog.cs", Crlf(ProcessSource)), ("Caller.cs", Crlf(caller)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await tools.MethodSignature(reason: "test message", filePath: workspace.PathOf("Dog.cs"), operation: MethodParameterAction.remove, methodName: "Process", paramName: "c", autoStage: true);
        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(workspace.ReadText("Dog.cs"), Does.Contain("Process(int a, int b, int d, int e)"));
        Assert.That(workspace.ReadText("Caller.cs"), Does.Contain("d.Process(1, 2, 4, 5)"));
    }

    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task MethodSignature_Remove_NamedArgumentCallSite_UpdatesCallSite()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", Crlf(RenameSource)), ("Caller.cs", Crlf(NamedRenameCallerSource)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await tools.MethodSignature(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: MethodParameterAction.remove, methodName: "Rename", paramName: "last", autoStage: true);
        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("Rename(string first)"));
        Assert.That(workspace.ReadText("Caller.cs"), Does.Contain("o.Rename(first: \"a\")"));
    }

    // An extension call in reduced form (x.Ext(1, 2)) has one argument fewer than the declaration has parameters.
    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task MethodSignature_Remove_ExtensionMethodReducedCall_UpdatesCallSite()
    {
        const string extension = "namespace TestProj;\npublic class X { }\npublic static class XExtensions { public static int Ext(this X x, int a, int b) => a; }\n";
        const string caller = "namespace TestProj;\npublic class Caller { public int Use(X x) => x.Ext(1, 2); }\n";
        using var workspace = InMemoryWorkspace.Create(("XExtensions.cs", Crlf(extension)), ("Caller.cs", Crlf(caller)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await tools.MethodSignature(reason: "test message", filePath: workspace.PathOf("XExtensions.cs"), operation: MethodParameterAction.remove, methodName: "Ext", paramName: "b", autoStage: true);
        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(workspace.ReadText("XExtensions.cs"), Does.Contain("Ext(this X x, int a)"));
        Assert.That(workspace.ReadText("Caller.cs"), Does.Contain("x.Ext(1)"));
        var compilation = await workspace.Manager.CurrentSolution!.Projects.Single().GetCompilationAsync();
        Assert.That(compilation!.GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error), Is.Empty);
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task MethodSignature_Remove_ExtensionFirstNonThisParameter_UpdatesReducedStaticAndNamedCalls()
    {
        const string extension = "namespace TestProj;\npublic class X { }\npublic static class XExtensions { public static int Ext(this X x, int a, int b) => b; }\n";
        const string caller = "namespace TestProj;\npublic class Caller { public int Use(X x) => x.Ext(1, 2) + XExtensions.Ext(x, 3, 4) + x.Ext(b: 5, a: 6); }\n";
        using var workspace = InMemoryWorkspace.Create(("XExtensions.cs", Crlf(extension)), ("Caller.cs", Crlf(caller)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await tools.MethodSignature(reason: "test message", filePath: workspace.PathOf("XExtensions.cs"), operation: MethodParameterAction.remove, methodName: "Ext", paramName: "a", autoStage: true);
        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(workspace.ReadText("XExtensions.cs"), Does.Contain("Ext(this X x, int b)"));
        Assert.That(workspace.ReadText("Caller.cs"), Does.Contain("x.Ext(2) + XExtensions.Ext(x, 4) + x.Ext(b: 5)"));
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task MethodSignature_Remove_OnlyParameter_UpdatesCallSite()
    {
        const string source = "namespace TestProj;\npublic class Order\n{\n    public void Ping(int times) { }\n    public void Use() => Ping(1);\n}\n";
        using var workspace = InMemoryWorkspace.Create(("Order.cs", Crlf(source)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await tools.MethodSignature(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: MethodParameterAction.remove, methodName: "Ping", paramName: "times", autoStage: true);
        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("Ping()").And.Contain("=> Ping();"));
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task MethodSignature_Remove_InterfaceMember_UpdatesImplementationAndCall()
    {
        const string source = "namespace TestProj;\npublic interface IRun { void Run(int a, int b); }\npublic class Runner : IRun\n{\n    public void Run(int a, int b) { }\n}\npublic class Caller { public void Use(IRun r) => r.Run(1, 2); }\n";
        using var workspace = InMemoryWorkspace.Create(("Run.cs", Crlf(source)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await tools.MethodSignature(reason: "test message", filePath: workspace.PathOf("Run.cs"), operation: MethodParameterAction.remove, methodName: "Run", paramName: "a", contextSnippet: "void Run(int a, int b);", autoStage: true);
        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(workspace.ReadText("Run.cs"), Does.Contain("void Run(int b);").And.Contain("public void Run(int b)").And.Contain("r.Run(2)"));
    }

    // Each row is a removal that cannot be written safely: nothing may change.
    [TestCase("public static class C { public static void M(this string s, int a) { } public static void U() => \"x\".M(1); }", "s", FailureCode.TargetIneligible)]
    [TestCase("public class C { public void M(int a, int b) { System.Action<int, int> f = M; } }", "b", FailureCode.TargetIneligible)]
    [TestCase("public class C { public int M(int a, int b) => b; }", "b", FailureCode.TargetIneligible)]
    [TestCase("public class C { public void M(int a) { } }", "missing", FailureCode.NotFound)]
    [TestCase("public class C { public void M() { } }", "a", FailureCode.NotFound)]
    [Category("RefactoringSignatureTools")]
    public async Task MethodSignature_Remove_Unsafe_IsRefusedAndWritesNothing(string declaration, string paramName, string expectedCode)
    {
        var source = Crlf("namespace TestProj;\n" + declaration + "\n");
        using var workspace = InMemoryWorkspace.Create(("C.cs", source));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await ServiceError.ExpectAsync(() => tools.MethodSignature(reason: "test message", filePath: workspace.PathOf("C.cs"), operation: MethodParameterAction.remove, methodName: "M", paramName: paramName, autoStage: true));
        Assert.That(result.ErrorCode, Is.EqualTo(expectedCode));
        Assert.That(workspace.ReadText("C.cs"), Is.EqualTo(source));
    }

    private const string SumSource = "namespace TestProj;\npublic class Adder\n{\n    public int Sum(int[] values) => values.Length;\n}\n";

    private const string SumParamsSource = "namespace TestProj;\npublic class Adder\n{\n    public int Sum(params int[] values) => values.Length;\n}\n";

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task MethodSignature_AddParams_WritesTheModifier()
    {
        using var workspace = InMemoryWorkspace.Create(("Adder.cs", Crlf(SumSource)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await tools.MethodSignature(reason: "test message", filePath: workspace.PathOf("Adder.cs"), operation: MethodParameterAction.addParams, methodName: "Sum", autoStage: true);
        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(workspace.ReadText("Adder.cs"), Does.Contain("params int[] values"));
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task MethodSignature_RemoveParams_ExpandedCallInAnotherFile_IsRefusedAndWritesNothing()
    {
        const string caller = "namespace TestProj;\npublic class Caller { public int Use(Adder a) => a.Sum(1, 2); }";
        using var workspace = InMemoryWorkspace.Create(("Adder.cs", Crlf(SumParamsSource)), ("Caller.cs", Crlf(caller)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await ServiceError.ExpectAsync(() => tools.MethodSignature(reason: "test message", filePath: workspace.PathOf("Adder.cs"), operation: MethodParameterAction.removeParams, methodName: "Sum", autoStage: true));
        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(workspace.ReadText("Adder.cs"), Does.Contain("params"));
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task MethodSignature_RemoveParams_ExplicitArrayCall_RemovesTheModifier()
    {
        const string caller = "namespace TestProj;\npublic class Caller { public int Use(Adder a) => a.Sum(new[] { 1, 2 }); }";
        using var workspace = InMemoryWorkspace.Create(("Adder.cs", Crlf(SumParamsSource)), ("Caller.cs", Crlf(caller)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await tools.MethodSignature(reason: "test message", filePath: workspace.PathOf("Adder.cs"), operation: MethodParameterAction.removeParams, methodName: "Sum", autoStage: true);
        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(workspace.ReadText("Adder.cs"), Does.Not.Contain("params"));
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task MethodSignature_AddParams_WithParamType_IsInvalidArgument()
    {
        using var workspace = InMemoryWorkspace.Create(("Adder.cs", Crlf(SumSource)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await ServiceError.ExpectAsync(() => tools.MethodSignature(reason: "test message", filePath: workspace.PathOf("Adder.cs"), operation: MethodParameterAction.addParams, methodName: "Sum", paramType: "int[]", autoStage: true));
        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }
}
