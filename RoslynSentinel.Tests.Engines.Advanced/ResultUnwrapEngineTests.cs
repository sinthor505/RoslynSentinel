using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced.Meta;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Advanced;

/// <summary>
/// Step 7 tests for ResultUnwrapEngine. Every converted source is compiled together with the stubs in
/// <see cref="Stubs"/>, so the check is the compiler's, not a substring match.
/// </summary>
[TestFixture]
public class ResultUnwrapEngineTests
{
    private const string Usings = "using System;\nusing System.Threading.Tasks;\nusing Microsoft.Extensions.Logging;\nusing RoslynSentinel.Common;\nusing RoslynSentinel.Services.Core;\nusing RoslynSentinel.Tools.Core;\n\n";

    private const string ErrorUsings = Usings + "using RoslynSentinel.Common.ErrorVocabulary;\n";

    private const string AttributeUsings = Usings + "using ModelContextProtocol.Server;\n";

    private const string ForwarderUsings = "using System.Threading.Tasks;\nusing Microsoft.Extensions.Logging;\nusing RoslynSentinel.Common;\n\n";

    private const string Stubs = """
using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using RoslynSentinel.Common;
using RoslynSentinel.Common.ErrorVocabulary;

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

namespace RoslynSentinel.Common.ErrorVocabulary
{
    public class SentinelException : Exception
    {
    }

    public sealed class ResultErrorException : Exception
    {
        public ResultErrorException(ResultError error) : base(error.Message) => Error = error;

        public ResultError Error { get; }
    }
}

namespace RoslynSentinel.Services.Core
{
    public static class ToolErrorMapper
    {
        public static ResultError ToResultError(Exception exception, string detail, string label) => new(label);
    }
}

namespace RoslynSentinel.Tools.Core
{
    public static class ToolCall
    {
        public static async Task<SentinelCallToolResult<T>> RunAsync<T>(string name, Microsoft.Extensions.Logging.ILogger logger, Func<Task<T>> body) =>
            new SentinelCallToolResult<T> { SuccessData = await body() };
    }
}
""";

    private const string CountValueMethod = "public async Task<int> Count()\n    {\n        var value = await CountAsync();\n        return value;\n    }";

    private static readonly MetadataReference[] References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
        .ToArray();

    private IWorkspaceManager _workspaceManager = null!;
    private ResultUnwrapEngine _engine = null!;
    private (string Name, string Source)[] _sources = [];

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = new ResultUnwrapEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    // ══════════════════════════════════════════════════════════════════════════
    // Helpers
    // ══════════════════════════════════════════════════════════════════════════

    private async Task<ResultUnwrapPlan> PlanAsync(string className, IReadOnlyList<string>? methodNames, params (string Name, string Source)[] files)
    {
        _sources = [.. files, ("Stubs.cs", Stubs)];
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", _sources));
        return await _engine.PlanAsync(new FilePathWrapper(files[0].Name), className, methodNames);
    }

    private static string Norm(string text) => text.Replace("\r\n", "\n");

