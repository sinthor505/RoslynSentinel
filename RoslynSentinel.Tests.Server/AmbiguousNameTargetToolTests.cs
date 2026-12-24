using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Tests.Server;

// In-memory (InMemoryWorkspace) refusal tests proving that name-keyed tools refuse an ambiguous name with a
// structured Ambiguous error and leave the file untouched. Each source holds exactly two candidates for the name.
// Substitutions for tools not reachable from this project's BatteryToolFactory are noted on the test.
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("AmbiguousNameTarget")]
public sealed class AmbiguousNameTargetToolTests
{

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task InlineSymbol_MethodNameDeclaredTwice_ReturnsErrorNamingTargetAndWritesNothing()
    {
        var original = "public class First\n{\n    public int Calc() => 1;\n}\n\npublic class Second\n{\n    public int Calc() => 2;\n    public int Use() => Calc();\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.InlineSymbolTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), targetName: "Calc", kind: InlineKind.method));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(result.ErrorData?.StructuredDetail, Has.Count.EqualTo(2), "Both declarations are listed as typed candidates.");
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task InlineSymbol_FieldNameDeclaredTwice_ReturnsAmbiguousAndWritesNothing()
    {
        var original = "public class First\n{\n    private int _value = 1;\n    public int Get() => _value;\n}\n\npublic class Second\n{\n    private int _value = 2;\n    public int Get() => _value;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.InlineSymbolTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), targetName: "_value", kind: InlineKind.field));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(result.ErrorData?.Message, Does.Contain("_value"));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task SyncInterface_InterfaceNameDeclaredTwice_ReturnsAmbiguousAndWritesNothing()
    {
        // Substitute for ExtractInterface: no ExtractInterface tool is reachable from this project's factory.
        var original = "namespace A\n{\n    public interface IService\n    {\n        int Run();\n    }\n}\n\nnamespace B\n{\n    public interface IService\n    {\n        int Run();\n    }\n}\n\npublic class Impl\n{\n    public int Run() => 1;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.SyncInterfaceTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), interfaceName: "IService", action: SyncInterfaceAction.sync, className: "Impl"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(result.ErrorData?.Message, Does.Contain("IService"));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveType_TypeNameDeclaredTwice_ReturnsAmbiguousAndWritesNothing()
    {
        // Substitute for ClassToRecord: ClassToRecord lives in Tools.Experimental, which this factory cannot reach.
        var original = "namespace A\n{\n    public class Dto\n    {\n    }\n}\n\nnamespace B\n{\n    public class Dto\n    {\n    }\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveTypeTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), typeName: "Dto", destination: "ownFile"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(result.ErrorData?.Message, Does.Contain("Dto"));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task SyncInterface_ImplementClassNameDeclaredTwice_ReturnsAmbiguousAndWritesNothing()
    {
        var original = "public interface IHandler\n{\n    void Handle();\n}\n\nnamespace A\n{\n    public class Worker : IHandler\n    {\n    }\n}\n\nnamespace B\n{\n    public class Worker : IHandler\n    {\n    }\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.SyncInterfaceTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), interfaceName: "IHandler", action: SyncInterfaceAction.implement, className: "Worker"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(result.ErrorData?.Message, Does.Contain("Worker"));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    [Test]
    [Category("IntelligenceTools")]
    [TestCase("forward")]
    [TestCase("reverse")]
    [TestCase("tree")]
    public async Task GetCallGraph_OverloadsWithoutSnippet_AmbiguousHintIsAValidGetCallGraphCall(string direction)
    {
        var original = "public class Worker\n{\n    public int Run(int a) => Add(a);\n    public int Run(string s) => Add(s.Length);\n    private int Add(int x) => x + 1;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Analysis.IntelligenceService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.GetCallGraphTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Run", direction: direction));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        var rows = result.ErrorData!.StructuredDetail!.Cast<AmbiguousCandidate>().ToList();
        Assert.That(rows, Has.Count.EqualTo(2), "One row per overload.");
        Assert.That(rows.SelectMany(r => r.Selections!).Select(s => s.ContextSnippet), Has.Some.StartsWith("public int Run(int a)"), "The row for this overload must offer its declaration line.");
        Assert.That(ToolCallHint.Validate("GetCallGraph", ("contextSnippet", "x"), ("direction", direction)), Is.Empty, "contextSnippet must be a real GetCallGraph parameter.");
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    [Test]
    [Category("IntelligenceTools")]
    public async Task GetCallGraph_OverloadsWithContextSnippet_ReturnsTheGraphOfThatOverloadOnly()
    {
        var original = "public class Worker\n{\n    public int Run(int a) => AddOne(a);\n    public int Run(string s) => Measure(s);\n    private int AddOne(int x) => x + 1;\n    private int Measure(string s) => s.Length;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Analysis.IntelligenceService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.GetCallGraphTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Run", contextSnippet: "public int Run(string s)"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var node = result.SuccessData as CallGraphNode;
        Assert.That(node, Is.Not.Null);
        var callees = node!.Callees.Select(c => c.MethodName).ToList();
        Assert.That(callees, Is.EquivalentTo(new[] { "Measure" }), "Only the selected overload's callees belong in the graph.");
    }

    [Test]
    [Category("IntelligenceTools")]
    public async Task GetCallGraph_TreeOverloadsWithContextSnippet_ReturnsTheTreeOfThatOverloadOnly()
    {
        var original = "public class Worker\n{\n    public int Run(int a) => AddOne(a);\n    public int Run(string s) => Measure(s);\n    private int AddOne(int x) => x + 1;\n    private int Measure(string s) => s.Length;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Analysis.IntelligenceService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.GetCallGraphTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Run", direction: "tree", contextSnippet: "public int Run(string s)"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var tree = (result.SuccessData as DocumentEditResult)?.UpdatedText ?? string.Empty;
        Assert.That(tree, Does.Contain("Measure"), "The selected overload's callee belongs in the tree.");
        Assert.That(tree, Does.Not.Contain("AddOne"), "The other overload's callee must not appear.");
    }

    [Test]
    [Category("IntelligenceTools")]
    public async Task GetCallGraph_TreeOverloadsWithUnmatchedContextSnippet_ReturnsSnippetNotFound()
    {
        var original = "public class Worker\n{\n    public int Run(int a) => AddOne(a);\n    public int Run(string s) => Measure(s);\n    private int AddOne(int x) => x + 1;\n    private int Measure(string s) => s.Length;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Analysis.IntelligenceService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.GetCallGraphTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Run", direction: "tree", contextSnippet: "public int Run(double d)"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.ErrorData?.Message, Does.Contain("contextSnippet"));
    }

    [Test]
    [Category("IntelligenceTools")]
    public async Task GetCallGraph_TreeMethodNotFound_IsNotFoundError()
    {
        var original = "public class Worker\n{\n    public int Run(int a) => a + 1;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Analysis.IntelligenceService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.GetCallGraphTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "NoSuchMethod99", direction: "tree"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    [Category("IntelligenceTools")]
    public async Task PreviewMoveFileToNamespaceFolder_FileNotInSolution_IsError()
    {
        var original = "public class Worker\n{\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Analysis.IntelligenceService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.PreviewMoveFileToNamespaceFolderTool(reason: "test message", filePath: workspace.PathOf("Missing.cs")));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.Not.EqualTo(FailureCode.Exception));
    }

    [Test]
    [Category("IntelligenceTools")]
    public async Task PreviewMoveFileToNamespaceFolder_FileAlreadyInNamespaceFolder_IsSuccess()
    {
        // The fixture project is "InMemoryProject" with its files at the project root, so this namespace maps to the root folder.
        var original = "namespace InMemoryProject;\n\npublic class Worker\n{\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Analysis.IntelligenceService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.PreviewMoveFileToNamespaceFolderTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs")));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(result.SuccessData, Does.Contain("already in the correct folder"));
    }

    [Test]
    [Category("IntelligenceTools")]
    public async Task GetCallGraph_TreeSingleMethodWithoutSnippet_StillReturnsItsTree()
    {
        var original = "public class Worker\n{\n    public int Run(int a) => AddOne(a);\n    private int AddOne(int x) => x + 1;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Analysis.IntelligenceService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.GetCallGraphTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Run", direction: "tree"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That((result.SuccessData as DocumentEditResult)?.UpdatedText, Does.Contain("AddOne"));
    }

    [Test]
    [Category("IntelligenceTools")]
    public async Task GetCallGraph_SingleMethodWithoutSnippet_StillReturnsItsGraph()
    {
        var original = "public class Worker\n{\n    public int Run(int a) => AddOne(a);\n    private int AddOne(int x) => x + 1;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Analysis.IntelligenceService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.GetCallGraphTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Run"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That((result.SuccessData as CallGraphNode)?.Callees.Select(c => c.MethodName), Is.EquivalentTo(new[] { "AddOne" }));
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveType_UnknownDestination_IsInvalidArgument()
    {
        var original = "public class Dto\r\n{\r\n}\r\n";
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveTypeTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), typeName: "Dto", destination: "sideways"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    [Test]
    [Category("IntelligenceTools")]
    public async Task GetCallGraph_UnknownDirection_IsInvalidArgument()
    {
        var original = "public class Worker\r\n{\r\n    public int Run(int a) => Add(a);\r\n    private int Add(int x) => x + 1;\r\n}\r\n";
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Analysis.IntelligenceService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.GetCallGraphTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Run", direction: "sideways"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task IntroduceParameterObject_FileNotInSolution_IsNotFound()
    {
        var original = "public class Worker\r\n{\r\n    public int Run(int a, int b) => a + b;\r\n}\r\n";
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.IntroduceParameterObjectTool(reason: "test message", filePath: workspace.PathOf("Missing.cs"), methodName: "Run"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    [Category("IntelligenceTools")]
    public async Task TraceVariableLifetime_VariableNotFound_IsNotFoundErrorWithOutlineFact()
    {
        var original = "public class Worker\r\n{\r\n    public int Run(int a)\r\n    {\r\n        int total = a + 1;\r\n        return total;\r\n    }\r\n}\r\n";
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Analysis.IntelligenceService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.TraceVariableLifetimeTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), variableName: "missing", lineNumber: 5));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.ErrorData?.Message, Does.Contain("missing"));
        Assert.That(result.ErrorData!.Facts.OfType<SourceOutlineHint>().Select(hint => hint.Purpose), Is.EqualTo(new[] { SourceOutlinePurpose.LocateMember }));
    }

    [Test]
    [Category("IntelligenceTools")]
    public async Task TraceVariableLifetime_LineOutOfRange_IsInvalidArgument()
    {
        var original = "public class Worker\r\n{\r\n    public int Run(int a)\r\n    {\r\n        int total = a + 1;\r\n        return total;\r\n    }\r\n}\r\n";
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Analysis.IntelligenceService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.TraceVariableLifetimeTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), variableName: "total", lineNumber: 999));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData?.Message, Does.Contain("999"));
        Assert.That(result.ErrorData!.Facts.OfType<SourceOutlineHint>().Select(hint => hint.Purpose), Is.EqualTo(new[] { SourceOutlinePurpose.LocateLines }));
    }

    // GetCallGraph_OverloadsWithoutSnippet validates a hint against the real tool catalog, which comes from the
    // server hooks (idempotent; the hook tests that clear them are NonParallelizable and never run beside this fixture).
    [OneTimeSetUp]
    public void InstallToolSurfaceHooks() => RoslynSentinel.Server.Advanced.ToolSurfaceHooks.Install();
}
