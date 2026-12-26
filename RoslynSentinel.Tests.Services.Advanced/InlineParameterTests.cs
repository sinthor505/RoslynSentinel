using Microsoft.CodeAnalysis;

using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Services.Advanced.Refactoring;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tests.Support.Advanced;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Services.Advanced;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class InlineParameterTests
{
    private static string Crlf(string source) => source.ReplaceLineEndings("\r\n");

    private static Task<object> InlineAsync(InMemoryWorkspace workspace, string file, string method, string parameter, string? containerName = null) =>
        TestServicesAdvanced.Create<AdvancedRefactoringService>(workspace.Manager)
            .InlineSymbolTool(reason: "test message", filePath: workspace.PathOf(file), targetName: parameter, kind: InlineKind.parameter, methodName: method, containerName: containerName);

    private static async Task AssertCompilesAsync(InMemoryWorkspace workspace)
    {
        var solution = await workspace.Manager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        foreach (var project in solution.Projects)
        {
            var compilation = await project.GetCompilationAsync();
            Assert.That(compilation!.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty);
        }
    }

    [Test]
    public async Task CallsInTwoFiles_NamedOmittedAndConstArguments_AreRemovedInOneChange()
    {
        using var workspace = InMemoryWorkspace.Create(
            ("Target.cs", Crlf(@"namespace App;

public static class Target
{
    public static int Scale(int value, int factor = 10)
    {
        return value * factor;
    }

    public static int Defaulted() => Scale(1);
}
")),
            ("Caller.cs", Crlf(@"namespace App;

public static class Caller
{
    private const int Ten = 10;

    public static int Run() => Target.Scale(factor: Ten, value: 2) + Target.Scale(3, 10);
}
")));

        var result = await InlineAsync(workspace, "Target.cs", "Scale", "factor");

        Assert.That(ServiceError.IsError(result), Is.False);
        var target = workspace.ReadText("Target.cs");
        Assert.That(target, Does.Contain("Scale(int value)\r\n    {\r\n        int factor = 10;\r\n        return value * factor;"));
        Assert.That(target, Does.Contain("=> Scale(1);"));
        var caller = workspace.ReadText("Caller.cs");
        Assert.That(caller, Does.Not.Contain("factor"));
        Assert.That(caller, Does.Contain("Target.Scale(3)"));
        await AssertCompilesAsync(workspace);
    }

    [Test]
    public async Task ExpressionBody_ConstNotVisibleAtTheTarget_IsQualified()
    {
        using var workspace = InMemoryWorkspace.Create(("A.cs", Crlf(@"namespace App;

public static class Target
{
    public static int Twice(int seed) => seed * 2;
}

public static class Caller
{
    public const int Seed = 4;

    public static int Run() => Target.Twice(Seed);
}
")));

        var result = await InlineAsync(workspace, "A.cs", "Twice", "seed");

        Assert.That(ServiceError.IsError(result), Is.False);
        var text = workspace.ReadText("A.cs");
        Assert.That(text, Does.Contain("public static int Twice()\r\n    {\r\n        int seed = Caller.Seed;\r\n        return seed * 2;\r\n    }"));
        Assert.That(text, Does.Contain("Target.Twice();"));
        await AssertCompilesAsync(workspace);
    }

    [Test]
    public async Task ReassignedParameter_KeepsWorkingAsALocal_AndUnusedParameterGetsNoLocal()
    {
        using var workspace = InMemoryWorkspace.Create(("A.cs", Crlf(@"namespace App;

public class C
{
    public int Count(int start, string unused)
    {
        start++;
        return start;
    }

    public int Run() => Count(5, ""x"");
}
")));

        Assert.That(ServiceError.IsError(await InlineAsync(workspace, "A.cs", "Count", "start")), Is.False);
        Assert.That(ServiceError.IsError(await InlineAsync(workspace, "A.cs", "Count", "unused")), Is.False);

        var text = workspace.ReadText("A.cs");
        Assert.That(text, Does.Contain("int start = 5;\r\n        start++;"));
        Assert.That(text, Does.Not.Contain("unused"));
        Assert.That(text, Does.Contain("Count();"));
        await AssertCompilesAsync(workspace);
    }

    [TestCase("public void Go(int x) { _ = x; } void Run() { Go(1); Go(2); }", TestName = "Refused_DifferentValues")]
    [TestCase("public void Go(int x) { _ = x; } void Run(int y) { Go(y); }", TestName = "Refused_NonConstantArgument")]
    [TestCase("public void Go(int x) { _ = x; } void Run() { Go(1); System.Action<int> a = Go; }", TestName = "Refused_MethodGroup")]
    [TestCase("public void Go(ref int x) { _ = x; } void Run() { int v = 1; Go(ref v); }", TestName = "Refused_Ref")]
    [TestCase("public void Go(params int[] x) { _ = x; } void Run() { Go(); }", TestName = "Refused_Params")]
    [TestCase("public void Go([System.Runtime.CompilerServices.CallerLineNumber] int x = 0) { _ = x; } void Run() { Go(); }", TestName = "Refused_CallerInfo")]
    [TestCase("public void Go(object x) { _ = x; } void Run() { Go(1); Go(1L); }", TestName = "Refused_SameDigitsDifferentBoxedType")]
    public async Task IneligibleShape_IsRefusedAndNothingChanges(string members)
    {
        var source = Crlf("namespace App;\r\n\r\npublic class C\r\n{\r\n    " + members + "\r\n}\r\n");
        using var workspace = InMemoryWorkspace.Create(("A.cs", source));

        var error = await ServiceError.ExpectAsync(() => InlineAsync(workspace, "A.cs", "Go", "x"));

        Assert.That(error?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible), error?.Message);
        Assert.That(workspace.ReadText("A.cs"), Is.EqualTo(source));
    }

    [TestCase("D", TestName = "Refused_Override_TargetingOverride")]
    [TestCase("C", TestName = "Refused_Override_TargetingBaseVirtual")]
    public async Task VirtualMethodWithOverride_IsRefusedAndNothingChanges(string containerName)
    {
        var source = Crlf("namespace App;\r\n\r\npublic class C\r\n{\r\n    public virtual void Go(int x) { _ = x; } void Run() { Go(1); } class D : C { public override void Go(int x) { } }\r\n}\r\n");
        using var workspace = InMemoryWorkspace.Create(("A.cs", source));

        var error = await ServiceError.ExpectAsync(() => InlineAsync(workspace, "A.cs", "Go", "x", containerName));

        Assert.That(error?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible), error?.Message);
        Assert.That(workspace.ReadText("A.cs"), Is.EqualTo(source));
    }
}
