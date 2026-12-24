using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Services.Advanced;

// Inline selects among same-named declarations with containerName or contextSnippet; in-memory (InMemoryWorkspace) tool tests.
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("AdvancedRefactoringTools")]
public sealed class InlineSelectorTests
{
    [Test]
    public async Task Inline_MethodOverloads_SnippetSelectsOne()
    {
        var original = "public class Calc\n{\n    public int Twice(int x) => x * 2;\n\n    public long Twice(long x) => x * 2;\n\n    public int Run()\n    {\n        return Twice(3);\n    }\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.InlineSymbolTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), targetName: "Twice", kind: InlineKind.method, contextSnippet: "public int Twice(int x)"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var text = workspace.ReadText("Refactor.cs");
        Assert.That(text, Does.Not.Contain("int Twice(int x)"), "The selected overload is removed.");
        Assert.That(text, Does.Contain("long Twice(long x)"), "The other overload stays.");
        Assert.That(text, Does.Not.Contain("Twice(3)"), "The call site is inlined.");
    }

    [Test]
    public async Task Inline_FieldDeclaredInTwoTypes_ContainerSelectsOne()
    {
        var original = "public class First\n{\n    private int _value = 1;\n    public int Get() => _value;\n}\n\npublic class Second\n{\n    private int _value = 2;\n    public int Get() => _value;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.InlineSymbolTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), targetName: "_value", kind: InlineKind.field, containerName: "Second"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var text = workspace.ReadText("Refactor.cs");
        Assert.That(text, Does.Contain("_value = 1;"), "The other type's field stays.");
        Assert.That(text, Does.Contain("Get() => _value;"), "The other type's usage stays.");
        Assert.That(text, Does.Not.Contain("_value = 2;"), "The selected field is removed.");
        Assert.That(text, Does.Contain("Get() => 2;"), "The selected field's usage is inlined.");
    }

    [Test]
    public async Task Inline_VariableTwoMethods_SnippetSelectsOne()
    {
        var original = "public class Calc\n{\n    public int A()\n    {\n        var x = 1;\n        return x + 1;\n    }\n\n    public int B()\n    {\n        var x = 2;\n        return x + 2;\n    }\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.InlineSymbolTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), targetName: "x", kind: InlineKind.variable, contextSnippet: "var x = 2;"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var text = workspace.ReadText("Refactor.cs");
        Assert.That(text, Does.Contain("var x = 1;"), "The other method's local stays.");
        Assert.That(text, Does.Contain("return x + 1;"), "The other method's usage stays.");
        Assert.That(text, Does.Not.Contain("var x = 2;"), "The selected local is removed.");
        Assert.That(text, Does.Contain("return 2 + 2;"), "The selected local's usage is inlined.");
    }

    [Test]
    public async Task Inline_VariableOnFieldHit_IsTargetIneligibleAndWritesNothing()
    {
        var original = "public class Counter\n{\n    private int _count = 1;\n    public int Get() => _count;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.InlineSymbolTool(reason: "test message", filePath: workspace.PathOf("Refactor.cs"), targetName: "_count", kind: InlineKind.variable));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }
}
