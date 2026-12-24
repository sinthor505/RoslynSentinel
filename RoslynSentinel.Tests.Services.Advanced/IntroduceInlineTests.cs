using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Services.Advanced;

// In-memory (FakeWorkspaceManager) tests split out of BatteryTwentyFourTests so they cannot leak files into the bin dir.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class IntroduceInlineTests
{
    private static readonly string SimpleSource = Sources.Order;

    private static readonly string RefactorSource = Sources.AnimalHierarchy;

    // A class with a real const field, used in a method body.
    private const string ConstFieldSource = @"
namespace TestProj;

public class Counter
{
    private const int Step = 2;

    public int Next(int value)
    {
        return value + Step;
    }
}
";

    // A method with a parameter used in its body, plus a call site that supplies the argument.
    private const string ParameterSource = @"
namespace TestProj;

public class Calc
{
    public int Add(int amount)
    {
        return amount + 1;
    }

    public int Run()
    {
        return Add(2);
    }
}
";

    // A local variable assigned once and used.
    private const string LocalVariableSource = @"
namespace TestProj;

public class Calc
{
    public int Run()
    {
        var total = 2 + 3;
        return total;
    }
}
";

    // Sources are written CRLF, matching the on-disk fixtures the original tests ran against.
    private static readonly string CrlfSimpleSource = SimpleSource.ReplaceLineEndings("\r\n");
    private static readonly string CrlfRefactorSource = RefactorSource.ReplaceLineEndings("\r\n");
    private static readonly string CrlfConstFieldSource = ConstFieldSource.ReplaceLineEndings("\r\n");
    private static readonly string CrlfParameterSource = ParameterSource.ReplaceLineEndings("\r\n");
    private static readonly string CrlfLocalVariableSource = LocalVariableSource.ReplaceLineEndings("\r\n");

    // --- InlineSymbol (method) ---
    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    public async Task InlineMethod_ValidMethod_ChangesSource()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.InlineSymbolTool(reason: "test message", filePath: workspace.PathOf("Order.cs"), targetName: "GetLabel", kind: InlineKind.method));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Order.cs"), Is.Not.EqualTo(CrlfSimpleSource));
    }

    // --- IntroduceField ---
    // contextSnippet is the literal "Unknown" (a constant, so the field initialiser needs no instance members).
    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    public async Task IntroduceField_ValidContext_AddsNamedField()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.IntroduceSymbolTool(reason: "test message", filePath: workspace.PathOf("Order.cs"), contextSnippet: "\"Unknown\"", newName: "unknownStatus", newType: IntroduceAsType.field));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("unknownStatus"));
    }

    // --- IntroduceParameter ---
    // contextSnippet is the literal "Active" inside GetStatus; the new parameter is named activeLabel.
    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    public async Task IntroduceParameter_ValidContext_AddsNamedParameter()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.IntroduceSymbolTool(reason: "test message", filePath: workspace.PathOf("Order.cs"), contextSnippet: "\"Active\"", newName: "activeLabel", newType: IntroduceAsType.parameter));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("activeLabel"));
    }

    // --- InlineField ---
    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    public async Task InlineField_ValidField_InlinesConstantValue()
    {
        using var workspace = InMemoryWorkspace.Create(("Counter.cs", CrlfConstFieldSource));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.InlineSymbolTool(reason: "test message", filePath: workspace.PathOf("Counter.cs"), targetName: "Step", kind: InlineKind.field));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var text = workspace.ReadText("Counter.cs");
        Assert.That(text, Does.Contain("value + 2"));
        Assert.That(text, Does.Not.Contain("+ Step"));
    }

    // --- InlineParameter ---
    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    public async Task InlineParameter_ValidParameter_IsRefusedAsNotImplementedAndLeavesFileUnchanged()
    {
        using var workspace = InMemoryWorkspace.Create(("Calc.cs", CrlfParameterSource));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.InlineSymbolTool(reason: "test message", filePath: workspace.PathOf("Calc.cs"), targetName: "amount", kind: InlineKind.parameter, methodName: "Add"));
        Assert.That(result.IsError, Is.True, "inline parameter must be refused until implemented");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotImplemented), $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Calc.cs"), Is.EqualTo(CrlfParameterSource));
    }

    // --- InlineClass ---
    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    public async Task InlineClass_CrossFile_MovesMembers()
    {
        using var workspace = InMemoryWorkspace.Create(
            ("Helper.cs", "namespace App; public class Helper { public int Value; public void Go() {} }".ReplaceLineEndings("\r\n")),
            ("Owner.cs", "namespace App; public class Owner {}".ReplaceLineEndings("\r\n")));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.InlineClassTool(reason: "test message", rawSourceFilePath: workspace.PathOf("Helper.cs"), rawTargetFilePath: workspace.PathOf("Owner.cs"), className: "Helper", dryRun: false, returnDiff: false));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var owner = workspace.ReadText("Owner.cs");
        Assert.That(owner, Does.Contain("Value"));
        Assert.That(owner, Does.Contain("Go"));
    }

    // --- IntroduceVariable ---
    // contextSnippet is the string.Format call in GetLabel; it is a string-valued expression, so the local is well typed.
    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    public async Task IntroduceVariable_ValidContext_IntroducesLocalVariable()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.IntroduceSymbolTool(reason: "test message", filePath: workspace.PathOf("Order.cs"), contextSnippet: "string.Format(\"{0}: {1}\", OrderId, CustomerName)", newName: "formatted", newType: IntroduceAsType.localVariable));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("formatted"));
    }

    // --- InlineVariable ---
    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    public async Task InlineVariable_ValidVariable_InlinesInitializer()
    {
        using var workspace = InMemoryWorkspace.Create(("Calc.cs", CrlfLocalVariableSource));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.InlineSymbolTool(reason: "test message", filePath: workspace.PathOf("Calc.cs"), targetName: "total", kind: InlineKind.variable));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var text = workspace.ReadText("Calc.cs");
        Assert.That(text, Does.Contain("return (2 + 3);"));
        Assert.That(text, Does.Not.Contain("var total"));
    }

    // --- IntroduceParameterObject ---
    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    public async Task IntroduceParameterObject_ValidMethod_CreatesParameterObject()
    {
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", CrlfRefactorSource));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.IntroduceParameterObjectTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Process"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Refactor.cs"), Is.Not.EqualTo(CrlfRefactorSource));
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    public async Task IntroduceParameterObject_InterfaceWithImplementersInOtherFilesAndNamespace_UpdatesAllAndPassesTheCompileGate()
    {
        using var workspace = InMemoryWorkspace.Create(
            ("A.cs", "namespace Contracts;\r\n\r\npublic interface IProcessor\r\n{\r\n    void Process(string name, int age);\r\n}\r\n"),
            ("B.cs", "namespace Impl;\r\n\r\npublic class Processor : Contracts.IProcessor\r\n{\r\n    public void Process(string fullName, int years)\r\n    {\r\n        var text = fullName + years;\r\n    }\r\n}\r\n"),
            ("C.cs", "namespace Impl;\r\n\r\npublic class ExplicitProcessor : Contracts.IProcessor\r\n{\r\n    void Contracts.IProcessor.Process(string name, int age) { }\r\n}\r\n"));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.IntroduceParameterObjectTool(reason: "test message", filePath: workspace.PathOf("A.cs"), methodName: "Process"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var summary = (RoslynSentinel.Engines.Core.EditApplication.AppliedChangeSummary)result.SuccessData!;
        Assert.That(summary.Description, Does.Not.Contain("WARNING"));
        Assert.That(summary.Description, Does.Contain("Updated 2 implementation(s) in 2 file(s)."));
        Assert.That(summary.Description, Does.Contain("Call sites need manual follow-up."));
        var contracts = workspace.ReadText("A.cs");
        Assert.That(contracts, Does.Contain("void Process(ProcessParameters request);"));
        Assert.That(contracts, Does.Contain("public record ProcessParameters(string Name, int Age);"));
        var implementer = workspace.ReadText("B.cs");
        Assert.That(implementer, Does.Contain("using Contracts;"));
        Assert.That(implementer, Does.Contain("public void Process(ProcessParameters request)"));
        Assert.That(implementer, Does.Contain("var text = request.Name + request.Age;"));
        var explicitImplementer = workspace.ReadText("C.cs");
        Assert.That(explicitImplementer, Does.Contain("using Contracts;"));
        Assert.That(explicitImplementer, Does.Contain("void Contracts.IProcessor.Process(ProcessParameters request)"));
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    public async Task IntroduceParameterObject_InterfaceWithNoImplementersInSolution_SummaryWarnsNoneFound()
    {
        const string interfaceOnlySource = @"
public interface IProcessor
{
    void Process(string name, int age, bool active);
}";
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", interfaceOnlySource));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.IntroduceParameterObjectTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Process"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var summary = (RoslynSentinel.Engines.Core.EditApplication.AppliedChangeSummary)result.SuccessData!;
        Assert.That(summary.Description, Does.Contain("WARNING: The interface method was updated, but no implementations of it were found in the solution."));
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    public async Task IntroduceParameterObject_NonExistentFile_IsRefused()
    {
        const string source = "public class C {}";
        using var workspace = InMemoryWorkspace.Create(("Test.cs", source));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.IntroduceParameterObjectTool(reason: "test message", filePath: workspace.PathOf("NonExistent.cs"), methodName: "Process"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.Message, Is.Not.Null.And.Not.Empty);
        Assert.That(workspace.ReadText("Test.cs"), Is.EqualTo(source));
    }
}
