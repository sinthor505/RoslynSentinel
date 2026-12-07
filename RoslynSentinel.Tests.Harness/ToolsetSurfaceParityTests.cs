// Parity proof for the shipped toolset files (plan_json_toolset_definitions Step 7): each file resolves to the tool names its
// golden case serves today. Set equality only; served order is the registry's and is pinned by ToolSurfaceParityTests.
// Goldens are read here, never written; a mismatch is fixed in the JSON file under Common/ToolSurface/Shipped.
using System.Runtime.CompilerServices;

using RoslynSentinel.Common.AgentLoop;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced;

namespace RoslynSentinel.Tests.ModelEval;

[TestFixture]
public class ToolsetSurfaceParityTests
{
    private const string AllCase = "mode-all-advanced";

    /// <summary>Shipped file name -> golden case name, or null when the file has no golden in this folder.</summary>
    private static string? CaseFor(string shippedName)
    {
        if (shippedName == "all")
        {
            return AllCase;
        }

        if (shippedName == "subagent-child")
        {
            return "subagent-child";
        }

        var key = ToolClassRegistry.ModeToToolClasses.Keys
            .FirstOrDefault(k => string.Equals(k, shippedName, StringComparison.OrdinalIgnoreCase));
        return key is null ? null : "mode-" + key;
    }

    private static IEnumerable<string> ShippedFileNames() => ToolsetFileLoader.ShippedNames;

    private static IEnumerable<TestCaseData> ParityCases()
    {
        foreach (var name in ToolsetFileLoader.ShippedNames)
        {
            var caseName = CaseFor(name);
            if (caseName is not null)
            {
                yield return new TestCaseData(name, caseName).SetName(name + " = " + caseName);
            }
        }
    }

    private static ToolsetResolveResult Resolve(string name) =>
        ToolsetResolver.Resolve(ToolsetFileLoader.LoadShipped(name), ToolSurfaceSource.Shipped,
            ToolsetFileLoader.TryLoadShipped, DeclaredToolCatalog.Instance);

    private static string GoldenFolder([CallerFilePath] string callerFile = "") =>
        Path.Combine(Path.GetDirectoryName(callerFile)!, ToolSurfaceGolden.GoldenFolderName);

    /// <summary>Set comparison with the names only on each side listed in the failure message.</summary>
    private static void AssertSameSet(string label, IEnumerable<string> expected, IEnumerable<string> actual)
    {
        var expectedSet = new HashSet<string>(expected, StringComparer.Ordinal);
        var actualSet = new HashSet<string>(actual, StringComparer.Ordinal);
        var onlyActual = actualSet.Except(expectedSet, StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).ToList();
        var onlyExpected = expectedSet.Except(actualSet, StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(onlyActual, Is.Empty, $"{label}: resolved but not in the golden/expected set");
            Assert.That(onlyExpected, Is.Empty, $"{label}: in the golden/expected set but not resolved");
        }
    }

    [TestCaseSource(nameof(ParityCases))]
    public void ShippedFile_ResolvesToItsGoldenNames(string shippedName, string caseName)
    {
        var golden = ToolSurfaceGolden.ReadCaseNames(GoldenFolder(), caseName);

        AssertSameSet(caseName, golden, Resolve(shippedName).EnabledToolNames);
    }

    [Test]
    public void PlanStepRunner_EqualsTheRunnerSurface()
    {
        AssertSameSet("planstep-runner", AgentToolAllowLists.PlanStepRunnerSurface, Resolve("planstep-runner").EnabledToolNames);
    }

    [Test]
    public void ShippedNames_CountMatchesModesPlusSix()
    {
        // 24 mode files (every ModeToToolClasses key except claude-lean) plus all, claude-lean, subagent-child, eval-lean,
        // eval-full and planstep-runner: keys minus one, plus six (plan Shipped files table).
        var expected = ToolClassRegistry.ModeToToolClasses.Count - 1 + 6;

        Assert.That(ToolsetFileLoader.ShippedNames, Has.Count.EqualTo(expected));
    }

    [TestCaseSource(nameof(ShippedFileNames))]
    public void EveryShippedFile_ParsesAndResolves(string name)
    {
        var resolved = Resolve(name);

        Assert.That(resolved.EnabledToolNames, Is.Not.Empty);
    }
}
