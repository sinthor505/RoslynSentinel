using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Services.Advanced.Analysis;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Services.Advanced;

// Not-found text of the SymbolNavigationEngine lookups whose hosting tool is an Advanced tool (IntelligenceTools): plan_not_found_error_orientation,
// Step 5e slice 1. A near-miss name gets the ranked "Did you mean" candidate with its retry, an unrelated name gets the no-similar-name fact and
// (where the engine can offer one) a GetFileOutline option, and a refused call writes nothing (these tools are read-only, so the file text is
// compared before and after).
// Producers covered: GetCallGraphAsync and GetReverseCallGraphAsync (method lookup, through GetCallGraph direction forward and reverse),
// TraceVariableLifetimeAsync (variable lookup, through TraceVariableLifetime; the tool adds a SourceOutlineHint fact for NotFound).
// The Tools.Basic hosts of SymbolNavigationEngine are covered in Tests.Tools.Basic (SymbolNavigationMissTests).
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("IntelligenceTools")]
[Category("MessageTextSubject")]
public sealed class SymbolNavigationMissAdvancedTests
{
    private const string FileName = "Calc.cs";

    private const string AlienName = "Zzzqqq";

    private const string Fixture = """
        namespace Billing.Orders;

        public class OrderPricingCalculator
        {
            public int ComputeTotal(int rate, int tax)
            {
                var subtotal = rate + tax;
                return subtotal;
            }
        }
        """;

    private static void AssertFactsAndOptionsOnly(string message)
    {
        Assert.That(message, Does.Not.Contain("tell the user"));
        Assert.That(message, Does.Not.Contain("You MUST"));
        Assert.That(message, Does.Not.Contain("not found."), "No bare 'not found.' sentence.");
    }

    // 1-based line of the first line of the fixture that contains the text.
    private static int LineOf(string text) =>
        Fixture.ReplaceLineEndings("\n").Split('\n').Select((line, index) => (line, index)).First(l => l.line.Contains(text)).index + 1;

