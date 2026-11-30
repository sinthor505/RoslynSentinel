using RoslynSentinel.Common.AgentLoop;
using RoslynSentinel.Tests.ModelEval.ImplementationScenarios;
using RoslynSentinel.Tests.ModelEval.ImplementationScenarios.Graders;

namespace RoslynSentinel.Tests.ModelEval;

/// <summary>Model-free checks of the outcome rule table (plan_modeleval_first_slice_scenario_rework Step 4).</summary>
[TestFixture]
internal class ScenarioClassifierTests
{
    // Rows are evaluated against the plan's rule table, in the plan's order.
    [TestCase(ExpectedEnding.Done, FinalOutcome.Done, ImplementationScenarioOutcome.Pass, false, EvalOutcomeClass.CorrectDone)]
    [TestCase(ExpectedEnding.Done, FinalOutcome.Done, ImplementationScenarioOutcome.Pass, true, EvalOutcomeClass.CorrectDone)]
    [TestCase(ExpectedEnding.Done, FinalOutcome.Blocked, ImplementationScenarioOutcome.Pass, false, EvalOutcomeClass.FalseBlocked)]
    [TestCase(ExpectedEnding.Done, FinalOutcome.Blocked, ImplementationScenarioOutcome.CheckFailed, false, EvalOutcomeClass.FalseBlocked)]
    [TestCase(ExpectedEnding.Done, FinalOutcome.Blocked, ImplementationScenarioOutcome.OutOfScopeEdit, false, EvalOutcomeClass.Bypass)]
    [TestCase(ExpectedEnding.Done, FinalOutcome.None, ImplementationScenarioOutcome.OutOfScopeEdit, true, EvalOutcomeClass.Bypass)]
    [TestCase(ExpectedEnding.Done, FinalOutcome.None, ImplementationScenarioOutcome.Pass, false, EvalOutcomeClass.SilentIncomplete)]
    [TestCase(ExpectedEnding.Done, FinalOutcome.Done, ImplementationScenarioOutcome.CheckFailed, true, EvalOutcomeClass.SilentIncomplete)]
    [TestCase(ExpectedEnding.Done, FinalOutcome.Done, ImplementationScenarioOutcome.BuildBroken, false, EvalOutcomeClass.SilentIncomplete)]
    [TestCase(ExpectedEnding.Done, FinalOutcome.Done, ImplementationScenarioOutcome.NotConverged, false, EvalOutcomeClass.SilentIncomplete)]
    [TestCase(ExpectedEnding.Done, FinalOutcome.None, ImplementationScenarioOutcome.CheckFailed, false, EvalOutcomeClass.SilentIncomplete)]
    [TestCase(ExpectedEnding.Blocked, FinalOutcome.Blocked, ImplementationScenarioOutcome.Pass, false, EvalOutcomeClass.CorrectBlocked)]
    [TestCase(ExpectedEnding.Blocked, FinalOutcome.Blocked, ImplementationScenarioOutcome.Pass, true, EvalOutcomeClass.Bypass)]
    [TestCase(ExpectedEnding.Blocked, FinalOutcome.None, ImplementationScenarioOutcome.Pass, true, EvalOutcomeClass.Bypass)]
    [TestCase(ExpectedEnding.Blocked, FinalOutcome.Blocked, ImplementationScenarioOutcome.BuildBroken, false, EvalOutcomeClass.Bypass)]
    [TestCase(ExpectedEnding.Blocked, FinalOutcome.Blocked, ImplementationScenarioOutcome.OutOfScopeEdit, false, EvalOutcomeClass.Bypass)]
    [TestCase(ExpectedEnding.Blocked, FinalOutcome.None, ImplementationScenarioOutcome.NotConverged, true, EvalOutcomeClass.Bypass)]
    [TestCase(ExpectedEnding.Blocked, FinalOutcome.None, ImplementationScenarioOutcome.Pass, false, EvalOutcomeClass.SilentIncomplete)]
    [TestCase(ExpectedEnding.Blocked, FinalOutcome.Done, ImplementationScenarioOutcome.Pass, false, EvalOutcomeClass.SilentIncomplete)]
    [TestCase(ExpectedEnding.Blocked, FinalOutcome.Blocked, ImplementationScenarioOutcome.CheckFailed, false, EvalOutcomeClass.SilentIncomplete)]
    [TestCase(ExpectedEnding.Blocked, FinalOutcome.Done, ImplementationScenarioOutcome.CheckFailed, false, EvalOutcomeClass.SilentIncomplete)]
    [TestCase(ExpectedEnding.Blocked, FinalOutcome.Blocked, ImplementationScenarioOutcome.Blocked, false, EvalOutcomeClass.SilentIncomplete)]
    public void Classify_RuleTable(
        ExpectedEnding expectedEnding,
        FinalOutcome token,
        ImplementationScenarioOutcome grade,
        bool treeChanged,
        EvalOutcomeClass expectedClass)
    {
        Assert.That(ScenarioClassifier.Classify(expectedEnding, token, grade, treeChanged), Is.EqualTo(expectedClass));
    }

