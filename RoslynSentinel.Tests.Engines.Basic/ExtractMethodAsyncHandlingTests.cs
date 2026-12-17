using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.SmallRefactors;
using RoslynSentinel.Tools.Basic;

#pragma warning disable CS8618
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// ExtractMethod async handling. A selection containing await must extract to an async
/// Task-returning method that compiles (tests 1-3; expected red until the engine handles async).
/// An await that only sits inside a nested lambda, anonymous method or local function must keep
/// the extracted method non-async (tests 4a-4c; expected green before and after).
/// </summary>
[TestFixture]
[Category("MsToolAugmentEngine")]
public class ExtractMethodAsyncHandlingTests
{
    private IWorkspaceManager _workspaceManager;
    private MsToolAugmentEngine _engine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Basic.TestEngines.MsToolAugmentEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetSource(string source, string fileName)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    /// <summary>Compiles the given C# text against the trusted platform assemblies and returns its error messages.</summary>
    private static List<string> CompileErrors(string source)
    {
        var trusted = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!;
        var references = trusted.Split(System.IO.Path.PathSeparator)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToList();
        var compilation = CSharpCompilation.Create("ExtractAsyncHandlingCheck",
            syntaxTrees: [CSharpSyntaxTree.ParseText(source)],
            options: new CSharpCompilationOptions(Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary),
            references: references);
        return compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.GetMessage())
            .ToList();
    }

    [Test]
    [Description("Await in the selection: extracted method must be async Task and the call site must await it")]
    public async Task ExtractMethod_AwaitInSelection_ExtractedMethodIsAsyncTaskAndCompiles()
    {
        const string source = @"
using System;
using System.Threading.Tasks;
public class Worker
{
    public async Task RunAsync()
    {
        int n = 1;
        await Task.Delay(n);
        Console.WriteLine(n);
    }
}";
        SetSource(source, "Worker.cs");

        var result = await _engine.ExtractMethodSafeAsync("Worker.cs", "Step", "await Task.Delay(n);");

        Assert.That(result.IsError, Is.False, result.Error);
        var content = result.UpdatedContent!;
        Assert.That(content, Does.Contain("async Task Step("), "Extracted method containing await must be async Task");
        Assert.That(content, Does.Not.Contain("void Step("), "Extracted method containing await must not return void");
        Assert.That(content, Does.Contain("await Step(n);"), "Call site must await the extracted method");
        var errors = CompileErrors(content);
        Assert.That(errors, Is.Empty, "Extracted source must compile: " + string.Join("; ", errors));
    }

    [Test]
    [Description("Await whose value flows out of the selection: extracted method must be async Task<int>")]
    public async Task ExtractMethod_AwaitValueFlowsOut_ExtractedMethodIsAsyncTaskOfTAndCompiles()
    {
        const string source = @"
using System;
using System.Threading.Tasks;
public class Worker
{
    public async Task<int> RunAsync()
    {
        int n = 1;
        var data = await Task.FromResult(n + 1);
        return data * 2;
    }
}";
        SetSource(source, "Worker.cs");

        var result = await _engine.ExtractMethodSafeAsync("Worker.cs", "Step", "var data = await Task.FromResult(n + 1);");

        Assert.That(result.IsError, Is.False, result.Error);
        var content = result.UpdatedContent!;
        Assert.That(content, Does.Contain("async Task<int> Step("), "Extracted method containing await must be async Task<int>");
        Assert.That(content, Does.Contain("var data = await Step(n);"), "Call site must await the extracted method's value");
        var errors = CompileErrors(content);
        Assert.That(errors, Is.Empty, "Extracted source must compile: " + string.Join("; ", errors));
    }

    [Test]
    [Description("Await in a return statement: extracted method must be async Task<int> and the call site must return await it")]
    public async Task ExtractMethod_AwaitInReturnStatement_ExtractedMethodReturnsTaskOfTAndCompiles()
    {
        const string source = @"
using System;
using System.Threading.Tasks;
public class Worker
{
    public async Task<int> RunAsync()
    {
        int n = 1;
        Console.WriteLine(n);
        return await Task.FromResult(n);
    }
}";
        SetSource(source, "Worker.cs");

        var result = await _engine.ExtractMethodSafeAsync("Worker.cs", "Step", "return await Task.FromResult(n);");

        Assert.That(result.IsError, Is.False, result.Error);
        var content = result.UpdatedContent!;
        Assert.That(content, Does.Contain("async Task<int> Step("), "Extracted method containing await must be async Task<int>");
        Assert.That(content, Does.Contain("return await Step(n);"), "Call site must return await the extracted method");
        var errors = CompileErrors(content);
        Assert.That(errors, Is.Empty, "Extracted source must compile: " + string.Join("; ", errors));
    }

    [Test]
    [Description("Await only inside a nested async lambda: extracted method must stay non-async")]
    public async Task ExtractMethod_AwaitOnlyInsideNestedLambda_StaysNonAsync()
    {
        const string source = @"
using System;
using System.Threading.Tasks;
public class Worker
{
    public void Run()
    {
        Func<Task> work = async () => { await Task.Delay(1); };
        work();
    }
}";
        SetSource(source, "Worker.cs");

        var result = await _engine.ExtractMethodSafeAsync(
            "Worker.cs", "Step", "Func<Task> work = async () => { await Task.Delay(1); };");

        Assert.That(result.IsError, Is.False, result.Error);
        var content = result.UpdatedContent!;
        var header = Regex.Match(content, @"private\s+(?<header>[^(]*?)Step\(");
        Assert.That(header.Success, Is.True, "Extracted method header not found");
        Assert.That(header.Groups["header"].Value, Does.Not.Contain("async"),
            "An await inside a nested lambda must not make the extracted method async");
        var errors = CompileErrors(content);
        Assert.That(errors, Is.Empty, "Extracted source must compile: " + string.Join("; ", errors));
    }

    [Test]
    [Description("Await only inside a nested anonymous async delegate: extracted method must stay non-async")]
    public async Task ExtractMethod_AwaitOnlyInsideAnonymousMethod_StaysNonAsync()
    {
        const string source = @"
using System;
using System.Threading.Tasks;
public class Worker
{
    public void Run()
    {
        Func<Task> work = async delegate { await Task.Delay(1); };
        work();
    }
}";
        SetSource(source, "Worker.cs");

        var result = await _engine.ExtractMethodSafeAsync(
            "Worker.cs", "Step", "Func<Task> work = async delegate { await Task.Delay(1); };");

        Assert.That(result.IsError, Is.False, result.Error);
        var content = result.UpdatedContent!;
        var header = Regex.Match(content, @"private\s+(?<header>[^(]*?)Step\(");
        Assert.That(header.Success, Is.True, "Extracted method header not found");
        Assert.That(header.Groups["header"].Value, Does.Not.Contain("async"),
            "An await inside an anonymous method must not make the extracted method async");
        var errors = CompileErrors(content);
        Assert.That(errors, Is.Empty, "Extracted source must compile: " + string.Join("; ", errors));
    }

    [Test]
    [Description("Await only inside a local function declared in the selection: extracted method must stay non-async")]
    public async Task ExtractMethod_AwaitOnlyInsideLocalFunction_StaysNonAsync()
    {
        const string source = "using System;\nusing System.Threading.Tasks;\n" +
            "public class Worker\n{\n" +
            "    public void Run()\n    {\n" +
            "        async Task Inner() { await Task.Delay(1); }\n" +
            "        Inner().GetAwaiter().GetResult();\n" +
            "    }\n}";
        const string snippet = "async Task Inner() { await Task.Delay(1); }\n" +
            "        Inner().GetAwaiter().GetResult();";
        SetSource(source, "Worker.cs");

        var result = await _engine.ExtractMethodSafeAsync("Worker.cs", "Step", snippet);

        Assert.That(result.IsError, Is.False, result.Error);
        var content = result.UpdatedContent!;
        var header = Regex.Match(content, @"private\s+(?<header>[^(]*?)Step\(");
        Assert.That(header.Success, Is.True, "Extracted method header not found");
        Assert.That(header.Groups["header"].Value, Does.Not.Contain("async"),
            "An await inside a local function must not make the extracted method async");
        var errors = CompileErrors(content);
        Assert.That(errors, Is.Empty, "Extracted source must compile: " + string.Join("; ", errors));
    }
}
