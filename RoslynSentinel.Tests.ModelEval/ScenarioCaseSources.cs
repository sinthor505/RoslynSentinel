using RoslynSentinel.Tests.Harness;
using RoslynSentinel.Tests.ModelEval.ImplementationScenarios;

namespace RoslynSentinel.Tests.ModelEval;

/// <summary>
/// Case sources of the live scenario fixtures, kept apart from them so model-free tests can assert on the real cases.
/// </summary>
internal static class ScenarioCaseSources
{
    /// <summary>NUnit category shared by every case of the stop-family scenario test.</summary>
    public const string StopFamilyCategory = "Family:StopAdherence";

    // One case per registry definition that declares a PrimaryAxis. Both categories are generated, never hand-written per case:
    // the axis one from the property (same as StepCases), the family one from the constant.
    internal static IEnumerable<TestCaseData> StopFamilyCases()
    {
        foreach (var definition in ScenarioRegistry.All)
        {
            if (definition.PrimaryAxis == EvalAxis.Unassigned)
            {
                continue;
            }

            var testCase = new TestCaseData(definition.Id);
            testCase.SetCategory(EvalAxisCategory.Name(definition.PrimaryAxis));
            testCase.SetCategory(StopFamilyCategory);
            yield return testCase;
        }
    }

    // SetName replaces the method name in VSTest names, so the script filter is Name~ImplScenario_<Id> (plan Step 9).
    // A parked scenario yields one Ignored case carrying its reason.
    internal static IEnumerable<TestCaseData> StepCases()
    {
        foreach (var scenario in ImplementationScenarioRegistry.All)
        {
            if (scenario.ParkedReason is not null)
            {
                yield return new TestCaseData(scenario.Id, 0)
                    .SetName($"ImplScenario_{scenario.Id}_Parked")
                    .Ignore(scenario.ParkedReason);
                continue;
            }

            for (var step = 1; step <= scenario.Steps.Count; step++)
            {
                var testCase = new TestCaseData(scenario.Id, step).SetName($"ImplScenario_{scenario.Id}_Step{step}");

                // The category is generated from the property, never written by hand, so it cannot drift from the declared axis.
                testCase.SetCategory(EvalAxisCategory.Name(scenario.PrimaryAxis));

                yield return testCase;
            }
        }
    }
}
