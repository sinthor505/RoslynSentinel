using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Category("RefactoringExtractionDocsTools")]
public class ExtractMethodEolEndToEndTests
{
    private static RefactoringExtractionDocsService BuildExtractionDocsService(IWorkspaceManager workspaceManager)
    {
        return TestTools.RefactoringExtractionDocsService(workspaceManager);
    }

    [Test]
    public async Task ExtractMethodTool_MixedEolPreImageUnderCrlf_WritesUniformCrlfAsync()
    {
        // Step 5 end-to-end case: a mixed-EOL pre-image run through ExtractMethod under crlf must converge to
        // uniform CRLF on disk. The EOL chokepoint converts the whole file, not only the edited lines.
        using var fixture = new TestSolutionFixture();
        var target = Path.Combine(fixture.SolutionDirectory, "ContosoOrders.Core", "EolExtractSample.cs");
        const string mixedSource =
            "namespace ContosoOrders.Core;\r\n" +
            "\r\n" +
            "public class EolExtractSample\r\n" +
            "{\r\n" +
            "    private int _n;\n" +
            "\r\n" +
            "    public void Run(int a)\r\n" +
            "    {\r\n" +
            "        _n = 0;\n" +
            "        _n = a + 1;\r\n" +
            "        _n = _n * 2;\r\n" +
            "    }\r\n" +
            "}\r\n";
        await File.WriteAllBytesAsync(target, System.Text.Encoding.UTF8.GetBytes(mixedSource));

        using var workspaceManager = TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        workspaceManager.EolModeOverride = EolMode.Crlf;
        await workspaceManager.LoadSolutionAsync(fixture.SolutionPath);

        var tools = BuildExtractionDocsService(workspaceManager);
        var result = await tools.ExtractMethod(reason: "test message", filePath: target, newMethodName: "Step", exactSourceBlock: "_n = a + 1;", autoStage: true);

        Assert.That(ServiceError.IsError(result), Is.False);
        var bytes = await File.ReadAllBytesAsync(target);
        Assert.That(bytes.Where((b, i) => b == (byte)'\n' && (i == 0 || bytes[i - 1] != (byte)'\r')).Count(), Is.Zero, "no bare LF byte may survive");
        Assert.That(bytes.Where((b, i) => b == (byte)'\r' && (i == bytes.Length - 1 || bytes[i + 1] != (byte)'\n')).Count(), Is.Zero, "no bare CR byte may survive");
        Assert.That(bytes.Where((b, i) => b == (byte)'\r' && i + 1 < bytes.Length && bytes[i + 1] == (byte)'\n').Any(), Is.True, "the file must contain CRLF");
        Assert.That(System.Text.Encoding.UTF8.GetString(bytes), Does.Contain("Step"));
    }

    private const string WholeBodySource =
        "namespace ContosoOrders.Core;\r\n" +
        "\r\n" +
        "public class WholeBodySample\r\n" +
        "{\r\n" +
        "    public int Sum(int a, int b)\r\n" +
        "    {\r\n" +
        "        var total = a + b;\r\n" +
        "        return total;\r\n" +
        "    }\r\n" +
        "\r\n" +
        "    public int Twice(int a) => a * 2;\r\n" +
        "\r\n" +
        "    public void Log(int a) { System.Console.WriteLine(a); }\r\n" +
        "\r\n" +
        "    public void Log(string a) { System.Console.WriteLine(a); }\r\n" +
        "}\r\n";

    /// <summary>Writes <see cref="WholeBodySource"/> into a fresh solution copy, runs ExtractMethod on it and returns the result with the file text afterwards.</summary>
    private static async Task<(T Result, string Content)> ExtractFromSampleAsync<T>(
        Func<RefactoringExtractionDocsService, string, Task<T>> extract)
    {
        using var fixture = new TestSolutionFixture();
        var target = Path.Combine(fixture.SolutionDirectory, "ContosoOrders.Core", "WholeBodySample.cs");
        await File.WriteAllTextAsync(target, WholeBodySource);

        using var workspaceManager = TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await workspaceManager.LoadSolutionAsync(fixture.SolutionPath);

        var tools = BuildExtractionDocsService(workspaceManager);
        var result = await extract(tools, target);
        return (result, await File.ReadAllTextAsync(target));
    }

    private static Task<AppliedChangeSummary> ExtractStepAsync(RefactoringExtractionDocsService tools, string target, string? exactSourceBlock, string? wholeBodyOf) =>
        tools.ExtractMethod(reason: "test message", filePath: target, newMethodName: "Step", exactSourceBlock: exactSourceBlock, wholeBodyOf: wholeBodyOf, autoStage: true);

    [Test]
    public async Task ExtractMethodTool_WholeBodyOf_MovesEveryStatementIntoTheNewMethodAsync()
    {
        var (result, content) = await ExtractFromSampleAsync((tools, target) => ExtractStepAsync(tools, target, exactSourceBlock: null, wholeBodyOf: "Sum"));

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(content, Does.Contain("return Step(a, b);"));
        Assert.That(content, Does.Contain("int Step(int a, int b)"));
        Assert.That(content.IndexOf("var total", StringComparison.Ordinal), Is.GreaterThan(content.IndexOf("int Step(", StringComparison.Ordinal)));
    }

    [TestCase("var total = a + b;", "Sum", FailureCode.InvalidArgument, TestName = "ExtractMethodTool_BothSelectors_Refused")]
    [TestCase(null, null, FailureCode.InvalidArgument, TestName = "ExtractMethodTool_NoSelector_Refused")]
    [TestCase(null, "Log", FailureCode.Ambiguous, TestName = "ExtractMethodTool_WholeBodyOfOverloadedName_Refused")]
    [TestCase(null, "Twice", FailureCode.TargetIneligible, TestName = "ExtractMethodTool_WholeBodyOfExpressionBody_Refused")]
    [TestCase(null, "Missing", FailureCode.NotFound, TestName = "ExtractMethodTool_WholeBodyOfUnknownName_Refused")]
    public async Task ExtractMethodTool_RefusedSelection_ReturnsCodeAndLeavesFileUnchangedAsync(
        string? exactSourceBlock, string? wholeBodyOf, string expected)
    {
        var (error, content) = await ExtractFromSampleAsync((tools, target) =>
            ServiceError.ExpectAsync(() => ExtractStepAsync(tools, target, exactSourceBlock, wholeBodyOf)));

        Assert.That(error.ErrorCode, Is.EqualTo(expected));
        Assert.That(content, Is.EqualTo(WholeBodySource));
    }
}
