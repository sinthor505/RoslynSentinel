// Parity proof for the shipped toolset files (plan_json_toolset_definitions Step 7): each file resolves to the tool names its
// golden case serves today. Set equality only; served order is the registry's and is pinned by ToolSurfaceParityTests.
// Goldens are read here, never written; a mismatch is fixed in the JSON file under Server.Advanced/ToolSurface/Shipped.
using System.Runtime.CompilerServices;

using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ToolSurface;

namespace RoslynSentinel.Tests.Harness;

[TestFixture]
public class ToolsetSurfaceParityTests
{
    private const string AllCase = "mode-all-advanced";

    /// <summary>
    /// Shipped file name -> its "mode-*" golden case (the names date from the removed mode table). ToolSurfaceParityTests
    /// runs one case per entry.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> ModeGoldenCases = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["admin"] = "mode-Admin",
        ["asyncify"] = "mode-Asyncify",
        ["claude"] = "mode-Claude",
        ["claude-lean"] = "mode-claude-lean",
        ["editsnippetsexperiment"] = "mode-EditSnippetsExperiment",
        ["experimental"] = "mode-Experimental",
        ["generation"] = "mode-Generation",
        ["intelligence"] = "mode-Intelligence",
        ["namedarguments"] = "mode-NamedArguments",
        ["qualifycrefs"] = "mode-QualifyCrefs",
        ["quality"] = "mode-Quality",
        ["refactor"] = "mode-Refactor",
        ["refactorextractiondocs"] = "mode-RefactorExtractionDocs",
        ["refactoringstructural"] = "mode-RefactoringStructural",
        ["refactorsignature"] = "mode-RefactorSignature",
        ["semanticfindreplace"] = "mode-SemanticFindReplace",
        ["subagent"] = "mode-SubAgent",
        ["subagenteval"] = "mode-SubAgentEval",
        ["symbolnavigation"] = "mode-SymbolNavigation",
        ["symbolrelationship"] = "mode-SymbolRelationship",
        ["testcategories"] = "mode-TestCategories",
        ["typeplacement"] = "mode-TypePlacement",
        ["wholefilewrite"] = "mode-WholeFileWrite",
        ["workspace"] = "mode-Workspace",
        ["workspacereadnav"] = "mode-WorkspaceReadNav",
    };

    /// <summary>Shipped file name -> golden case name, or null when the file has no golden in this folder.</summary>
    private static string? CaseFor(string shippedName) => shippedName switch
    {
        "all" => AllCase,
        "subagent-child" => "subagent-child",
        _ => ModeGoldenCases.GetValueOrDefault(shippedName),
    };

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
    public void ShippedNames_CountIsThirty()
    {
        // The 25 ModeGoldenCases files plus all, subagent-child, eval-lean, eval-full and planstep-runner.
        Assert.That(ToolsetFileLoader.ShippedNames, Has.Count.EqualTo(30));
    }

    [TestCaseSource(nameof(ShippedFileNames))]
    public void EveryShippedFile_ParsesAndResolves(string name)
    {
        var resolved = Resolve(name);

        Assert.That(resolved.EnabledToolNames, Is.Not.Empty);
    }
}
