// Coverage for plan_roslyn_features_host_adapter.md Step 8: the Experimental transform use_index_from_end_roslyn,
// run through the production DI registration over an in-memory test solution.
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.RoslynFeatures;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Experimental;

namespace RoslynSentinel.Tests.Tools.Experimental;

[TestFixture]
[Category("CodeTransformTools")]
public class CodeTransformToolsRoslynTests
{
    private ServiceProvider _provider = null!;
    private IWorkspaceManager _workspace = null!;
    private CodeTransformTools _tools = null!;

    private const string ConvertibleSource = "public class C\n{\n    public int M(int[] arr)\n    {\n        var x = arr[arr.Length - 1];\n        return x;\n    }\n}\n";
    private const string NothingToConvertSource = "public class C\n{\n    public int M(int[] arr)\n    {\n        return arr[0];\n    }\n}\n";

    [SetUp]
    public void SetUp() => Build(removeRunner: false);

    [TearDown]
    public void TearDown() => _provider.Dispose();

    private void Build(bool removeRunner)
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddRoslynSentinelEnginesBasic();
        services.AddRoslynSentinelEnginesAdvanced();
        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.AddRoslynSentinelToolsAdvanced(
            services, LegacyModeToolset.ForModes(new HashSet<string>(["Experimental"], StringComparer.OrdinalIgnoreCase)));
        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());
        if (removeRunner)
        {
            services.RemoveAll<RoslynFeatureRunner>();
        }

        _provider = services.BuildServiceProvider();
        _workspace = _provider.GetRequiredService<IWorkspaceManager>();
        _tools = _provider.GetRequiredService<CodeTransformTools>();
    }

    private string SetSource(string source)
    {
        var path = Path.Combine(Path.GetTempPath(), "TestProj", "Sample.cs");
        _workspace.SetTestSolution(RoslynSentinel.Tests.TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(path, source)]));
        return path;
    }

    private async Task<string> CommittedTextAsync(string path)
    {
        var solution = await _workspace.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        var document = solution.Projects.SelectMany(p => p.Documents).Single(d => string.Equals(d.FilePath, path, StringComparison.OrdinalIgnoreCase));
        return (await document.GetTextAsync()).ToString();
    }

    [Test]
    public async Task UseIndexFromEndRoslyn_ReturnsModifiedEditResultWithoutWriting()
    {
        var path = SetSource(ConvertibleSource);

        var result = await _tools.ApplyFileCodeTransform("roslyn features test", path, CodeTransformCatalogues.UseIndexFromEndRoslyn);

        Assert.That(result.IsError, Is.False);
        var edit = (DocumentEditResult)result.SuccessData!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(edit.Outcome, Is.EqualTo(EditOutcome.Modified));
            Assert.That(edit.UpdatedText, Does.Contain("^1"));
            Assert.That(edit.IsCommitted, Is.False);
            Assert.That(await CommittedTextAsync(path), Is.EqualTo(ConvertibleSource));
        }
    }

    [Test]
    public async Task UseIndexFromEndRoslyn_NothingToConvert_ReturnsNoCandidatesFound()
    {
        var path = SetSource(NothingToConvertSource);

        var result = await _tools.ApplyFileCodeTransform("roslyn features test", path, CodeTransformCatalogues.UseIndexFromEndRoslyn);

        // IsError derives from the payload status (NoCandidatesFound maps to NotFound), so only the Outcome is asserted.
        Assert.That(result.ErrorData, Is.Null);
        Assert.That(((DocumentEditResult)result.SuccessData!).Outcome, Is.EqualTo(EditOutcome.NoCandidatesFound));
    }

    [Test]
    public async Task UseIndexFromEndRoslyn_RunnerNotRegistered_ReturnsPreconditionNotMet()
    {
        _provider.Dispose();
        Build(removeRunner: true);
        var path = SetSource(ConvertibleSource);

        var result = await _tools.ApplyFileCodeTransform("roslyn features test", path, CodeTransformCatalogues.UseIndexFromEndRoslyn);

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.PreconditionNotMet));
    }
}
