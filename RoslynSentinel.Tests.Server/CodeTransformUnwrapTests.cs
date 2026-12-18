// UnwrapResultEnvelope is the one envelope-rewrite tool: these pin its keepValid and rejectAll policies and dryRun
// over the production registration and an in-memory solution, and the converted file is compiled, not matched by text.
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Engines.Advanced.Meta;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Experimental;
using RoslynSentinel.Tools.Experimental.Meta;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[Category("CodeTransformTools")]
public class CodeTransformUnwrapTests
{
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

    // One convertible method (Count) and one refused one (Sync is synchronous, so SynchronousMethod).
    private const string MixedSource = """
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using RoslynSentinel.Common;

public class Service
{
    private readonly ILogger _logger = null!;

    public async Task<SentinelCallToolResult<int>> Count()
    {
        var value = await CountAsync();
        return new SentinelCallToolResult<int> { IsError = false, SuccessData = value };
    }

    public SentinelCallToolResult<int> Sync()
    {
        return new SentinelCallToolResult<int> { IsError = false, SuccessData = 2 };
    }

    private static Task<int> CountAsync() => Task.FromResult(1);
}
""";

    private const string CountOnlySource = """
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using RoslynSentinel.Common;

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
""";

    private const string CountValueMethod = "public async Task<int> Count()\n    {\n        var value = await CountAsync();\n        return value;\n    }";

    private static readonly MetadataReference[] References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
        .ToArray();

    private ServiceProvider _provider = null!;
    private IWorkspaceManager _workspace = null!;
    private MigrationMetaTools _tools = null!;

    [SetUp]
    public void SetUp()
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddRoslynSentinelEnginesAdvanced();
        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.AddRoslynSentinelToolsAdvanced(
            services, new HashSet<string>(["Experimental"], StringComparer.OrdinalIgnoreCase));

        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());
        _provider = services.BuildServiceProvider();
        _workspace = _provider.GetRequiredService<IWorkspaceManager>();
        _tools = _provider.GetRequiredService<MigrationMetaTools>();
    }

    [TearDown]
    public void TearDown() => _provider.Dispose();

    private static string TestPath(string fileName) => Path.Combine(Path.GetTempPath(), "TestProj", fileName);

    private void SetSources(params (string Path, string Source)[] files) =>
        _workspace.SetTestSolution(RoslynSentinel.Tests.TestSolutionBuilder.CreateSolutionWithProject("TestProj", files));

    private async Task<string> ReadWorkspaceTextAsync(string path)
    {
        var solution = await _workspace.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        var document = solution.Projects.SelectMany(p => p.Documents).Single(d => string.Equals(d.FilePath, path, StringComparison.OrdinalIgnoreCase));
        return (await document.GetTextAsync()).ToString();
    }

    private static string MethodText(string source, string name) =>
        CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.Text == name).ToString().Replace("\r\n", "\n");

    // Compiles the workspace's current texts of the service file and the stubs, so the converted file is checked by the compiler.
    private async Task<List<string>> WorkspaceCompileErrorsAsync(string servicePath, string stubsPath)
    {
        var trees = new[] { await ReadWorkspaceTextAsync(servicePath), await ReadWorkspaceTextAsync(stubsPath) }
            .Select(text => CSharpSyntaxTree.ParseText(text))
            .ToList();
        var compilation = CSharpCompilation.Create("Check", trees, References, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        return compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.ToString())
            .ToList();
    }

    [Test]
    public async Task Unwrap_KeepValid_ConvertsAcceptedMethodsAndReportsRefusals()
    {
        var service = TestPath("Service.cs");
        var stubs = TestPath("Stubs.cs");
        SetSources((service, MixedSource), (stubs, Stubs));

        var result = await _tools.UnwrapResultEnvelope("unwrap test", service, "Service",
            methodNames: null, errorPolicy: ExtractionErrorPolicy.keepValid);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var data = result.SuccessData!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(data.Converted, Is.EqualTo(new[] { "Count" }));
            Assert.That(data.Refused.Single().Method, Is.EqualTo("Sync"));
            Assert.That(data.Refused.Single().Reason, Is.EqualTo(ResultUnwrapRefusalReason.SynchronousMethod));
            Assert.That(data.Applied!.DryRun, Is.False);
            Assert.That(data.Applied.AffectedFiles, Has.Count.EqualTo(1));
            Assert.That(MethodText(await ReadWorkspaceTextAsync(service), "Count"), Is.EqualTo(CountValueMethod));
            Assert.That(await WorkspaceCompileErrorsAsync(service, stubs), Is.Empty);
        }
    }

    [Test]
    public async Task Unwrap_RejectAll_WithRefusal_WritesNothing()
    {
        var service = TestPath("Service.cs");
        var stubs = TestPath("Stubs.cs");
        SetSources((service, MixedSource), (stubs, Stubs));

        var result = await _tools.UnwrapResultEnvelope("unwrap test", service, "Service",
            methodNames: null, errorPolicy: ExtractionErrorPolicy.rejectAll);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var data = result.SuccessData!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(data.Applied, Is.Null);
            Assert.That(data.Converted, Is.Empty);
            Assert.That(data.Refused.Single().Method, Is.EqualTo("Sync"));
            Assert.That(data.Refused.Single().Reason, Is.EqualTo(ResultUnwrapRefusalReason.SynchronousMethod));
            Assert.That(await ReadWorkspaceTextAsync(service), Is.EqualTo(MixedSource));
        }
    }

    [Test]
    public async Task Unwrap_DryRun_WritesNothing()
    {
        var service = TestPath("Service.cs");
        var stubs = TestPath("Stubs.cs");
        SetSources((service, CountOnlySource), (stubs, Stubs));

        var result = await _tools.UnwrapResultEnvelope("unwrap test", service, "Service", dryRun: true);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var data = result.SuccessData!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(data.Converted, Is.EqualTo(new[] { "Count" }));
            Assert.That(data.Applied!.DryRun, Is.True);
            Assert.That(await ReadWorkspaceTextAsync(service), Is.EqualTo(CountOnlySource));
        }
    }
}