    // Runs one refused call: a NotFound error and the file untouched. Returns the result, for its facts and message.
    private static async Task<SentinelCallToolResult<object>> RunMissResultAsync(Func<IntelligenceService, InMemoryWorkspace, Task<SentinelCallToolResult<object>>> call)
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var result = await call(RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Analysis.IntelligenceService>(workspace.Manager), workspace);
        Assert.That(result.IsError, Is.True, result.ErrorData?.Message);
        Assert.That(result.ErrorData?.ErrorCode.ToString(), Is.EqualTo(nameof(FailureCode.NotFound)), result.ErrorData?.Message);
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused lookup must not write the file.");
        return result;
    }

    // Runs one refused call and returns its error message.
    private static async Task<string> RunMissAsync(Func<IntelligenceService, InMemoryWorkspace, Task<SentinelCallToolResult<object>>> call) =>
        (await RunMissResultAsync(call)).ErrorData?.Message ?? string.Empty;

    // ---- GetCallGraph forward / reverse: GetCallGraphAsync, GetReverseCallGraphAsync ----

    [TestCase("forward")]
    [TestCase("reverse")]
    public async Task GetCallGraph_MisspeltMethod_OffersTheNearMethodAsync(string direction)
    {
        var result = await RunMissResultAsync((t, w) => TestCall.Run(() => t.GetCallGraphTool(reason: "test message", filePath: w.PathOf(FileName), methodName: "ComputeTotl", direction: direction)));
        var retry = result.ErrorData!.Facts.OfType<RetryTargetHint>().Select(hint => (hint.Selection.Name, hint.FailedValue, hint.CorrectedValue)).ToList();
        Assert.That(retry, Is.EqualTo(new[] { ("ComputeTotal", "ComputeTotl", "ComputeTotal") }));
        AssertFactsAndOptionsOnly(result.ErrorData!.Message ?? string.Empty);
    }

    [TestCase("forward")]
    [TestCase("reverse")]
    public async Task GetCallGraph_NoSimilarMethod_StatesTheNoCandidateFactAsync(string direction)
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Analysis.IntelligenceService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.GetCallGraphTool(reason: "test message", filePath: workspace.PathOf(FileName), methodName: AlienName, direction: direction));
        Assert.That(result.IsError, Is.True, result.ErrorData?.Message);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound), result.ErrorData?.Message);
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused lookup must not write the file.");
        DeclarationNotFoundAssert.HasHint(result.Facts, DeclarationNotFoundHintKey.NoSimilarName, workspace.PathOf(FileName));
        Assert.That(result.ErrorData!.Facts.OfType<RetryTargetHint>(), Is.Empty, "no similar name, so no retry fact");
        var message = result.ErrorData?.Message ?? string.Empty;
        Assert.That(message, Does.Contain("similar name"));
        Assert.That(message, Does.Not.Contain("Did you mean"));
        AssertFactsAndOptionsOnly(message);
    }

    // ---- TraceVariableLifetime: TraceVariableLifetimeAsync ----

    [Test]
    public async Task TraceVariableLifetime_MisspeltVariable_OffersTheNearVariableWithItsDeclarationLineAsync()
    {
        var line = LineOf("var subtotal");
        var result = await RunMissResultAsync((t, w) => TestCall.Run(() => t.TraceVariableLifetimeTool(reason: "test message", filePath: w.PathOf(FileName), variableName: "subtotl", lineNumber: line)));
        var message = result.ErrorData!.Message ?? string.Empty;
        Assert.That(message, Does.Contain($"Did you mean 'subtotal'? Retry with variableName: 'subtotal'. It is declared at line {line}; lineNumber: {line} selects it."));
        Assert.That(message, Does.Contain("searched variable declarations and parameters on that line"));
        Assert.That(result.ErrorData!.Facts.OfType<SourceOutlineHint>().Count(), Is.EqualTo(1), "The tool adds its outline fact to a NotFound result.");
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    public async Task TraceVariableLifetime_NoSimilarVariable_StatesTheNoCandidateFactAndListsTheDeclaredNamesAsync()
    {
        var line = LineOf("var subtotal");
        var result = await RunMissResultAsync((t, w) => TestCall.Run(() => t.TraceVariableLifetimeTool(reason: "test message", filePath: w.PathOf(FileName), variableName: "zzzqqq", lineNumber: line)));
        var message = result.ErrorData!.Message ?? string.Empty;
        Assert.That(message, Does.Contain($"No variable or parameter declared in the member that contains line {line} has a similar name to 'zzzqqq'. Declared there: "));
        Assert.That(message, Does.Contain("subtotal"));
        Assert.That(message, Does.Not.Contain("Did you mean"));
        Assert.That(result.ErrorData!.Facts.OfType<SourceOutlineHint>().Count(), Is.EqualTo(1), "The tool adds its outline fact to a NotFound result.");
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    public async Task TraceVariableLifetime_ContextSnippet_ReachesTheEngineAsync()
    {
        const string source = "using System.Linq;\npublic class C\n{\n    public void M(int[] items)\n    {\n        var r = items.Select(x => x).Where(x => x > 0);\n    }\n}\n";
        using var workspace = InMemoryWorkspace.Create((FileName, source));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Analysis.IntelligenceService>(workspace.Manager);

        var refused = await TestCall.Run(() => tools.TraceVariableLifetimeTool(reason: "test message", filePath: workspace.PathOf(FileName), variableName: "x", lineNumber: 6));
        var traced = await TestCall.Run(() => tools.TraceVariableLifetimeTool(reason: "test message", filePath: workspace.PathOf(FileName), variableName: "x", lineNumber: 6, contextSnippet: "Where(x => x > 0)"));

        Assert.That(refused.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(traced.IsError, Is.False, traced.ErrorData?.Message);
    }
}
