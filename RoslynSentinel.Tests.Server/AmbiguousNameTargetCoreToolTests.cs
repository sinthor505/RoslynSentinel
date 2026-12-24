using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Server;

// MoveMember and ChangeSignature halves of the ambiguous-name refusal tests (InMemoryWorkspace).
// The SyncInterface halves stay in Tests.Tools.Advanced (AmbiguousNameTargetToolTests).
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("AmbiguousNameTarget")]
public sealed class AmbiguousNameTargetCoreToolTests
{
    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_TargetNameDeclaredTwice_ReturnsAmbiguousAndWritesNothing()
    {
        var original = "namespace A\n{\n    public class Target\n    {\n    }\n}\n\nnamespace B\n{\n    public class Target\n    {\n    }\n\n    public class Source\n    {\n        public int Get() => 1;\n    }\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Get"], targetClassName: "Target"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(result.ErrorData?.Message, Does.Contain("Target"));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ChangeSignature_MethodNameIsTwoOverloads_ReturnsAmbiguousAndWritesNothing()
    {
        // Substitute for AddGuardClauses: AddGuardClauses lives in Tools.Experimental, which this factory cannot reach.
        var original = "public class Worker\n{\n    public int Run(int a) => a;\n    public int Run(string s) => s.Length;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Run", parameters: [new ChangeSignatureParameterInput(OriginalIndex: 0)]));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(result.ErrorData?.Message, Does.Contain("Run"));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ChangeSignature_SingleStatementCalcInTwoClasses_ReturnsAmbiguousAndWritesNothing()
    {
        // Substitute for ConvertMethodToExpressionBody: no such tool is reachable from this factory. Same name-keyed
        // refusal shape, with the two single-statement candidates in different classes.
        var original = "public class First\n{\n    public int Calc(int a) { return a; }\n}\n\npublic class Second\n{\n    public int Calc(string s) { return s.Length; }\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Calc", parameters: [new ChangeSignatureParameterInput(OriginalIndex: 0)]));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(result.ErrorData?.Message, Does.Contain("Calc"));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ChangeSignature_OverloadsWithContextSnippet_ChangesOnlyTheSelectedOverload()
    {
        var original = "public class Worker\n{\n    public int Run(int a, int b) => a - b;\n    public int Run(string s, string t) => s.Length - t.Length;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Run", parameters: [new ChangeSignatureParameterInput(OriginalIndex: 1), new ChangeSignatureParameterInput(OriginalIndex: 0)], contextSnippet: "public int Run(string s, string t)"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var updated = workspace.ReadText("Refactor.cs");
        Assert.That(updated, Does.Contain("Run(string t, string s)"), "The selected overload must be reordered.");
        Assert.That(updated, Does.Contain("Run(int a, int b)"), "The other overload must be untouched.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ChangeSignature_ConstructorsWithContextSnippet_ChangesOnlyTheSelectedConstructor()
    {
        var original = "public class Box\n{\n    public Box(int a, int b) { }\n    public Box(string s, string t) { }\n    public Box(double d, double e) { }\n    public Box(long x, long y) { }\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Box", parameters: [new ChangeSignatureParameterInput(OriginalIndex: 1), new ChangeSignatureParameterInput(OriginalIndex: 0)], contextSnippet: "public Box(double d, double e)"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var updated = workspace.ReadText("Refactor.cs");
        Assert.That(updated, Does.Contain("Box(double e, double d)"), "The selected constructor must be reordered.");
        Assert.That(updated, Does.Contain("Box(int a, int b)").And.Contain("Box(string s, string t)").And.Contain("Box(long x, long y)"), "The other constructors must be untouched.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ChangeSignature_OverloadsWithoutSnippet_AmbiguousHintIsAValidChangeSignatureCall()
    {
        var original = "public class Worker\n{\n    public int Run(int a, int b) => a - b;\n    public int Run(string s, string t) => s.Length - t.Length;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Run", parameters: [new ChangeSignatureParameterInput(OriginalIndex: 1), new ChangeSignatureParameterInput(OriginalIndex: 0)]));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        var rows = result.ErrorData!.StructuredDetail!.Cast<AmbiguousCandidate>().ToList();
        Assert.That(rows, Has.Count.EqualTo(2), "One row per overload.");
        Assert.That(rows.SelectMany(r => r.Selections!).Select(s => s.ContextSnippet), Has.Some.StartsWith("public int Run(int a, int b)"), "The row for this overload must offer its declaration line.");
        Assert.That(ToolCallHint.Validate("ChangeSignature", ("contextSnippet", "x")), Is.Empty, "contextSnippet must be a real ChangeSignature parameter.");
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ChangeSignature_OverloadsWithUnmatchedContextSnippet_ReturnsSnippetNotFoundAndWritesNothing()
    {
        var original = "public class Worker\n{\n    public int Run(int a, int b) => a - b;\n    public int Run(string s, string t) => s.Length - t.Length;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Run", parameters: [new ChangeSignatureParameterInput(OriginalIndex: 1), new ChangeSignatureParameterInput(OriginalIndex: 0)], contextSnippet: "public int Run(double d, double e)"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.ErrorData?.Message, Does.Contain("contextSnippet"));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ChangeSignature_SignatureInMethodName_ChangesOnlyThatOverload()
    {
        var original = "public class Worker\n{\n    public int Run(int a) => a;\n    public int Run(string s) => s.Length;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Run(string)", parameters: [new ChangeSignatureParameterInput(OriginalIndex: 0), new ChangeSignatureParameterInput(Name: "t", Type: "int", DefaultValue: "0")]));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.ErrorCode}");
        var updated = workspace.ReadText("Refactor.cs");
        Assert.That(updated, Does.Contain("public int Run(int a) => a;"), "The int overload must be untouched.");
        Assert.That(updated, Does.Contain("Run(string s, int t"), "The string overload must gain the new parameter.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ChangeSignature_ContainerName_ChangesTheNamedTypesMethod()
    {
        // First.Calc and Second.Calc share their first line; only containerName separates them.
        var original = "public class First\n{\n    public int Calc(int a)\n    {\n        return a;\n    }\n}\n\npublic class Second\n{\n    public int Calc(int a)\n    {\n        return a * 2;\n    }\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Calc", parameters: [new ChangeSignatureParameterInput(OriginalIndex: 0), new ChangeSignatureParameterInput(Name: "b", Type: "int", DefaultValue: "0")], containerName: "Second"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.ErrorCode}");
        var updated = workspace.ReadText("Refactor.cs");
        var secondStart = original.IndexOf("public class Second", StringComparison.Ordinal);
        Assert.That(updated[..secondStart], Is.EqualTo(original[..secondStart]), "First.Calc must be untouched.");
        Assert.That(updated[secondStart..], Does.Contain("Calc(int a, int b"), "Second.Calc must gain the new parameter.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ChangeSignature_ContainerAndSignature_Combine()
    {
        var original = "public class First\n{\n    public int Run(int a) => a;\n    public int Run(string s) => s.Length;\n}\n\npublic class Second\n{\n    public int Run(int a) => a;\n    public int Run(string s) => s.Length;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Run(string)", parameters: [new ChangeSignatureParameterInput(OriginalIndex: 0), new ChangeSignatureParameterInput(Name: "t", Type: "int", DefaultValue: "0")], containerName: "Second"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.ErrorCode}");
        var updated = workspace.ReadText("Refactor.cs");
        var secondStart = original.IndexOf("public class Second", StringComparison.Ordinal);
        Assert.That(updated[..secondStart], Is.EqualTo(original[..secondStart]), "First must be untouched.");
        Assert.That(updated[secondStart..], Does.Contain("public int Run(int a) => a;"), "Second's int overload must be untouched.");
        Assert.That(updated[secondStart..], Does.Contain("Run(string s, int t"), "Second's string overload must gain the new parameter.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ChangeSignature_ContainerStillLeavesOverloads_IsAmbiguousAndWritesNothing()
    {
        var original = "public class Worker\n{\n    public int Run(int a) => a;\n    public int Run(string s) => s.Length;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Run", parameters: [new ChangeSignatureParameterInput(OriginalIndex: 0)], containerName: "Worker"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ChangeSignature_SignatureMatchesNothing_IsNotFoundListingSignatures()
    {
        var original = "public class Worker\n{\n    public int Run(int a) => a;\n    public int Run(string s) => s.Length;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Run(double)", parameters: [new ChangeSignatureParameterInput(OriginalIndex: 0), new ChangeSignatureParameterInput(Name: "t", Type: "int", DefaultValue: "0")]));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.ErrorData?.StructuredDetail, Is.Not.Null);
        Assert.That(result.ErrorData!.StructuredDetail!, Has.Count.EqualTo(2), "Both declared Run overloads must be listed as candidates.");
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ChangeSignature_ConstructorSignature_ChangesThatConstructor()
    {
        var original = "public class Svc\n{\n    public Svc(int a) { }\n    public Svc(string s) { }\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Svc(int)", parameters: [new ChangeSignatureParameterInput(OriginalIndex: 0), new ChangeSignatureParameterInput(Name: "b", Type: "int", DefaultValue: "0")]));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.ErrorCode}");
        var updated = workspace.ReadText("Refactor.cs");
        Assert.That(updated, Does.Contain("Svc(int a, int b"), "The int constructor must gain the new parameter.");
        Assert.That(updated, Does.Contain("public Svc(string s) { }"), "The string constructor must be untouched.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ChangeSignature_ContainerPlusSnippet_NarrowsBoth()
    {
        var original = "public class First\n{\n    public int Calc(int a) => a;\n}\n\npublic class Second\n{\n    public int Calc(int a) => a;\n    public int Calc(string s) => s.Length;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Calc", parameters: [new ChangeSignatureParameterInput(OriginalIndex: 0), new ChangeSignatureParameterInput(Name: "t", Type: "int", DefaultValue: "0")], contextSnippet: "public int Calc(string s)", containerName: "Second"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.ErrorCode}");
        var updated = workspace.ReadText("Refactor.cs");
        var secondStart = original.IndexOf("public class Second", StringComparison.Ordinal);
        Assert.That(updated[..secondStart], Is.EqualTo(original[..secondStart]), "First must be untouched.");
        Assert.That(updated[secondStart..], Does.Contain("public int Calc(int a) => a;"), "Second's int overload must be untouched.");
        Assert.That(updated[secondStart..], Does.Contain("Calc(string s, int t"), "Only the selected overload must gain the new parameter.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ChangeSignature_SignatureOnPrimaryConstructorType_IsNotFound()
    {
        var original = "public class Box(int a)\n{\n    public int Get() => a;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Box(int)", parameters: [new ChangeSignatureParameterInput(OriginalIndex: 0)]));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ChangeSignature_MisspelledNameWithSignature_KeepsTheNearMissRefusal()
    {
        // Control: a signature on a misspelled name must get the same refusal code as the bare misspelled name.
        var original = "public class Worker\n{\n    public int Run(int a) => a;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var bare = await TestCall.Run(() => tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Rnu", parameters: [new ChangeSignatureParameterInput(OriginalIndex: 0)]));
        var withSignature = await TestCall.Run(() => tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Rnu(int)", parameters: [new ChangeSignatureParameterInput(OriginalIndex: 0)]));
        Assert.That(withSignature.IsError, Is.True);
        Assert.That(withSignature.ErrorData?.ErrorCode, Is.EqualTo(bare.ErrorData?.ErrorCode));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ChangeSignature_SignatureMissWithContainer_RetryKeepsTheContainer()
    {
        var original = "public class First\n{\n    public int Run(int a) => a;\n}\n\npublic class Second\n{\n    public int Run(string s) => s.Length;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Run(double)", parameters: [new ChangeSignatureParameterInput(OriginalIndex: 0)], containerName: "Second"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var retry = result.ErrorData!.Facts.OfType<RoslynSentinel.Common.EngineHints.RetryInputsHint>().Single();
        Assert.That(retry.Set["methodName"], Is.EqualTo("Run(string)"), "The retry must name the Second overload.");
        Assert.That(retry.Remove, Is.Empty, "The retry must keep the container.");
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ChangeSignature_SignatureMissWithSharedSignature_RetryOffersNoSignature()
    {
        var original = "public class First\n{\n    public int Run(int a) => a;\n}\n\npublic class Second\n{\n    public int Run(int a) => a;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), methodName: "Run(double)", parameters: [new ChangeSignatureParameterInput(OriginalIndex: 0)]));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.ErrorData!.Facts.OfType<RoslynSentinel.Common.EngineHints.RetryInputsHint>(), Is.Empty, "A shared signature picks neither and the plain name would be refused as ambiguous.");
        var rows = result.ErrorData.StructuredDetail!.Cast<AmbiguousCandidate>().ToList();
        Assert.That(rows.Select(r => (r.Selections!.Single().Name, r.Selections!.Single().ContainerName)), Is.EquivalentTo(new[] { ("Run", "First"), ("Run", "Second") }));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    // ChangeSignature_OverloadsWithoutSnippet validates a hint against the real tool catalog, which comes from the
    // server hooks (idempotent; the hook tests that clear them are NonParallelizable and never run beside this fixture).
    [OneTimeSetUp]
    public void InstallToolSurfaceHooks() => RoslynSentinel.Server.Advanced.ToolSurfaceHooks.Install();
}
