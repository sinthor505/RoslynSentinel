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

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = new ToolForwarderUnwrapEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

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
}
