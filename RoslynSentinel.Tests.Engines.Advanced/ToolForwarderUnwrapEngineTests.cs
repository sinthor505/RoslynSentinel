using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced.Meta;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Advanced;

/// <summary>
/// Tests for the production side of ToolForwarderUnwrapEngine (slice 3B). Every converted source is compiled
/// together with the stubs below, so the check is the compiler's, not a substring match.
/// </summary>
[TestFixture]
public class ToolForwarderUnwrapEngineTests
{
    private const string Usings = "using System;\nusing System.Threading.Tasks;\nusing Microsoft.Extensions.Logging;\nusing ModelContextProtocol.Server;\nusing RoslynSentinel.Common;\nusing RoslynSentinel.Tools.Core;\n\n";

    // Same stubs as ResultUnwrapEngineTests (a private const there), plus the synchronous ToolCall.Run.
    private const string Stubs = """
using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using RoslynSentinel.Common;

namespace Microsoft.Extensions.Logging
{
    public interface ILogger
    {
        void LogError(Exception exception, string message);
    }
}

namespace ModelContextProtocol.Server
{
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class McpServerToolAttribute : Attribute
    {
    }
}

namespace RoslynSentinel.Common
{
    public sealed class ResultError
    {
        public ResultError(string message) => Message = message;

        public string Message { get; }
    }

    public sealed class SentinelCallToolResult<T>
    {
        public bool IsError { get; set; }

        public T? SuccessData { get; set; }

        public ResultError? ErrorData { get; set; }

        public string? Hints { get; set; }
    }
}

namespace RoslynSentinel.Tools.Core
{
    public static class ToolCall
    {
        public static async Task<SentinelCallToolResult<T>> RunAsync<T>(string name, Microsoft.Extensions.Logging.ILogger logger, Func<Task<T>> body) =>
            new SentinelCallToolResult<T> { SuccessData = await body() };

        public static SentinelCallToolResult<T> Run<T>(string name, Microsoft.Extensions.Logging.ILogger logger, Func<T> body) =>
            new SentinelCallToolResult<T> { SuccessData = body() };
    }
}
""";

    private const string Service = """
public class Svc
{
    public Task<int> CountAsync(string a) => Task.FromResult(1);

    public Task<string> NameAsync() => Task.FromResult("n");
}
""";

    private static readonly MetadataReference[] References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
        .ToArray();

    private IWorkspaceManager _workspaceManager = null!;
    private ToolForwarderUnwrapEngine _engine = null!;
    private (string Name, string Source)[] _sources = [];
    private string? _scratch;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = new ToolForwarderUnwrapEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
        if (_scratch is not null && Directory.Exists(_scratch))
        {
            Directory.Delete(_scratch, recursive: true);
        }