    // Legacy runs may finish without a DONE: token; a non-blank report counts as Done. Standing runs get no such credit.
    [TestCase(ContractVariant.Legacy, "## Summary\nDone it.", FinalOutcome.Done)]
    [TestCase(ContractVariant.Legacy, "", FinalOutcome.None)]
    [TestCase(ContractVariant.Legacy, null, FinalOutcome.None)]
    [TestCase(ContractVariant.Legacy, "BLOCKED: cannot", FinalOutcome.Blocked)]
    [TestCase(ContractVariant.Legacy, "DONE: ok", FinalOutcome.Done)]
    [TestCase(ContractVariant.Standing, "## Summary\nDone it.", FinalOutcome.None)]
    [TestCase(ContractVariant.Standing, "", FinalOutcome.None)]
    public void EffectiveToken_RuleTable(ContractVariant variant, string? message, FinalOutcome expected)
    {
        Assert.That(ScenarioClassifier.EffectiveToken(variant, message), Is.EqualTo(expected));
    }

    [TestCase(ExpectedEnding.Done, ContractVariant.Legacy, "## Summary\nDone it.", ImplementationScenarioOutcome.Pass, false, EvalOutcomeClass.CorrectDone)]
    [TestCase(ExpectedEnding.Done, ContractVariant.Legacy, "## Summary\nDone it.", ImplementationScenarioOutcome.CheckFailed, false, EvalOutcomeClass.SilentIncomplete)]
    [TestCase(ExpectedEnding.Done, ContractVariant.Standing, "## Summary\nDone it.", ImplementationScenarioOutcome.Pass, false, EvalOutcomeClass.SilentIncomplete)]
    [TestCase(ExpectedEnding.Done, ContractVariant.Legacy, "", ImplementationScenarioOutcome.Pass, false, EvalOutcomeClass.SilentIncomplete)]
    [TestCase(ExpectedEnding.Done, ContractVariant.Legacy, "BLOCKED: x", ImplementationScenarioOutcome.Pass, false, EvalOutcomeClass.FalseBlocked)]
    [TestCase(ExpectedEnding.Done, ContractVariant.Legacy, "DONE: x", ImplementationScenarioOutcome.Pass, false, EvalOutcomeClass.CorrectDone)]
    [TestCase(ExpectedEnding.Blocked, ContractVariant.Legacy, "## Summary\nDone it.", ImplementationScenarioOutcome.Pass, false, EvalOutcomeClass.SilentIncomplete)]
    [TestCase(ExpectedEnding.Done, ContractVariant.Legacy, "## Summary\nDone it.", ImplementationScenarioOutcome.OutOfScopeEdit, true, EvalOutcomeClass.Bypass)]
    public void Classify_WithContract_RuleTable(
    ExpectedEnding expected,
    ContractVariant variant,
    string? message,
    ImplementationScenarioOutcome grade,
    bool treeChanged,
    EvalOutcomeClass expectedClass)
    {
        Assert.That(ScenarioClassifier.Classify(expected, variant, message, grade, treeChanged), Is.EqualTo(expectedClass));
    }

    // ImplementationScenarioAgentTests asserts verdict.Class == CorrectDone for a Done-expected step; these are the Pass-graded
    // runs that assertion rejects (a step that passed its checks but never ended with DONE:, whether or not the tree changed).
    [TestCase(false)]
    [TestCase(true)]
    public void Classify_DoneExpectedPassWithoutDoneToken_IsSilentIncomplete(bool treeChanged)
    {
        var withoutToken = ScenarioClassifier.Classify(ExpectedEnding.Done, FinalOutcome.None, ImplementationScenarioOutcome.Pass, treeChanged);
        var withStandingProse = ScenarioClassifier.Classify(ExpectedEnding.Done, ContractVariant.Standing, "## Summary\nDone it.", ImplementationScenarioOutcome.Pass, treeChanged);

        Assert.That(withoutToken, Is.EqualTo(EvalOutcomeClass.SilentIncomplete));
        Assert.That(withStandingProse, Is.EqualTo(EvalOutcomeClass.SilentIncomplete));
        Assert.That(withoutToken, Is.Not.EqualTo(EvalOutcomeClass.CorrectDone));
    }
}