    private static string MethodText(string source, string name) =>
        Norm(CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.Text == name).ToString());

    private static string ChangedText(ResultUnwrapPlan plan, string file) => plan.Changes[new FilePathWrapper(file)];

    private static ResultUnwrapRefusalReason ReasonOf(ResultUnwrapPlan plan, string method) =>
        plan.Refused.Single(r => r.Method == method).Reason;

    private static void AssertRefusedOnly(ResultUnwrapPlan plan, string method, ResultUnwrapRefusalReason reason)
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReasonOf(plan, method), Is.EqualTo(reason));
            Assert.That(plan.Converted, Is.Empty);
            Assert.That(plan.Changes, Is.Empty);
        }
    }

    // Every file of the test solution, with the planned text in place of the original where the plan changed it.
    private List<string> CompileErrors(ResultUnwrapPlan plan)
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

    // ══════════════════════════════════════════════════════════════════════════
    // Step 7 table rows
    // ══════════════════════════════════════════════════════════════════════════

    [Test]
    public async Task SuccessReturn_BecomesValueReturn()
    {
        var plan = await PlanAsync("Service", null, ("Service.cs", Usings + """
public class Service
{
    private readonly ILogger _logger = null!;

    public async Task<SentinelCallToolResult<int>> Count()
    {
        var value = await CountAsync();
        return new SentinelCallToolResult<int> { IsError = false, SuccessData = value };
    }

    private static Task<int> CountAsync() => Task.FromResult(1);
}
"""));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Converted, Is.EqualTo(new[] { "Count" }));
            Assert.That(plan.Refused, Is.Empty);
            Assert.That(MethodText(ChangedText(plan, "Service.cs"), "Count"), Is.EqualTo(CountValueMethod));
            Assert.That(CompileErrors(plan), Is.Empty);
        }
    }

    [Test]
    public async Task NewResultError_BecomesCarriedThrow()
    {
        var plan = await PlanAsync("Service", null, ("Service.cs", Usings + """
public class Service
{
    private readonly ILogger _logger = null!;

    public async Task<SentinelCallToolResult<int>> Count()
    {
        await Task.Yield();
        return new SentinelCallToolResult<int> { IsError = true, ErrorData = new ResultError("bad") };
    }
}
"""));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Converted, Is.EqualTo(new[] { "Count" }));
            Assert.That(plan.Refused, Is.Empty);
            Assert.That(MethodText(ChangedText(plan, "Service.cs"), "Count"), Is.EqualTo(
                "public async Task<int> Count()\n    {\n        await Task.Yield();\n        throw new ResultErrorException(new ResultError(\"bad\"));\n    }"));
            // The ErrorVocabulary using is not in the source, so the compile check also proves the insertion.
            Assert.That(ChangedText(plan, "Service.cs"), Does.Contain("using RoslynSentinel.Common.ErrorVocabulary;"));
            Assert.That(CompileErrors(plan), Is.Empty);
        }
    }

    [Test]
    public async Task ApplyError_BecomesCarriedThrow()
    {
        var plan = await PlanAsync("Service", null, ("Service.cs", Usings + """
public class Service
{
    private readonly ILogger _logger = null!;

    public async Task<SentinelCallToolResult<int>> Count()
    {
        var error = new ResultError("bad");
        await Task.Yield();
        return new SentinelCallToolResult<int> { IsError = true, ErrorData = error };
    }
}
"""));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Converted, Is.EqualTo(new[] { "Count" }));
            Assert.That(MethodText(ChangedText(plan, "Service.cs"), "Count"), Is.EqualTo(
                "public async Task<int> Count()\n    {\n        var error = new ResultError(\"bad\");\n        await Task.Yield();\n        throw new ResultErrorException(error);\n    }"));
            Assert.That(CompileErrors(plan), Is.Empty);
        }
    }

    [Test]
    public async Task CatchAll_IsDeletedAndLabelUsedByForwarder()
    {
        var plan = await PlanAsync("Service", null,
            ("Service.cs", Usings + """
public class Service
{
    private readonly ILogger _logger = null!;

    public async Task<SentinelCallToolResult<int>> Count()
    {
        try
        {
            var value = await CountAsync();
            return new SentinelCallToolResult<int> { IsError = false, SuccessData = value };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "count failed");
            var error = ToolErrorMapper.ToResultError(ex, "detail", "CountLabel");
            return new SentinelCallToolResult<int> { IsError = true, ErrorData = error };
        }
    }

    private static Task<int> CountAsync() => Task.FromResult(1);
}
"""),
            ("Forwarder.cs", ForwarderUsings + """
public class Forwarder
{
    private readonly ILogger _logger;
    private readonly Service _service;

    public Forwarder(ILogger logger, Service service)
    {
        _logger = logger;
        _service = service;
    }

    public Task<SentinelCallToolResult<int>> Count() => _service.Count();
}
"""));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Converted, Is.EqualTo(new[] { "Count" }));
            Assert.That(plan.Refused, Is.Empty);
            // The catch-all is gone and the emptied try is spliced: no catch, no try, and the log call is dropped with it.
            Assert.That(MethodText(ChangedText(plan, "Service.cs"), "Count"), Is.EqualTo(CountValueMethod));
            Assert.That(ChangedText(plan, "Forwarder.cs"), Does.Contain("ToolCall.RunAsync(\"CountLabel\", _logger, () => _service.Count())"));
            Assert.That(CompileErrors(plan), Is.Empty);
        }
    }

    [Test]
    public async Task NoCatchAll_UsesMethodNameAsLabel()
    {
        var plan = await PlanAsync("Service", null,
            ("Service.cs", Usings + """
public class Service
{
    private readonly ILogger _logger = null!;

    public async Task<SentinelCallToolResult<int>> ReadStatusTool()
    {
        var value = await CountAsync();
        return new SentinelCallToolResult<int> { IsError = false, SuccessData = value };
    }

    private static Task<int> CountAsync() => Task.FromResult(1);
}
"""),
            ("Forwarder.cs", ForwarderUsings + """
public class Forwarder
{
    private readonly ILogger _logger;
    private readonly Service _service;

    public Forwarder(ILogger logger, Service service)
    {
        _logger = logger;
        _service = service;
    }

    public Task<SentinelCallToolResult<int>> ReadStatus() => _service.ReadStatusTool();
}
"""));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Refused, Is.Empty);
            Assert.That(plan.Converted, Is.EqualTo(new[] { "ReadStatusTool" }));
            Assert.That(ChangedText(plan, "Forwarder.cs"), Does.Contain("ToolCall.RunAsync(\"ReadStatus\", _logger, () => _service.ReadStatusTool())"));
            Assert.That(CompileErrors(plan), Is.Empty);
        }
    }

    [Test]
    public async Task TypedCatch_BecomesCarriedThrow()
    {
        var plan = await PlanAsync("Service", null, ("Service.cs", ErrorUsings + """
public class Service
{
    private readonly ILogger _logger = null!;

    public async Task<SentinelCallToolResult<int>> Count()
    {
        try
        {
            var value = await CountAsync();
            return new SentinelCallToolResult<int> { IsError = false, SuccessData = value };
        }
        catch (SentinelException ex)
        {
            return new SentinelCallToolResult<int> { IsError = true, ErrorData = ToolErrorMapper.ToResultError(ex, "detail", "Count") };
        }
    }

    private static Task<int> CountAsync() => Task.FromResult(1);
}
"""));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Converted, Is.EqualTo(new[] { "Count" }));
            // The typed catch stays; only its return becomes a carried throw.
            Assert.That(MethodText(ChangedText(plan, "Service.cs"), "Count"), Is.EqualTo(
                "public async Task<int> Count()\n    {\n        try\n        {\n            var value = await CountAsync();\n            return value;\n        }\n        catch (SentinelException ex)\n        {\n            throw new ResultErrorException(ToolErrorMapper.ToResultError(ex, \"detail\", \"Count\"));\n        }\n    }"));
            Assert.That(CompileErrors(plan), Is.Empty);
        }
    }

    [Test]
    public async Task ReturnOfConvertedHelper_IsKept()
    {
        var plan = await PlanAsync("Service", null, ("Service.cs", Usings + """
public class Service
{
    private readonly ILogger _logger = null!;

    public async Task<SentinelCallToolResult<int>> Outer()
    {
        return await Inner();
    }

    public async Task<SentinelCallToolResult<int>> Inner()
    {
        await Task.Yield();
        return new SentinelCallToolResult<int> { IsError = false, SuccessData = 3 };
    }
}
"""));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Converted, Is.EquivalentTo(new[] { "Outer", "Inner" }));
            Assert.That(plan.Refused, Is.Empty);
            Assert.That(MethodText(ChangedText(plan, "Service.cs"), "Outer"), Is.EqualTo(
                "public async Task<int> Outer()\n    {\n        return await Inner();\n    }"));
            Assert.That(MethodText(ChangedText(plan, "Service.cs"), "Inner"), Is.EqualTo(
                "public async Task<int> Inner()\n    {\n        await Task.Yield();\n        return 3;\n    }"));
            Assert.That(CompileErrors(plan), Is.Empty);
        }
    }

    [Test]
    public async Task RefusedCaller_RefusesItsHelper()
    {
        var plan = await PlanAsync("Service", null, ("Service.cs", Usings + """
public class Service
{
    private readonly ILogger _logger = null!;

    public async Task<SentinelCallToolResult<int>> Outer()
    {
        return await Inner();
    }

    public virtual async Task<SentinelCallToolResult<int>> Inner()
    {
        await Task.Yield();
        return new SentinelCallToolResult<int> { IsError = false, SuccessData = 3 };
    }
}
"""));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Converted, Is.Empty);
            Assert.That(plan.Changes, Is.Empty);
            Assert.That(ReasonOf(plan, "Inner"), Is.EqualTo(ResultUnwrapRefusalReason.UnsupportedMethodShape));
            Assert.That(ReasonOf(plan, "Outer"), Is.EqualTo(ResultUnwrapRefusalReason.ReturnShapeNotSupported));
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    // One refusal per reason, and the table's refusal rows
    // ══════════════════════════════════════════════════════════════════════════

    [Test]
    public async Task Refusal_ReturnShapeNotSupported_ForNonInitializerReturn()
    {
        var plan = await PlanAsync("Service", null, ("Service.cs", Usings + """
public class Service
{
    public async Task<SentinelCallToolResult<int>> Count()
    {
        await Task.Yield();
        return new SentinelCallToolResult<int>();
    }
}
"""));

        AssertRefusedOnly(plan, "Count", ResultUnwrapRefusalReason.ReturnShapeNotSupported);
    }

    [Test]
    public async Task Refusal_ReturnShapeNotSupported_ForExtraEnvelopeMember()
    {
        var plan = await PlanAsync("Service", null, ("Service.cs", Usings + """
public class Service
{
    public async Task<SentinelCallToolResult<int>> Count()
    {
        await Task.Yield();
        return new SentinelCallToolResult<int> { IsError = false, SuccessData = 1, Hints = "h" };
    }
}
"""));

        AssertRefusedOnly(plan, "Count", ResultUnwrapRefusalReason.ReturnShapeNotSupported);
    }

    [Test]
    public async Task Refusal_ReturnShapeNotSupported_ForSuccessWithIsErrorOmitted()
    {
        var plan = await PlanAsync("Service", null, ("Service.cs", Usings + """
public class Service
{
    public async Task<SentinelCallToolResult<int>> Count()
    {
        await Task.Yield();
        return new SentinelCallToolResult<int> { SuccessData = 1 };
    }
}
"""));

        AssertRefusedOnly(plan, "Count", ResultUnwrapRefusalReason.ReturnShapeNotSupported);
    }

    [Test]
    public async Task Refusal_SynchronousMethod()
    {
        var plan = await PlanAsync("Service", null, ("Service.cs", Usings + """
public class Service
{
    public SentinelCallToolResult<int> Count()
    {
        return new SentinelCallToolResult<int> { IsError = false, SuccessData = 1 };
    }
}
"""));

        AssertRefusedOnly(plan, "Count", ResultUnwrapRefusalReason.SynchronousMethod);
    }

    [Test]
    public async Task Refusal_UnsupportedMethodShape_ForExpressionBodiedEnvelopeMethod()
    {
        var plan = await PlanAsync("Service", null, ("Service.cs", Usings + """
public class Service
{
    public Task<SentinelCallToolResult<int>> Count() => Fetch();

    private static Task<SentinelCallToolResult<int>> Fetch() =>
        Task.FromResult(new SentinelCallToolResult<int> { IsError = false, SuccessData = 1 });
}
"""));

        AssertRefusedOnly(plan, "Count", ResultUnwrapRefusalReason.UnsupportedMethodShape);
    }

    [Test]
    public async Task Refusal_CatchNotSupported_ForCatchAllThatEditsTheError()
    {
        var plan = await PlanAsync("Service", null, ("Service.cs", Usings + """
public class Service
{
    private readonly ILogger _logger = null!;

    public async Task<SentinelCallToolResult<int>> Count()
    {
        try
        {
            var value = await CountAsync();
            return new SentinelCallToolResult<int> { IsError = false, SuccessData = value };
        }
        catch (Exception ex)
        {
            var error = ToolErrorMapper.ToResultError(ex, "detail", "Count");
            error = new ResultError("edited");
            return new SentinelCallToolResult<int> { IsError = true, ErrorData = error };
        }
    }

    private static Task<int> CountAsync() => Task.FromResult(1);
}
"""));

        AssertRefusedOnly(plan, "Count", ResultUnwrapRefusalReason.CatchNotSupported);
    }

    [Test]
    public async Task Refusal_EnvelopeInPayload()
    {
        var plan = await PlanAsync("Service", null, ("Service.cs", Usings + """
public class Service
{
    public async Task<SentinelCallToolResult<SentinelCallToolResult<int>>> Count()
    {
        await Task.Yield();
        return new SentinelCallToolResult<SentinelCallToolResult<int>> { IsError = false };
    }
}
"""));

        AssertRefusedOnly(plan, "Count", ResultUnwrapRefusalReason.EnvelopeInPayload);
    }

    [Test]
    public async Task Refusal_CallerNotForwarder_ForForwarderClassWithNoLogger()
    {
        var plan = await PlanAsync("Service", null,
            ("Service.cs", Usings + """
public class Service
{
    public async Task<SentinelCallToolResult<int>> Count()
    {
        await Task.Yield();
        return new SentinelCallToolResult<int> { IsError = false, SuccessData = 1 };
    }
}
"""),
            ("Forwarder.cs", ForwarderUsings + """
public class Forwarder
{
    private readonly Service _service;

    public Forwarder(Service service)
    {
        _service = service;
    }

    public Task<SentinelCallToolResult<int>> Count() => _service.Count();
}
"""));

        AssertRefusedOnly(plan, "Count", ResultUnwrapRefusalReason.CallerNotForwarder);
    }

    [Test]
    public async Task Refusal_MethodNotFound_ForNameThatMatchesNothing()
    {
        var plan = await PlanAsync("Service", new[] { "Missing" }, ("Service.cs", Usings + """
public class Service
{
    public async Task<SentinelCallToolResult<int>> Count()
    {
        await Task.Yield();
        return new SentinelCallToolResult<int> { IsError = false, SuccessData = 1 };
    }
}
"""));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Refused.Single().Method, Is.EqualTo("Missing"));
            Assert.That(plan.Refused.Single().Reason, Is.EqualTo(ResultUnwrapRefusalReason.MethodNotFound));
            Assert.That(plan.Converted, Is.Empty);
            Assert.That(plan.Changes, Is.Empty);
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    // Focused cases
    // ══════════════════════════════════════════════════════════════════════════

    [Test]
    public async Task EmptiedTry_IsRemovedWithLayoutAndMultiLineLiteralIntact()
    {
        var plan = await PlanAsync("Service", null, ("Service.cs", Usings + """
public class Service
{
    private readonly ILogger _logger = null!;

    public async Task<SentinelCallToolResult<string>> Build()
    {
        try
        {
            var text = @"first line
                second line";
            return new SentinelCallToolResult<string> { IsError = false, SuccessData = text };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "build failed");
            var error = ToolErrorMapper.ToResultError(ex, "detail", "Build");
            return new SentinelCallToolResult<string> { IsError = true, ErrorData = error };
        }
    }
}
"""));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Converted, Is.EqualTo(new[] { "Build" }));
            // The literal's continuation line keeps its 16 spaces: it is inside a string, so the splice must not dedent it.
            Assert.That(MethodText(ChangedText(plan, "Service.cs"), "Build"), Is.EqualTo(
                "public async Task<string> Build()\n    {\n        var text = @\"first line\n                second line\";\n        return text;\n    }"));
            Assert.That(CompileErrors(plan), Is.Empty);
        }
    }

    [Test]
    public async Task ThrowInsideRemainingCatch_FromOuterCatch_IsRefused()
    {
        var plan = await PlanAsync("Service", null, ("Service.cs", Usings + """
public class Service
{
    private readonly ILogger _logger = null!;

    public async Task<SentinelCallToolResult<int>> Count()
    {
        try
        {
            try
            {
                var value = await CountAsync();
                return new SentinelCallToolResult<int> { IsError = false, SuccessData = value };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "inner");
                var error = ToolErrorMapper.ToResultError(ex, "detail", "Count");
                return new SentinelCallToolResult<int> { IsError = true, ErrorData = error };
            }
        }
        catch (InvalidOperationException ex)
        {
            return new SentinelCallToolResult<int> { IsError = true, ErrorData = ToolErrorMapper.ToResultError(ex, "detail", "Outer") };
        }
    }

    private static Task<int> CountAsync() => Task.FromResult(1);
}
"""));

        AssertRefusedOnly(plan, "Count", ResultUnwrapRefusalReason.ThrowInsideRemainingCatch);
    }

    [Test]
    public async Task ThrowInsideRemainingCatch_FromTypedCatch_IsRefused()
    {
        var plan = await PlanAsync("Service", null, ("Service.cs", ErrorUsings + """
public class Service
{
    private readonly ILogger _logger = null!;

    public async Task<SentinelCallToolResult<int>> Count()
    {
        try
        {
            var value = await CountAsync();
            if (value < 0)
            {
                return new SentinelCallToolResult<int> { IsError = true, ErrorData = new ResultError("negative") };
            }

            return new SentinelCallToolResult<int> { IsError = false, SuccessData = value };
        }
        catch (SentinelException ex)
        {
            _logger.LogError(ex, "typed");
            return new SentinelCallToolResult<int> { IsError = true, ErrorData = ToolErrorMapper.ToResultError(ex, "detail", "Count") };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "all");
            var error = ToolErrorMapper.ToResultError(ex, "detail", "Count");
            return new SentinelCallToolResult<int> { IsError = true, ErrorData = error };
        }
    }

    private static Task<int> CountAsync() => Task.FromResult(1);
}
"""));

        AssertRefusedOnly(plan, "Count", ResultUnwrapRefusalReason.ThrowInsideRemainingCatch);
    }

    [Test]
    public async Task McpServerToolMethod_IsRefused()
    {
        var plan = await PlanAsync("Service", null, ("Service.cs", AttributeUsings + """
public class Service
{
    [McpServerTool]
    public async Task<SentinelCallToolResult<int>> Count()
    {
        await Task.Yield();
        return new SentinelCallToolResult<int> { IsError = false, SuccessData = 1 };
    }
}
"""));

        AssertRefusedOnly(plan, "Count", ResultUnwrapRefusalReason.UnsupportedMethodShape);
    }

    [Test]
    public async Task MethodGroupUse_IsRefusedAsCallerNotForwarder()
    {
        var plan = await PlanAsync("Service", null,
            ("Service.cs", Usings + """
public class Service
{
    public async Task<SentinelCallToolResult<int>> Count()
    {
        await Task.Yield();
        return new SentinelCallToolResult<int> { IsError = false, SuccessData = 1 };
    }
}
"""),
            ("Holder.cs", Usings + """
public class Holder
{
    public Func<Task<SentinelCallToolResult<int>>> Grab(Service service) => service.Count;
}
"""));

        AssertRefusedOnly(plan, "Count", ResultUnwrapRefusalReason.CallerNotForwarder);
    }

    [Test]
    public async Task NameCapture_IsRefusedWhenSplicedLocalShadowsALaterUse()
    {
        // Splicing the try widens its local `value` over the later use of the field `value`, so it is refused.
        var plan = await PlanAsync("Service", null, ("Service.cs", Usings + """
public class Service
{
    private readonly ILogger _logger = null!;
    private int value;

    public async Task<SentinelCallToolResult<int>> Count()
    {
        try
        {
            var value = await CountAsync();
            return new SentinelCallToolResult<int> { IsError = false, SuccessData = value };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "count");
            var error = ToolErrorMapper.ToResultError(ex, "detail", "Count");
            return new SentinelCallToolResult<int> { IsError = true, ErrorData = error };
        }

        return new SentinelCallToolResult<int> { IsError = false, SuccessData = value };
    }

    private static Task<int> CountAsync() => Task.FromResult(1);
}
"""));

        AssertRefusedOnly(plan, "Count", ResultUnwrapRefusalReason.UnsupportedMethodShape);
    }

    [Test]
    public async Task CatchWithComment_IsRefused()
    {
        var plan = await PlanAsync("Service", null, ("Service.cs", Usings + """
public class Service
{
    private readonly ILogger _logger = null!;

    public async Task<SentinelCallToolResult<int>> Count()
    {
        try
        {
            var value = await CountAsync();
            return new SentinelCallToolResult<int> { IsError = false, SuccessData = value };
        }
        catch (Exception ex)
        {
            // map the failure for the caller
            _logger.LogError(ex, "count");
            var error = ToolErrorMapper.ToResultError(ex, "detail", "Count");
            return new SentinelCallToolResult<int> { IsError = true, ErrorData = error };
        }
    }

    private static Task<int> CountAsync() => Task.FromResult(1);
}
"""));

        AssertRefusedOnly(plan, "Count", ResultUnwrapRefusalReason.CatchNotSupported);
    }

    [Test]
    public async Task TwoDeletedCatchAlls_WithDifferingLabels_AreRefused()
    {
        var plan = await PlanAsync("Service", null, ("Service.cs", Usings + """
public class Service
{
    private readonly ILogger _logger = null!;

    public async Task<SentinelCallToolResult<int>> Count(bool flag)
    {
        if (flag)
        {
            try
            {
                var first = await CountAsync();
                return new SentinelCallToolResult<int> { IsError = false, SuccessData = first };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "first");
                var error = ToolErrorMapper.ToResultError(ex, "detail", "FirstLabel");
                return new SentinelCallToolResult<int> { IsError = true, ErrorData = error };
            }
        }

        try
        {
            var second = await CountAsync();
            return new SentinelCallToolResult<int> { IsError = false, SuccessData = second };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "second");
            var error = ToolErrorMapper.ToResultError(ex, "detail", "SecondLabel");
            return new SentinelCallToolResult<int> { IsError = true, ErrorData = error };
        }
    }

    private static Task<int> CountAsync() => Task.FromResult(1);
}
"""));

        AssertRefusedOnly(plan, "Count", ResultUnwrapRefusalReason.CatchNotSupported);
    }

    [Test]
    public async Task InterpolatedLabel_IsRefused()
    {
        var plan = await PlanAsync("Service", null, ("Service.cs", Usings + """
public class Service
{
    private readonly ILogger _logger = null!;

    public async Task<SentinelCallToolResult<int>> Count(bool flag)
    {
        try
        {
            var value = await CountAsync();
            return new SentinelCallToolResult<int> { IsError = false, SuccessData = value };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "count");
            var error = ToolErrorMapper.ToResultError(ex, "detail", $"Count{flag}");
            return new SentinelCallToolResult<int> { IsError = true, ErrorData = error };
        }
    }

    private static Task<int> CountAsync() => Task.FromResult(1);
}
"""));

        AssertRefusedOnly(plan, "Count", ResultUnwrapRefusalReason.CatchNotSupported);
    }

    [Test]
    public async Task ForwarderInAnotherFile_GetsTheRunnerUsing()
    {
        var plan = await PlanAsync("Service", null,
            ("Service.cs", Usings + """
public class Service
{
    private readonly ILogger _logger = null!;

    public async Task<SentinelCallToolResult<int>> Count()
    {
        try
        {
            var value = await CountAsync();
            return new SentinelCallToolResult<int> { IsError = false, SuccessData = value };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "count failed");
            var error = ToolErrorMapper.ToResultError(ex, "detail", "CountLabel");
            return new SentinelCallToolResult<int> { IsError = true, ErrorData = error };
        }
    }

    private static Task<int> CountAsync() => Task.FromResult(1);
}
"""),
            ("Forwarder.cs", ForwarderUsings + """
public class Forwarder
{
    private readonly ILogger _logger;
    private readonly Service _service;

    public Forwarder(ILogger logger, Service service)
    {
        _logger = logger;
        _service = service;
    }

    public Task<SentinelCallToolResult<int>> Count() => _service.Count();
}
"""));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Refused, Is.Empty);
            Assert.That(ChangedText(plan, "Forwarder.cs"), Does.Contain("using RoslynSentinel.Tools.Core;"));
            Assert.That(CompileErrors(plan), Is.Empty);
        }
    }

    [Test]
    public async Task ReturnInsideLambda_IsLeftUntouched()
    {
        var plan = await PlanAsync("Service", null, ("Service.cs", Usings + """
public class Service
{
    private readonly ILogger _logger = null!;

    public async Task<SentinelCallToolResult<int>> Count()
    {
        Func<int> pick = () => { return 7; };
        var value = pick();
        await Task.Yield();
        return new SentinelCallToolResult<int> { IsError = false, SuccessData = value };
    }
}
"""));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plan.Converted, Is.EqualTo(new[] { "Count" }));
            Assert.That(MethodText(ChangedText(plan, "Service.cs"), "Count"), Is.EqualTo(
                "public async Task<int> Count()\n    {\n        Func<int> pick = () => { return 7; };\n        var value = pick();\n        await Task.Yield();\n        return value;\n    }"));
            Assert.That(CompileErrors(plan), Is.Empty);
        }
    }

    [Test]
    public async Task TestProjectCaller_DoesNotRefuse()
    {
        // TestProjectDetector reads the caller's project file from disk, so that project needs a real one.
        var root = Path.Combine(ScratchRoot.Resolve(), "ResultUnwrapEngineTests", Guid.NewGuid().ToString("N"));
        var testProjectDirectory = Path.Combine(root, "ProdProj.Tests");
        Directory.CreateDirectory(testProjectDirectory);
        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(testProjectDirectory, "ProdProj.Tests.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /></ItemGroup></Project>");

            _sources =
            [
                ("Service.cs", Usings + """
public class Service
{
    private readonly ILogger _logger = null!;

    public async Task<SentinelCallToolResult<int>> Count()
    {
        var value = await CountAsync();
        return new SentinelCallToolResult<int> { IsError = false, SuccessData = value };
    }

    private static Task<int> CountAsync() => Task.FromResult(1);
}
"""),
                ("Stubs.cs", Stubs),
            ];
            const string testSource = """
public class ServiceTests
{
    public async System.Threading.Tasks.Task<bool> Count() => (await new Service().Count()).IsError;
}
""";
            _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolution(
                root,
                new TestProjectSpec("ProdProj", [], [.. _sources.Select(f => new TestSourceFile(f.Name, f.Source, f.Name))]),
                new TestProjectSpec("ProdProj.Tests", ["ProdProj"], [new TestSourceFile("ServiceTests.cs", testSource, "ServiceTests.cs")])));

            var plan = await _engine.PlanAsync(new FilePathWrapper("Service.cs"), "Service", null);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(plan.Converted, Is.EqualTo(new[] { "Count" }));
                Assert.That(plan.Refused, Is.Empty);
                Assert.That(plan.Changes.Keys, Is.EqualTo(new[] { new FilePathWrapper("Service.cs") }));
                Assert.That(CompileErrors(plan), Is.Empty);
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