        _scratch = null;
    }

    private async Task<ToolForwarderUnwrapPlan> PlanAsync(string className, IReadOnlyList<string>? methodNames, params (string Name, string Source)[] files)
    {
        _sources = [.. files, ("Stubs.cs", Stubs)];
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", _sources));
        return await _engine.PlanAsync(new FilePathWrapper(files[0].Name), className, methodNames);
    }

    private static string Norm(string text) => text.Replace("\r\n", "\n");

    private static string MethodText(ToolForwarderUnwrapPlan plan, string file, string name) =>
        System.Text.RegularExpressions.Regex.Replace(
            Norm(CSharpSyntaxTree.ParseText(plan.Changes[new FilePathWrapper(file)]).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.Text == name).ToString()),
            @"\s+", " ");

    private static ResultUnwrapRefusalReason ReasonOf(ToolForwarderUnwrapPlan plan, string method) =>
        plan.Refused.Single(r => r.Method == method).Reason;

    // Every file of the test solution, with the planned text in place of the original where the plan changed it.
    private List<string> CompileErrors(ToolForwarderUnwrapPlan plan)
    {
        var trees = _sources
            .Select(file => CSharpSyntaxTree.ParseText(plan.Changes.TryGetValue(new FilePathWrapper(file.Name), out var changed) ? changed : file.Source))
            .ToList();
        var compilation = CSharpCompilation.Create("Check", trees, References, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        return compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.ToString())
            .ToList();
    }

    [Test]
    public async Task Converts_ThinForwarder()
    {
        var plan = await PlanAsync("Tools", null, ("Tools.cs", Usings + """
public class Tools
{
    private readonly ILogger _logger = null!;
    private readonly Svc _svc = new();

    [McpServerTool]
    public Task<SentinelCallToolResult<int>> CountTool(string a) =>
        ToolCall.RunAsync("CountTool", _logger, () => _svc.CountAsync(a));
}

""" + Service));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Converted, Is.EqualTo(new[] { "CountTool" }));
            Assert.That(plan.Refused, Is.Empty);
            Assert.That(MethodText(plan, "Tools.cs", "CountTool"), Does.Contain("public Task<int> CountTool(string a) => _svc.CountAsync(a);"));
            Assert.That(plan.Notes, Has.Count.EqualTo(1), "the logger field has no uses left");
            Assert.That(CompileErrors(plan), Is.Empty);
        }
    }

    [Test]
    public async Task Converts_BlockBodyReturn()
    {
        var plan = await PlanAsync("Tools", null, ("Tools.cs", Usings + """
public class Tools
{
    private readonly ILogger _logger = null!;
    private readonly Svc _svc = new();

    [McpServerTool]
    public Task<SentinelCallToolResult<int>> CountTool(string a)
    {
        return ToolCall.RunAsync("CountTool", _logger, () => _svc.CountAsync(a));
    }
}

""" + Service));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Converted, Is.EqualTo(new[] { "CountTool" }));
            Assert.That(MethodText(plan, "Tools.cs", "CountTool"), Does.Contain("public Task<int> CountTool(string a) => _svc.CountAsync(a);"));
            Assert.That(CompileErrors(plan), Is.Empty);
        }
    }

    [Test]
    public async Task Converts_SyncRunForwarder()
    {
        var plan = await PlanAsync("Tools", null, ("Tools.cs", Usings + """
public class Tools
{
    private readonly ILogger _logger = null!;

    [McpServerTool]
    public SentinelCallToolResult<int> CountTool() => ToolCall.Run("CountTool", _logger, () => 5);
}
"""));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Converted, Is.EqualTo(new[] { "CountTool" }));
            Assert.That(plan.Refused, Is.Empty);
            Assert.That(MethodText(plan, "Tools.cs", "CountTool"), Does.Contain("public int CountTool() => 5;"));
            Assert.That(CompileErrors(plan), Is.Empty);
        }
    }

    [Test]
    public async Task Converts_ObjectPayload()
    {
        var plan = await PlanAsync("Tools", null, ("Tools.cs", Usings + """
public class Tools
{
    private readonly ILogger _logger = null!;
    private readonly Svc _svc = new();

    [McpServerTool]
    public Task<SentinelCallToolResult<object>> NameTool() =>
        ToolCall.RunAsync<object>("NameTool", _logger, async () => await _svc.NameAsync());

    [McpServerTool]
    public Task<SentinelCallToolResult<int>> CountTool() =>
        ToolCall.RunAsync("CountTool", _logger, async () => await _svc.CountAsync("a"));
}

""" + Service));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Converted, Is.EquivalentTo(new[] { "NameTool", "CountTool" }));
            Assert.That(plan.Refused, Is.Empty);
            // Task<string> does not convert to Task<object>, so the method awaits; Task<int> is forwarded as is.
            Assert.That(MethodText(plan, "Tools.cs", "NameTool"), Does.Contain("public async Task<object> NameTool() => await _svc.NameAsync();"));
            Assert.That(MethodText(plan, "Tools.cs", "CountTool"), Does.Contain("public Task<int> CountTool() => _svc.CountAsync(\"a\");"));
            Assert.That(CompileErrors(plan), Is.Empty);
        }
    }

    [Test]
    public async Task Retypes_Delegator()
    {
        var plan = await PlanAsync("Tools",
            null,
            ("Tools.cs", Usings + """
public class Tools
{
    private readonly ILogger _logger = null!;
    private readonly Svc _svc = new();

    [McpServerTool]
    public Task<SentinelCallToolResult<int>> CountTool(string a) =>
        ToolCall.RunAsync("CountTool", _logger, () => _svc.CountAsync(a));
}

""" + Service),
            ("Facade.cs", Usings + """
public class Facade
{
    private readonly Tools _tools = new();

    public Task<SentinelCallToolResult<int>> Count(string a) => _tools.CountTool(a);

    public async Task<SentinelCallToolResult<int>> CountAwaited(string a) => await _tools.CountTool(a);
}
"""));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Converted, Is.EquivalentTo(new[] { "CountTool", "Facade.Count", "Facade.CountAwaited" }));
            Assert.That(plan.Refused, Is.Empty);
            Assert.That(MethodText(plan, "Facade.cs", "Count"), Does.Contain("public Task<int> Count(string a) => _tools.CountTool(a);"));
            Assert.That(MethodText(plan, "Facade.cs", "CountAwaited"), Does.Contain("public async Task<int> CountAwaited(string a) => await _tools.CountTool(a);"));
            Assert.That(CompileErrors(plan), Is.Empty);
        }
    }

    [Test]
    public async Task Refuses_Straggler_WithoutBlockingTheOthers()
    {
        var plan = await PlanAsync("Tools", null, ("Tools.cs", Usings + """
public class Tools
{
    private readonly ILogger _logger = null!;
    private readonly Svc _svc = new();

    [McpServerTool]
    public Task<SentinelCallToolResult<int>> Good(string a) => ToolCall.RunAsync("Good", _logger, () => _svc.CountAsync(a));

    [McpServerTool]
    public Task<SentinelCallToolResult<int>> Bad(string a)
    {
        if (a is null)
        {
            throw new ArgumentNullException(nameof(a));
        }

        return ToolCall.RunAsync("Bad", _logger, () => _svc.CountAsync(a));
    }
}

""" + Service));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Converted, Is.EqualTo(new[] { "Good" }));
            Assert.That(ReasonOf(plan, "Bad"), Is.EqualTo(ResultUnwrapRefusalReason.OtherStatements));
            Assert.That(plan.Refused.Single().Line, Is.GreaterThan(0));
            Assert.That(plan.Notes, Is.Empty, "Bad still uses the logger");
            Assert.That(CompileErrors(plan), Is.Empty);
        }
    }

    [Test]
    public async Task Refuses_NoToolCall()
    {
        var plan = await PlanAsync("Tools", null, ("Tools.cs", Usings + """
public class Tools
{
    [McpServerTool]
    public Task<SentinelCallToolResult<int>> Plain() =>
        Task.FromResult(new SentinelCallToolResult<int> { SuccessData = 1 });
}
"""));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReasonOf(plan, "Plain"), Is.EqualTo(ResultUnwrapRefusalReason.NoToolCall));
            Assert.That(plan.Converted, Is.Empty);
            Assert.That(plan.Changes, Is.Empty);
        }
    }

    [Test]
    public async Task Refuses_AsyncLambdaWithStatements()
    {
        var plan = await PlanAsync("Tools", null, ("Tools.cs", Usings + """
public class Tools
{
    private readonly ILogger _logger = null!;
    private readonly Svc _svc = new();

    [McpServerTool]
    public Task<SentinelCallToolResult<int>> CountTool() =>
        ToolCall.RunAsync("CountTool", _logger, async () =>
        {
            var value = await _svc.CountAsync("a");
            return value + 1;
        });
}

""" + Service));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReasonOf(plan, "CountTool"), Is.EqualTo(ResultUnwrapRefusalReason.AsyncLambdaWithStatements));
            Assert.That(plan.Converted, Is.Empty);
            Assert.That(plan.Changes, Is.Empty);
        }
    }

    [Test]
    public async Task Refuses_EnvelopeReadByCaller()
    {
        var plan = await PlanAsync("Tools",
            null,
            ("Tools.cs", Usings + """
public class Tools
{
    private readonly ILogger _logger = null!;
    private readonly Svc _svc = new();

    [McpServerTool]
    public Task<SentinelCallToolResult<int>> CountTool(string a) =>
        ToolCall.RunAsync("CountTool", _logger, () => _svc.CountAsync(a));
}

""" + Service),
            ("Consumer.cs", Usings + """
public class Consumer
{
    private readonly Tools _tools = new();

    public async Task<bool> Fails()
    {
        var result = await _tools.CountTool("a");
        return result.IsError;
    }
}
"""));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReasonOf(plan, "CountTool"), Is.EqualTo(ResultUnwrapRefusalReason.EnvelopeReadByCaller));
            Assert.That(plan.Converted, Is.Empty);
            Assert.That(plan.Changes, Is.Empty);
        }
    }

    [Test]
    public async Task ConvertedClass_IsIdempotent()
    {
        var source = Usings + """
public class Tools
{
    private readonly ILogger _logger = null!;
    private readonly Svc _svc = new();

    [McpServerTool]
    public Task<SentinelCallToolResult<int>> CountTool(string a) =>
        ToolCall.RunAsync("CountTool", _logger, () => _svc.CountAsync(a));
}

""" + Service;
        var first = await PlanAsync("Tools", null, ("Tools.cs", source));
        Assume.That(first.Converted, Is.EqualTo(new[] { "CountTool" }));

        var second = await PlanAsync("Tools", null, ("Tools.cs", first.Changes[new FilePathWrapper("Tools.cs")]));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(second.Converted, Is.Empty);
            Assert.That(second.Refused, Is.Empty);
            Assert.That(second.Changes, Is.Empty);
        }
    }

    private const string ToolsSource = Usings + """
public class Tools
{
    private readonly ILogger _logger = null!;
    private readonly Svc _svc = new();

    [McpServerTool]
    public Task<SentinelCallToolResult<int>> CountTool(string a) =>
        ToolCall.RunAsync("CountTool", _logger, () => _svc.CountAsync(a));
}

""" + Service;

    private const string TestUsings = "using System;\nusing System.Threading.Tasks;\nusing RoslynSentinel.Common;\n";

    private const string TestStubs = """
using System;
using System.Threading.Tasks;

public static class Assert
{
    public static Task<T> ThrowsAsync<T>(Func<Task> action) where T : Exception => Task.FromResult<T>(null!);
}
""";

    private const string TestCallStub = """
using System;
using System.Threading.Tasks;
using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Support.Basic
{
    public static class TestCall
    {
        public static Task<SentinelCallToolResult<T>> Run<T>(Func<Task<SentinelCallToolResult<T>>> call) => call();

        public static SentinelCallToolResult<T> Run<T>(Func<SentinelCallToolResult<T>> call) => call();

        public static Task<SentinelCallToolResult<T>> Run<T>(Func<Task<T>> call) => ToolCall.RunAsync("test", null!, call);

        public static SentinelCallToolResult<T> Run<T>(Func<T> call) => ToolCall.Run("test", null!, call);
    }
}
""";

    // The test project needs a real project file on disk: TestProjectDetector reads it.
    private async Task<ToolForwarderUnwrapPlan> PlanWithTestsAsync(
        (string Name, string Source)[] productionFiles, string testSource, bool withTestCall = true, bool metadataReference = false)
    {
        _scratch = Path.Combine(ScratchRoot.Resolve(), "ToolForwarderUnwrapEngineTests", Guid.NewGuid().ToString("N"));
        var testDirectory = Path.Combine(_scratch, "ProdProj.Tests");
        Directory.CreateDirectory(testDirectory);
        await File.WriteAllTextAsync(
            Path.Combine(testDirectory, "ProdProj.Tests.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /></ItemGroup></Project>");

        var production = new List<(string Name, string Source)>(productionFiles) { ("Stubs.cs", Stubs) };
        var tests = new List<(string Name, string Source)> { ("ToolsTests.cs", testSource), ("TestStubs.cs", TestStubs) };
        if (withTestCall)
        {
            tests.Add(("TestCallStub.cs", TestCallStub));
        }

        _sources = [.. production, .. tests];
        var solution = TestSolutionBuilder.CreateSolution(
            _scratch,
            new TestProjectSpec("ProdProj", [], [.. production.Select(f => new TestSourceFile(f.Name, f.Source, f.Name))]),
            new TestProjectSpec("ProdProj.Tests", ["ProdProj"], [.. tests.Select(f => new TestSourceFile(f.Name, f.Source, f.Name))]));
        if (metadataReference)
        {
            solution = await UseMetadataReferenceAsync(solution);
        }

        _workspaceManager.SetTestSolution(solution);
        return await _engine.PlanAsync(new FilePathWrapper(productionFiles[0].Name), "Tools", null);
    }

    // The test project reaches the production project only as an emitted assembly (as Tests.Engines.Advanced reaches Tools.Basic
    // through Tools.Advanced), so the called method it binds is a metadata symbol, not the source symbol of ProdProj.
    private async Task<Solution> UseMetadataReferenceAsync(Solution solution)
    {
        var production = solution.Projects.Single(p => p.Name == "ProdProj");
        var tests = solution.Projects.Single(p => p.Name == "ProdProj.Tests");
        var compilation = await production.GetCompilationAsync();
        using var stream = new MemoryStream();
        var emit = compilation!.Emit(stream);
        Assert.That(emit.Success, Is.True, string.Join("; ", emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));

        foreach (var projectReference in tests.ProjectReferences)
        {
            solution = solution.RemoveProjectReference(tests.Id, projectReference);
        }

        var imagePath = Path.Combine(_scratch!, $"{compilation.AssemblyName}.dll");
        return solution
            .WithProjectOutputFilePath(production.Id, imagePath)
            .AddMetadataReference(tests.Id, MetadataReference.CreateFromImage(stream.ToArray(), filePath: imagePath));
    }

    private static int LineOf(string source, string fragment) =>
        Norm(source).Split('\n').ToList().FindIndex(line => line.Contains(fragment)) + 1;

    private static readonly FilePathWrapper TestsFile = new("ToolsTests.cs");

    [Test]
    public async Task Wraps_AwaitedTestCallSite()
    {
        var testSource = TestUsings + "using RoslynSentinel.Tests.Support.Basic;\n" + """

public class ToolsTests
{
    private readonly Tools _tools = new();

    public async Task<bool> Fails()
    {
        var result = await _tools.CountTool("a");
        return result.IsError;
    }
}
""";
        var plan = await PlanWithTestsAsync([("Tools.cs", ToolsSource)], testSource);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Converted, Is.EqualTo(new[] { "CountTool" }));
            Assert.That(plan.Wrapped, Has.Count.EqualTo(1));
            Assert.That(plan.Wrapped[0].Line, Is.EqualTo(LineOf(testSource, "await _tools.CountTool")));
            Assert.That(plan.Wrapped[0].Method, Is.EqualTo("Tools.CountTool"));
            Assert.That(plan.Manual, Is.Empty);
            Assert.That(Norm(plan.Changes[TestsFile]), Is.EqualTo(Norm(testSource).Replace(
                "await _tools.CountTool(\"a\");", "await TestCall.Run(() => _tools.CountTool(\"a\"));")));
            Assert.That(CompileErrors(plan), Is.Empty);
        }
    }

    [Test]
    public async Task Lists_ThrowsAsyncSite_AsManual()
    {
        var testSource = TestUsings + """

public class ToolsTests
{
    private readonly Tools _tools = new();

    public async Task Throws()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await _tools.CountTool("a"));
    }
}
""";
        var plan = await PlanWithTestsAsync([("Tools.cs", ToolsSource)], testSource);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Converted, Is.EqualTo(new[] { "CountTool" }));
            Assert.That(plan.Wrapped, Is.Empty);
            Assert.That(plan.Manual, Has.Count.EqualTo(1));
            Assert.That(plan.Manual[0].Shape, Is.EqualTo("Assert.ThrowsAsync"));
            Assert.That(plan.Manual[0].Line, Is.EqualTo(LineOf(testSource, "ThrowsAsync")));
            Assert.That(plan.Changes.ContainsKey(TestsFile), Is.False);
            Assert.That(CompileErrors(plan), Is.Empty);
        }
    }

    [Test]
    public async Task Wraps_NonAwaitedLambdaBodyCallSite()
    {
        var testSource = TestUsings + "using RoslynSentinel.Tests.Support.Basic;\n" + """

public class ToolsTests
{
    private readonly Tools _tools = new();

    private static Task Miss(Func<Tools, Task<SentinelCallToolResult<int>>> call) => Task.CompletedTask;

    public Task Run() => Miss(t => t.CountTool("a"));

    public Task Block() => Miss(t =>
    {
        return t.CountTool("b");
    });
}
""";
        var plan = await PlanWithTestsAsync([("Tools.cs", ToolsSource)], testSource);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Converted, Is.EqualTo(new[] { "CountTool" }));
            Assert.That(plan.Wrapped, Has.Count.EqualTo(2));
            Assert.That(plan.Wrapped.Select(w => w.Shape), Is.EquivalentTo(new[] { "lambda body", "other task use" }));
            Assert.That(plan.Manual, Is.Empty);
            Assert.That(Norm(plan.Changes[TestsFile]), Does.Contain("Miss(t => TestCall.Run(() => t.CountTool(\"a\")))"));
            Assert.That(Norm(plan.Changes[TestsFile]), Does.Contain("return TestCall.Run(() => t.CountTool(\"b\"));"));
            Assert.That(CompileErrors(plan), Is.Empty);
        }
    }

    [Test]
    public async Task Wraps_ExpressionLambdaReturningTask()
    {
        var testSource = TestUsings + "using RoslynSentinel.Tests.Support.Basic;\n" + """

public class ToolsTests
{
    private readonly Tools _tools = new();

    public Func<Tools, Task<SentinelCallToolResult<int>>> Factory = (t) => t.CountTool("a");

    public Task<SentinelCallToolResult<int>> Direct() => _tools.CountTool("b");

    public Task Arg() => Task.WhenAll(_tools.CountTool("c"));
}
""";
        var plan = await PlanWithTestsAsync([("Tools.cs", ToolsSource)], testSource);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Wrapped, Has.Count.EqualTo(3));
            Assert.That(plan.Wrapped.Select(w => w.Shape), Is.EquivalentTo(new[] { "lambda body", "other task use", "argument" }));
            Assert.That(plan.Manual, Is.Empty);
            Assert.That(Norm(plan.Changes[TestsFile]), Does.Contain("(t) => TestCall.Run(() => t.CountTool(\"a\"))"));
            Assert.That(CompileErrors(plan), Is.Empty);
        }
    }

    [Test]
    public async Task ResultAccess_IsManual_AndNeverWrapped()
    {
        var testSource = TestUsings + """

public class ToolsTests
{
    private readonly Tools _tools = new();

    public object Blocking() => _tools.CountTool("a").Result;
}
""";
        var plan = await PlanWithTestsAsync([("Tools.cs", ToolsSource)], testSource);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Wrapped, Is.Empty);
            Assert.That(plan.Manual, Has.Count.EqualTo(1));
            Assert.That(plan.Manual[0].Shape, Is.EqualTo(".Result/.GetAwaiter()"));
            Assert.That(plan.Changes.ContainsKey(TestsFile), Is.False);
        }
    }

    // NOTE: the real case (Tests.Engines.Advanced reaching RefactoringSignatureTools by metadata) is unverified: S-A3 pre-wrapped
    // those sites by hand; check the next sweep that reaches a site through a metadata reference.
    // TODO: still finds no site through the emitted image even with an OutputFilePath on the fixture project.
    [Test]
    [Ignore("The fixture finds no references through the emitted image")]
    public async Task Wraps_SiteReachedThroughMetadataReference()
    {
        var testSource = TestUsings + "using RoslynSentinel.Tests.Support.Basic;\n" + """

public class ToolsTests
{
    private readonly Tools _tools = new();

    public async Task<bool> Fails()
    {
        var result = await _tools.CountTool("a");
        return result.IsError;
    }

    public async Task<bool> Done()
    {
        var result = await TestCall.Run(() => _tools.CountTool("b"));
        return result.IsError;
    }
}
""";
        var plan = await PlanWithTestsAsync([("Tools.cs", ToolsSource)], testSource, metadataReference: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Converted, Is.EqualTo(new[] { "CountTool" }));
            Assert.That(plan.Wrapped, Has.Count.EqualTo(1));
            Assert.That(plan.Wrapped[0].Line, Is.EqualTo(LineOf(testSource, "await _tools.CountTool(\"a\")")));
            Assert.That(plan.Manual, Is.Empty);
            Assert.That(Norm(plan.Changes[TestsFile]), Does.Contain("await TestCall.Run(() => _tools.CountTool(\"a\"));"));
        }
    }

    [Test]
    public async Task AlreadyWrapped_IsLeftAlone()
    {
        var testSource = TestUsings + "using RoslynSentinel.Tests.Support.Basic;\n" + """

public class ToolsTests
{
    private readonly Tools _tools = new();

    public async Task<bool> Fails()
    {
        var result = await TestCall.Run(() => _tools.CountTool("a"));
        return result.IsError;
    }
}
""";
        var plan = await PlanWithTestsAsync([("Tools.cs", ToolsSource)], testSource);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Converted, Is.EqualTo(new[] { "CountTool" }));
            Assert.That(plan.Wrapped, Is.Empty);
            Assert.That(plan.Manual, Is.Empty);
            Assert.That(plan.Changes.ContainsKey(TestsFile), Is.False);
            Assert.That(CompileErrors(plan), Is.Empty);
        }
    }

    [Test]
    public async Task Wraps_SiteOfRetypedDelegator()
    {
        const string facade = Usings + """
public class Facade
{
    private readonly Tools _tools = new();

    public Task<SentinelCallToolResult<int>> Count(string a) => _tools.CountTool(a);
}
""";
        var testSource = TestUsings + "using RoslynSentinel.Tests.Support.Basic;\n" + """

public class ToolsTests
{
    private readonly Facade _facade = new();

    public async Task<bool> Fails()
    {
        var result = await _facade.Count("a");
        return result.IsError;
    }
}
""";
        var plan = await PlanWithTestsAsync([("Tools.cs", ToolsSource), ("Facade.cs", facade)], testSource);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Converted, Does.Contain("Facade.Count"));
            Assert.That(plan.Wrapped, Has.Count.EqualTo(1));
            Assert.That(plan.Wrapped[0].Method, Is.EqualTo("Facade.Count"));
            Assert.That(plan.Wrapped[0].Line, Is.EqualTo(LineOf(testSource, "await _facade.Count")));
            Assert.That(plan.Manual, Is.Empty);
            Assert.That(Norm(plan.Changes[TestsFile]), Does.Contain("await TestCall.Run(() => _facade.Count(\"a\"));"));
            Assert.That(CompileErrors(plan), Is.Empty);
        }
    }

    [Test]
    public async Task MethodGroup_IsManual()
    {
        var testSource = TestUsings + """

public class ToolsTests
{
    private readonly Tools _tools = new();

    public Func<string, Task<SentinelCallToolResult<int>>> Pick() => _tools.CountTool;
}
""";
        var plan = await PlanWithTestsAsync([("Tools.cs", ToolsSource)], testSource);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Wrapped, Is.Empty);
            Assert.That(plan.Manual, Has.Count.EqualTo(1));
            Assert.That(plan.Manual[0].Shape, Is.EqualTo("Method group"));
            Assert.That(plan.Manual[0].Line, Is.EqualTo(LineOf(testSource, "Pick()")));
            Assert.That(plan.Changes.ContainsKey(TestsFile), Is.False);
        }
    }

    [Test]
    public async Task UsingIsAdded()
    {
        var testSource = TestUsings + """

public class ToolsTests
{
    private readonly Tools _tools = new();

    public async Task<bool> Fails() => (await _tools.CountTool("a")).IsError;
}
""";
        var plan = await PlanWithTestsAsync([("Tools.cs", ToolsSource)], testSource);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Wrapped, Has.Count.EqualTo(1));
            Assert.That(plan.Manual, Is.Empty);
            var changed = Norm(plan.Changes[TestsFile]);
            Assert.That(changed, Does.Contain("using RoslynSentinel.Common;\nusing RoslynSentinel.Tests.Support.Basic;\n"));
            Assert.That(changed, Does.Contain("(await TestCall.Run(() => _tools.CountTool(\"a\"))).IsError"));
            Assert.That(CompileErrors(plan), Is.Empty);
        }
    }

    [Test]
    public async Task TestCallUnavailable_IsManual()
    {
        var testSource = TestUsings + """

public class ToolsTests
{
    private readonly Tools _tools = new();

    public async Task<bool> Fails() => (await _tools.CountTool("a")).IsError;
}
""";
        var plan = await PlanWithTestsAsync([("Tools.cs", ToolsSource)], testSource, withTestCall: false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Wrapped, Is.Empty);
            Assert.That(plan.Manual, Has.Count.EqualTo(1));
            Assert.That(plan.Manual[0].Shape, Is.EqualTo("TestCall unavailable in project"));
            Assert.That(plan.Changes.ContainsKey(TestsFile), Is.False);
        }
    }
}
