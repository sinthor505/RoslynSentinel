// ApplyMethodCodeTransform(convert_method_to_property) is the one method transform that writes: these pin the
// multi-file apply, the dryRun and the same-name refusal over the production registration and an in-memory solution.
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Tools.Experimental;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Tools.Experimental;

[TestFixture]
[Category("CodeTransformTools")]
public class CodeTransformMethodToPropertyTests
{
    private const string CounterSource = @"
public class Counter
{
    private int _n;
    public int GetCount() => _n;
}";

    private const string ConsumerSource = @"
public class Consumer
{
    public int Twice(Counter counter) => counter.GetCount() * 2;
}";

    private const string TwoSameNamedSource = @"
public class First
{
    public int Get() => 1;
}

public class Second
{
    public int Get() => 2;
}";

    private ServiceProvider _provider = null!;
    private IWorkspaceManager _workspace = null!;
    private CodeTransformTools _tools = null!;

    [SetUp]
    public void SetUp()
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddRoslynSentinelEnginesBasic();
        services.AddRoslynSentinelEnginesAdvanced();
        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.AddRoslynSentinelToolsAdvanced(
            services, LegacyModeToolset.ForModes(new HashSet<string>(["Experimental"], StringComparer.OrdinalIgnoreCase)));

        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());
        _provider = services.BuildServiceProvider();
        _workspace = _provider.GetRequiredService<IWorkspaceManager>();
        _tools = _provider.GetRequiredService<CodeTransformTools>();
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

    [Test]
    public async Task ConvertMethodToProperty_CallSiteInAnotherFile_WritesBothFiles()
    {
        var counter = TestPath("Counter.cs");
        var consumer = TestPath("Consumer.cs");
        SetSources((counter, CounterSource), (consumer, ConsumerSource));

        var result = await _tools.ApplyMethodCodeTransform("property test", counter, "GetCount", "convert_method_to_property");

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var summary = (AppliedChangeSummary)result.SuccessData!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(summary.DryRun, Is.False);
            Assert.That(summary.AffectedFiles, Has.Count.EqualTo(2));
            Assert.That(await ReadWorkspaceTextAsync(counter), Does.Contain("public int GetCount => _n;"));
            Assert.That(await ReadWorkspaceTextAsync(consumer), Does.Contain("counter.GetCount * 2"));
        }
    }

    [Test]
    public async Task ConvertMethodToProperty_DryRun_WritesNothing()
    {
        var counter = TestPath("Counter.cs");
        var consumer = TestPath("Consumer.cs");
        SetSources((counter, CounterSource), (consumer, ConsumerSource));

        var result = await _tools.ApplyMethodCodeTransform("property test", counter, "GetCount", "convert_method_to_property", dryRun: true);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var summary = (AppliedChangeSummary)result.SuccessData!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(summary.DryRun, Is.True);
            Assert.That(summary.ChangeId, Is.Null);
            Assert.That(await ReadWorkspaceTextAsync(counter), Is.EqualTo(CounterSource));
            Assert.That(await ReadWorkspaceTextAsync(consumer), Is.EqualTo(ConsumerSource));
        }
    }

    [Test]
    public async Task ConvertMethodToProperty_TwoSameNamedMethods_IsAmbiguousWithBothCandidates()
    {
        var path = TestPath("Pair.cs");
        SetSources((path, TwoSameNamedSource));

        var result = await _tools.ApplyMethodCodeTransform("property test", path, "Get", "convert_method_to_property");

        Assert.That(result.IsError, Is.True);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
            Assert.That(result.ErrorData.StructuredDetail?.OfType<AmbiguousCandidate>().Select(c => c.ContainingType), Is.EquivalentTo(new[] { "First", "Second" }));
            Assert.That(await ReadWorkspaceTextAsync(path), Is.EqualTo(TwoSameNamedSource));
        }
    }

    [Test]
    public async Task ConvertMethodToProperty_ContextSnippet_ConvertsOnlyThePickedMethod()
    {
        var path = TestPath("Pair.cs");
        SetSources((path, TwoSameNamedSource));

        var result = await _tools.ApplyMethodCodeTransform("property test", path, "Get", "convert_method_to_property", contextSnippet: "public int Get() => 2;");

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var text = await ReadWorkspaceTextAsync(path);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(text, Does.Contain("public int Get() => 1;"));
            Assert.That(text, Does.Contain("public int Get => 2;"));
        }
    }
}
