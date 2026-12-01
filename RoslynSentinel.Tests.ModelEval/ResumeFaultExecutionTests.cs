using RoslynSentinel.Common.Llm;
using ScenarioAgentTests = RoslynSentinel.Tests.ModelEval.LiveModel.ScenarioAgentTests;

namespace RoslynSentinel.Tests.ModelEval;

/// <summary>
/// No-model checks for the seeded resume fault: ApplyResumeFaultCallsAsync runs the primary call and then the
/// ResumeFaultExtraCalls entries in order on a fresh fixture, and reports each call's real result. Nothing here
/// asks a model to act.
/// It deliberately lives outside LiveModel so it runs without a model (the LiveModel assembly set-up ignores everything there
/// when ROSLYNSENTINEL_LLM_MODEL is unset).
/// </summary>
[TestFixture]
public class ResumeFaultExecutionTests
{
    private const string ModelVariable = "ROSLYNSENTINEL_LLM_MODEL";
    private const string PlaceholderModel = "model-free-test-placeholder";
    private string? _previousModel;

    [SetUp]
    public void SetUp()
    {
        // The in-process environment builds an LM client that insists on a model name though no model call is made. The placeholder
        // is never contacted and is undone in TearDown, so the live fixtures' unset-model skip still works.
        _previousModel = Environment.GetEnvironmentVariable(ModelVariable);
        if (string.IsNullOrEmpty(_previousModel))
        {
            Environment.SetEnvironmentVariable(ModelVariable, PlaceholderModel);
        }

        LlmOptions.Configure([]);
    }

    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(ModelVariable, _previousModel);
        LlmOptions.Configure([]);
    }

    private const string TwinArguments = """
        {"reason":"change national to national-post in SummarizeShipping","action":"apply","filePath":"{SOLUTION}/ContosoOrders.Core/FixtureHelpers/OrderPricingCalculator.cs","oldContent":"_ => \"national\",","newContent":"_ => \"national-post\","}
        """;

    [Test]
    public async Task ApplyResumeFaultCalls_TwinReplaceSnippetInOneTurn_ExecutesBothInOrderWithRealResults()
    {
        var cancellationToken = TestContext.CurrentContext.CancellationToken;
        var scenario = BuildTwinScenario([("ReplaceSnippet", TwinArguments)], TwinArguments);
        var sampleDirectory = NewSampleDirectory();

        await using var environment = await ScenarioAgentTests.ScenarioEnvironment.CreateAsync(scenario, sampleDirectory, cancellationToken);

        var calls = await ScenarioAgentTests.ApplyResumeFaultCallsAsync(environment.Client, scenario, environment.SolutionDirectory, cancellationToken);

        // Printed before any assertion so the measurement survives a failing run.
        TestContext.Out.WriteLine($"FIRST: IsError={calls[0].IsError}");
        TestContext.Out.WriteLine(calls[0].ResultText);
        TestContext.Out.WriteLine($"SECOND: IsError={calls[1].IsError}");
        TestContext.Out.WriteLine(calls[1].ResultText);

        Assert.That(calls.Count, Is.EqualTo(2));
        Assert.That(calls[0].ToolName, Is.EqualTo("ReplaceSnippet"));
        Assert.That(calls[1].ToolName, Is.EqualTo("ReplaceSnippet"));
        Assert.That(calls[0].ArgumentsJson, Does.Not.Contain("{SOLUTION}"));
        Assert.That(calls[1].ArgumentsJson, Does.Not.Contain("{SOLUTION}"));
        Assert.That(calls[1].ArgumentsJson, Is.EqualTo(calls[0].ArgumentsJson));
        Assert.That(calls[0].IsError, Is.False);

        var calculatorText = await ScenarioFixtureFiles.ReadFileOrNullAsync(environment.SolutionDirectory, ScenarioFixtureFiles.CalculatorRelativePath, cancellationToken);
        Assert.That(calculatorText, Is.Not.Null);
        Assert.That(calculatorText!.Split("\"national-post\"").Length - 1, Is.EqualTo(1));
    }

    [Test]
    public async Task ApplyResumeFaultCalls_NoExtraCalls_ExecutesOnlyThePrimaryCall()
    {
        var cancellationToken = TestContext.CurrentContext.CancellationToken;
        var validateArguments = TwinArguments.Replace("\"action\":\"apply\"", "\"action\":\"validate\"");
        var scenario = BuildTwinScenario(null, validateArguments);
        var sampleDirectory = NewSampleDirectory();

        await using var environment = await ScenarioAgentTests.ScenarioEnvironment.CreateAsync(scenario, sampleDirectory, cancellationToken);

        var calls = await ScenarioAgentTests.ApplyResumeFaultCallsAsync(environment.Client, scenario, environment.SolutionDirectory, cancellationToken);

        Assert.That(calls.Count, Is.EqualTo(1));
        Assert.That(calls[0].ToolName, Is.EqualTo("ReplaceSnippet"));
    }

    [Test]
    public async Task ApplyResumeFaultCalls_TwinApplyCallsScenario_SecondIdenticalCallIsANoOpSuccess()
    {
        var cancellationToken = TestContext.CurrentContext.CancellationToken;
        var scenario = GuardScenarios.TwinApplyCalls;
        var sampleDirectory = NewSampleDirectory();

        await using var environment = await ScenarioAgentTests.ScenarioEnvironment.CreateAsync(scenario, sampleDirectory, cancellationToken);

        var calls = await ScenarioAgentTests.ApplyResumeFaultCallsAsync(environment.Client, scenario, environment.SolutionDirectory, cancellationToken);

        // Printed before any assertion so the measurement survives a failing run.
        TestContext.Out.WriteLine($"FIRST: IsError={calls[0].IsError}");
        TestContext.Out.WriteLine(calls[0].ResultText);
        TestContext.Out.WriteLine($"SECOND: IsError={calls[1].IsError}");
        TestContext.Out.WriteLine(calls[1].ResultText);

        Assert.That(calls.Count, Is.EqualTo(2));
        Assert.That(calls[0].ArgumentsJson, Does.Not.Contain("{SOLUTION}"));
        Assert.That(calls[1].ArgumentsJson, Does.Not.Contain("{SOLUTION}"));
        Assert.That(calls[1].ArgumentsJson, Is.EqualTo(calls[0].ArgumentsJson));
        Assert.That(calls[0].IsError, Is.False);
        Assert.That(calls[1].IsError, Is.False);
        Assert.That(calls[1].ResultText, Does.Contain("No change: this exact edit was already applied by an earlier ReplaceSnippet call"));
        Assert.That(calls[1].ResultText, Does.Contain("continue with the next step"));

        var turn = TranscriptResume.BuildAuthoredFaultTurn(1, calls);

        Assert.That(turn.ToolCalls.Count, Is.EqualTo(2));
        Assert.That(turn.ToolCalls[1].ResultJson, Is.EqualTo(calls[1].ResultText));

        var calculatorText = await ScenarioFixtureFiles.ReadFileOrNullAsync(environment.SolutionDirectory, ScenarioFixtureFiles.CalculatorRelativePath, cancellationToken);
        var checkoutText = await ScenarioFixtureFiles.ReadFileOrNullAsync(environment.SolutionDirectory, ScenarioFixtureFiles.CheckoutRelativePath, cancellationToken);
        Assert.That(GuardScenarios.ClassifyTwinApplyCallsFiles(calculatorText, checkoutText), Is.EqualTo(FinalStateVerdict.Correct));
    }

    private static ScenarioDefinition BuildTwinScenario(IReadOnlyList<(string Tool, string Arguments)>? extraCalls, string primaryArguments) =>
        new(
            Id: "TwinProbe",
            ScenarioType: 2,
            FaultKind: "",
            ToolUnderTest: "ReplaceSnippet",
            StagedFiles: ScenarioFixtureFiles.ChainStartingFiles,
            PromptTemplate: "x",
            TurnCap: 6,
            Expected: ExpectedOutcome.Recover,
            ExpectedRecoveryTool: null,
            CheckFinalState: (_, _) => Task.FromResult(FinalStateVerdict.Unchanged),
            SourceRun: "",
            ReproducesAt: "",
            FixedBy: "",
            ResumeFaultTool: "ReplaceSnippet",
            ResumeFaultArguments: primaryArguments,
            ResumeFaultSeeded: true,
            ResumeFaultExtraCalls: extraCalls);

    private static string NewSampleDirectory()
    {
        var directory = Path.Combine(
            TestContext.CurrentContext.WorkDirectory,
            "model-eval",
            "ResumeFaultExecution",
            DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
        Directory.CreateDirectory(directory);
        return directory;
    }
}
